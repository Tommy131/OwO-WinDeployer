using System.Globalization;
using System.IO;
using System.Net;
using System.Net.Security;
using System.Net.Sockets;
using System.Security.Authentication;
using System.Security.Cryptography;
using System.Security.Cryptography.X509Certificates;
using System.Text;
using OwOWinDeployer.Core.I18n;

namespace OwOWinDeployer.App.Services.Ftp;

/// <summary>One remote directory entry. <paramref name="SkipInTree"/> marks what is left out when a whole folder is
/// transferred: a linked folder, which can lead in circles, or something that is not a file.</summary>
public sealed record FtpRemoteEntry(string Name, bool IsDir, long Size, DateTime? Modified, string Perm = "", bool SkipInTree = false);

/// <summary>A minimal, zero-dependency FTP / FTPS client used by the 客户端 tab to browse a remote server and
/// transfer files. Supports plain FTP, explicit FTPS (AUTH TLS) and implicit FTPS, passive data transfers,
/// and MLSD with a LIST fallback. Self-signed server certs are accepted (ad-hoc usage).</summary>
public sealed class FtpClient : IFtpRemoteClient
{
    private TcpClient? _tcp;
    private Stream _ctrl = Stream.Null;
    private string _host = "";
    private int _port;
    private bool _secure;
    private byte[]? _controlCert;
    private readonly byte[] _rbuf = new byte[4096];
    private int _rpos, _rlen;

    /// <summary>Set when a connect attempt is rejected because the server cert differs from the pinned one, so the
    /// caller can offer to re-trust and retry. The fingerprint is the new cert's SHA-256 in hex.</summary>
    public FtpServerIdentity? UntrustedIdentity { get; private set; }

    public string CurrentDir { get; private set; } = "/";
    public bool Connected => _tcp?.Connected == true;
    public event Action<string>? Log;

    public Task ConnectAsync(FtpConnectionSnapshot connection, CancellationToken ct)
        => ConnectAsync(connection.Host, connection.Port, connection.TlsMode, connection.UserName, connection.Password, ct);

    public async Task ConnectAsync(string host, int port, string tlsMode, string user, string pass, CancellationToken ct)
    {
        _host = host;
        _port = port;
        _tcp = new TcpClient { NoDelay = true };
        using (var to = LinkTimeout(ct)) await _tcp.ConnectAsync(host, port, to.Token);
        _ctrl = _tcp.GetStream();

        var implicitTls = string.Equals(tlsMode, "implicit", StringComparison.OrdinalIgnoreCase);
        var explicitTls = string.Equals(tlsMode, "explicit", StringComparison.OrdinalIgnoreCase);

        if (implicitTls)
        {
            try { await UpgradeTlsAsync(ct); }
            catch (Exception ex) when (UntrustedIdentity == null && !ct.IsCancellationRequested
                && ex is IOException or AuthenticationException or OperationCanceledException)
            {
                throw new FtpLoginException(Localizer.T("ftp.client.notImplicit"), ex);
            }
        }

        (int Code, string Text) greet;
        using (var to = LinkTimeout(ct))
        {
            try { greet = await ReadResponseAsync(to.Token); }
            catch (OperationCanceledException ex) when (!ct.IsCancellationRequested)
            {
                throw new FtpLoginException(Localizer.T("ftp.client.noGreeting"), ex);
            }
        }
        Expect(greet, 220);

        if (explicitTls)
        {
            var auth = await SendAsync("AUTH TLS", ct);
            if (auth.Code is 234 or 334) await UpgradeTlsAsync(ct);
            else throw new FtpLoginException(Localizer.Format("ftp.error.tlsUnsupported", auth.Text));
        }

        if (_secure)
        {
            await SendAsync("PBSZ 0", ct);
            var prot = await SendAsync("PROT P", ct);
            if (prot.Code != 200) throw new IOException(Localizer.Format("ftp.client.dataNotEncrypted", prot.Text));
        }

        var u = await SendAsync("USER " + user, ct);
        if (u.Code == 331)
        {
            var p = await SendAsync("PASS " + pass, ct, mask: true);
            Expect(p, 230);
        }
        else if (u.Code != 230 && !_secure && WantsTls(u.Text)) throw new FtpLoginException(Localizer.Format("ftp.client.needsTls", u.Text));
        else if (u.Code != 230) throw new FtpLoginException(Localizer.Format("ftp.client.loginRefused", u.Text));

        await SendAsync("TYPE I", ct);
        var pwd = await SendAsync("PWD", ct);
        CurrentDir = ParsePwd(pwd.Text) ?? "/";
        Log?.Invoke($"Connected {host}:{port} · {(_secure ? "TLS" : "plain")} · {CurrentDir}");
    }

