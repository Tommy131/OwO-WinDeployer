using System.Collections.Concurrent;
using System.IO;
using System.Net;
using System.Net.Sockets;
using System.Security.Cryptography.X509Certificates;
using OwOWinDeployer.Core.I18n;

namespace OwOWinDeployer.App.Services.Ftp;

/// <summary>Live state of one connected control session, surfaced to the monitor UI.</summary>
public sealed class FtpConnectionInfo
{
    public int Id { get; init; }
    public string Remote { get; init; } = "";
    public DateTime ConnectedAt { get; init; } = DateTime.Now;
    private volatile string? _user;
    public string User { get => _user ?? Localizer.T("ftp.server.notLoggedIn"); set => _user = value; }

    // Kept as a question rather than as text, so the monitor follows a change of language.
    private volatile Func<string> _activity = () => Localizer.T("ftp.server.activity.connected");
    public string Activity => _activity();
    internal void Doing(string command) => _activity = () => command;
    internal void Doing(string key, string argument) => _activity = () => Localizer.Format(key, argument);
    public long BytesUp;     // received from client (uploads)
    public long BytesDown;   // sent to client (downloads)
}

/// <summary>A single line for the live server log.</summary>
public readonly record struct FtpLogEntry(DateTime Time, int ConnId, string Text);

/// <summary>A zero-dependency FTP / FTPS control server. Binds the control port (and, in implicit mode, the
/// implicit-TLS port), accepts connections, enforces the configured concurrency caps, and hands each socket
/// to an <see cref="FtpSession"/>. Per-connection state and a rolling log are exposed for the monitor page.</summary>
public sealed class FtpServer : IDisposable
{
    private readonly bool _useEphemeralPassivePorts;

    public FtpServer() { }

    internal FtpServer(bool useEphemeralPassivePorts) => _useEphemeralPassivePorts = useEphemeralPassivePorts;

    private TcpListener? _control;
    private TcpListener? _implicit;
    private CancellationTokenSource? _cts;
    private sealed class AuthFailState
    {
        public int Count;
        public DateTime LastUtc;
        public DateTime BlockedUntilUtc;
    }

    private const int MaxAuthFailures = 5;
    private static readonly TimeSpan AuthBlockDuration = TimeSpan.FromSeconds(60);
    private static readonly TimeSpan AuthFailureMemory = TimeSpan.FromMinutes(10);
    private const int MaxAuthSources = 4096;

    private readonly ConcurrentDictionary<int, FtpConnectionInfo> _sessions = new();
    private readonly Dictionary<string, AuthFailState> _authFailures = new(StringComparer.OrdinalIgnoreCase);   // also the lock
    private int _idSeq;
    private int _passiveCursor;
    private readonly object _passiveLock = new();

    public FtpServerConfig Config { get; private set; } = new();
    public X509Certificate2? Certificate { get; private set; }
    public bool Running { get; private set; }
    public DateTime? StartedAt { get; private set; }

    /// <summary>Raised (on a background thread) for every protocol/diagnostic line — marshal to the UI.</summary>
    public event Action<FtpLogEntry>? Logged;
    /// <summary>Raised (on a background thread) when a session is added or removed.</summary>
    public event Action? ConnectionsChanged;

    public IReadOnlyList<FtpConnectionInfo> Connections => _sessions.Values.OrderBy(c => c.Id).ToList();
    public int ConnectionCount => _sessions.Count;
    internal int BoundControlPort => ((IPEndPoint)_control!.LocalEndpoint).Port;

