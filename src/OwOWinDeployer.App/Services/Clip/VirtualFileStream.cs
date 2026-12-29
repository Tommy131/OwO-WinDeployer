using System.Buffers;
using System.IO;
using System.Runtime.InteropServices;
using System.Runtime.InteropServices.ComTypes;
using OwOWinDeployer.App.Services.Link.Files;

namespace OwOWinDeployer.App.Services.Clip;

internal sealed class VirtualFileStream(long size,
    Func<(Func<long, Memory<byte>, CancellationToken, Task> Read, IDisposable? Owner)> open,
    Func<bool> online, CancellationToken lifetime, CancellationToken operation,
    Action<long, int>? deliveredRange = null) : IDisposable
{
    private const int ReadFault = unchecked((int)0x8003001E), Cancelled = unchecked((int)0x800704C7),
        AccessDenied = unchecked((int)0x80030005), InvalidFunction = unchecked((int)0x80030001);
    private long _position, _bufferStart;
    private byte[]? _buffer;
    private int _bufferLength;
    private readonly (Func<long, Memory<byte>, CancellationToken, Task> Read, IDisposable? Owner) _reader = open();

    internal void VerifyEmptyFile()
    {
        if (size != 0) return;
        Fetch(0, Memory<byte>.Empty);
        deliveredRange?.Invoke(0, 0);
    }

    // The data object is called in its own STA. Run asynchronous IO off that apartment.
    private void Fetch(long offset, Memory<byte> buffer)
    {
        using var stop = CancellationTokenSource.CreateLinkedTokenSource(lifetime, operation);
        Task.Run(() => _reader.Read(offset, buffer, stop.Token), stop.Token).GetAwaiter().GetResult();
    }

    public int Read(IntPtr destination, int count, IntPtr bytesRead)
    {
        var start = _position;
        var result = ReadCore(destination, count, out var delivered);
        if (delivered != 0) deliveredRange?.Invoke(start, delivered);
        if (bytesRead != IntPtr.Zero) Marshal.WriteInt32(bytesRead, delivered);
        return result;
    }

    private int ReadCore(IntPtr destination, int count, out int delivered)
    {
        delivered = 0;
        if (count < 0 || count > 0 && destination == IntPtr.Zero) return InvalidFunction;
        try
        {
            lifetime.ThrowIfCancellationRequested();
            operation.ThrowIfCancellationRequested();
            while (delivered < count && _position < size)
            {
                if (_position < _bufferStart || _position - _bufferStart >= _bufferLength || !online())
                {
                    var length = (int)Math.Min(DeviceFiles.ClipboardReadSize, size - _position);
                    _buffer ??= new byte[Math.Min(DeviceFiles.ClipboardReadSize, size)];
                    _bufferLength = 0;
                    Fetch(_position, _buffer.AsMemory(0, length));
                    _bufferStart = _position;
                    _bufferLength = length;
                }
                var start = (int)(_position - _bufferStart);
                var take = Math.Min(count - delivered, _bufferLength - start);
                Marshal.Copy(_buffer!, start, destination + delivered, take);
                _position += take;
                delivered += take;
            }
            return delivered == count ? 0 : 1;
        }
        catch (OperationCanceledException) { return Cancelled; }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException or System.Text.Json.JsonException) { return ReadFault; }
    }

    public int Seek(long offset, int origin, IntPtr position)
    {
        if (origin is < 0 or > 2) return InvalidFunction;
        long next;
        try { next = checked((origin == 0 ? 0 : origin == 1 ? _position : size) + offset); }
        catch (OverflowException) { return InvalidFunction; }
        if (next < 0) return InvalidFunction;
        _position = next;
        if (position != IntPtr.Zero) Marshal.WriteInt64(position, next);
        return 0;
    }

    [UnmanagedFunctionPointer(CallingConvention.StdCall)]
    private delegate int WriteStream(IntPtr stream, IntPtr data, int count, out int written);

    public int CopyTo(IntPtr target, long count, IntPtr bytesRead, IntPtr bytesWritten)
    {
        if (count < 0 || target == IntPtr.Zero) return InvalidFunction;
        long totalRead = 0, totalWritten = 0;
        var buffer = ArrayPool<byte>.Shared.Rent(FileChannel.BufferSize);
        var pin = GCHandle.Alloc(buffer, GCHandleType.Pinned);
        try
        {
            // Invoke IStream::Write directly. COM may supply a managed CCW or a native stream.
            var write = Marshal.GetDelegateForFunctionPointer<WriteStream>(Marshal.ReadIntPtr(Marshal.ReadIntPtr(target), 4 * IntPtr.Size));
            var pointer = pin.AddrOfPinnedObject();
            while (totalRead < count)
            {
                var hr = ReadCore(pointer, (int)Math.Min(count - totalRead, FileChannel.BufferSize), out var got);
                totalRead += got;
                if (hr < 0) return hr;
                if (got != 0)
                {
                    var result = write(target, pointer, got, out var written);
                    totalWritten += written;
                    if (written > 0 && written <= got) deliveredRange?.Invoke(_position - got, written);
                    if (result < 0) return result;
                    if (written != got) return unchecked((int)0x8003001D); // STG_E_WRITEFAULT
                }
                if (hr == 1) return 1;
            }
            return 0;
        }
        finally
        {
            pin.Free();
            ArrayPool<byte>.Shared.Return(buffer, clearArray: true);
            if (bytesRead != IntPtr.Zero) Marshal.WriteInt64(bytesRead, totalRead);
            if (bytesWritten != IntPtr.Zero) Marshal.WriteInt64(bytesWritten, totalWritten);
        }
    }

    public int Stat(out STATSTG stat, int flags) { stat = new() { type = 2, cbSize = size }; return 0; }
    internal VirtualFileStream Clone() => new(size, open, online, lifetime, operation, deliveredRange) { _position = _position };

    public void Dispose() => _reader.Owner?.Dispose();

    public int Write(IntPtr buffer, int count, IntPtr written) => AccessDenied;
    public int SetSize(long newSize) => AccessDenied;
    public int Commit(int flags) => 0;
    public int Revert() => InvalidFunction;
    public int LockRegion(long offset, long count, int type) => InvalidFunction;
    public int UnlockRegion(long offset, long count, int type) => InvalidFunction;
}
