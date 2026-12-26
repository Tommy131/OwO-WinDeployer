using System.Collections.Concurrent;
using System.IO;
using System.Security.Cryptography;
using System.Text;
using OwOWinDeployer.Core.I18n;

namespace OwOWinDeployer.App.Services.Ftp;

/// <summary>Executes one physical file transfer using isolated FTP sessions and atomic local downloads.</summary>
public sealed class FtpTransferExecutor : IFtpTransferExecutor, IDisposable
{
    private readonly FtpConnectionSnapshot _connection;
    private readonly IFtpTransferSessionFactory _sessions;
    private readonly long _largeFileThreshold;
    private readonly int _maxSegments;
    private readonly SemaphoreSlim _connectionSlots;
    private readonly TimeSpan _cleanupTimeout;
    private readonly long _resumeThreshold;
    // Partial files in use: two transfers writing into the same one would mix their data.
    private static readonly ConcurrentDictionary<string, bool> Claimed = new(StringComparer.OrdinalIgnoreCase);

    public FtpTransferExecutor(
        FtpConnectionSnapshot connection,
        IFtpTransferSessionFactory sessions,
        long largeFileThreshold = 64L * 1024 * 1024,
        int maxSegments = 4,
        int maxConnections = 8,
        TimeSpan? cleanupTimeout = null,
        long resumeThreshold = 1024 * 1024)
    {
        ArgumentNullException.ThrowIfNull(connection);
        ArgumentNullException.ThrowIfNull(sessions);
        if (largeFileThreshold < 1) throw new ArgumentOutOfRangeException(nameof(largeFileThreshold));
        if (maxSegments is < 2 or > 8) throw new ArgumentOutOfRangeException(nameof(maxSegments));
        if (maxConnections is < 1 or > 32) throw new ArgumentOutOfRangeException(nameof(maxConnections));
        if (cleanupTimeout is { } timeout && timeout <= TimeSpan.Zero)
            throw new ArgumentOutOfRangeException(nameof(cleanupTimeout));

        _connection = connection;
        _sessions = sessions;
        _largeFileThreshold = largeFileThreshold;
        _maxSegments = maxSegments;
        _connectionSlots = new SemaphoreSlim(maxConnections, maxConnections);
        _cleanupTimeout = cleanupTimeout ?? TimeSpan.FromSeconds(3);
        _resumeThreshold = resumeThreshold;   // below this, starting over costs less than leaving a partial file around
    }

    public Task ExecuteAsync(FtpTransferRequest request, IProgress<long> progress, CancellationToken cancellationToken)
        => request.Kind == FtpTransferEntryKind.Directory
            ? EnsureDirectoryAsync(request, cancellationToken)
            : request.Direction == FtpTransferDirection.Download
            ? DownloadAsync(request, progress, cancellationToken)
            : UploadAsync(request, progress, cancellationToken);

    private async Task EnsureDirectoryAsync(FtpTransferRequest request, CancellationToken cancellationToken)
    {
        if (request.Direction == FtpTransferDirection.Download)
        {
            Directory.CreateDirectory(request.DestinationPath);
            return;
        }

        using var slot = await AcquireConnectionAsync(cancellationToken).ConfigureAwait(false);
        using var session = await _sessions.ConnectAsync(_connection, cancellationToken).ConfigureAwait(false);
        await session.EnsureDirectoryAsync(request.DestinationPath, cancellationToken).ConfigureAwait(false);
    }

