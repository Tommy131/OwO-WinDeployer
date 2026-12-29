using System.IO;

namespace OwOWinDeployer.App.Services.Link.Files;

internal sealed record ClipboardFile(string Path, long Size, bool Directory);
internal sealed record ClipboardManifest(Guid Id, string Peer, long Epoch, ClipboardFile[] Entries, bool PasteHistory = false);
internal sealed record ClipboardRange(int Index, long Offset, int Length);

internal sealed partial class DeviceFiles
{
    internal const int ClipboardPathLimit = 259;
    internal const int ClipboardReadSize = 1024 * 1024;
    private const int ClipboardPageSize = 64;
    private static readonly TimeSpan ClipboardDialTimeout = TimeSpan.FromSeconds(3);
    private static readonly TimeSpan ClipboardIdleTimeout = TimeSpan.FromSeconds(10);
    private readonly SemaphoreSlim _fileConnections = new(8, 8);
    private readonly SemaphoreSlim _clipboardConnections = new(4, 4);
    private readonly SemaphoreSlim _clipboardOffers = new(1, 1);
    private readonly object _clipboardGate = new();
    private readonly Queue<ClipboardSource> _clipboardSources = new();
    private sealed record ClipboardSource(ClipboardManifest Manifest, FileSource[] Sources,
        (long Size, long Written, long Changed, string Identity)[] Versions);

    internal event Func<ClipboardManifest, uint, Task>? ClipboardOffered;

    // False means this batch requires the regular file queue because of a long path.
    internal async Task<bool> OfferClipboardAsync(string peer, IReadOnlyList<string> paths)
    {
        var copiedAt = DateTime.UtcNow.ToFileTimeUtc();
        var permission = _hub.ClipboardFilesPermission(peer);
        var epoch = _hub.ClipboardFilesEpoch(peer);
        using var lifetime = CancellationTokenSource.CreateLinkedTokenSource(permission, _stop.Token);
        await _clipboardOffers.WaitAsync(lifetime.Token).ConfigureAwait(false);
        try
        {
            var source = await Task.Run(() => CaptureClipboard(peer, epoch, paths, copiedAt, lifetime.Token), lifetime.Token)
                .ConfigureAwait(false);
            if (source == null) return false;
            var manifest = source.Manifest;
            lifetime.Token.ThrowIfCancellationRequested();
            lock (_clipboardGate)
            {
                if (_clipboardSources.Count == 4) _clipboardSources.Dequeue();
                _clipboardSources.Enqueue(source);
            }
            await _hub.SendFilesAsync(peer, async (stream, token) =>
            {
                using var channel = new FileChannel(stream, token);
                await channel.WriteAsync(new FileOffer(manifest.Id, "", manifest.Entries.Length, 0, 0,
                    Version: 2, Clipboard: true, PasteHistory: true));
                await channel.ExpectAsync();
                foreach (var page in manifest.Entries.Chunk(ClipboardPageSize))
                    await channel.WriteAsync(page);
                await channel.ExpectAsync();
            }, lifetime.Token, clipboard: true, dialTimeout: ClipboardDialTimeout);
            return true;
        }
        finally { _clipboardOffers.Release(); }
    }

    private static ClipboardSource? CaptureClipboard(string peer, long epoch, IReadOnlyList<string> paths, long copiedAt,
        CancellationToken token)
    {
        var plan = FilePaths.Scan(paths, token);
        if (plan.Entries.Length == 0) throw new FileTransferException(FileResult.Read);
        if (plan.Entries.Any(e => e.Name.Length > ClipboardPathLimit)) return null;
        var entries = new ClipboardFile[plan.Entries.Length];
        var versions = new (long Size, long Written, long Changed, string Identity)[entries.Length];
        for (var i = 0; i < entries.Length; i++)
        {
            token.ThrowIfCancellationRequested();
            var item = plan.Entries[i];
            if (!item.Directory)
            {
                using var parents = new FilePaths.DirectoryGuard(Path.GetDirectoryName(item.Path)!, create: false);
                using var file = FilePaths.OpenSource(item.Path);
                versions[i] = FilePaths.Snapshot(file);
                if (versions[i].Changed > copiedAt) throw new FileTransferException(FileResult.Changed);
            }
            entries[i] = new(FilePaths.CleanIncoming(item.Name), versions[i].Size, item.Directory);
        }
        ValidateClipboard(entries);
        return new(new(Guid.NewGuid(), peer, epoch, entries), plan.Entries, versions);
    }

