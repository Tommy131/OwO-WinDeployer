using System.IO;
using System.Runtime.CompilerServices;
using OwOWinDeployer.Core.I18n;

namespace OwOWinDeployer.App.Services.Ftp;

/// <summary>Streams local or remote directory trees into independent physical transfer requests.</summary>
public sealed class FtpTransferPlanner
{
    private readonly IFtpDirectorySessionFactory? _directorySessions;

    public FtpTransferPlanner(IFtpDirectorySessionFactory? directorySessions = null)
        => _directorySessions = directorySessions;

    /// <summary>Path of something inside a folder that is not transferred, see <see cref="FtpRemoteEntry.SkipInTree"/>.</summary>
    public event Action<string>? Skipped;

    private async Task<List<FtpRemoteEntry>> ListTreeAsync(IFtpDirectorySession session, string path, CancellationToken cancellationToken)
    {
        var entries = await session.ListAsync(path, cancellationToken).ConfigureAwait(false);
        foreach (var entry in entries.Where(x => x.SkipInTree)) Skipped?.Invoke(CombineRemote(path, entry.Name));
        return entries.Where(x => !x.SkipInTree).ToList();
    }

    public async IAsyncEnumerable<FtpTransferRequest> PlanUploadsAsync(
        IEnumerable<string> sourcePaths,
        string remoteDirectory,
        Guid batchId,
        [EnumeratorCancellation] CancellationToken cancellationToken)
    {
        foreach (var sourcePath in sourcePaths)
        {
            cancellationToken.ThrowIfCancellationRequested();
            await foreach (var request in PlanLocalAsync(sourcePath,
                               CombineRemote(remoteDirectory, Path.GetFileName(sourcePath.TrimEnd('\\', '/'))),
                               batchId, cancellationToken))
                yield return request;
        }
    }

    public async IAsyncEnumerable<FtpTransferRequest> PlanDownloadsAsync(
        FtpConnectionSnapshot connection,
        IEnumerable<FtpRemoteEntry> entries,
        string remoteDirectory,
        string localDirectory,
        Guid batchId,
        [EnumeratorCancellation] CancellationToken cancellationToken)
    {
        if (_directorySessions == null)
            throw new InvalidOperationException("A directory session factory is required for remote planning.");

        using var session = await _directorySessions.ConnectAsync(connection, cancellationToken).ConfigureAwait(false);
        foreach (var (entry, localName) in AllocateLocalNames(entries))
        {
            cancellationToken.ThrowIfCancellationRequested();
            var remotePath = CombineRemote(remoteDirectory, entry.Name);
            var localPath = Path.Combine(localDirectory, localName);
            if (!entry.IsDir)
            {
                yield return new FtpTransferRequest(FtpTransferDirection.Download, remotePath, localPath,
                    entry.Size, batchId) { SourceModified = entry.Modified };
                continue;
            }

            await foreach (var request in PlanRemoteDirectoryAsync(session, remotePath, localPath,
                               batchId, cancellationToken))
                yield return request;
        }
    }

    /// <summary>Expand remote entries into server-to-server requests. The whole tree is listed before anything is
    /// returned: when both sides are the same server, copying a folder into itself would otherwise keep finding
    /// the files it just wrote.</summary>
    public async Task<IReadOnlyList<FtpTransferRequest>> PlanRelayAsync(
        FtpConnectionSnapshot source,
        IEnumerable<FtpRemoteEntry> entries,
        string sourceDirectory,
        string destinationDirectory,
        Guid batchId,
        CancellationToken cancellationToken)
    {
        if (_directorySessions == null)
            throw new InvalidOperationException("A directory session factory is required for remote planning.");

        using var session = await _directorySessions.ConnectAsync(source, cancellationToken).ConfigureAwait(false);
        var requests = new List<FtpTransferRequest>();
        await AddAsync(entries, sourceDirectory, destinationDirectory, 0).ConfigureAwait(false);
        return requests;

        async Task AddAsync(IEnumerable<FtpRemoteEntry> items, string from, string to, int depth)
        {
            // A server that reports a linked directory as a plain one can loop forever.
            if (depth > MaxRelayDepth) throw new IOException(Localizer.Format("ftp.error.tooDeep", from));
            foreach (var entry in items)
            {
                cancellationToken.ThrowIfCancellationRequested();
                // Names are kept as the source reports them; the executor rejects the ones that are unsafe.
                var sourcePath = from.TrimEnd('/') + "/" + entry.Name;
                var destinationPath = to.TrimEnd('/') + "/" + entry.Name;
                requests.Add(new FtpTransferRequest(FtpTransferDirection.Relay, sourcePath, destinationPath,
                    entry.IsDir ? 0 : entry.Size, batchId,
                    entry.IsDir ? FtpTransferEntryKind.Directory : FtpTransferEntryKind.File) { SourceModified = entry.Modified });
                if (entry.IsDir)
                    await AddAsync(await ListTreeAsync(session, sourcePath, cancellationToken).ConfigureAwait(false),
                        sourcePath, destinationPath, depth + 1).ConfigureAwait(false);
            }
        }
    }