    private async Task DownloadAsync(FtpTransferRequest request, IProgress<long> progress, CancellationToken cancellationToken)
    {
        RejectExistingLocal(request);
        var destinationDir = Path.GetDirectoryName(request.DestinationPath);
        if (!string.IsNullOrEmpty(destinationDir)) Directory.CreateDirectory(destinationDir);

        // With a stamp the partial file is named after this very version of the source and survives a failure.
        var stamp = await ResumeStampAsync(request, cancellationToken).ConfigureAwait(false);
        var prefix = $"{request.DestinationPath}.owo-part-{Short($"{_connection.Host}|{_connection.Port}|{_connection.UserName}|{request.SourcePath}")}-";
        var temporaryPath = stamp == null ? "" : prefix + Short($"{stamp.Size}|{stamp.ModifiedUtc.Ticks}");
        if (stamp != null && !Claimed.TryAdd(temporaryPath, true)) stamp = null;
        if (stamp == null) temporaryPath = request.DestinationPath + ".owo-part-" + Guid.NewGuid().ToString("N");
        else DeleteOutdated(prefix, temporaryPath);

        var keep = false;
        try
        {
            var expected = stamp?.Size ?? request.Size;
            var have = stamp != null && File.Exists(temporaryPath) ? new FileInfo(temporaryPath).Length : 0;
            if (have > expected) { TryDelete(temporaryPath); have = 0; }
            keep = stamp != null;

            var done = false;
            if (have == 0 && expected >= _largeFileThreshold)
            {
                // Segments arrive out of order, so they are collected in a file that is never mistaken for a beginning.
                var segments = request.DestinationPath + ".owo-seg-" + Guid.NewGuid().ToString("N");
                var received = new long[_maxSegments];
                try
                {
                    await DownloadSegmentedAsync(request with { Size = expected }, segments, received, progress, cancellationToken).ConfigureAwait(false);
                    File.Move(segments, temporaryPath, overwrite: true);
                    done = true;
                }
                catch (Exception) when (!cancellationToken.IsCancellationRequested)
                {
                    if (stamp != null) Salvage(segments, temporaryPath, expected, received);
                    TryDelete(segments);
                    progress.Report(0);
                }
                catch
                {
                    if (stamp != null) Salvage(segments, temporaryPath, expected, received);
                    throw;
                }
                finally { TryDelete(segments); }
                have = !done && File.Exists(temporaryPath) ? new FileInfo(temporaryPath).Length : 0;
            }

            if (!done && !(have > 0 && have == expected))
                await DownloadSingleAsync(request.SourcePath, temporaryPath, have, progress, cancellationToken).ConfigureAwait(false);

            cancellationToken.ThrowIfCancellationRequested();
            var actualSize = new FileInfo(temporaryPath).Length;
            if ((stamp != null || expected > 0) && actualSize != expected)
            {
                keep &= actualSize < expected;
                throw new IOException(Localizer.Format("ftp.error.sizeDownloaded", expected, actualSize));
            }
            if (stamp != null)
            {
                progress.Report(actualSize);
                try { File.SetLastWriteTimeUtc(temporaryPath, stamp.ModifiedUtc); } catch (IOException) { /* best effort */ }
            }

            keep = false;
            RejectExistingLocal(request);
            File.Move(temporaryPath, request.DestinationPath, overwrite: request.Conflict == FtpConflictPolicy.Overwrite);
        }
        finally
        {
            if (!keep || (File.Exists(temporaryPath) && new FileInfo(temporaryPath).Length == 0)) TryDelete(temporaryPath);
            if (stamp != null) Claimed.TryRemove(temporaryPath, out _);
        }
    }

    private async Task<FtpFileStamp?> ResumeStampAsync(FtpTransferRequest request, CancellationToken cancellationToken)
    {
        if (!request.Resumable || request.Size < _resumeThreshold) return null;
        using var slot = await AcquireConnectionAsync(cancellationToken).ConfigureAwait(false);
        using var session = await _sessions.ConnectAsync(_connection, cancellationToken).ConfigureAwait(false);
        return session is IFtpResumableSession resumable
            ? await resumable.GetStampAsync(request.SourcePath, cancellationToken).ConfigureAwait(false) : null;
    }

    private static string Short(string identity) => Convert.ToHexString(SHA256.HashData(Encoding.UTF8.GetBytes(identity)))[..10];

    /// <summary>Partial files of an earlier version of the same source are of no use any more.</summary>
    private static void DeleteOutdated(string prefix, string current)
    {
        foreach (var path in Directory.EnumerateFiles(Path.GetDirectoryName(prefix)!, Path.GetFileName(prefix) + "*"))
            if (!path.Equals(current, StringComparison.OrdinalIgnoreCase)) TryDelete(path);
    }

    /// <summary>Keeps the unbroken beginning of an interrupted segmented download.</summary>
    private static void Salvage(string segments, string partial, long size, long[] received)
    {
        var count = received.Count(x => x >= 0);
        long prefix = 0;
        var each = size / Math.Max(1, count);
        for (var i = 0; i < count; i++)
        {
            prefix += received[i];
            if (received[i] < (i == count - 1 ? size - each * i : each)) break;
        }
        if (prefix <= 0 || !File.Exists(segments)) return;
        try
        {
            using (var file = new FileStream(segments, FileMode.Open, FileAccess.Write)) file.SetLength(prefix);
            File.Move(segments, partial, overwrite: true);
        }
        catch (IOException) { /* then it starts over */ }
    }

