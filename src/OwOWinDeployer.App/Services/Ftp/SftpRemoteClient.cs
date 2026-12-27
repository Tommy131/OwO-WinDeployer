using System.IO;
using OwOWinDeployer.Core.I18n;
using Renci.SshNet;
using Renci.SshNet.Common;
using Renci.SshNet.Security;
using Renci.SshNet.Sftp;

namespace OwOWinDeployer.App.Services.Ftp;

/// <summary>SFTP (file transfer over SSH) behind the same interface as <see cref="FtpClient"/>, so browsing, the
/// queue and server-to-server copies work with either. The SSH protocol itself comes from SSH.NET.</summary>
public sealed class SftpRemoteClient : IFtpRemoteClient
{
    private static readonly TimeSpan ConnectTimeout = TimeSpan.FromSeconds(15);
    private static readonly TimeSpan AliveTimeout = TimeSpan.FromSeconds(10);
    // Also the longest wait for the last write confirmations of an upload, so it must suit slow lines.
    private static readonly TimeSpan OperationTimeout = TimeSpan.FromSeconds(60);
    private const int LinkLookups = 16;

    private SftpClient? _client;
    private PrivateKeyFile? _key;

    public event Action<string>? Log;
    public string CurrentDir => _client?.WorkingDirectory ?? "/";
    public FtpServerIdentity? UntrustedIdentity { get; private set; }

    private SftpClient Client => _client ?? throw new IOException(Localizer.T("ftp.transfer.serverGone"));

    internal static string TrustKey(string host, int port) => $"sftp://{host}:{port}";

    /// <summary>How long to wait for the connection as a whole.</summary>
    internal TimeSpan ConnectLimit { get; init; } = ConnectTimeout;

    // ── connecting ───────────────────────────────────────────────────────────
    // On a worker thread: decrypting a key and starting the SFTP subsystem block.
    public Task ConnectAsync(FtpConnectionSnapshot connection, CancellationToken ct)
        => Task.Run(() => OpenAsync(connection, ct), ct);

    private async Task OpenAsync(FtpConnectionSnapshot c, CancellationToken ct)
    {
        var info = new ConnectionInfo(c.Host, c.Port, c.UserName, LoginMethods(c)) { Timeout = ConnectTimeout };
        var client = new SftpClient(info) { OperationTimeout = OperationTimeout };
        _client = client;
        client.HostKeyReceived += (_, e) => e.CanTrust = IsTrusted(c, e);
        using var limit = CancellationTokenSource.CreateLinkedTokenSource(ct);
        limit.CancelAfter(ConnectLimit);
        try
        {
            await client.ConnectAsync(limit.Token).ConfigureAwait(false);
        }
        catch (Exception) when (UntrustedIdentity is { } identity)
        {
            throw new FtpLoginException(Localizer.Format(identity.IsNew ? "ftp.client.hostKeyUnknown" : "ftp.client.hostKeyChanged",
                c.Host, identity.Fingerprint));
        }
        catch (SshAuthenticationException ex)
        {
            throw new FtpLoginException(Localizer.Format("ftp.client.loginRefused", ex.Message), ex);
        }
        // Whichever limit ends first: both take equally long.
        catch (Exception ex) when (IsServerError(ex) || ex is OperationCanceledException && !ct.IsCancellationRequested)
        {
            // SSH waits for an SSH greeting and only reports that none came; what did come says more.
            if (await GreetsAsFtpAsync(c.Host, c.Port, ct).ConfigureAwait(false))
                throw new FtpLoginException(Localizer.T("ftp.client.portIsFtp"), ex);
            if (ex is OperationCanceledException) throw;
            throw new IOException(ex.Message, ex);
        }
        Log?.Invoke($"SFTP {c.Host}:{c.Port} · {info.ServerVersion} · {info.CurrentServerEncryption} · {CurrentDir}");
    }

