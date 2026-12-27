using System.Globalization;
using System.IO;
using System.Net;
using System.Net.Security;
using System.Net.Sockets;
using System.Security.Authentication;
using System.Text;
using OwOWinDeployer.Core.I18n;

namespace OwOWinDeployer.App.Services.Ftp;

/// <summary>Handles one client control connection: reads commands, enforces auth/permissions, confines the
/// user to their home directory, and runs active/passive (optionally TLS-protected) data transfers.</summary>
internal sealed class FtpSession
{
    private static readonly StringComparison OIC = StringComparison.OrdinalIgnoreCase;

    private readonly FtpServer _server;
    private readonly int _id;
    private readonly TcpClient _client;
    private readonly FtpConnectionInfo _info;
    private readonly bool _implicitTls;

    private Stream _ctrl = Stream.Null;
    private CancellationToken _ct;

    private readonly byte[] _rbuf = new byte[4096];
    private int _rpos, _rlen;

    // ── session state ────────────────────────────────────────────────────────
    private bool _ctrlSecure;
    private bool _authed;
    private string _pendingUser = "";
    private string _user = "";
    private string _home = "";          // real root directory (chroot)
    private string _cwd = "/";          // virtual current directory
    private FtpPerm _perms = FtpPerm.None;
    private Dictionary<string, (string Root, bool ReadOnly)> _mounts = new(StringComparer.OrdinalIgnoreCase);
    private bool _protectData;           // PROT P
    private long _restOffset;
    private string? _renameFrom;
    private bool _renameFromReadOnly;

    // data channel
    private TcpListener? _pasvListener;
    private IPEndPoint? _activeEp;

    public FtpSession(FtpServer server, int id, TcpClient client, FtpConnectionInfo info, bool implicitTls)
    {
        _server = server;
        _id = id;
        _client = client;
        _info = info;
        _implicitTls = implicitTls;
    }

    public async Task RunAsync(CancellationToken ct)
    {
        _ct = ct;
        try
        {
            _client.NoDelay = true;
            _ctrl = _client.GetStream();

            if (_implicitTls)
            {
                if (!await UpgradeControlTlsAsync()) return;
                _protectData = true;   // implicit FTPS defaults to protected data
            }

            await SendAsync(220, "OwOWinDeployer FTP service ready.");

            while (!ct.IsCancellationRequested)
            {
                var line = await ReadCommandLineAsync();
                if (line == null) break;                 // client disconnected
                if (line.Length == 0) continue;

                var (cmd, arg) = Split(line);
                _server.Log(_id, $"← {cmd}{(cmd is "PASS" ? " ******" : arg.Length > 0 ? " " + arg : "")}");
                _info.Doing(cmd);

                if (await Dispatch(cmd, arg)) break;     // QUIT
            }
        }
        catch (OperationCanceledException) { /* shutting down */ }
        catch (IOException) { /* peer reset */ }
        catch (Exception ex) { _server.Log(_id, Localizer.Format("ftp.log.error", ex.Message)); }
        finally
        {
            CloseData();
            await ShutdownStreamAsync(_ctrl);
            try { _ctrl.Dispose(); } catch { }
        }
    }

    /// <summary>Returns true when the session should end (QUIT).</summary>
    private async Task<bool> Dispatch(string cmd, string arg)
    {
        // REST counts for the transfer that follows it. Only the commands that open the data connection may come between.
        if (cmd is not ("REST" or "PASV" or "EPSV" or "PORT" or "EPRT" or "RETR" or "STOR" or "STOU" or "APPE")) _restOffset = 0;

        switch (cmd)
        {
            case "QUIT": await SendAsync(221, "Goodbye."); return true;
            case "NOOP": await SendAsync(200, "OK"); return false;
            case "SYST": await SendAsync(215, "UNIX Type: L8"); return false;
            case "FEAT": await SendFeaturesAsync(); return false;
            case "OPTS": await HandleOptsAsync(arg); return false;
            case "AUTH": await HandleAuthAsync(arg); return false;
            case "PBSZ": await SendAsync(200, "PBSZ=0"); return false;
            case "PROT": await HandleProtAsync(arg); return false;
            case "USER": await HandleUserAsync(arg); return false;
            case "PASS": return await HandlePassAsync(arg);
            case "TYPE": await SendAsync(arg.Trim().ToUpperInvariant() is "A" or "I" or "A N" or "I N" ? 200 : 504, "Type set."); return false;
            case "MODE": await SendAsync(arg.Trim().Equals("S", OIC) ? 200 : 504, "Only Stream mode supported."); return false;
            case "STRU": await SendAsync(arg.Trim().Equals("F", OIC) ? 200 : 504, "Only File structure supported."); return false;
            case "HELP": await SendAsync(214, "OwOWinDeployer FTP - common FTP/FTPS commands supported."); return false;
        }

        // Everything below requires a logged-in user.
        if (!_authed) { await SendAsync(530, "Please log in first (USER/PASS)."); return false; }

        switch (cmd)
        {
            case "PWD":
            case "XPWD": await SendAsync(257, $"\"{_cwd}\" is current directory."); break;
            case "CWD":
            case "XCWD": await HandleCwdAsync(arg); break;
            case "CDUP":
            case "XCUP": await HandleCwdAsync(".."); break;
            case "PASV": await HandlePasvAsync(extended: false); break;
            case "EPSV": await HandlePasvAsync(extended: true); break;
            case "PORT": await HandlePortAsync(arg, extended: false); break;
            case "EPRT": await HandlePortAsync(arg, extended: true); break;
            case "LIST": await HandleListAsync(arg, ListFormat.List); break;
            case "NLST": await HandleListAsync(arg, ListFormat.Nlst); break;
            case "MLSD": await HandleListAsync(arg, ListFormat.Mlsd); break;
            case "MLST": await HandleMlstAsync(arg); break;
            case "RETR": await HandleRetrAsync(arg); break;
            case "STOR": await HandleStorAsync(arg, append: false); break;
            case "STOU": await HandleStorAsync(arg, append: false, unique: true); break;
            case "APPE": await HandleStorAsync(arg, append: true); break;
            case "DELE": await HandleDeleAsync(arg); break;
            case "RNFR": await HandleRnfrAsync(arg); break;
            case "RNTO": await HandleRntoAsync(arg); break;
            case "MKD":
            case "XMKD": await HandleMkdAsync(arg); break;
            case "RMD":
            case "XRMD": await HandleRmdAsync(arg); break;
            case "SIZE": await HandleSizeAsync(arg); break;
            case "MDTM": await HandleMdtmAsync(arg); break;
            case "MFMT": await HandleMfmtAsync(arg); break;
            case "REST": await HandleRestAsync(arg); break;
            case "ABOR": await SendAsync(226, "No transfer in progress."); break;
            case "STAT": await SendAsync(211, $"Logged in as {_user}, directory {_cwd}."); break;
            default: await SendAsync(500, $"Unknown command: {cmd}"); break;
        }
        return false;
    }

