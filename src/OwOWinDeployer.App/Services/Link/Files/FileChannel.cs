using System.Buffers.Binary;
using System.IO;
using System.Text.Json;

namespace OwOWinDeployer.App.Services.Link.Files;

internal enum FileResult { Ok, Complete, Paused, Cancelled, Full, Unsafe, Hash, Read, Write, Limit, Missing, Changed, Busy, StateWrite, KeepAlive, Unreachable, Revoked }
internal sealed class FileTransferException(FileResult result, bool fromPeer = false) : IOException
{
    public FileResult Result { get; } = result;
    public bool FromPeer { get; } = fromPeer;
}
internal sealed class FileNetworkException(Exception inner) : IOException("File connection interrupted", inner) { }

internal sealed record FileOffer(Guid Id, string Name, int Count, long Total, int Skipped, bool Cancel = false,
    int Version = 1, bool Retry = false, bool FromReceiver = false, bool Flow = false, bool UserRetry = false,
    [property: System.Text.Json.Serialization.JsonIgnore(Condition = System.Text.Json.Serialization.JsonIgnoreCondition.WhenWritingDefault)]
    bool Clipboard = false,
    [property: System.Text.Json.Serialization.JsonIgnore(Condition = System.Text.Json.Serialization.JsonIgnoreCondition.WhenWritingNull)]
    ClipboardRange? Range = null,
    [property: System.Text.Json.Serialization.JsonIgnore(Condition = System.Text.Json.Serialization.JsonIgnoreCondition.WhenWritingNull)]
    ClipboardPasteRequest? Paste = null,
    [property: System.Text.Json.Serialization.JsonIgnore(Condition = System.Text.Json.Serialization.JsonIgnoreCondition.WhenWritingDefault)]
    bool PasteHistory = false);
internal sealed record FileEntry(string Path, long Size, long Stamp, bool Directory = false);
internal sealed record FileReply(FileResult Result, long Offset = 0, string? Prefix = null, long Committed = 0);
internal sealed record FileCursor(int Index, long? Total = null);
internal sealed record FileSource(string Path, string Name, bool Directory);
internal sealed record FilePlan(FileSource[] Entries, int Skipped, int Hidden = 0);

internal sealed class FileChannel(Stream stream, CancellationToken cancellation) : IDisposable
{
    internal const int BufferSize = 128 * 1024;
    internal const int WindowSize = 4 * 1024 * 1024;
    private const int MaxFrame = 200 * 1024;
    private static readonly JsonSerializerOptions Protocol = new() { RespectRequiredConstructorParameters = true };
    private readonly CancellationTokenSource _read = CancellationTokenSource.CreateLinkedTokenSource(cancellation);
    private readonly CancellationTokenSource _write = CancellationTokenSource.CreateLinkedTokenSource(cancellation);
    private readonly byte[] _readLength = new byte[4], _writeLength = new byte[4];
    public CancellationToken Lifetime => cancellation;

    public async ValueTask ReadBytesAsync(Memory<byte> bytes, TimeSpan? timeout = null)
    {
        _read.CancelAfter(timeout ?? LinkWire.TransferTimeout);
        try { await stream.ReadExactlyAsync(bytes, _read.Token); }
        catch (IOException ex) { throw new FileNetworkException(ex); }
        finally { _read.CancelAfter(Timeout.Infinite); }
    }

    public async ValueTask WriteBytesAsync(ReadOnlyMemory<byte> bytes)
    {
        _write.CancelAfter(LinkWire.TransferTimeout);
        try { await stream.WriteAsync(bytes, _write.Token); }
        catch (IOException ex) { throw new FileNetworkException(ex); }
        finally { _write.CancelAfter(Timeout.Infinite); }
    }

    public async Task<T> ReadAsync<T>() where T : class
    {
        await ReadBytesAsync(_readLength);
        var length = BinaryPrimitives.ReadInt32BigEndian(_readLength);
        if (length is < 1 or > MaxFrame) throw new FileTransferException(FileResult.Unsafe);
        var bytes = new byte[length];
        await ReadBytesAsync(bytes);
        return JsonSerializer.Deserialize<T>(bytes, Protocol) ?? throw new FileTransferException(FileResult.Unsafe);
    }

    public async Task WriteAsync<T>(T message)
    {
        var bytes = JsonSerializer.SerializeToUtf8Bytes(message);
        if (bytes.Length > MaxFrame) throw new FileTransferException(FileResult.Limit);
        BinaryPrimitives.WriteInt32BigEndian(_writeLength, bytes.Length);
        await WriteBytesAsync(_writeLength);
        await WriteBytesAsync(bytes);
    }

    public async Task SyncHashAsync(Func<CancellationToken, Task> hash)
    {
        using var stop = CancellationTokenSource.CreateLinkedTokenSource(Lifetime);
        var incoming = ReadHashReadyAsync();
        var local = Task.Run(() => hash(stop.Token), stop.Token);
        try
        {
            while (!local.IsCompleted)
            {
                var interval = Task.Delay(TimeSpan.FromSeconds(5), stop.Token);
                await Task.WhenAny(local, interval, incoming.IsCompletedSuccessfully ? local : incoming);
                if (incoming.IsFaulted || incoming.IsCanceled) await incoming;
                if (!local.IsCompleted && interval.IsCompletedSuccessfully)
                    await WriteAsync(new FileReply(FileResult.KeepAlive));
            }
            await local;
            await WriteAsync(new FileReply(FileResult.Ok));
            await incoming;
        }
        catch
        {
            stop.Cancel();
            await _read.CancelAsync();
            try { await local; } catch (Exception) { }
            try { await incoming; } catch (Exception) { }
            throw;
        }
    }

    private async Task ReadHashReadyAsync()
    {
        // A ready peer keeps reading while the slower peer finishes hashing.
        FileReply reply;
        do { reply = await ReadAsync<FileReply>(); } while (reply.Result == FileResult.KeepAlive);
        if (reply.Result != FileResult.Ok) throw Rejected(reply.Result);
    }

    public async Task<long> ExpectAsync()
    {
        var reply = await ReadAsync<FileReply>();
        if (reply.Result == FileResult.Ok) return reply.Offset;
        throw Rejected(reply.Result);
    }

    public static FileTransferException Rejected(FileResult result) => new(Enum.IsDefined(result)
        && result is not (FileResult.Ok or FileResult.Complete) ? result : FileResult.Unsafe, fromPeer: true);

    public void Dispose() { _read.Dispose(); _write.Dispose(); }
}