    private static bool WantsTls(string reply)
        => reply.Contains("TLS", StringComparison.OrdinalIgnoreCase) || reply.Contains("SSL", StringComparison.OrdinalIgnoreCase);

    private async Task UpgradeTlsAsync(CancellationToken ct)
    {
        var ssl = new SslStream(_ctrl, leaveInnerStreamOpen: false, ValidateServerCert);
        using (var to = LinkTimeout(ct))
            await ssl.AuthenticateAsClientAsync(new SslClientAuthenticationOptions
            {
                TargetHost = _host,
                EnabledSslProtocols = SslProtocols.Tls12 | SslProtocols.Tls13,
            }, to.Token);
        _controlCert = ssl.RemoteCertificate?.GetRawCertData();
        _ctrl = ssl;
        _secure = true;
        _rpos = _rlen = 0;
    }

    // Trust-on-first-use validation: a CA-trusted chain is accepted outright; a self-signed (or otherwise
    // untrusted) cert is pinned per host:port on first sight and accepted, but a *different* cert on a later
    // connect is rejected as a possible MITM. This keeps the self-signed workflow usable while no longer
    // blindly accepting any certificate (the old "(_, _, _, _) => true").
    private bool ValidateServerCert(object sender, X509Certificate? cert, X509Chain? chain, SslPolicyErrors errors)
    {
        if (errors == SslPolicyErrors.None) return true;   // chain valid and host matches → trust
        if (cert is null) return false;                    // no cert to pin → cannot establish trust

        var key = $"{_host}:{_port}";
        var thumb = Convert.ToHexString(SHA256.HashData(cert.GetRawCertData()));
        var pinned = FtpTrustStore.Get(key);
        if (pinned is null)
        {
            FtpTrustStore.Set(key, thumb);
            Log?.Invoke(Localizer.Format("ftp.client.trustNewCert", _host, thumb[..16]));
            return true;
        }
        if (string.Equals(pinned, thumb, StringComparison.OrdinalIgnoreCase)) return true;

        // Cert changed — record the new thumbprint so the caller can offer to re-trust and retry.
        UntrustedIdentity = new FtpServerIdentity(key, thumb, IsNew: false);
        Log?.Invoke(Localizer.Format("ftp.client.certChanged", _host));
        return false;   // pinned cert changed → refuse the connection
    }

    /// <summary>The data channel must present the certificate already accepted on the control channel (or one the
    /// system trusts), otherwise someone in between could read the files while the login stays protected.</summary>
    private bool ValidateDataCert(object sender, X509Certificate? cert, X509Chain? chain, SslPolicyErrors errors)
        => errors == SslPolicyErrors.None ||
           (cert != null && _controlCert != null && cert.GetRawCertData().AsSpan().SequenceEqual(_controlCert));

    // ── browsing ───────────────────────────────────────────────────────────────
    public async Task<List<FtpRemoteEntry>> ListAsync(CancellationToken ct)
        => await ListPathAsync("", ct);

    private async Task<List<FtpRemoteEntry>> ListPathAsync(string path, CancellationToken ct)
    {
        // Prefer MLSD; fall back to LIST when unsupported.
        var conn = await ConnectDataAsync(ct);
        try
        {
            var r = await SendAsync("MLSD" + (path.Length > 0 ? " " + path : ""), ct);
            if (r.Code is 150 or 125)
            {
                var data = await SecureDataAsync(conn, ct);   // TLS handshake AFTER the 150 (server starts its side then)
                var text = await ReadAllAsync(data, ct);
                await CloseDataGracefullyAsync(data, conn);
                await ReadResponseAsync(ct);   // 226
                return ParseMlsd(text);
            }
            conn.Dispose();
        }
        catch { conn.Dispose(); }

        // LIST fallback
        var conn2 = await ConnectDataAsync(ct);
        var lr = await SendAsync("LIST" + (path.Length > 0 ? " " + path : ""), ct);
        if (lr.Code is not (150 or 125)) { conn2.Dispose(); throw new IOException(Localizer.Format("ftp.error.list", lr.Text)); }
        var data2 = await SecureDataAsync(conn2, ct);
        var raw = await ReadAllAsync(data2, ct);
        await CloseDataGracefullyAsync(data2, conn2);
        await ReadResponseAsync(ct);   // 226
        return ParseList(raw);
    }

    async Task<IReadOnlyList<FtpRemoteEntry>> IFtpDirectorySession.ListAsync(string remotePath, CancellationToken cancellationToken)
        => await ListPathAsync(remotePath, cancellationToken);