    // ── auth / TLS ─────────────────────────────────────────────────────────────
    private async Task HandleAuthAsync(string arg)
    {
        var mech = arg.Trim().ToUpperInvariant();
        if (mech is not ("TLS" or "SSL" or "TLS-C" or "TLS-P")) { await SendAsync(504, "Only AUTH TLS is supported."); return; }
        if (!_server.Config.TlsEnabled || _server.Certificate == null) { await SendAsync(431, "TLS is not enabled on this server."); return; }
        if (_ctrlSecure) { await SendAsync(234, "Already using TLS."); return; }
        await SendAsync(234, "AUTH TLS ready; starting handshake.");
        if (!await UpgradeControlTlsAsync())
        {
            _server.Log(_id, Localizer.T("ftp.log.tlsHandshakeFailed"));
        }
    }

    private async Task<bool> UpgradeControlTlsAsync()
    {
        try
        {
            var ssl = new SslStream(_ctrl, leaveInnerStreamOpen: false);
            await ssl.AuthenticateAsServerAsync(new SslServerAuthenticationOptions
            {
                ServerCertificate = _server.Certificate,
                ClientCertificateRequired = false,
                EnabledSslProtocols = SslProtocols.Tls12 | SslProtocols.Tls13,
            }, _ct);
            _ctrl = ssl;
            _ctrlSecure = true;
            _rpos = _rlen = 0;
            return true;
        }
        catch (Exception ex) { _server.Log(_id, Localizer.Format("ftp.log.controlTlsFailed", ex.Message)); return false; }
    }

    private async Task HandleProtAsync(string arg)
    {
        var lvl = arg.Trim().ToUpperInvariant();
        switch (lvl)
        {
            case "P": _protectData = true; await SendAsync(200, "Data channel protection set to Private (P)."); break;
            case "C": _protectData = false; await SendAsync(200, "Data channel protection set to Clear (C)."); break;
            default: await SendAsync(504, "Only PROT C / P supported."); break;
        }
    }

    private async Task HandleUserAsync(string arg)
    {
        _authed = false;
        _pendingUser = arg.Trim();
        if (_server.Config.RequireTls && !_ctrlSecure)
        {
            await SendAsync(534, "Policy requires TLS: send AUTH TLS first.");
            return;
        }
        if (string.IsNullOrEmpty(_pendingUser)) { await SendAsync(501, "Username required."); return; }
        await SendAsync(331, $"Password required for {_pendingUser}.");
    }

    private async Task<bool> HandlePassAsync(string arg)
    {
        if (string.IsNullOrEmpty(_pendingUser)) { await SendAsync(503, "Send USER first."); return false; }
        if (_server.Config.RequireTls && !_ctrlSecure) { await SendAsync(534, "Policy requires TLS: send AUTH TLS first."); return false; }

        var remoteIp = (_client.Client.RemoteEndPoint as IPEndPoint)?.Address.ToString() ?? "";
        if (_server.IsIpBlocked(remoteIp))
        {
            await SendAsync(421, "Too many failed login attempts. Try again later.");
            return true;
        }

        if (!TryAuthenticate(_pendingUser, arg, out var home, out var perms, out var maxConn, out var mounts))
        {
            var (failures, blocked) = _server.RecordAuthFailure(remoteIp);
            _server.Log(_id, Localizer.Format("ftp.log.loginFailed", _pendingUser, failures));
            if (blocked)
            {
                await SendAsync(421, "Too many failed login attempts. Try again later.");
                return true;
            }
            var delayMs = Math.Min(500 * failures, 3000);
            try { await Task.Delay(delayMs, _ct); } catch (OperationCanceledException) { return true; }
            await SendAsync(530, "Login incorrect.");
            return false;
        }

        _server.ClearAuthFailures(remoteIp);

        // Confine to (and ensure) the home directory.
        try { Directory.CreateDirectory(home); }
        catch (Exception ex)
        {
            _server.Log(_id, Localizer.Format("ftp.log.homeUnavailable", _pendingUser, ex.Message));
            await SendAsync(530, "Unable to access home directory.");
            return false;
        }

        _user = _pendingUser;
        _info.User = _user;
        _home = FtpVirtualFs.Folder(home);
        _perms = perms;
        _mounts = BuildMounts(mounts);
        _cwd = "/";
        _authed = true;

        // Per-user concurrency cap (this session is already counted in the registry via _info.User).
        if (maxConn > 0 && _server.CountForUser(_user) > maxConn)
        {
            _authed = false;
            await SendAsync(530, $"Too many connections for this user ({maxConn}).");
            _server.Log(_id, Localizer.Format("ftp.log.userLimit", _user, maxConn));
            // signal end by throwing a benign IO to close
            throw new IOException("per-user limit");
        }

        await SendAsync(230, $"Login successful. Welcome, {_user}.");
        _server.Log(_id, Localizer.Format("ftp.log.loggedIn", _user, _home, _perms));
        return false;
    }