    private static async Task<bool> GreetsAsFtpAsync(string host, int port, CancellationToken ct)
    {
        using var limit = CancellationTokenSource.CreateLinkedTokenSource(ct);
        limit.CancelAfter(TimeSpan.FromSeconds(3));
        try
        {
            using var tcp = new System.Net.Sockets.TcpClient();
            await tcp.ConnectAsync(host, port, limit.Token).ConfigureAwait(false);
            var start = new byte[3];
            await tcp.GetStream().ReadExactlyAsync(start, limit.Token).ConfigureAwait(false);
            return start.AsSpan().SequenceEqual("220"u8);
        }
        catch (Exception ex) when (ex is IOException or System.Net.Sockets.SocketException or OperationCanceledException && !ct.IsCancellationRequested)
        {
            return false;
        }
    }

    private AuthenticationMethod[] LoginMethods(FtpConnectionSnapshot c)
    {
        if (c.KeyPath.Length > 0)
        {
            // Only the key: here the password is the key's passphrase, which the server must never see.
            try { _key = new PrivateKeyFile(c.KeyPath, c.Password.Length > 0 ? c.Password : null); }
            catch (SshPassPhraseNullOrEmptyException ex) { throw new FtpLoginException(Localizer.T("ftp.client.keyNeedsPassphrase"), ex); }
            catch (Exception ex) when (ex is not OutOfMemoryException)
            {
                throw new FtpLoginException(Localizer.Format("ftp.client.keyUnreadable", Path.GetFileName(c.KeyPath), ex.Message), ex);
            }
            return [new PrivateKeyAuthenticationMethod(c.UserName, new ModernFirst(_key))];
        }

        // Many servers ask for the password as a question instead. Only the first one is answered, because a
        // second question is usually a one-time code.
        var questions = new KeyboardInteractiveAuthenticationMethod(c.UserName);
        var answered = false;
        questions.AuthenticationPrompt += (_, e) =>
        {
            foreach (var prompt in e.Prompts)
            {
                prompt.Response = answered || prompt.IsEchoed ? "" : c.Password;
                if (!prompt.IsEchoed) answered = true;
            }
        };
        return [new PasswordAuthenticationMethod(c.UserName, c.Password), questions];
    }

    /// <summary>SSH.NET offers an RSA key with the outdated SHA-1 signature first, which some servers answer by
    /// hanging up. This leaves it for old servers that know nothing newer.</summary>
    private sealed class ModernFirst(IPrivateKeySource key) : IPrivateKeySource
    {
        public IReadOnlyCollection<HostAlgorithm> HostKeyAlgorithms { get; } = key.HostKeyAlgorithms.OrderBy(x => x.Name == "ssh-rsa").ToList();
    }

    /// <summary>SSH has no authority that vouches for a host key, so the user confirms the first one and every
    /// later change. Login details are only sent after this.</summary>
    private bool IsTrusted(FtpConnectionSnapshot c, HostKeyEventArgs e)
    {
        var key = TrustKey(c.Host, c.Port);
        var fingerprint = "SHA256:" + e.FingerPrintSHA256;
        var known = FtpTrustStore.Get(key);
        if (known == fingerprint) return true;
        UntrustedIdentity = new FtpServerIdentity(key, fingerprint, known is null);
        return false;
    }

    public async Task<bool> IsAliveAsync(CancellationToken ct)
    {
        if (_client is not { IsConnected: true } client) return false;
        using var limit = CancellationTokenSource.CreateLinkedTokenSource(ct);
        limit.CancelAfter(AliveTimeout);
        try { await client.ExistsAsync("/", limit.Token).ConfigureAwait(false); return true; }
        catch (Exception) when (!ct.IsCancellationRequested) { return false; }
    }

    // ── browsing ─────────────────────────────────────────────────────────────
    public Task<List<FtpRemoteEntry>> ListAsync(CancellationToken ct) => ListPathAsync(CurrentDir, ct);

    async Task<IReadOnlyList<FtpRemoteEntry>> IFtpDirectorySession.ListAsync(string remotePath, CancellationToken ct)
        => await ListPathAsync(remotePath, ct).ConfigureAwait(false);