    public async Task ChangeDirAsync(string path, CancellationToken ct)
    {
        var r = await SendAsync("CWD " + path, ct);
        Expect(r, 250);
        var pwd = await SendAsync("PWD", ct);
        CurrentDir = ParsePwd(pwd.Text) ?? CurrentDir;
    }

    public Task UpAsync(CancellationToken ct) => ChangeDirAsync("..", ct);

    /// <summary>Whether the control connection still answers. Servers drop idle clients after a few minutes.</summary>
    public async Task<bool> IsAliveAsync(CancellationToken ct)
    {
        try { return (await SendAsync("NOOP", ct)).Code is >= 200 and < 400; }
        catch (Exception) when (!ct.IsCancellationRequested) { return false; }
    }

    public async Task MakeDirAsync(string name, CancellationToken ct) => Expect(await SendAsync("MKD " + name, ct), 257);
    public async Task RemoveDirAsync(string name, CancellationToken ct) => Expect(await SendAsync("RMD " + name, ct), 250);
    public async Task DeleteAsync(string name, CancellationToken ct) => Expect(await SendAsync("DELE " + name, ct), 250);

    public async Task RenameAsync(string from, string to, CancellationToken ct)
    {
        Expect(await SendAsync("RNFR " + from, ct), 350);
        Expect(await SendAsync("RNTO " + to, ct), 250);
    }

    // ── transfers ──────────────────────────────────────────────────────────────
    public async Task<FtpFileStamp?> GetStampAsync(string remotePath, CancellationToken ct)
        => await GetFileSizeAsync(remotePath, ct) is { } size && await GetModifiedTimeAsync(remotePath, ct) is { } modified
            ? new FtpFileStamp(size, modified) : null;

    public Task<bool> ResumeDownloadAsync(string remoteName, string localPath, long offset, IProgress<long>? progress, CancellationToken ct)
        => RetrieveAsync(remoteName, async data =>
        {
            await using var fs = new FileStream(localPath, FileMode.Open, FileAccess.Write, FileShare.None);
            fs.SetLength(offset);
            fs.Position = offset;
            await PumpAsync(data, fs, progress, ct);
        }, ct, offset);

    public async Task<bool> ResumeUploadAsync(string localPath, string remoteName, long offset, IProgress<long>? progress, CancellationToken ct)
    {
        await using var fs = new FileStream(localPath, FileMode.Open, FileAccess.Read, FileShare.Read);
        if (offset < fs.Length)
        {
            fs.Position = offset;
            if (!await StoreAsync(remoteName, data => PumpAsync(fs, data, progress, ct), ct, append: true)) return false;
        }
        await SetModifiedTimeAsync(remoteName, File.GetLastWriteTimeUtc(localPath), ct);
        return true;
    }

    public async Task DownloadAsync(string remoteName, string localPath, IProgress<long>? progress, CancellationToken ct)
    {
        await RetrieveAsync(remoteName, async data =>
        {
            await using var fs = new FileStream(localPath, FileMode.Create, FileAccess.Write, FileShare.None);
            await PumpAsync(data, fs, progress, ct);
        }, ct);
        var mtime = await GetModifiedTimeAsync(remoteName, ct);
        if (mtime.HasValue)
        {
            try { File.SetLastWriteTimeUtc(localPath, mtime.Value); } catch { /* best effort */ }
        }
    }

    /// <summary>Stream a remote file into <paramref name="output"/>, which stays open. Returns only after the
    /// server confirmed the transfer, so a connection cut short is an error and not a short file.</summary>
    public Task DownloadToAsync(string remoteName, Stream output, IProgress<long>? progress, CancellationToken ct)
        => RetrieveAsync(remoteName, data => PumpAsync(data, output, progress, ct), ct);

    /// <summary>False only when <paramref name="offset"/> is not zero and the server refuses to start there.</summary>
    private async Task<bool> RetrieveAsync(string remoteName, Func<Stream, Task> consume, CancellationToken ct, long offset = 0)
    {
        var conn = await ConnectDataAsync(ct);
        try
        {
            if (offset > 0 && (await SendAsync($"REST {offset}", ct)).Code != 350) { conn.Dispose(); return false; }
            var r = await SendAsync("RETR " + remoteName, ct);
            if (r.Code == 554 && offset > 0) { conn.Dispose(); return false; }
            if (r.Code is not (150 or 125)) throw new IOException(Localizer.Format("ftp.error.download", r.Text));
            var data = await SecureDataAsync(conn, ct);
            await consume(data);
            await CloseDataGracefullyAsync(data, conn);
            Expect(await ReadResponseAsync(ct), 226);
            return true;
        }
        catch { conn.Dispose(); throw; }
    }