    private async Task DownloadSingleAsync(
        string remotePath, string temporaryPath, long offset, IProgress<long> progress, CancellationToken cancellationToken)
    {
        using var slot = await AcquireConnectionAsync(cancellationToken).ConfigureAwait(false);
        using var session = await _sessions.ConnectAsync(_connection, cancellationToken).ConfigureAwait(false);
        long completed = offset;
        var aggregate = new FtpInlineProgress<long>(delta => progress.Report(Interlocked.Add(ref completed, delta)));
        if (offset > 0)
        {
            progress.Report(offset);
            if (session is IFtpResumableSession resumable &&
                await resumable.ResumeDownloadAsync(remotePath, temporaryPath, offset, aggregate, cancellationToken).ConfigureAwait(false))
                return;
            completed = 0;
            progress.Report(0);
        }
        await session.DownloadAsync(remotePath, temporaryPath, aggregate, cancellationToken).ConfigureAwait(false);
    }

    private async Task DownloadSegmentedAsync(
        FtpTransferRequest request, string temporaryPath, long[] received, IProgress<long> progress, CancellationToken cancellationToken)
    {
        Array.Fill(received, -1);
        var segmentCount = Math.Min(_maxSegments,
            Math.Max(2, (int)Math.Ceiling(request.Size / (double)_largeFileThreshold)));
        await using (var output = new FileStream(temporaryPath, FileMode.CreateNew, FileAccess.Write,
                         FileShare.ReadWrite, 4096, FileOptions.Asynchronous | FileOptions.RandomAccess))
        {
            output.SetLength(request.Size);
            await output.FlushAsync(cancellationToken).ConfigureAwait(false);
        }

        using var segmentedCancellation = CancellationTokenSource.CreateLinkedTokenSource(cancellationToken);
        long completed = 0;
        var baseLength = request.Size / segmentCount;
        var tasks = new List<Task>(segmentCount);
        for (var index = 0; index < segmentCount; index++)
        {
            var offset = index * baseLength;
            var length = index == segmentCount - 1 ? request.Size - offset : baseLength;
            var segment = index;
            received[segment] = 0;
            tasks.Add(DownloadSegmentAsync(request.SourcePath, temporaryPath, offset, length,
                delta => { Interlocked.Add(ref received[segment], delta); progress.Report(Interlocked.Add(ref completed, delta)); },
                segmentedCancellation));
        }

        try
        {
            await Task.WhenAll(tasks).ConfigureAwait(false);
        }
        catch
        {
            segmentedCancellation.Cancel();
            try { await Task.WhenAll(tasks).ConfigureAwait(false); } catch { }
            var rangeFailure = tasks.Select(x => x.Exception)
                .Where(x => x != null)
                .SelectMany(x => x!.Flatten().InnerExceptions)
                .OfType<FtpRangeNotSupportedException>()
                .FirstOrDefault();
            if (rangeFailure != null) throw rangeFailure;
            cancellationToken.ThrowIfCancellationRequested();
            throw;
        }
    }

    private async Task DownloadSegmentAsync(
        string remotePath,
        string temporaryPath,
        long offset,
        long length,
        Action<long> report,
        CancellationTokenSource cancellation)
    {
        try
        {
            using var slot = await AcquireConnectionAsync(cancellation.Token).ConfigureAwait(false);
            using var session = await _sessions.ConnectAsync(_connection, cancellation.Token).ConfigureAwait(false);
            var segmentProgress = new FtpInlineProgress<long>(report);
            await session.DownloadRangeAsync(remotePath, temporaryPath, offset, length,
                segmentProgress, cancellation.Token).ConfigureAwait(false);
        }
        catch
        {
            cancellation.Cancel();
            throw;
        }
    }