    private Task<List<FtpRemoteEntry>> ListPathAsync(string path, CancellationToken ct) => RunAsync("ls " + path, async () =>
    {
        var files = await ReadFolderAsync(path, ct).ConfigureAwait(false);
        var entries = new FtpRemoteEntry[files.Count];
        await Parallel.ForAsync(0, files.Count, new ParallelOptions { MaxDegreeOfParallelism = LinkLookups, CancellationToken = ct },
            async (i, token) => entries[i] = await DescribeAsync(files[i], token).ConfigureAwait(false)).ConfigureAwait(false);
        return entries.OrderByDescending(e => e.IsDir).ThenBy(e => e.Name, StringComparer.OrdinalIgnoreCase).ToList();
    });

    private async Task<List<ISftpFile>> ReadFolderAsync(string path, CancellationToken ct)
    {
        var files = new List<ISftpFile>();
        await foreach (var file in Client.ListDirectoryAsync(path, ct).ConfigureAwait(false))
            if (file.Name is not ("." or "..")) files.Add(file);
        return files;
    }

    private async ValueTask<FtpRemoteEntry> DescribeAsync(ISftpFile file, CancellationToken ct)
    {
        var attributes = file.Attributes;
        var isLink = attributes.IsSymbolicLink;
        if (isLink)
        {
            try { attributes = await Client.GetAttributesAsync(file.FullName, ct).ConfigureAwait(false); }
            catch (SftpException) { /* points nowhere, or to a place this user cannot see */ }
        }
        // Reading a pipe or a device may never end.
        var unreadable = attributes.IsSymbolicLink || attributes.IsNamedPipe || attributes.IsSocket
            || attributes.IsCharacterDevice || attributes.IsBlockDevice;
        return new FtpRemoteEntry(file.Name, attributes.IsDirectory,
            attributes.IsDirectory || unreadable ? 0 : attributes.Size, attributes.LastWriteTime,
            unreadable ? "df" : "", SkipInTree: unreadable || (isLink && attributes.IsDirectory));
    }

    public Task ChangeDirAsync(string path, CancellationToken ct)
        => RunAsync("cd " + path, () => Client.ChangeDirectoryAsync(path, ct));

    public Task<bool> FileExistsAsync(string remotePath, CancellationToken ct)
        => RunAsync(null, async () => await StatAsync(remotePath, ct).ConfigureAwait(false) is { IsDirectory: false });

    public Task<long?> GetFileSizeAsync(string remotePath, CancellationToken ct)
        => RunAsync(null, async () => (await StatAsync(remotePath, ct).ConfigureAwait(false))?.Size);

    /// <summary>What a path leads to, following links. Null when there is nothing.</summary>
    private async Task<SftpFileAttributes?> StatAsync(string path, CancellationToken ct)
    {
        try { return await Client.GetAttributesAsync(path, ct).ConfigureAwait(false); }
        catch (SftpPathNotFoundException) { return null; }
    }

    // ── changes ──────────────────────────────────────────────────────────────
    public Task MakeDirAsync(string path, CancellationToken ct)
        => RunAsync("mkdir " + path, () => Client.CreateDirectoryAsync(path, ct));

    public Task EnsureDirectoryAsync(string remotePath, CancellationToken ct)
        => RunAsync(null, () => EnsureAsync(remotePath.Replace('\\', '/').TrimEnd('/'), ct));

    // Starts at the deepest folder: the ones above it may exist without being visible to this user.
    private async Task EnsureAsync(string path, CancellationToken ct)
    {
        if (path.Length == 0 || await StatAsync(path, ct).ConfigureAwait(false) is { IsDirectory: true }) return;
        await EnsureAsync(path[..Math.Max(path.LastIndexOf('/'), 0)], ct).ConfigureAwait(false);
        try { await Client.CreateDirectoryAsync(path, ct).ConfigureAwait(false); }
        catch (SshException)
        {
            // Another worker may have created it in the meantime.
            if (await StatAsync(path, ct).ConfigureAwait(false) is not { IsDirectory: true }) throw;
        }
    }