    /// <summary>Bind the listeners and begin accepting. Throws on bind failure (port in use / invalid cert).</summary>
    public void Start(FtpServerConfig cfg)
    {
        if (Running) return;
        Config = cfg;

        if (cfg.TlsEnabled)
        {
            try { Certificate = FtpCertificate.Resolve(cfg); }
            catch (Exception ex) { throw new InvalidOperationException(Localizer.Format("ftp.server.error.certificate", ex.Message), ex); }
        }

        var bindIp = ParseBindAddress(cfg.ListenAddress);
        _cts = new CancellationTokenSource();
        var token = _cts.Token;

        // Control port (plain or explicit-TLS). In implicit mode this same port is unused by clients but we
        // still bind it for explicit AUTH TLS compatibility unless implicit-only is desired; bind both.
        _control = new TcpListener(bindIp, cfg.Port);
        try { _control.Start(); }
        catch (Exception ex)
        {
            _control = null;
            throw new InvalidOperationException(Localizer.Format("ftp.server.error.controlPort", cfg.Port, ex.Message), ex);
        }
        _ = AcceptLoopAsync(_control, implicitTls: false, token);

        if (cfg.ImplicitTls)
        {
            _implicit = new TcpListener(bindIp, cfg.ImplicitPort);
            try { _implicit.Start(); }
            catch (Exception ex)
            {
                StopListeners();
                throw new InvalidOperationException(Localizer.Format("ftp.server.error.implicitPort", cfg.ImplicitPort, ex.Message), ex);
            }
            _ = AcceptLoopAsync(_implicit, implicitTls: true, token);
        }

        Running = true;
        StartedAt = DateTime.Now;
        var security = !cfg.TlsEnabled ? Localizer.T("ftp.server.endpointPlain")
            : cfg.ImplicitTls ? Localizer.Format("ftp.server.endpointImplicit", cfg.ImplicitPort) : Localizer.T("ftp.server.endpointExplicit");
        Log(0, Localizer.Format("ftp.log.started", cfg.Port, security, cfg.PassiveMin, cfg.PassiveMax));
    }

    public void Stop()
    {
        if (!Running) return;
        Running = false;
        try { _cts?.Cancel(); } catch { }
        StopListeners();
        foreach (var c in _sessions.Values) c.Doing("ftp.server.activity.stopped", "");
        _sessions.Clear();
        ConnectionsChanged?.Invoke();
        Certificate?.Dispose();
        Certificate = null;
        StartedAt = null;
        Log(0, Localizer.T("ftp.log.stopped"));
    }

    private void StopListeners()
    {
        try { _control?.Stop(); } catch { }
        try { _implicit?.Stop(); } catch { }
        _control = null;
        _implicit = null;
    }

    private async Task AcceptLoopAsync(TcpListener listener, bool implicitTls, CancellationToken token)
    {
        while (!token.IsCancellationRequested)
        {
            TcpClient client;
            try { client = await listener.AcceptTcpClientAsync(token); }
            catch (OperationCanceledException) { break; }
            catch (ObjectDisposedException) { break; }
            catch (SocketException) { break; }

            _ = HandleAcceptedAsync(client, implicitTls, token);
        }
    }

    private async Task HandleAcceptedAsync(TcpClient client, bool implicitTls, CancellationToken token)
    {
        var remote = (client.Client.RemoteEndPoint as IPEndPoint);
        var remoteText = remote?.ToString() ?? "?";
        var remoteIp = remote?.Address.ToString() ?? "";

        if (IsIpBlocked(remoteIp))
        {
            await RejectAsync(client, "421 Too many failed login attempts. Try again later.\r\n");
            Log(0, Localizer.Format("ftp.log.refusedBlocked", remoteText));
            return;
        }

        // Total-connection cap: refuse politely and close.
        if (Config.MaxConnections > 0 && _sessions.Count >= Config.MaxConnections)
        {
            await RejectAsync(client, "421 Too many connections. Try again later.\r\n");
            Log(0, Localizer.Format("ftp.log.refusedTotal", remoteText, Config.MaxConnections));
            return;
        }
        // Per-IP cap.
        if (Config.MaxConnectionsPerIp > 0 && remote != null &&
            _sessions.Values.Count(s => s.Remote.StartsWith(remote.Address.ToString() + ":", StringComparison.Ordinal)) >= Config.MaxConnectionsPerIp)
        {
            await RejectAsync(client, "421 Too many connections from this IP.\r\n");
            Log(0, Localizer.Format("ftp.log.refusedPerIp", remoteText, Config.MaxConnectionsPerIp));
            return;
        }

        var id = Interlocked.Increment(ref _idSeq);
        var info = new FtpConnectionInfo { Id = id, Remote = remoteText };
        _sessions[id] = info;
        ConnectionsChanged?.Invoke();
        Log(id, Localizer.Format(implicitTls ? "ftp.log.connectedImplicit" : "ftp.log.connected", remoteText));

        var session = new FtpSession(this, id, client, info, implicitTls);
        try { await session.RunAsync(token); }
        catch (Exception ex) { Log(id, Localizer.Format("ftp.log.sessionError", ex.Message)); }
        finally
        {
            _sessions.TryRemove(id, out _);
            ConnectionsChanged?.Invoke();
            Log(id, Localizer.T("ftp.log.closed"));
            try { client.Dispose(); } catch { }
        }
    }