    private bool TryAuthenticate(string user, string pass, out string home, out FtpPerm perms, out int maxConn, out IReadOnlyList<FtpMount> mounts)
    {
        home = ""; perms = FtpPerm.None; maxConn = 0; mounts = Array.Empty<FtpMount>();
        var cfg = _server.Config;

        if (cfg.AllowAnonymous && (user.Equals("anonymous", OIC) || user.Equals("ftp", OIC)))
        {
            if (string.IsNullOrWhiteSpace(cfg.AnonymousHome)) return false;
            home = cfg.AnonymousHome!;
            perms = cfg.AnonymousPermissions;
            mounts = cfg.AnonymousMounts;
            return true;
        }

        var u = cfg.Users.FirstOrDefault(x => x.Name.Equals(user, OIC));
        if (u == null || !u.Enabled) return false;
        if (!FtpPassword.Verify(pass, u.PasswordHash, u.PasswordSalt)) return false;
        (home, perms, maxConn) = cfg.Resolve(u);
        mounts = cfg.ResolveMounts(u);
        return !string.IsNullOrWhiteSpace(home);
    }

    private static Dictionary<string, (string Root, bool ReadOnly)> BuildMounts(IReadOnlyList<FtpMount> mounts)
    {
        var dict = new Dictionary<string, (string Root, bool ReadOnly)>(StringComparer.OrdinalIgnoreCase);
        foreach (var m in mounts)
        {
            var alias = (m.Alias ?? "").Trim().Trim('/', '\\');
            if (alias.Length == 0 || alias.Contains('/') || alias.Contains('\\') || alias is "." or "..") continue;
            if (string.IsNullOrWhiteSpace(m.Path)) continue;
            try
            {
                var full = FtpVirtualFs.Folder(m.Path);
                if (Directory.Exists(full)) dict[alias] = (full, m.ReadOnly);
            }
            catch { /* skip invalid mount path */ }
        }
        return dict;
    }

    // ── navigation ─────────────────────────────────────────────────────────────
    private async Task HandleCwdAsync(string arg)
    {
        var v = ResolveVirtual(arg);
        if (v == null || ResolveReal(v) is not { } r || !Directory.Exists(r.RealPath))
        {
            await SendAsync(550, "Directory not found.");
            return;
        }
        _cwd = v;
        await SendAsync(250, $"Directory changed to {_cwd}.");
    }

    // ── passive / active ───────────────────────────────────────────────────────
    private async Task HandlePasvAsync(bool extended)
    {
        CloseData();
        try
        {
            var local = ((IPEndPoint)_client.Client.LocalEndPoint!).Address;
            _pasvListener = _server.CreatePassiveListener(local, out var port);

            if (extended)
            {
                await SendAsync(229, $"Entering Extended Passive Mode (|||{port}|)");
            }
            else
            {
                var adv = AdvertisedIp(local);
                var b = adv.GetAddressBytes();
                await SendRawAsync($"227 Entering Passive Mode ({b[0]},{b[1]},{b[2]},{b[3]},{port / 256},{port % 256})\r\n");
            }
        }
        catch (Exception ex)
        {
            _server.Log(_id, Localizer.Format("ftp.log.pasvFailed", ex.Message));
            await SendAsync(425, "Failed to enter passive mode.");
        }
    }

    private IPAddress AdvertisedIp(IPAddress local)
    {
        var ext = _server.Config.PassiveExternalIp;
        if (!string.IsNullOrWhiteSpace(ext) && IPAddress.TryParse(ext.Trim(), out var ip) &&
            ip.AddressFamily == AddressFamily.InterNetwork) return ip;
        if (local.AddressFamily == AddressFamily.InterNetwork && !local.Equals(IPAddress.Any)) return local;
        return IPAddress.Loopback;
    }

    private async Task HandlePortAsync(string arg, bool extended)
    {
        CloseData();
        try
        {
            if (extended)
            {
                // EPRT |proto|addr|port|
                var parts = arg.Split('|');
                if (parts.Length < 4) { await SendAsync(501, "Invalid EPRT arguments."); return; }
                _activeEp = new IPEndPoint(IPAddress.Parse(parts[2]), int.Parse(parts[3]));
            }
            else
            {
                var n = arg.Split(',');
                if (n.Length != 6) { await SendAsync(501, "Invalid PORT arguments."); return; }
                var ip = new IPAddress(new[] { byte.Parse(n[0]), byte.Parse(n[1]), byte.Parse(n[2]), byte.Parse(n[3]) });
                var port = int.Parse(n[4]) * 256 + int.Parse(n[5]);
                _activeEp = new IPEndPoint(ip, port);
            }
            // Only dial back to the client itself. Any other target would let a logged-in user reach machines
            // on this network through the server (FTP bounce).
            var peer = (_client.Client.RemoteEndPoint as IPEndPoint)?.Address.MapToIPv6();
            if (!_activeEp.Address.MapToIPv6().Equals(peer) || _activeEp.Port < 1024)
            {
                _activeEp = null;
                await SendAsync(504, "Only connections back to the client address are allowed.");
                return;
            }
            await SendAsync(200, "PORT command successful.");
        }
        catch { await SendAsync(501, "Failed to parse address."); }
    }