    public Task DeleteAsync(string remotePath, CancellationToken ct) => RunAsync("rm " + remotePath, async () =>
        await (await FindAsync(remotePath, ct).ConfigureAwait(false)).DeleteAsync(ct).ConfigureAwait(false));

    public Task RenameAsync(string sourcePath, string destinationPath, CancellationToken ct)
        => RunAsync($"mv {sourcePath} {destinationPath}", async () =>
        {
            var file = await FindAsync(sourcePath, ct).ConfigureAwait(false);
            file.MoveTo(Absolute(destinationPath));
        });

    public Task DeleteDirectoryAsync(string path, CancellationToken ct) => RunAsync("rm -r " + path, async () =>
        await DeleteTreeAsync(await FindAsync(path, ct).ConfigureAwait(false), ct).ConfigureAwait(false));

    // A link inside the folder is not a directory here, so only the link goes and never what it points to.
    private async Task DeleteTreeAsync(ISftpFile file, CancellationToken ct)
    {
        ct.ThrowIfCancellationRequested();
        if (file.IsDirectory)
            foreach (var child in await ReadFolderAsync(file.FullName, ct).ConfigureAwait(false))
                await DeleteTreeAsync(child, ct).ConfigureAwait(false);
        await file.DeleteAsync(ct).ConfigureAwait(false);
    }

    /// <summary>The entry at exactly this path. SSH.NET resolves links before it deletes or renames by path, which
    /// would hit the file a link points to; an entry read from its folder is used as it is.</summary>
    private async Task<ISftpFile> FindAsync(string path, CancellationToken ct)
    {
        path = Absolute(path);
        try
        {
            var file = await Client.GetAsync(path, ct).ConfigureAwait(false);
            if (file.FullName == path) return file;
        }
        catch (SftpPathNotFoundException) { /* may be a link that points nowhere */ }

        var slash = path.LastIndexOf('/');
        var folder = await ReadFolderAsync(slash == 0 ? "/" : path[..slash], ct).ConfigureAwait(false);
        return folder.FirstOrDefault(x => x.Name == path[(slash + 1)..])
            ?? throw new SftpPathNotFoundException(Localizer.Format("ftp.client.notFound", path));
    }

    private string Absolute(string path)
    {
        var trimmed = path.Length > 1 ? path.TrimEnd('/') : path;
        return trimmed.StartsWith('/') ? trimmed : CurrentDir.TrimEnd('/') + "/" + trimmed;
    }

    // ── transfers ────────────────────────────────────────────────────────────
    public Task DownloadAsync(string remotePath, string localPath, IProgress<long>? progress, CancellationToken ct)
        => RunAsync(null, async () =>
        {
            await using var output = new FileStream(localPath, FileMode.Create, FileAccess.Write, FileShare.None);
            await DownloadToAsync(remotePath, output, progress, ct).ConfigureAwait(false);
        });

    public Task DownloadToAsync(string remotePath, Stream output, IProgress<long>? progress, CancellationToken ct)
        => RunAsync("get " + remotePath, () =>
        {
            var steps = new Steps(progress);
            return Client.DownloadFileAsync(remotePath, output,
                new FtpInlineProgress<DownloadFileProgressReport>(x => steps.Reach(x.TotalBytesDownloaded)), ct);
        });

    public Task DownloadRangeAsync(string remotePath, string localPath, long offset, long length,
        IProgress<long>? progress, CancellationToken ct)
        => RunAsync($"get {remotePath} [{offset}+{length}]", async () =>
        {
            ArgumentOutOfRangeException.ThrowIfNegative(offset);
            ArgumentOutOfRangeException.ThrowIfNegative(length);
            await using var input = await Client.OpenAsync(remotePath, FileMode.Open, FileAccess.Read, ct).ConfigureAwait(false);
            input.Position = offset;
            await using var output = new FileStream(localPath, FileMode.OpenOrCreate, FileAccess.Write,
                FileShare.ReadWrite, 81920, FileOptions.Asynchronous | FileOptions.RandomAccess);
            output.Position = offset;
            await FtpClient.PumpExactAsync(input, output, length, progress, ct).ConfigureAwait(false);
        });

