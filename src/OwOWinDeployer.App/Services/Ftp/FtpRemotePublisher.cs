using System.IO;

namespace OwOWinDeployer.App.Services.Ftp;

/// <summary>Makes a finished temporary file appear under its real name on a server, and removes it when the
/// transfer did not finish. Shared by uploads and server-to-server copies.</summary>
internal static class FtpRemotePublisher
{
    private static readonly TimeSpan RetryDelay = TimeSpan.FromMilliseconds(100);

    public static async Task EnsureNoConflictAsync(
        IFtpRemoteFiles server, string path, FtpConflictPolicy conflict, CancellationToken cancellationToken)
    {
        if (conflict == FtpConflictPolicy.Fail &&
            await server.FileExistsAsync(path, cancellationToken).ConfigureAwait(false))
            throw new FtpDestinationExistsException(path);
    }

    public static async Task PublishAsync(
        IFtpRemoteFiles server, string temporaryPath, string path, FtpConflictPolicy conflict,
        CancellationToken cancellationToken)
    {
        // Checked again because the transfer may have taken long, and some servers replace silently on rename.
        await EnsureNoConflictAsync(server, path, conflict, cancellationToken).ConfigureAwait(false);
        try
        {
            await server.RenameAsync(temporaryPath, path, cancellationToken).ConfigureAwait(false);
            return;
        }
        catch (IOException) when (conflict == FtpConflictPolicy.Overwrite) { /* may refuse to replace a file */ }

        if (!await server.FileExistsAsync(path, cancellationToken).ConfigureAwait(false))
        {
            await server.RenameAsync(temporaryPath, path, cancellationToken).ConfigureAwait(false);
            return;
        }

        // Move the old file aside instead of deleting it, so a failed rename can put it back. Not cancelable:
        // stopping between the two renames would leave the destination without its file.
        var backupPath = SiblingPath(path, "owo-backup");
        await server.RenameAsync(path, backupPath, CancellationToken.None).ConfigureAwait(false);
        try
        {
            await server.RenameAsync(temporaryPath, path, CancellationToken.None).ConfigureAwait(false);
        }
        catch
        {
            await server.RenameAsync(backupPath, path, CancellationToken.None).ConfigureAwait(false);
            throw;
        }
        await server.DeleteAsync(backupPath, CancellationToken.None).ConfigureAwait(false);
    }

    /// <summary>Remove a partial file on a fresh connection. Returns true once it is confirmed gone. Retries
    /// because the server may keep the file open for a moment after the transfer connection drops.</summary>
    public static async Task<bool> TryRemoveAsync(
        Func<CancellationToken, Task<IFtpRemoteFiles>> connect, string temporaryPath, TimeSpan timeout)
    {
        using var limit = new CancellationTokenSource(timeout);
        try
        {
            using var server = await connect(limit.Token).ConfigureAwait(false);
            while (await server.FileExistsAsync(temporaryPath, limit.Token).ConfigureAwait(false))
            {
                try { await server.DeleteAsync(temporaryPath, limit.Token).ConfigureAwait(false); }
                catch (IOException) { await Task.Delay(RetryDelay, limit.Token).ConfigureAwait(false); }
            }
            return true;
        }
        catch { return false; }
    }

    public static string SiblingPath(string path, string tag)
    {
        var normalized = path.Replace('\\', '/');
        var slash = normalized.LastIndexOf('/');
        return $"{normalized[..(slash + 1)]}.{normalized[(slash + 1)..]}.{tag}-{Guid.NewGuid():N}";
    }
}