    /// <summary>Open the data connection (accept the passive client or dial the active endpoint), wrapping it
    /// in TLS when PROT P is in effect. The caller disposes the returned stream.</summary>
    private async Task<Stream?> OpenDataAsync()
    {
        Stream? raw = null;
        Socket? socket = null;
        try
        {
            if (_pasvListener != null)
            {
                using var to = CancellationTokenSource.CreateLinkedTokenSource(_ct);
                to.CancelAfter(TimeSpan.FromSeconds(30));
                var c = await _pasvListener.AcceptTcpClientAsync(to.Token);
                socket = c.Client;
                raw = c.GetStream();
            }
            else if (_activeEp != null)
            {
                var c = new TcpClient();
                using var to = CancellationTokenSource.CreateLinkedTokenSource(_ct);
                to.CancelAfter(TimeSpan.FromSeconds(30));
                await c.ConnectAsync(_activeEp.Address, _activeEp.Port, to.Token);
                socket = c.Client;
                raw = c.GetStream();
            }
            else return null;

            if (_protectData && _server.Certificate != null)
            {
                // The server is always the TLS server on the data channel, regardless of who opened the TCP.
                var ssl = new SslStream(raw, leaveInnerStreamOpen: false);
                await ssl.AuthenticateAsServerAsync(new SslServerAuthenticationOptions
                {
                    ServerCertificate = _server.Certificate,
                    ClientCertificateRequired = false,
                    EnabledSslProtocols = SslProtocols.Tls12 | SslProtocols.Tls13,
                }, _ct);
                return ssl;
            }
            return raw;
        }
        catch
        {
            try { raw?.Dispose(); } catch { }
            try { socket?.Dispose(); } catch { }
            return null;
        }
        finally { CloseData(); }   // a listener is single-use; active endpoint consumed
    }

    private void CloseData()
    {
        try { _pasvListener?.Stop(); } catch { }
        _pasvListener = null;
        _activeEp = null;
    }

    // ── listings ───────────────────────────────────────────────────────────────
    private enum ListFormat { List, Nlst, Mlsd }

    private async Task HandleListAsync(string arg, ListFormat fmt)
    {
        if (!Has(FtpPerm.List)) { await SendAsync(550, "Permission denied."); return; }

        // LIST may carry options like "-la"; ignore leading dash-args.
        var path = StripListFlags(arg);
        var v = string.IsNullOrEmpty(path) ? _cwd : ResolveVirtual(path);
        if (v == null) { await SendAsync(550, "Invalid path."); return; }
        if (ResolveReal(v) is not { } resolved || !Directory.Exists(resolved.RealPath)) { await SendAsync(550, "Directory not found."); return; }
        var real = resolved.RealPath;

        await SendAsync(150, "Opening data connection for directory listing.");
        var data = await OpenDataAsync();
        if (data == null) { await SendAsync(425, "Failed to open data connection."); return; }
        var disposed = false;
        try
        {
            var sb = new StringBuilder();
            var dirs = Directory.GetDirectories(real).OrderBy(p => p, StringComparer.OrdinalIgnoreCase);
            var files = Directory.GetFiles(real).OrderBy(p => p, StringComparer.OrdinalIgnoreCase);
            foreach (var d in dirs)
            {
                var info = new DirectoryInfo(d);
                if (v == "/" && _mounts.ContainsKey(info.Name)) continue;   // mount alias takes precedence over same-named home dir
                sb.Append(FormatEntry(info, true, fmt, resolved.ReadOnly));
            }
            if (v == "/")
            {
                foreach (var kv in _mounts.OrderBy(k => k.Key, StringComparer.OrdinalIgnoreCase))
                {
                    if (Directory.Exists(kv.Value.Root))
                        sb.Append(FormatMountEntry(kv.Key, new DirectoryInfo(kv.Value.Root), fmt, kv.Value.ReadOnly));
                }
            }
            foreach (var f in files)
            {
                if (v == "/" && _mounts.ContainsKey(Path.GetFileName(f))) continue;
                sb.Append(FormatEntry(new FileInfo(f), false, fmt, resolved.ReadOnly));
            }

            var bytes = Encoding.UTF8.GetBytes(sb.ToString());
            await data.WriteAsync(bytes, _ct);
            await data.FlushAsync(_ct);
            await ShutdownStreamAsync(data);
            data.Dispose();
            disposed = true;
            await SendAsync(226, "Directory send OK.");
        }
        catch (Exception ex)
        {
            _server.Log(_id, Localizer.Format("ftp.log.transferAborted", "LIST", v, ex.Message));
            if (!disposed) { try { data.Dispose(); } catch { } disposed = true; }
            await SendAsync(426, "Transfer aborted.");
        }
        finally
        {
            if (!disposed) { try { data.Dispose(); } catch { } }
        }
    }

    private string FormatMountEntry(string alias, DirectoryInfo di, ListFormat fmt, bool readOnly)
    {
        var mtime = SafeWriteTime(di);
        return fmt switch
        {
            ListFormat.Nlst => alias + "\r\n",
            ListFormat.Mlsd => $"type=dir;perm={PermFact(true, readOnly)};modify={mtime.ToUniversalTime():yyyyMMddHHmmss}; {alias}\r\n",
            _ => $"drwxr-xr-x 1 owner group {0,12} {FormatLsDate(mtime)} {alias}\r\n",
        };
    }

    private string FormatEntry(FileSystemInfo fi, bool isDir, ListFormat fmt, bool readOnly = false)
    {
        long size = 0;
        try { size = isDir ? 0 : ((FileInfo)fi).Length; } catch { }
        var mtime = SafeWriteTime(fi);

        switch (fmt)
        {
            case ListFormat.Nlst:
                return fi.Name + "\r\n";
            case ListFormat.Mlsd:
                var type = isDir ? "dir" : "file";
                var sz = isDir ? "" : $"size={size};";
                return $"type={type};{sz}perm={PermFact(isDir, readOnly)};modify={mtime.ToUniversalTime():yyyyMMddHHmmss}; {fi.Name}\r\n";
            default: // Unix ls -l
                var perm = isDir ? "drwxr-xr-x" : "-rw-r--r--";
                var date = FormatLsDate(mtime);
                return $"{perm} 1 owner group {size,12} {date} {fi.Name}\r\n";
        }
    }