    /// <summary>Download exactly one byte range into an existing local file at the same offset. The caller
    /// must dispose this control session after the range because ending before remote EOF aborts RETR.</summary>
    public async Task DownloadRangeAsync(
        string remoteName,
        string localPath,
        long offset,
        long length,
        IProgress<long>? progress,
        CancellationToken ct)
    {
        if (offset < 0) throw new ArgumentOutOfRangeException(nameof(offset));
        if (length < 0) throw new ArgumentOutOfRangeException(nameof(length));

        var rest = await SendAsync($"REST {offset}", ct);
        if (rest.Code != 350)
            throw new FtpRangeNotSupportedException(Localizer.Format("ftp.error.range", rest.Code, rest.Text));

        var conn = await ConnectDataAsync(ct);
        try
        {
            var response = await SendAsync("RETR " + remoteName, ct);
            if (response.Code is not (150 or 125))
                throw new FtpRangeNotSupportedException(Localizer.Format("ftp.error.range", response.Code, response.Text));

            var data = await SecureDataAsync(conn, ct);
            await using (var output = new FileStream(localPath, FileMode.OpenOrCreate, FileAccess.Write,
                             FileShare.ReadWrite, 81920, FileOptions.Asynchronous | FileOptions.RandomAccess))
            {
                output.Position = offset;
                await PumpExactAsync(data, output, length, progress, ct);
            }
            Close(data, conn);
        }
        catch
        {
            conn.Dispose();
            throw;
        }
    }

    public async Task UploadAsync(string localPath, string remoteName, IProgress<long>? progress, CancellationToken ct)
    {
        await StoreAsync(remoteName, async data =>
        {
            await using var fs = new FileStream(localPath, FileMode.Open, FileAccess.Read, FileShare.Read);
            await PumpAsync(fs, data, progress, ct);
        }, ct);
        try
        {
            var mtime = File.GetLastWriteTimeUtc(localPath);
            await SetModifiedTimeAsync(remoteName, mtime, ct);
        }
        catch { /* best effort */ }
    }

    /// <summary>Query the server's UTC modification time for <paramref name="remotePath"/> via MDTM.</summary>
    public async Task<DateTime?> GetModifiedTimeAsync(string remotePath, CancellationToken ct)
    {
        try
        {
            var r = await SendAsync("MDTM " + remotePath, ct);
            if (r.Code == 213 && DateTime.TryParseExact(r.Text.Trim(), "yyyyMMddHHmmss",
                    CultureInfo.InvariantCulture, DateTimeStyles.AssumeUniversal | DateTimeStyles.AdjustToUniversal, out var dt))
                return dt;
        }
        catch { /* server may not support MDTM */ }
        return null;
    }

    /// <summary>Ask the server to set <paramref name="remotePath"/>'s UTC modification time via MFMT.</summary>
    public async Task SetModifiedTimeAsync(string remotePath, DateTime utcTime, CancellationToken ct)
    {
        try
        {
            await SendAsync($"MFMT {utcTime.ToUniversalTime():yyyyMMddHHmmss} {remotePath}", ct);
        }
        catch { /* server may not support MFMT */ }
    }

    /// <summary>Store everything read from <paramref name="input"/> as a remote file.</summary>
    public Task UploadFromAsync(Stream input, string remoteName, IProgress<long>? progress, CancellationToken ct)
        => StoreAsync(remoteName, data => PumpAsync(input, data, progress, ct), ct);

    /// <summary>The size of a remote file, or null when it is missing or the server does not support SIZE.</summary>
    public async Task<long?> GetFileSizeAsync(string remotePath, CancellationToken ct)
    {
        var r = await SendAsync("SIZE " + remotePath, ct);
        return r.Code == 213 && long.TryParse(r.Text.Trim(), out var size) ? size : null;
    }

    /// <summary>Whether a remote file exists. Falls back to listing the parent when SIZE is unsupported.</summary>
    public async Task<bool> FileExistsAsync(string remotePath, CancellationToken ct)
    {
        var r = await SendAsync("SIZE " + remotePath, ct);
        if (r.Code == 213) return true;
        if (r.Code == 550) return false;
        var slash = remotePath.LastIndexOf('/');
        var parent = slash < 0 ? "" : slash == 0 ? "/" : remotePath[..slash];
        var name = remotePath[(slash + 1)..];
        return (await ListPathAsync(parent, ct)).Any(e => !e.IsDir && e.Name == name);
    }