    private static async Task RejectAsync(TcpClient client, string line)
    {
        try
        {
            using (client)
            {
                var bytes = System.Text.Encoding.ASCII.GetBytes(line);
                await client.GetStream().WriteAsync(bytes);
            }
        }
        catch { /* ignore */ }
    }

    // ── helpers used by sessions ─────────────────────────────────────────────
    internal int CountForUser(string user) =>
        _sessions.Values.Count(s => string.Equals(s.User, user, StringComparison.OrdinalIgnoreCase));

    /// <summary>Replaced by tests; failures are forgotten after a while.</summary>
    internal Func<DateTime> UtcNow { get; set; } = () => DateTime.UtcNow;
    internal int TrackedAuthSources { get { lock (_authFailures) return _authFailures.Count; } }

    private static bool Expired(AuthFailState state, DateTime now)
        => state.BlockedUntilUtc != DateTime.MinValue ? state.BlockedUntilUtc <= now : now - state.LastUtc >= AuthFailureMemory;

    internal bool IsIpBlocked(string ip)
    {
        lock (_authFailures)
            return _authFailures.TryGetValue(ip, out var state) && state.BlockedUntilUtc > UtcNow();
    }

    internal (int Failures, bool Blocked) RecordAuthFailure(string ip)
    {
        if (string.IsNullOrEmpty(ip)) return (1, false);
        lock (_authFailures)
        {
            var now = UtcNow();
            if (!_authFailures.TryGetValue(ip, out var state) || Expired(state, now))
            {
                if (_authFailures.Count >= MaxAuthSources) MakeRoom(now);
                _authFailures[ip] = state = new AuthFailState();
            }
            state.LastUtc = now;
            var blocked = ++state.Count >= MaxAuthFailures;
            if (blocked) state.BlockedUntilUtc = now + AuthBlockDuration;
            return (state.Count, blocked);
        }
    }

    // Drops what has expired, then the oldest quarter, so that a flood of addresses does not sort on every attempt.
    private void MakeRoom(DateTime now)
    {
        foreach (var ip in _authFailures.Where(x => Expired(x.Value, now)).Select(x => x.Key).ToList()) _authFailures.Remove(ip);
        if (_authFailures.Count < MaxAuthSources) return;
        foreach (var ip in _authFailures.OrderBy(x => x.Value.LastUtc).Take(MaxAuthSources / 4).Select(x => x.Key).ToList()) _authFailures.Remove(ip);
    }

    internal void ClearAuthFailures(string ip)
    {
        lock (_authFailures) _authFailures.Remove(ip);
    }

    internal void Log(int connId, string text)
        => Logged?.Invoke(new FtpLogEntry(DateTime.Now, connId, text));

    /// <summary>Bind a passive-data listener on the next free port in the configured range.</summary>
    internal TcpListener CreatePassiveListener(IPAddress bindIp, out int port)
    {
        if (_useEphemeralPassivePorts)
        {
            var listener = new TcpListener(bindIp, 0);
            listener.Start();
            port = ((IPEndPoint)listener.LocalEndpoint).Port;
            return listener;
        }

        lock (_passiveLock)
        {
            var min = Math.Max(1, Config.PassiveMin);
            var max = Math.Max(min, Config.PassiveMax);
            var span = max - min + 1;
            for (var i = 0; i < span; i++)
            {
                var p = min + ((_passiveCursor++ % span + span) % span);
                try
                {
                    var l = new TcpListener(bindIp, p);
                    l.Start();
                    port = p;
                    return l;
                }
                catch (SocketException) { /* in use — try next */ }
            }
        }
        throw new IOException(Localizer.Format("ftp.server.error.noPassivePort", Config.PassiveMin, Config.PassiveMax));
    }

    private static IPAddress ParseBindAddress(string addr)
    {
        if (string.IsNullOrWhiteSpace(addr) || addr is "0.0.0.0" or "*") return IPAddress.Any;
        return IPAddress.TryParse(addr, out var ip) ? ip : IPAddress.Any;
    }

    public void Dispose() => Stop();
}