    /// <summary>The MLSD <c>perm</c> fact (RFC 3659) for an entry, derived from the user's effective
    /// permissions, so clients can pre-disable actions they aren't allowed to perform.</summary>
    private string PermFact(bool isDir, bool readOnly = false)
    {
        var sb = new StringBuilder();
        if (isDir)
        {
            if (Has(FtpPerm.List)) { sb.Append('e'); sb.Append('l'); }   // enter + list
            if (!readOnly && Has(FtpPerm.Upload)) sb.Append('c');                      // create files within
            if (!readOnly && Has(FtpPerm.CreateDir)) sb.Append('m');                   // make subdir
            if (!readOnly && Has(FtpPerm.Delete)) sb.Append('p');                      // purge files within
            if (!readOnly && Has(FtpPerm.DeleteDir)) sb.Append('d');                   // delete this dir
            if (!readOnly && Has(FtpPerm.Rename)) sb.Append('f');                      // rename this dir
        }
        else
        {
            if (Has(FtpPerm.Download)) sb.Append('r');                    // retrieve
            if (!readOnly && Has(FtpPerm.Upload)) sb.Append('w');                      // (over)write
            if (!readOnly && Has(FtpPerm.Append)) sb.Append('a');                      // append
            if (!readOnly && Has(FtpPerm.Delete)) sb.Append('d');                      // delete
            if (!readOnly && Has(FtpPerm.Rename)) sb.Append('f');                      // rename
        }
        return sb.ToString();
    }

    private async Task HandleMlstAsync(string arg)
    {
        var v = string.IsNullOrEmpty(arg.Trim()) ? _cwd : ResolveVirtual(arg);
        if (v == null || ResolveReal(v) is not { } resolved) { await SendAsync(550, "Invalid path."); return; }
        var real = resolved.RealPath;
        var isDir = Directory.Exists(real);
        if (!isDir && !File.Exists(real)) { await SendAsync(550, "Not found."); return; }
        FileSystemInfo fi = isDir ? new DirectoryInfo(real) : new FileInfo(real);
        await SendRawAsync($"250-MLST {v}\r\n {FormatEntry(fi, isDir, ListFormat.Mlsd, resolved.ReadOnly).TrimEnd()}\r\n250 End\r\n");
    }

    // ── transfers ──────────────────────────────────────────────────────────────
    private async Task HandleRetrAsync(string arg)
    {
        if (!Has(FtpPerm.Download)) { await SendAsync(550, "Permission denied."); _restOffset = 0; return; }
        var v = ResolveVirtual(arg);
        if (v == null || ResolveReal(v) is not { } resolved || !File.Exists(resolved.RealPath)) { await SendAsync(550, "File not found."); _restOffset = 0; return; }
        var real = resolved.RealPath;
        if (_restOffset > new FileInfo(real).Length) { await SendAsync(554, "Restart offset is beyond the end of the file."); _restOffset = 0; return; }

        await SendAsync(150, "Opening data connection for download.");
        var data = await OpenDataAsync();
        if (data == null) { await SendAsync(425, "Failed to open data connection."); _restOffset = 0; return; }
        var disposed = false;
        try
        {
            long sent;
            // Closed before the client hears that it is done: it may delete or rename the file at once.
            await using (var fs = new FileStream(real, FileMode.Open, FileAccess.Read, FileShare.Read))
            {
                if (_restOffset > 0) fs.Seek(_restOffset, SeekOrigin.Begin);
                _restOffset = 0;
                sent = await PumpAsync(fs, data, down: true);
            }
            await ShutdownStreamAsync(data);
            data.Dispose();
            disposed = true;
            _info.Doing("ftp.server.activity.download", Path.GetFileName(real));
            await SendAsync(226, $"Transfer complete ({sent} bytes).");
        }
        catch (Exception ex)
        {
            _server.Log(_id, Localizer.Format("ftp.log.transferAborted", "RETR", v, ex.Message));
            if (!disposed) { try { data.Dispose(); } catch { } disposed = true; }
            await SendAsync(426, "Download aborted.");
        }
        finally
        {
            if (!disposed) { try { data.Dispose(); } catch { } }
            _restOffset = 0;
        }
    }

    private async Task HandleStorAsync(string arg, bool append, bool unique = false)
    {
        var need = append ? FtpPerm.Append : FtpPerm.Upload;
        if (!Has(need)) { await SendAsync(550, "Permission denied."); _restOffset = 0; return; }

        string? v;
        if (unique)
        {
            var baseV = ResolveVirtual(arg.Length == 0 ? "upload" : arg) ?? _cwd;
            var unique2 = $"stou_{DateTime.Now:yyyyMMddHHmmss}_{_id}.dat";
            v = CombineVirtual(ParentOf(baseV), unique2);
        }
        else v = ResolveVirtual(arg);

        if (v == null || ResolveReal(v) is not { } resolved) { await SendAsync(550, "Invalid path."); _restOffset = 0; return; }
        if (resolved.ReadOnly) { await SendAsync(550, "Mount point is read-only."); _restOffset = 0; return; }
        if (resolved.IsMountPoint || IsProtected(resolved.RealPath)) { await SendAsync(550, "Cannot overwrite mount point."); _restOffset = 0; return; }
        var real = resolved.RealPath;
        var offset = append || unique ? 0 : _restOffset;
        _restOffset = 0;
        if (offset > 0)
        {
            // Continuing an upload changes what is already there, like APPE.
            if (!Has(FtpPerm.Append)) { await SendAsync(550, "Permission denied."); return; }
            if (!File.Exists(real) || offset > new FileInfo(real).Length) { await SendAsync(554, "Restart offset is beyond the end of the file."); return; }
        }
        try { Directory.CreateDirectory(Path.GetDirectoryName(real)!); } catch { }

        if (unique) await SendRawAsync($"150 FILE: {v}\r\n");
        else await SendAsync(150, "Opening data connection for upload.");

        var data = await OpenDataAsync();
        if (data == null) { await SendAsync(425, "Failed to open data connection."); _restOffset = 0; return; }
        var disposed = false;
        try
        {
            FileMode mode = append ? FileMode.Append : offset > 0 ? FileMode.Open : FileMode.Create;
            long got;
            // Closing writes the last part. Only then is the upload complete, and a full disk still gets reported.
            await using (var fs = new FileStream(real, mode, FileAccess.Write, FileShare.None))
            {
                if (offset > 0) { fs.SetLength(offset); fs.Position = offset; }
                got = await PumpAsync(data, fs, down: false);
            }
            await ShutdownStreamAsync(data);
            data.Dispose();
            disposed = true;
            _info.Doing("ftp.server.activity.upload", Path.GetFileName(real));
            await SendAsync(226, $"Transfer complete ({got} bytes).");
        }
        catch (Exception ex)
        {
            _server.Log(_id, Localizer.Format("ftp.log.transferAborted", "STOR", v, ex.Message));
            if (!disposed) { try { data.Dispose(); } catch { } disposed = true; }
            await SendAsync(426, "Upload aborted.");
        }
        finally
        {
            if (!disposed) { try { data.Dispose(); } catch { } }
            _restOffset = 0;
        }
    }