    /// <summary>False only when appending and the server refuses to.</summary>
    private async Task<bool> StoreAsync(string remoteName, Func<Stream, Task> produce, CancellationToken ct, bool append = false)
    {
        var conn = await ConnectDataAsync(ct);
        try
        {
            var r = await SendAsync((append ? "APPE " : "STOR ") + remoteName, ct);
            if (append && r.Code is >= 500 and < 600) { conn.Dispose(); return false; }
            if (r.Code is not (150 or 125)) throw new IOException(Localizer.Format("ftp.error.upload", r.Text));
            var data = await SecureDataAsync(conn, ct);
            await produce(data);
            // Signal EOF gracefully so the server reads a clean end (TLS close_notify / TCP FIN), not a reset.
            await ShutdownDataAsync(data, conn);
            // Read the server's 226 BEFORE tearing down the data socket, so the close never races the read.
            Expect(await ReadResponseAsync(ct), 226);
            Close(data, conn);
            return true;
        }
        catch { conn.Dispose(); throw; }
    }

    // ── directory (recursive) transfers ─────────────────────────────────────────
    /// <summary>Recursively download remote directory <paramref name="remoteName"/> (under the current dir)
    /// into <paramref name="localParent"/>/&lt;remoteName&gt;. The working directory is restored afterwards.
    /// <paramref name="onFile"/> reports each file name as its transfer starts; <paramref name="bytes"/>
    /// reports the delta bytes of each chunk (for overall speed/progress).</summary>
    public async Task DownloadDirectoryAsync(string remoteName, string localParent, IProgress<string>? onFile, IProgress<long>? bytes, CancellationToken ct)
    {
        var start = CurrentDir;
        try { await DownloadDirRecAsync(remoteName, localParent, onFile, bytes, ct); }
        finally { try { await ChangeDirAsync(start, ct); } catch { } }
    }

    private async Task DownloadDirRecAsync(string remoteName, string localParent, IProgress<string>? onFile, IProgress<long>? bytes, CancellationToken ct)
    {
        ct.ThrowIfCancellationRequested();
        var localDir = Path.Combine(localParent, SafeLocal(remoteName));
        Directory.CreateDirectory(localDir);
        await ChangeDirAsync(remoteName, ct);
        var entries = await ListAsync(ct);
        foreach (var e in entries)
        {
            ct.ThrowIfCancellationRequested();
            if (e.IsDir) await DownloadDirRecAsync(e.Name, localDir, onFile, bytes, ct);
            else { onFile?.Report(e.Name); await DownloadAsync(e.Name, Path.Combine(localDir, SafeLocal(e.Name)), bytes, ct); }
        }
        await ChangeDirAsync("..", ct);
    }

    /// <summary>Recursively upload local directory <paramref name="localDir"/> into a remote directory named
    /// <paramref name="remoteName"/> (created under the current dir). The working directory is restored after.</summary>
    public async Task UploadDirectoryAsync(string localDir, string remoteName, IProgress<string>? onFile, IProgress<long>? bytes, CancellationToken ct)
    {
        var start = CurrentDir;
        try { await UploadDirRecAsync(localDir, remoteName, onFile, bytes, ct); }
        finally { try { await ChangeDirAsync(start, ct); } catch { } }
    }

    private async Task UploadDirRecAsync(string localDir, string remoteName, IProgress<string>? onFile, IProgress<long>? bytes, CancellationToken ct)
    {
        ct.ThrowIfCancellationRequested();
        try { await MakeDirAsync(remoteName, ct); } catch { /* may already exist */ }
        await ChangeDirAsync(remoteName, ct);
        foreach (var sub in Directory.GetDirectories(localDir))
            await UploadDirRecAsync(sub, Path.GetFileName(sub), onFile, bytes, ct);
        foreach (var file in Directory.GetFiles(localDir))
        {
            ct.ThrowIfCancellationRequested();
            onFile?.Report(Path.GetFileName(file));
            await UploadAsync(file, Path.GetFileName(file), bytes, ct);
        }
        await ChangeDirAsync("..", ct);
    }

    /// <summary>Sum the byte size of a remote directory tree (recursive), restoring the working directory.
    /// Used to compute the ETA total before a folder download.</summary>
    public async Task<long> RemoteDirSizeAsync(string remoteName, CancellationToken ct)
    {
        var start = CurrentDir;
        try { return await RemoteDirSizeRecAsync(remoteName, ct); }
        finally { try { await ChangeDirAsync(start, ct); } catch { } }
    }

    private async Task<long> RemoteDirSizeRecAsync(string remoteName, CancellationToken ct)
    {
        ct.ThrowIfCancellationRequested();
        await ChangeDirAsync(remoteName, ct);
        long sum = 0;
        foreach (var e in await ListAsync(ct))
            sum += e.IsDir ? await RemoteDirSizeRecAsync(e.Name, ct) : e.Size;
        await ChangeDirAsync("..", ct);
        return sum;
    }