    public Task<FtpFileStamp?> GetStampAsync(string remotePath, CancellationToken ct)
        => RunAsync(null, async () => await StatAsync(remotePath, ct).ConfigureAwait(false) is { } x
            ? new FtpFileStamp(x.Size, x.LastWriteTimeUtc) : null);

    public Task<bool> ResumeDownloadAsync(string remotePath, string localPath, long offset, IProgress<long>? progress, CancellationToken ct)
        => RunAsync($"get {remotePath} [{offset}+]", async () =>
        {
            await using var input = await Client.OpenAsync(remotePath, FileMode.Open, FileAccess.Read, ct).ConfigureAwait(false);
            await using var output = new FileStream(localPath, FileMode.Open, FileAccess.Write, FileShare.None);
            output.SetLength(offset);
            input.Position = output.Position = offset;
            await FtpClient.PumpExactAsync(input, output, input.Length - offset, progress, ct).ConfigureAwait(false);
            return true;
        });

    public Task<bool> ResumeUploadAsync(string localPath, string remotePath, long offset, IProgress<long>? progress, CancellationToken ct)
        => RunAsync($"put {remotePath} [{offset}+]", async () =>
        {
            await using var input = new FileStream(localPath, FileMode.Open, FileAccess.Read, FileShare.Read);
            await using var output = await Client.OpenAsync(remotePath, FileMode.Open, FileAccess.Write, ct).ConfigureAwait(false);
            input.Position = output.Position = offset;
            await FtpClient.PumpExactAsync(input, output, input.Length - offset, progress, ct).ConfigureAwait(false);
            return true;
        });

    public Task UploadAsync(string localPath, string remotePath, IProgress<long>? progress, CancellationToken ct)
        => RunAsync(null, async () =>
        {
            await using var input = new FileStream(localPath, FileMode.Open, FileAccess.Read, FileShare.Read);
            await UploadFromAsync(input, remotePath, progress, ct).ConfigureAwait(false);
        });

    public Task UploadFromAsync(Stream input, string remotePath, IProgress<long>? progress, CancellationToken ct)
        => RunAsync("put " + remotePath, () =>
        {
            var steps = new Steps(progress);
            return Client.UploadFileAsync(input, remotePath, true,
                new FtpInlineProgress<UploadFileProgressReport>(x => steps.Reach(x.TotalBytesUploaded)), ct);
        });

    /// <summary>Turns SSH.NET's running totals into the steps the queue adds up. Totals can arrive out of order.</summary>
    private sealed class Steps(IProgress<long>? progress)
    {
        private readonly object _gate = new();
        private long _reached;

        public void Reach(ulong total)
        {
            lock (_gate)
            {
                var step = (long)total - _reached;
                if (step <= 0) return;
                _reached += step;
                progress?.Report(step);
            }
        }
    }

    // ── errors ───────────────────────────────────────────────────────────────
    private async Task<T> RunAsync<T>(string? logged, Func<Task<T>> work)
    {
        if (logged != null) Log?.Invoke("→ " + logged);
        try { return await work().ConfigureAwait(false); }
        catch (Exception ex) when (IsServerError(ex))
        {
            Log?.Invoke("← " + ex.Message);
            throw new IOException(ex.Message, ex);
        }
    }

    private Task RunAsync(string? logged, Func<Task> work)
        => RunAsync(logged, async () => { await work().ConfigureAwait(false); return true; });

    // The rest of the app expects an IOException for everything a server or the network can cause.
    private static bool IsServerError(Exception ex)
        => ex is SshException or System.Net.Sockets.SocketException or ObjectDisposedException;

    public void Dispose()
    {
        try { _client?.Dispose(); } catch { /* the connection may already be broken */ }
        _key?.Dispose();
    }
}