    /// <summary>Copy between streams, counting bytes into the connection's up/down totals.</summary>
    private async Task<long> PumpAsync(Stream from, Stream to, bool down)
    {
        var buf = new byte[81920];
        long total = 0;
        int n;
        while ((n = await from.ReadAsync(buf, _ct)) > 0)
        {
            await to.WriteAsync(buf.AsMemory(0, n), _ct);
            total += n;
            if (down) Interlocked.Add(ref _info.BytesDown, n);
            else Interlocked.Add(ref _info.BytesUp, n);
        }
        await to.FlushAsync(_ct);
        return total;
    }

    // ── file ops ─────────────────────────────────────────────────────────────
    private async Task HandleDeleAsync(string arg)
    {
        if (!Has(FtpPerm.Delete)) { await SendAsync(550, "Permission denied."); return; }
        var v = ResolveVirtual(arg);
        if (v == null || v == "/" || ResolveReal(v) is not { } resolved) { await SendAsync(550, "File not found."); return; }
        if (resolved.ReadOnly) { await SendAsync(550, "Mount point is read-only."); return; }
        if (resolved.IsMountPoint || IsProtected(resolved.RealPath) || !File.Exists(resolved.RealPath)) { await SendAsync(550, "File not found."); return; }
        try { File.Delete(resolved.RealPath); await SendAsync(250, "Deleted."); }
        catch (Exception ex)
        {
            _server.Log(_id, Localizer.Format("ftp.log.commandFailed", "DELE", v, ex.Message));
            await SendAsync(550, "Delete failed.");
        }
    }

    private async Task HandleRnfrAsync(string arg)
    {
        if (!Has(FtpPerm.Rename)) { await SendAsync(550, "Permission denied."); return; }
        var v = ResolveVirtual(arg);
        if (v == null) { await SendAsync(550, "Invalid path."); return; }
        if (v == "/") { await SendAsync(550, "Cannot rename root directory."); return; }
        if (ResolveReal(v) is not { } resolved) { await SendAsync(550, "Invalid path."); return; }
        if (resolved.IsMountPoint || IsProtected(resolved.RealPath)) { await SendAsync(550, "Cannot rename mount point."); return; }
        if (resolved.ReadOnly) { await SendAsync(550, "Mount point is read-only."); return; }
        var real = resolved.RealPath;
        if (!File.Exists(real) && !Directory.Exists(real)) { await SendAsync(550, "Source not found."); return; }
        _renameFrom = real;
        _renameFromReadOnly = resolved.ReadOnly;
        await SendAsync(350, "Ready for RNTO.");
    }

    private async Task HandleRntoAsync(string arg)
    {
        if (_renameFrom == null) { await SendAsync(503, "Send RNFR first."); return; }
        var v = ResolveVirtual(arg);
        if (v == null || v == "/" || ResolveReal(v) is not { } resolved) { await SendAsync(550, "Invalid target path."); _renameFrom = null; return; }
        if (resolved.IsMountPoint || IsProtected(resolved.RealPath) || _renameFromReadOnly || resolved.ReadOnly)
        {
            await SendAsync(550, "Cannot move to or from read-only / mount root.");
            _renameFrom = null;
            return;
        }
        var dest = resolved.RealPath;
        try
        {
            if (Directory.Exists(_renameFrom)) Directory.Move(_renameFrom, dest);
            else
            {
                try { File.Move(_renameFrom, dest, overwrite: false); }
                catch (IOException) when (!string.Equals(Path.GetPathRoot(_renameFrom), Path.GetPathRoot(dest), OIC))
                {
                    File.Copy(_renameFrom, dest, overwrite: false);
                    File.Delete(_renameFrom);
                }
            }
            await SendAsync(250, "Renamed.");
        }
        catch (Exception ex)
        {
            _server.Log(_id, Localizer.Format("ftp.log.commandFailed", "RNTO", v, ex.Message));
            await SendAsync(550, RenameFailure(ex, _renameFrom, dest));
        }
        finally { _renameFrom = null; _renameFromReadOnly = false; }
    }