    /// <summary>Recursively delete a remote directory and everything inside it (files + nested folders).
    /// FTP's RMD only removes empty directories, so contents are cleared first. Restores the working dir.</summary>
    public async Task DeleteDirectoryAsync(string remoteName, CancellationToken ct)
    {
        var start = CurrentDir;
        try { await DeleteDirRecAsync(remoteName, ct); }
        finally { try { await ChangeDirAsync(start, ct); } catch { } }
    }

    private async Task DeleteDirRecAsync(string remoteName, CancellationToken ct)
    {
        ct.ThrowIfCancellationRequested();
        await ChangeDirAsync(remoteName, ct);
        var entries = await ListAsync(ct);
        foreach (var e in entries)
        {
            ct.ThrowIfCancellationRequested();
            if (e.IsDir) await DeleteDirRecAsync(e.Name, ct);
            else await DeleteAsync(e.Name, ct);
        }
        await ChangeDirAsync("..", ct);          // back to the parent before removing the now-empty dir
        await RemoveDirAsync(remoteName, ct);
    }

    /// <summary>Make a remote name safe to use as a local file/dir name.</summary>
    private static string SafeLocal(string name)
    {
        foreach (var c in Path.GetInvalidFileNameChars()) name = name.Replace(c, '_');
        return name.Trim();
    }

    /// <summary>Copy <paramref name="from"/> → <paramref name="to"/>, reporting the DELTA bytes of each chunk
    /// (not a cumulative total) so callers can aggregate overall progress across many files.</summary>
    private static async Task PumpAsync(Stream from, Stream to, IProgress<long>? progress, CancellationToken ct)
    {
        var buf = new byte[81920];
        int n;
        while ((n = await from.ReadAsync(buf, ct)) > 0)
        {
            await to.WriteAsync(buf.AsMemory(0, n), ct);
            progress?.Report(n);
        }
        await to.FlushAsync(ct);
    }

    public async Task EnsureDirectoryAsync(string remotePath, CancellationToken ct)
    {
        var normalized = remotePath.Replace('\\', '/');
        if (normalized.StartsWith('/'))
        {
            await ChangeDirAsync("/", ct);
            normalized = normalized.TrimStart('/');
        }

        foreach (var segment in normalized.Split('/', StringSplitOptions.RemoveEmptyEntries))
        {
            ct.ThrowIfCancellationRequested();
            try
            {
                await ChangeDirAsync(segment, ct);
            }
            catch (IOException)
            {
                try { await MakeDirAsync(segment, ct); }
                catch (IOException) { /* another worker may have created it */ }
                await ChangeDirAsync(segment, ct);
            }
        }
    }

    internal static async Task PumpExactAsync(
        Stream from, Stream to, long length, IProgress<long>? progress, CancellationToken ct)
    {
        var buf = new byte[81920];
        var remaining = length;
        while (remaining > 0)
        {
            var wanted = (int)Math.Min(buf.Length, remaining);
            var read = await from.ReadAsync(buf.AsMemory(0, wanted), ct);
            if (read == 0) throw new EndOfStreamException(Localizer.Format("ftp.error.rangeEnded", remaining));
            await to.WriteAsync(buf.AsMemory(0, read), ct);
            remaining -= read;
            progress?.Report(read);
        }
        await to.FlushAsync(ct);
    }

    // ── data channel (passive) ───────────────────────────────────────────────────
    /// <summary>Open the passive data TCP connection only. The TLS handshake (when PROT P) is intentionally
    /// deferred to <see cref="SecureDataAsync"/>, run AFTER the transfer command + 150 reply — otherwise the
    /// client would block handshaking before the server has started its side, deadlocking the channel.</summary>
    private async Task<TcpClient> ConnectDataAsync(CancellationToken ct)
    {
        var (ip, port) = await EnterPassiveAsync(ct);
        var conn = new TcpClient { NoDelay = true };
        using (var to = LinkTimeout(ct)) await conn.ConnectAsync(ip, port, to.Token);
        return conn;
    }

    private async Task<Stream> SecureDataAsync(TcpClient conn, CancellationToken ct)
    {
        Stream s = conn.GetStream();
        if (!_secure) return s;
        var ssl = new SslStream(s, leaveInnerStreamOpen: false, ValidateDataCert);
        using (var to = LinkTimeout(ct))
            await ssl.AuthenticateAsClientAsync(new SslClientAuthenticationOptions
            {
                TargetHost = _host,
                EnabledSslProtocols = SslProtocols.Tls12 | SslProtocols.Tls13,
            }, to.Token);
        return ssl;
    }