    private async Task UploadAsync(FtpTransferRequest request, IProgress<long> progress, CancellationToken cancellationToken)
    {
        var temporaryRemotePath = FtpRemotePublisher.SiblingPath(request.DestinationPath, "owo-upload");
        var started = false;
        var keep = false;
        string? claim = null;
        try
        {
            using var slot = await AcquireConnectionAsync(cancellationToken).ConfigureAwait(false);
            using var session = await _sessions.ConnectAsync(_connection, cancellationToken).ConfigureAwait(false);
            await FtpRemotePublisher.EnsureNoConflictAsync(session, request.DestinationPath, request.Conflict,
                cancellationToken).ConfigureAwait(false);
            var parent = RemoteParent(request.DestinationPath);
            if (parent.Length > 0) await session.EnsureDirectoryAsync(parent, cancellationToken).ConfigureAwait(false);

            var source = new FileInfo(request.SourcePath);
            var resumable = request.Resumable && source.Length >= _resumeThreshold ? session as IFtpResumableSession : null;
            long offset = 0;
            if (resumable != null)
            {
                // Named after this version of the source, so a changed file never continues an old partial one.
                var normalized = request.DestinationPath.Replace('\\', '/');
                var name = normalized[(normalized.LastIndexOf('/') + 1)..];
                var tag = $".{name}.owo-upload-{Short(source.FullName)}-";
                var path = normalized[..^name.Length] + tag + Short($"{source.Length}|{source.LastWriteTimeUtc.Ticks}");
                var key = $"{_connection.Host}|{_connection.Port}|{_connection.UserName}|{path}";
                if (Claimed.TryAdd(key, true))
                {
                    claim = key;
                    temporaryRemotePath = path;
                    var stored = await resumable.GetFileSizeAsync(path, cancellationToken).ConfigureAwait(false);
                    if (stored > source.Length) await session.DeleteAsync(path, cancellationToken).ConfigureAwait(false);
                    else offset = stored ?? 0;
                    if (stored == null) await DeleteOutdatedAsync(session, parent, tag, cancellationToken).ConfigureAwait(false);
                }
                else resumable = null;
            }

            long completed = offset;
            var aggregate = new FtpInlineProgress<long>(delta => progress.Report(Interlocked.Add(ref completed, delta)));
            started = true;
            keep = resumable != null;
            var continued = false;
            if (offset > 0)
            {
                progress.Report(offset);
                continued = await resumable!.ResumeUploadAsync(request.SourcePath, temporaryRemotePath, offset, aggregate,
                    cancellationToken).ConfigureAwait(false);
                if (!continued) { completed = 0; progress.Report(0); }
            }
            if (!continued)
                await session.UploadAsync(request.SourcePath, temporaryRemotePath, aggregate, cancellationToken).ConfigureAwait(false);

            // A partial file is only published once the server has all of it.
            if (resumable != null &&
                await resumable.GetFileSizeAsync(temporaryRemotePath, cancellationToken).ConfigureAwait(false) is { } length &&
                length != source.Length)
            {
                keep = length < source.Length;
                throw new IOException(Localizer.Format("ftp.error.sizeStored", source.Length, length));
            }
            await FtpRemotePublisher.PublishAsync(session, temporaryRemotePath, request.DestinationPath, request.Conflict,
                cancellationToken).ConfigureAwait(false);
        }
        catch (Exception transferError) when (started)
        {
            if (!keep || transferError is FtpDestinationExistsException)
            {
                var removed = await FtpRemotePublisher.TryRemoveAsync(
                    async token => await _sessions.ConnectAsync(_connection, token).ConfigureAwait(false),
                    temporaryRemotePath, _cleanupTimeout).ConfigureAwait(false);
                if (!removed) throw new FtpUploadCleanupException(temporaryRemotePath, transferError);
            }
            if (cancellationToken.IsCancellationRequested)
                throw new OperationCanceledException("Upload was canceled.", transferError, cancellationToken);
            throw;
        }
        finally { if (claim != null) Claimed.TryRemove(claim, out _); }
    }

    private static async Task DeleteOutdatedAsync(IFtpTransferSession session, string parent, string tag, CancellationToken cancellationToken)
    {
        if (session is not IFtpDirectorySession directory) return;
        try
        {
            var folder = parent.Length == 0 ? "/" : parent;
            foreach (var entry in await directory.ListAsync(folder, cancellationToken).ConfigureAwait(false))
                if (!entry.IsDir && entry.Name.StartsWith(tag, StringComparison.Ordinal))
                    await session.DeleteAsync(FtpTransferPlanner.CombineRemote(folder, entry.Name), cancellationToken).ConfigureAwait(false);
        }
        catch (IOException) { /* tidying up must not stop the upload */ }
    }

    private async Task<IDisposable> AcquireConnectionAsync(CancellationToken cancellationToken)
    {
        await _connectionSlots.WaitAsync(cancellationToken).ConfigureAwait(false);
        return new SemaphoreLease(_connectionSlots);
    }

    private static void RejectExistingLocal(FtpTransferRequest request)
    {
        if (request.Conflict == FtpConflictPolicy.Fail && File.Exists(request.DestinationPath))
            throw new FtpDestinationExistsException(request.DestinationPath);
    }

    private static void TryDelete(string path)
    {
        try { if (File.Exists(path)) File.Delete(path); } catch { }
    }

    private static string RemoteParent(string path)
    {
        var normalized = path.Replace('\\', '/').TrimEnd('/');
        var slash = normalized.LastIndexOf('/');
        return slash < 0 ? "" : slash == 0 ? "/" : normalized[..slash];
    }

    public void Dispose() => _connectionSlots.Dispose();

    private sealed class SemaphoreLease : IDisposable
    {
        private SemaphoreSlim? _semaphore;
        public SemaphoreLease(SemaphoreSlim semaphore) => _semaphore = semaphore;
        public void Dispose() => Interlocked.Exchange(ref _semaphore, null)?.Release();
    }
}