    /// <summary>Why a move did not happen, as far as Windows lets one tell, without naming real paths.</summary>
    internal static string RenameFailure(Exception error, string source, string target)
    {
        var code = error.HResult & 0xFFFF;
        if (code == 17 || !string.Equals(Path.GetPathRoot(source), Path.GetPathRoot(target), OIC))
            return "Cannot move a folder to a different drive.";
        if (File.Exists(target) || Directory.Exists(target)) return "The target already exists.";
        // Renaming a folder with an open file inside is answered with "access denied", so look for that file.
        if (code is 32 or 33 || IsInUse(source)) return "The file or folder is in use.";
        return error is UnauthorizedAccessException || code == 5 ? "Access denied." : "Rename failed.";
    }

    private static bool IsInUse(string path)
    {
        try
        {
            var files = Directory.Exists(path)
                ? Directory.EnumerateFiles(path, "*", new EnumerationOptions { RecurseSubdirectories = true }).Take(2000)
                : File.Exists(path) ? [path] : [];
            foreach (var file in files)
            {
                try { using var _ = new FileStream(file, FileMode.Open, FileAccess.Read, FileShare.None); }
                catch (IOException ex) when ((ex.HResult & 0xFFFF) is 32 or 33) { return true; }
                catch (UnauthorizedAccessException) { /* says nothing about being open */ }
            }
        }
        catch (IOException) { }
        catch (UnauthorizedAccessException) { }
        return false;
    }

    private async Task HandleMkdAsync(string arg)
    {
        if (!Has(FtpPerm.CreateDir)) { await SendAsync(550, "Permission denied."); return; }
        var v = ResolveVirtual(arg);
        if (v == null || ResolveReal(v) is not { } resolved) { await SendAsync(550, "Invalid path."); return; }
        if (resolved.ReadOnly) { await SendAsync(550, "Mount point is read-only."); return; }
        if (IsProtected(resolved.RealPath)) { await SendAsync(550, "Create directory failed."); return; }
        try { Directory.CreateDirectory(resolved.RealPath); await SendAsync(257, $"\"{v}\" created."); }
        catch (Exception ex)
        {
            _server.Log(_id, Localizer.Format("ftp.log.commandFailed", "MKD", v, ex.Message));
            await SendAsync(550, "Create directory failed.");
        }
    }

    private async Task HandleRmdAsync(string arg)
    {
        if (!Has(FtpPerm.DeleteDir)) { await SendAsync(550, "Permission denied."); return; }
        var v = ResolveVirtual(arg);
        if (v == null) { await SendAsync(550, "Invalid path."); return; }
        if (v == "/") { await SendAsync(550, "Cannot remove root directory."); return; }
        if (ResolveReal(v) is not { } resolved) { await SendAsync(550, "Invalid path."); return; }
        if (resolved.IsMountPoint || IsProtected(resolved.RealPath)) { await SendAsync(550, "Cannot remove mount point."); return; }
        if (resolved.ReadOnly) { await SendAsync(550, "Mount point is read-only."); return; }
        var real = resolved.RealPath;
        if (!Directory.Exists(real)) { await SendAsync(550, "Directory not found."); return; }
        try { Directory.Delete(real, recursive: false); await SendAsync(250, "Directory removed."); }
        catch (Exception ex)
        {
            _server.Log(_id, Localizer.Format("ftp.log.commandFailed", "RMD", v, ex.Message));
            await SendAsync(550, "Remove directory failed (not empty or in use).");
        }
    }

    private async Task HandleSizeAsync(string arg)
    {
        var v = ResolveVirtual(arg);
        if (v == null || ResolveReal(v) is not { } resolved || !File.Exists(resolved.RealPath)) { await SendAsync(550, "File not found."); return; }
        try { await SendAsync(213, new FileInfo(resolved.RealPath).Length.ToString()); }
        catch (Exception ex)
        {
            _server.Log(_id, Localizer.Format("ftp.log.commandFailed", "SIZE", v, ex.Message));
            await SendAsync(550, "Could not read file size.");
        }
    }

    private async Task HandleMdtmAsync(string arg)
    {
        var v = ResolveVirtual(arg);
        if (v == null || ResolveReal(v) is not { } resolved) { await SendAsync(550, "Invalid path."); return; }
        var real = resolved.RealPath;
        if (!File.Exists(real) && !Directory.Exists(real)) { await SendAsync(550, "Not found."); return; }
        var t = SafeWriteTime(File.Exists(real) ? new FileInfo(real) : new DirectoryInfo(real));
        await SendAsync(213, t.ToUniversalTime().ToString("yyyyMMddHHmmss"));
    }

    private async Task HandleMfmtAsync(string arg)
    {
        if (!Has(FtpPerm.Upload)) { await SendAsync(550, "Permission denied."); return; }
        var sp = arg.Trim().IndexOf(' ');
        if (sp <= 0) { await SendAsync(501, "Invalid MFMT syntax."); return; }
        var ts = arg.Trim()[..sp];
        var pathArg = arg.Trim()[(sp + 1)..].Trim();
        if (!DateTime.TryParseExact(ts, "yyyyMMddHHmmss", CultureInfo.InvariantCulture,
                DateTimeStyles.AssumeUniversal | DateTimeStyles.AdjustToUniversal, out var utc))
        {
            await SendAsync(501, "Invalid MFMT timestamp.");
            return;
        }
        var v = ResolveVirtual(pathArg);
        if (v == null || ResolveReal(v) is not { } resolved) { await SendAsync(550, "Invalid path."); return; }
        if (resolved.ReadOnly) { await SendAsync(550, "Mount point is read-only."); return; }
        if (!File.Exists(resolved.RealPath)) { await SendAsync(550, "File not found."); return; }
        try
        {
            File.SetLastWriteTimeUtc(resolved.RealPath, utc);
            await SendAsync(213, $"Modify={ts}; {v}");
        }
        catch (Exception ex)
        {
            _server.Log(_id, Localizer.Format("ftp.log.commandFailed", "MFMT", v, ex.Message));
            await SendAsync(550, "Could not update modification time.");
        }
    }