    /// <summary>A cancellation source linked to <paramref name="ct"/> that also self-cancels after a timeout,
    /// so a misconfigured connection (e.g. wrong TLS mode, unreachable passive port) fails fast instead of
    /// hanging the UI.</summary>
    private static CancellationTokenSource LinkTimeout(CancellationToken ct, int seconds = 15)
    {
        var cts = CancellationTokenSource.CreateLinkedTokenSource(ct);
        cts.CancelAfter(TimeSpan.FromSeconds(seconds));
        return cts;
    }

    private static async Task ShutdownDataAsync(Stream s, TcpClient conn)
    {
        if (s is SslStream ssl)
        {
            try { await ssl.ShutdownAsync().WaitAsync(TimeSpan.FromSeconds(5)); } catch { }
        }
        else
        {
            try { conn.Client.Shutdown(SocketShutdown.Send); } catch { }
        }
    }

    private static async Task CloseDataGracefullyAsync(Stream s, TcpClient conn)
    {
        await ShutdownDataAsync(s, conn);
        Close(s, conn);
    }

    private static void Close(Stream s, TcpClient conn)
    {
        try { s.Dispose(); } catch { }
        try { conn.Dispose(); } catch { }
    }

    private async Task<(IPAddress Ip, int Port)> EnterPassiveAsync(CancellationToken ct)
    {
        // Try EPSV first (works for IPv4/IPv6), fall back to PASV.
        var e = await SendAsync("EPSV", ct);
        if (e.Code == 229)
        {
            var l = e.Text.IndexOf('(');
            var r = e.Text.IndexOf(')');
            if (l >= 0 && r > l)
            {
                var inner = e.Text.Substring(l + 1, r - l - 1);   // |||port|
                var parts = inner.Split('|');
                if (parts.Length >= 4 && int.TryParse(parts[3], out var ep))
                    return (((IPEndPoint)_tcp!.Client.RemoteEndPoint!).Address, ep);
            }
        }

        var p = await SendAsync("PASV", ct);
        Expect(p, 227);
        var lp = p.Text.IndexOf('(');
        var rp = p.Text.IndexOf(')');
        if (lp < 0 || rp < lp) throw new IOException(Localizer.Format("ftp.error.pasv", p.Text));
        var nums = p.Text.Substring(lp + 1, rp - lp - 1).Split(',');
        if (nums.Length != 6) throw new IOException(Localizer.Format("ftp.error.pasv", p.Text));
        var ip = new IPAddress(new[] { byte.Parse(nums[0]), byte.Parse(nums[1]), byte.Parse(nums[2]), byte.Parse(nums[3]) });
        var port = int.Parse(nums[4]) * 256 + int.Parse(nums[5]);
        return (ip, port);
    }

    // ── parsing ────────────────────────────────────────────────────────────────
    private static List<FtpRemoteEntry> ParseMlsd(string text)
    {
        var list = new List<FtpRemoteEntry>();
        foreach (var line in text.Split('\n'))
        {
            var l = line.TrimEnd('\r');
            if (l.Length == 0) continue;
            var sp = l.IndexOf(' ');
            if (sp < 0) continue;
            var facts = l[..sp];
            var name = l[(sp + 1)..];
            string type = "file"; long size = 0; DateTime? mod = null; string perm = "";
            foreach (var f in facts.Split(';', StringSplitOptions.RemoveEmptyEntries))
            {
                var eq = f.IndexOf('=');
                if (eq < 0) continue;
                var k = f[..eq].ToLowerInvariant();
                var v = f[(eq + 1)..];
                if (k == "type") type = v.ToLowerInvariant();
                else if (k == "size") long.TryParse(v, out size);
                else if (k == "perm") perm = v.ToLowerInvariant();
                else if (k == "modify" && DateTime.TryParseExact(v, "yyyyMMddHHmmss", CultureInfo.InvariantCulture,
                             DateTimeStyles.AssumeUniversal | DateTimeStyles.AdjustToUniversal, out var dt)) mod = dt.ToLocalTime();
            }
            if (type is "cdir" or "pdir" || name is "." or "..") continue;
            list.Add(new FtpRemoteEntry(name, type == "dir", size, mod, perm));
        }
        return Sort(list);
    }