    internal static void ValidateClipboard(ClipboardFile[] entries)
    {
        if (entries.Length is < 1 or > FilePaths.EntryLimit) throw new FileTransferException(FileResult.Limit);
        var paths = new HashSet<string>(StringComparer.OrdinalIgnoreCase);
        var directories = new HashSet<string>(StringComparer.Ordinal);
        long total = 0;
        var files = 0;
        foreach (var entry in entries)
        {
            if (entry?.Path is not { Length: > 0 and <= ClipboardPathLimit } path
                || path != FilePaths.CleanIncoming(path) || entry.Size < 0 || entry.Size > long.MaxValue - total
                || entry.Directory && entry.Size != 0 || !paths.Add(path))
                throw new FileTransferException(FileResult.Unsafe);
            FilePaths.Target(@"C:\", path);
            var slash = path.LastIndexOf('/');
            if (slash >= 0 && !directories.Contains(path[..slash]))
                throw new FileTransferException(FileResult.Unsafe);
            if (entry.Directory) directories.Add(path);
            else files++;
            if (files > FilePaths.Limit || directories.Count > FilePaths.Limit)
                throw new FileTransferException(FileResult.Limit);
            total += entry.Size;
        }
    }

    private async Task HandleClipboardOfferAsync(LinkWire wire, FileChannel first, FileOffer offer)
    {
        ValidateClipboardOffer(offer);
        var peer = wire.PeerFingerprint;
        var permission = _hub.ClipboardFilesPermission(peer);
        if (permission.IsCancellationRequested) throw new FileTransferException(FileResult.Cancelled);
        using var lifetime = CancellationTokenSource.CreateLinkedTokenSource(first.Lifetime, permission);
        using var channel = new FileChannel(wire.FileStream, lifetime.Token);
        if (offer.Range != null || offer.Paste != null)
        {
            var manifestId = offer.Id;
            var pasteId = offer.Paste?.Id;
            while (true)
            {
                if (offer.Count != 0 || offer.PasteHistory || offer.Id != manifestId || offer.Paste?.Id != pasteId)
                    throw new FileTransferException(FileResult.Unsafe);
                channel.Lifetime.ThrowIfCancellationRequested();
                var epoch = _hub.ClipboardFilesEpoch(peer);
                if (offer.Paste is { } paste)
                {
                    await ServePasteAsync(channel, peer, epoch, offer);
                    if (paste.End != null) return;
                }
                else if (offer.Range is { } range)
                {
                    var source = FindClipboardSource(peer, epoch, offer.Id)
                        ?? throw new FileTransferException(FileResult.Missing);
                    await WriteClipboardRangeAsync(channel, await ReadClipboardRangeAsync(channel, source, range));
                }
                else throw new FileTransferException(FileResult.Unsafe);
                lifetime.CancelAfter(ClipboardIdleTimeout);
                offer = await channel.ReadAsync<FileOffer>();
                lifetime.CancelAfter(Timeout.InfiniteTimeSpan);
                ValidateClipboardOffer(offer);
            }
        }

        var offerEpoch = _hub.ClipboardFilesEpoch(peer);
        if (offer.Count is < 1 or > FilePaths.EntryLimit) throw new FileTransferException(FileResult.Limit);
        var received = ClipboardOffered;
        var sequence = received == null ? 0 : ClipboardMonitor.GetClipboardSequenceNumber();
        lifetime.CancelAfter(TimeSpan.FromSeconds(45));
        await channel.WriteAsync(new FileReply(FileResult.Ok));
        var entries = new ClipboardFile[offer.Count];
        for (var i = 0; i < entries.Length;)
        {
            var page = await channel.ReadAsync<ClipboardFile[]>();
            if (page.Length != Math.Min(ClipboardPageSize, entries.Length - i))
                throw new FileTransferException(FileResult.Unsafe);
            page.CopyTo(entries, i);
            i += page.Length;
        }
        ValidateClipboard(entries);
        channel.Lifetime.ThrowIfCancellationRequested();
        if (received != null) await received(new(offer.Id, peer, offerEpoch, entries, offer.PasteHistory), sequence);
        await channel.WriteAsync(new FileReply(FileResult.Ok));
    }

    private static void ValidateClipboardOffer(FileOffer offer)
    {
        if (offer is not { Version: 2, Clipboard: true, Name: "", Total: 0, Skipped: 0, Cancel: false,
                Retry: false, FromReceiver: false, Flow: false, UserRetry: false } || offer.Id == Guid.Empty)
            throw new FileTransferException(FileResult.Unsafe);
    }

    private ClipboardSource? FindClipboardSource(string peer, long epoch, Guid id)
    {
        lock (_clipboardGate)
            return _clipboardSources.FirstOrDefault(s => s.Manifest.Id == id && s.Manifest.Peer == peer && s.Manifest.Epoch == epoch);
    }

    private static async Task<byte[]> ReadClipboardRangeAsync(FileChannel channel, ClipboardSource source, ClipboardRange range)
    {
        var (index, offset, length) = range;
        if ((uint)index >= source.Sources.Length || offset < 0 || length is < 0 or > ClipboardReadSize)
            throw new FileTransferException(FileResult.Unsafe);
        var entry = source.Manifest.Entries[index];
        if (entry.Directory || offset > entry.Size || length > entry.Size - offset || length == 0 && entry.Size != 0)
            throw new FileTransferException(FileResult.Unsafe);
        var bytes = new byte[length];
        try
        {
            var path = source.Sources[index].Path;
            using var parents = new FilePaths.DirectoryGuard(Path.GetDirectoryName(path)!, create: false);
            await using var file = FilePaths.OpenSource(path);
            if (FilePaths.Snapshot(file) != source.Versions[index])
                throw new FileTransferException(FileResult.Changed);
            file.Position = offset;
            await file.ReadExactlyAsync(bytes, channel.Lifetime);
        }
        catch (Exception ex) when (FilePaths.IsPathError(ex)) { throw new FileTransferException(FileResult.Changed); }
        channel.Lifetime.ThrowIfCancellationRequested();
        return bytes;
    }

    private static async Task WriteClipboardRangeAsync(FileChannel channel, byte[] bytes)
    {
        await channel.WriteAsync(new FileReply(FileResult.Ok, bytes.Length));
        await channel.WriteBytesAsync(bytes);
    }

    internal bool ClipboardAvailable(ClipboardManifest manifest) => _hub.ClipboardFilesAvailable(manifest.Peer, manifest.Epoch);

    internal ClipboardReader OpenClipboard(ClipboardManifest manifest, CancellationToken lifetime = default)
        => new(this, manifest, lifetime);

    internal sealed class ClipboardReader : IDisposable
    {
        private readonly DeviceFiles _files;
        private readonly ClipboardManifest _manifest;
        private readonly CancellationTokenSource _stop;
        private readonly CancellationToken _lifetime;
        private readonly SemaphoreSlim _reads = new(1, 1);
        private ClipboardSocket? _socket;
        private int _disposed;

        internal ClipboardReader(DeviceFiles files, ClipboardManifest manifest, CancellationToken lifetime)
        {
            _files = files;
            _manifest = manifest;
            _stop = CancellationTokenSource.CreateLinkedTokenSource(files._stop.Token, lifetime);
            _lifetime = _stop.Token;
        }

        internal async Task ReadAsync(int index, long offset, Memory<byte> buffer, CancellationToken stop)
            => await ExchangeAsync(new(index, offset, buffer.Length), buffer, null, stop).ConfigureAwait(false);

        internal async Task<FileReply> ExchangeAsync(ClipboardRange? range, Memory<byte> buffer,
            ClipboardPasteRequest? paste, CancellationToken stop)
        {
            using var deadline = CancellationTokenSource.CreateLinkedTokenSource(stop, _lifetime);
            deadline.CancelAfter(TimeSpan.FromSeconds(15));
            try
            {
                await _reads.WaitAsync(deadline.Token).ConfigureAwait(false);
                try
                {
                    while (true)
                    {
                        deadline.Token.ThrowIfCancellationRequested();
                        if (_files.ClipboardAvailable(_manifest))
                        {
                            try
                            {
                                return await ExchangeOnSocketAsync(range, buffer, paste, deadline.Token).ConfigureAwait(false);
                            }
                            catch (Exception ex) when (ex is FileNetworkException or OperationCanceledException
                                or ObjectDisposedException or FileTransferException { Result: FileResult.Unreachable or FileResult.Busy }) { }
                        }
                        await Task.Delay(200, deadline.Token).ConfigureAwait(false);
                    }
                }
                catch
                {
                    CloseSocket();
                    throw;
                }
                finally { _reads.Release(); }
            }
            catch (OperationCanceledException) when (!stop.IsCancellationRequested && !_lifetime.IsCancellationRequested)
            {
                throw new FileTransferException(FileResult.Unreachable);
            }
        }

        private async Task<FileReply> ExchangeOnSocketAsync(ClipboardRange? range, Memory<byte> buffer,
            ClipboardPasteRequest? paste, CancellationToken stop)
        {
            try
            {
                if (_socket == null || _socket.Lifetime.IsCancellationRequested)
                {
                    CloseSocket();
                    var connection = await _files._hub.OpenFilesAsync(_manifest.Peer, stop,
                        clipboard: true, dialTimeout: ClipboardDialTimeout).ConfigureAwait(false);
                    _socket = new ClipboardSocket(connection, _lifetime);
                }
                _socket.SetIdle(false);
                using var request = CancellationTokenSource.CreateLinkedTokenSource(stop, _socket.Lifetime);
                using var channel = new FileChannel(_socket.Stream, request.Token);
                await channel.WriteAsync(new FileOffer(_manifest.Id, "", 0, 0, 0, Version: 2,
                    Clipboard: true, Range: range, Paste: paste)).ConfigureAwait(false);
                var reply = await channel.ReadAsync<FileReply>().ConfigureAwait(false);
                if (reply.Result is FileResult.Unreachable or FileResult.Busy
                    || paste == null && reply.Result != FileResult.Ok)
                    throw FileChannel.Rejected(reply.Result);
                if (reply.Result == FileResult.Ok && reply.Offset != buffer.Length)
                    throw new FileTransferException(FileResult.Unsafe);
                if (reply.Result == FileResult.Ok && range != null)
                    await channel.ReadBytesAsync(buffer).ConfigureAwait(false);
                request.Token.ThrowIfCancellationRequested();
                if (!_files.ClipboardAvailable(_manifest)) throw new OperationCanceledException();
                _socket.SetIdle(true);
                return reply;
            }
            catch
            {
                CloseSocket();
                throw;
            }
        }

        private void CloseSocket()
        {
            _socket?.Dispose();
            _socket = null;
        }

        public void Dispose()
        {
            if (Interlocked.Exchange(ref _disposed, 1) != 0) return;
            _stop.Cancel();
            _reads.Wait();
            try { CloseSocket(); }
            finally
            {
                _reads.Release();
                _stop.Dispose();
            }
        }

        private sealed class ClipboardSocket : IDisposable
        {
            private readonly DeviceHub.FileConnection _connection;
            private readonly CancellationTokenSource _stop;
            private readonly CancellationTokenRegistration _close;

            public ClipboardSocket(DeviceHub.FileConnection connection, CancellationToken lifetime)
            {
                _connection = connection;
                _stop = CancellationTokenSource.CreateLinkedTokenSource(connection.Permission, lifetime);
                _close = _stop.Token.UnsafeRegister(static state => ((DeviceHub.FileConnection)state!).Dispose(), connection);
            }

            public Stream Stream => _connection.Stream;
            public CancellationToken Lifetime => _stop.Token;
            public void SetIdle(bool idle) => _stop.CancelAfter(idle ? ClipboardIdleTimeout : Timeout.InfiniteTimeSpan);

            public void Dispose()
            {
                _close.Dispose();
                _stop.Dispose();
                _connection.Dispose();
            }
        }
    }
}