    private const int MaxRelayDepth = 64;

    private static async IAsyncEnumerable<FtpTransferRequest> PlanLocalAsync(
        string localPath,
        string remotePath,
        Guid batchId,
        [EnumeratorCancellation] CancellationToken cancellationToken)
    {
        cancellationToken.ThrowIfCancellationRequested();
        if (File.Exists(localPath))
        {
            yield return new FtpTransferRequest(FtpTransferDirection.Upload, localPath, remotePath,
                new FileInfo(localPath).Length, batchId) { SourceModified = File.GetLastWriteTime(localPath) };
            yield break;
        }

        if (!Directory.Exists(localPath)) yield break;
        yield return new FtpTransferRequest(FtpTransferDirection.Upload, localPath, remotePath, 0,
            batchId, FtpTransferEntryKind.Directory);
        await Task.Yield();

        foreach (var directory in Directory.EnumerateDirectories(localPath).OrderBy(x => x, StringComparer.OrdinalIgnoreCase))
        {
            await foreach (var request in PlanLocalAsync(directory,
                               CombineRemote(remotePath, Path.GetFileName(directory)), batchId, cancellationToken))
                yield return request;
        }
        foreach (var file in Directory.EnumerateFiles(localPath).OrderBy(x => x, StringComparer.OrdinalIgnoreCase))
        {
            cancellationToken.ThrowIfCancellationRequested();
            yield return new FtpTransferRequest(FtpTransferDirection.Upload, file,
                CombineRemote(remotePath, Path.GetFileName(file)), new FileInfo(file).Length, batchId)
                { SourceModified = File.GetLastWriteTime(file) };
        }
    }

    private async IAsyncEnumerable<FtpTransferRequest> PlanRemoteDirectoryAsync(
        IFtpDirectorySession session,
        string remotePath,
        string localPath,
        Guid batchId,
        [EnumeratorCancellation] CancellationToken cancellationToken)
    {
        cancellationToken.ThrowIfCancellationRequested();
        yield return new FtpTransferRequest(FtpTransferDirection.Download, remotePath, localPath, 0,
            batchId, FtpTransferEntryKind.Directory);

        var entries = AllocateLocalNames(
            await ListTreeAsync(session, remotePath, cancellationToken).ConfigureAwait(false));
        foreach (var (entry, localName) in entries.Where(x => x.Entry.IsDir))
        {
            await foreach (var request in PlanRemoteDirectoryAsync(session,
                               CombineRemote(remotePath, entry.Name), Path.Combine(localPath, localName),
                               batchId, cancellationToken))
                yield return request;
        }
        foreach (var (entry, localName) in entries.Where(x => !x.Entry.IsDir))
        {
            cancellationToken.ThrowIfCancellationRequested();
            yield return new FtpTransferRequest(FtpTransferDirection.Download,
                CombineRemote(remotePath, entry.Name), Path.Combine(localPath, localName),
                entry.Size, batchId) { SourceModified = entry.Modified };
        }
    }

    internal static string CombineRemote(string parent, string name)
    {
        var left = parent.Replace('\\', '/').TrimEnd('/');
        var right = name.Replace('\\', '/').Trim('/');
        if (left.Length == 0 || left == "/") return "/" + right;
        return left + "/" + right;
    }

    internal static string SafeLocalName(string name)
    {
        foreach (var invalid in Path.GetInvalidFileNameChars()) name = name.Replace(invalid, '_');
        var safe = name.Trim().TrimEnd('.', ' ');
        if (safe.Length == 0 || safe is "." or "..") return "_";
        var stem = Path.GetFileNameWithoutExtension(safe);
        if (ReservedWindowsNames.Contains(stem)) safe = "_" + safe;
        return safe;
    }

    private static IReadOnlyList<(FtpRemoteEntry Entry, string LocalName)> AllocateLocalNames(
        IEnumerable<FtpRemoteEntry> entries)
    {
        var result = new List<(FtpRemoteEntry, string)>();
        var used = new HashSet<string>(StringComparer.OrdinalIgnoreCase);
        foreach (var entry in entries)
        {
            var safe = SafeLocalName(entry.Name);
            var candidate = safe;
            var suffix = 2;
            while (!used.Add(candidate))
            {
                var extension = Path.GetExtension(safe);
                var stem = extension.Length == 0 ? safe : safe[..^extension.Length];
                candidate = $"{stem} ({suffix++}){extension}";
            }
            result.Add((entry, candidate));
        }
        return result;
    }

    private static readonly HashSet<string> ReservedWindowsNames = new(
        new[] { "CON", "PRN", "AUX", "NUL" }
            .Concat(Enumerable.Range(1, 9).Select(x => "COM" + x))
            .Concat(Enumerable.Range(1, 9).Select(x => "LPT" + x)),
        StringComparer.OrdinalIgnoreCase);
}