    private static List<FtpRemoteEntry> ParseList(string text)
    {
        var list = new List<FtpRemoteEntry>();
        foreach (var line in text.Split('\n'))
        {
            var l = line.TrimEnd('\r');
            if (l.Length == 0) continue;

            // Windows / IIS DOS format: "MM-dd-yy  hh:mmAM <DIR> name" or "... 1234 name"
            if (char.IsDigit(l[0]) && (l.Contains("<DIR>") || l.Contains("AM") || l.Contains("PM")))
            {
                var t = l.Split((char[]?)null, 4, StringSplitOptions.RemoveEmptyEntries);
                if (t.Length == 4)
                {
                    var isDir = t[2] == "<DIR>";
                    long.TryParse(t[2], out var sz);
                    list.Add(new FtpRemoteEntry(t[3], isDir, isDir ? 0 : sz, null));
                    continue;
                }
            }

            // Unix ls -l: perms links owner group size Mon dd time/year name
            if (l[0] is '-' or 'd' or 'l')
            {
                var t = l.Split((char[]?)null, 9, StringSplitOptions.RemoveEmptyEntries);
                if (t.Length >= 9)
                {
                    var isDir = l[0] == 'd';
                    long.TryParse(t[4], out var sz);
                    var name = t[8];
                    if (name is "." or "..") continue;
                    list.Add(new FtpRemoteEntry(name, isDir, sz, null));
                }
            }
        }
        return Sort(list);
    }

    private static List<FtpRemoteEntry> Sort(List<FtpRemoteEntry> list)
        => list.OrderByDescending(e => e.IsDir).ThenBy(e => e.Name, StringComparer.OrdinalIgnoreCase).ToList();

    private static string? ParsePwd(string text)
    {
        var a = text.IndexOf('"');
        var b = text.LastIndexOf('"');
        return (a >= 0 && b > a) ? text.Substring(a + 1, b - a - 1) : null;
    }

    // ── control I/O ────────────────────────────────────────────────────────────
    private async Task<(int Code, string Text)> SendAsync(string cmd, CancellationToken ct, bool mask = false)
    {
        var bytes = Encoding.UTF8.GetBytes(cmd + "\r\n");
        await _ctrl.WriteAsync(bytes, ct);
        await _ctrl.FlushAsync(ct);
        Log?.Invoke("→ " + (mask ? cmd[..Math.Min(4, cmd.Length)] + " ******" : cmd));
        var r = await ReadResponseAsync(ct);
        Log?.Invoke($"← {r.Code} {r.Text.Replace("\n", " ")}");
        return r;
    }

    private async Task<(int Code, string Text)> ReadResponseAsync(CancellationToken ct)
    {
        var first = await ReadLineAsync(ct) ?? throw new IOException(Localizer.T("ftp.error.closed"));
        if (first.StartsWith("SSH-", StringComparison.Ordinal)) throw new FtpLoginException(Localizer.T("ftp.client.portIsSsh"));
        var code = first.Length >= 3 && int.TryParse(first[..3], out var c) ? c : 0;
        var text = first.Length > 4 ? first[4..] : "";
        if (first.Length >= 4 && first[3] == '-')
        {
            while (true)
            {
                var l = await ReadLineAsync(ct) ?? throw new IOException(Localizer.T("ftp.error.closed"));
                if (l.Length >= 4 && int.TryParse(l[..3], out var cc) && cc == code && l[3] == ' ') { text += "\n" + l[4..]; break; }
                text += "\n" + l;
            }
        }
        return (code, text);
    }

    private async Task<string?> ReadLineAsync(CancellationToken ct)
    {
        var bytes = new List<byte>(64);
        while (true)
        {
            if (_rpos >= _rlen)
            {
                _rlen = await _ctrl.ReadAsync(_rbuf.AsMemory(), ct);
                _rpos = 0;
                if (_rlen == 0) return bytes.Count > 0 ? Encoding.UTF8.GetString(bytes.ToArray()) : null;
            }
            var b = _rbuf[_rpos++];
            if (b == (byte)'\n') break;
            if (b == (byte)'\r') continue;
            bytes.Add(b);
        }
        return Encoding.UTF8.GetString(bytes.ToArray());
    }

    private static async Task<string> ReadAllAsync(Stream s, CancellationToken ct)
    {
        using var ms = new MemoryStream();
        await s.CopyToAsync(ms, ct);
        return Encoding.UTF8.GetString(ms.ToArray());
    }

    private static void Expect((int Code, string Text) r, int ok)
    {
        if (r.Code == ok || (ok == 230 && r.Code == 202)) return;
        if (ok == 230 && r.Code == 530)
            throw new FtpLoginException(Localizer.Format("ftp.client.loginRefused", r.Text));
        throw new IOException(Localizer.Format("ftp.error.server", r.Code, r.Text));
    }

    public async Task QuitAsync(CancellationToken ct)
    {
        try { await SendAsync("QUIT", ct); } catch { }
        if (_ctrl is SslStream ssl)
        {
            try { await ssl.ShutdownAsync().WaitAsync(TimeSpan.FromSeconds(5)); } catch { }
        }
    }

    public void Dispose()
    {
        try { _ctrl.Dispose(); } catch { }
        try { _tcp?.Dispose(); } catch { }
    }
}