    private async Task HandleRestAsync(string arg)
    {
        if (long.TryParse(arg.Trim(), out var n) && n >= 0) { _restOffset = n; await SendAsync(350, $"Restarting at {n}."); }
        else await SendAsync(501, "Invalid REST offset.");
    }

    private async Task HandleOptsAsync(string arg)
    {
        if (arg.Trim().ToUpperInvariant().StartsWith("UTF8")) await SendAsync(200, "UTF8 enabled.");
        else await SendAsync(200, "OK");
    }

    private async Task SendFeaturesAsync()
    {
        var sb = new StringBuilder();
        sb.Append("211-Features:\r\n");
        sb.Append(" UTF8\r\n");
        sb.Append(" SIZE\r\n");
        sb.Append(" MDTM\r\n");
        sb.Append(" MFMT\r\n");
        sb.Append(" REST STREAM\r\n");
        sb.Append(" MLST type*;size*;modify*;\r\n");
        sb.Append(" MLSD\r\n");
        sb.Append(" PASV\r\n");
        sb.Append(" EPSV\r\n");
        sb.Append(" EPRT\r\n");
        sb.Append(" TVFS\r\n");
        if (_server.Config.TlsEnabled && _server.Certificate != null)
        {
            sb.Append(" AUTH TLS\r\n");
            sb.Append(" PBSZ\r\n");
            sb.Append(" PROT\r\n");
        }
        sb.Append("211 End\r\n");
        await SendRawAsync(sb.ToString());
    }

    // ── virtual filesystem (chroot) ────────────────────────────────────────────
    private bool Has(FtpPerm p) => (_perms & p) == p;

    /// <summary>Normalize an FTP path argument to a canonical virtual path ("/a/b"), rejecting any attempt to
    /// escape above the home root. Returns null when the path is invalid.</summary>
    private string? ResolveVirtual(string arg)
    {
        arg = arg.Trim();
        if (arg.Length == 0) return _cwd;
        arg = arg.Replace('\\', '/');
        var baseParts = arg.StartsWith('/')
            ? new List<string>()
            : _cwd.Split('/', StringSplitOptions.RemoveEmptyEntries).ToList();

        foreach (var seg in arg.Split('/', StringSplitOptions.RemoveEmptyEntries))
        {
            if (seg == ".") continue;
            if (seg == "..") { if (baseParts.Count > 0) baseParts.RemoveAt(baseParts.Count - 1); continue; }
            if (!FtpVirtualFs.IsSafeName(seg)) return null;
            baseParts.Add(seg);
        }
        return "/" + string.Join('/', baseParts);
    }

    private static string ParentOf(string virtualPath)
    {
        var parts = virtualPath.Split('/', StringSplitOptions.RemoveEmptyEntries).ToList();
        if (parts.Count > 0) parts.RemoveAt(parts.Count - 1);
        return "/" + string.Join('/', parts);
    }

    private static string CombineVirtual(string dir, string name)
        => (dir == "/" ? "/" : dir + "/") + name;

    private FtpResolvedPath? ResolveReal(string virtualPath)
        => FtpVirtualFs.Resolve(_home, _mounts, virtualPath);

    private bool IsProtected(string realPath) => FtpVirtualFs.IsProtected(_home, _mounts, realPath);

    // ── control I/O ────────────────────────────────────────────────────────────
    private async Task<string?> ReadCommandLineAsync()
    {
        var bytes = new List<byte>(64);
        while (true)
        {
            if (_rpos >= _rlen)
            {
                _rlen = await _ctrl.ReadAsync(_rbuf.AsMemory(), _ct);
                _rpos = 0;
                if (_rlen == 0) return bytes.Count > 0 ? Encoding.UTF8.GetString(bytes.ToArray()) : null;
            }
            var b = _rbuf[_rpos++];
            if (b == (byte)'\n') break;
            if (b == (byte)'\r') continue;
            bytes.Add(b);
            if (bytes.Count > 8192) break;   // guard against runaway lines
        }
        return Encoding.UTF8.GetString(bytes.ToArray());
    }

    private async Task SendAsync(int code, string text)
    {
        await SendRawAsync($"{code} {text}\r\n");
        _server.Log(_id, $"→ {code} {text}");
    }

    private static async Task ShutdownStreamAsync(Stream s)
    {
        if (s is SslStream ssl)
        {
            try { await ssl.ShutdownAsync().WaitAsync(TimeSpan.FromSeconds(5)); }
            catch { /* peer unresponsive or already closed */ }
        }
    }

    private async Task SendRawAsync(string text)
    {
        var bytes = Encoding.UTF8.GetBytes(text);
        await _ctrl.WriteAsync(bytes, _ct);
        await _ctrl.FlushAsync(_ct);
    }

    // ── small helpers ──────────────────────────────────────────────────────────
    private static (string Cmd, string Arg) Split(string line)
    {
        var sp = line.IndexOf(' ');
        return sp < 0 ? (line.ToUpperInvariant(), "") : (line[..sp].ToUpperInvariant(), line[(sp + 1)..]);
    }

    private static string StripListFlags(string arg)
    {
        arg = arg.Trim();
        while (arg.StartsWith('-'))
        {
            var sp = arg.IndexOf(' ');
            arg = sp < 0 ? "" : arg[(sp + 1)..].Trim();
        }
        return arg;
    }

    private static DateTime SafeWriteTime(FileSystemInfo fi)
    {
        try { return fi.LastWriteTime; } catch { return DateTime.Now; }
    }

    private static string FormatLsDate(DateTime t)
    {
        var now = DateTime.Now;
        var recent = t <= now && (now - t).TotalDays < 180;
        return recent
            ? t.ToString("MMM dd HH:mm", CultureInfo.InvariantCulture)
            : t.ToString("MMM dd  yyyy", CultureInfo.InvariantCulture);
    }
}
