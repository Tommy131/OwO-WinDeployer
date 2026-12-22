using System.Net;
using System.Net.Sockets;

namespace OwOWinDeployer.App.Services.Net;

/// <summary>One-second snapshot of the perf test's activity (deltas for the last window, then reset).</summary>
public readonly record struct PerfSnapshot(long SendPkt, long ReceivePkt, long SendBytes, long ReceiveBytes);

/// <summary>Config handed to <see cref="PerfTester"/> at start.</summary>
public sealed record PerfConfig(string Host, int Port, bool Udp, bool Server, int Connections, int IntervalMs, int SizeBytes);

/// <summary>The TCP/UDP throughput generator/monitor behind the 性能测试 tab. Runs entirely on background tasks
/// (the UI thread never blocks); raises raw log lines, a once-per-second metrics snapshot, and fatal errors.
/// Client mode opens N sockets and blasts a fixed zero-filled payload every interval; server mode listens and
/// counts inbound traffic. Ported from the Flutter <c>perf_test_provider.dart</c> isolate.</summary>
public sealed class PerfTester
{
    public event Action<string>? Message;          // raw, pre-formatted log line (no timestamp)
    public event Action<PerfSnapshot>? Tick;        // per-second metrics delta
    public event Action<string>? Fatal;             // fatal error message → caller stops

    private long _sendPkt, _recvPkt, _sendBytes, _recvBytes;
    private CancellationTokenSource? _cts;
    private readonly List<Socket> _sockets = new();
    private Socket? _listener;                       // TCP server accept socket / UDP server socket
    private readonly object _lock = new();
    private volatile bool _running;

    public bool IsRunning => _running;

    public void Start(PerfConfig cfg)
    {
        if (_running) return;
        _running = true;
        _sendPkt = _recvPkt = _sendBytes = _recvBytes = 0;
        _cts = new CancellationTokenSource();
        var ct = _cts.Token;
        _ = Task.Run(() => RunAsync(cfg, ct), ct);
        _ = Task.Run(() => TickLoopAsync(ct), ct);
    }

    public void Stop()
    {
        if (!_running) return;
        _running = false;
        try { _cts?.Cancel(); } catch { /* ignore */ }
        lock (_lock)
        {
            foreach (var s in _sockets) { try { s.Close(); } catch { } }
            _sockets.Clear();
            try { _listener?.Close(); } catch { }
            _listener = null;
        }
    }

    private async Task TickLoopAsync(CancellationToken ct)
    {
        try
        {
            while (!ct.IsCancellationRequested)
            {
                await Task.Delay(1000, ct);
                var snap = new PerfSnapshot(
                    Interlocked.Exchange(ref _sendPkt, 0),
                    Interlocked.Exchange(ref _recvPkt, 0),
                    Interlocked.Exchange(ref _sendBytes, 0),
                    Interlocked.Exchange(ref _recvBytes, 0));
                Tick?.Invoke(snap);
            }
        }
        catch (OperationCanceledException) { /* stopped */ }
    }

    private async Task RunAsync(PerfConfig cfg, CancellationToken ct)
    {
        try
        {
            if (cfg.Server) await RunServerAsync(cfg, ct);
            else await RunClientAsync(cfg, ct);
        }
        catch (OperationCanceledException) { /* stopped */ }
        catch (Exception ex) { Fatal?.Invoke(ex.Message); }
    }

    // ── Server ───────────────────────────────────────────────────────────────
    private async Task RunServerAsync(PerfConfig cfg, CancellationToken ct)
    {
        var bind = ResolveBind(cfg.Host);
        Message?.Invoke($"Server started. Listening on {bind}:{cfg.Port}\n");
        if (cfg.Udp) await ServerUdpAsync(bind, cfg.Port, ct);
        else await ServerTcpAsync(bind, cfg.Port, ct);
    }

    private async Task ServerTcpAsync(IPAddress bind, int port, CancellationToken ct)
    {
        var listener = new Socket(AddressFamily.InterNetwork, SocketType.Stream, ProtocolType.Tcp);
        listener.Bind(new IPEndPoint(bind, port));
        listener.Listen(128);
        lock (_lock) _listener = listener;
        while (!ct.IsCancellationRequested)
        {
            Socket client;
            try { client = await listener.AcceptAsync(ct); }
            catch (OperationCanceledException) { break; }
            catch (Exception e) { Message?.Invoke($"Socket Error: {e.Message}\n"); break; }
            lock (_lock) _sockets.Add(client);
            var ep = client.RemoteEndPoint as IPEndPoint;
            Message?.Invoke($"Client connected: {ep?.Address}:{ep?.Port}\n");
            _ = ReceiveTcpAsync(client, ep, ct);
        }
    }

    private async Task ReceiveTcpAsync(Socket client, IPEndPoint? ep, CancellationToken ct)
    {
        var buf = new byte[64 * 1024];
        try
        {
            while (!ct.IsCancellationRequested)
            {
                int n = await client.ReceiveAsync(buf, SocketFlags.None, ct);
                if (n <= 0) break;
                Interlocked.Increment(ref _recvPkt);
                Interlocked.Add(ref _recvBytes, n);
            }
        }
        catch (OperationCanceledException) { }
        catch (Exception e) { Message?.Invoke($"Socket Error: {e.Message}\n"); }
        finally
        {
            lock (_lock) _sockets.Remove(client);
            try { client.Close(); } catch { }
            Message?.Invoke($"Client disconnected: {ep?.Address}:{ep?.Port}\n");
        }
    }

    private async Task ServerUdpAsync(IPAddress bind, int port, CancellationToken ct)
    {
        var sock = new Socket(AddressFamily.InterNetwork, SocketType.Dgram, ProtocolType.Udp);
        sock.Bind(new IPEndPoint(bind, port));
        lock (_lock) _listener = sock;
        var buf = new byte[64 * 1024];
        var any = new IPEndPoint(IPAddress.Any, 0);
        while (!ct.IsCancellationRequested)
        {
            try
            {
                var r = await sock.ReceiveFromAsync(buf, SocketFlags.None, any, ct);
                Interlocked.Increment(ref _recvPkt);
                Interlocked.Add(ref _recvBytes, r.ReceivedBytes);
            }
            catch (OperationCanceledException) { break; }
            catch (Exception e) { Message?.Invoke($"Socket Error: {e.Message}\n"); break; }
        }
    }

    // ── Client ───────────────────────────────────────────────────────────────
    private async Task RunClientAsync(PerfConfig cfg, CancellationToken ct)
    {
        Message?.Invoke($"Resolving host {cfg.Host}...\n");
        var addrs = await Dns.GetHostAddressesAsync(cfg.Host, ct);
        var ip = Array.Find(addrs, a => a.AddressFamily == AddressFamily.InterNetwork) ?? (addrs.Length > 0 ? addrs[0] : null);
        if (ip == null) throw new Exception("Host resolve failed");
        var target = new IPEndPoint(ip, cfg.Port);
        Message?.Invoke($"Client started. Targeting {ip}:{cfg.Port} with {cfg.Connections} connections\n");

        var payload = new byte[cfg.SizeBytes];   // zero-filled once, reused every send
        if (cfg.Udp) await ClientUdpAsync(cfg, target, payload, ct);
        else await ClientTcpAsync(cfg, target, payload, ct);
    }

    private async Task ClientTcpAsync(PerfConfig cfg, IPEndPoint target, byte[] payload, CancellationToken ct)
    {
        for (int i = 0; i < cfg.Connections && !ct.IsCancellationRequested; i++)
        {
            var sock = new Socket(AddressFamily.InterNetwork, SocketType.Stream, ProtocolType.Tcp);
            try
            {
                using var cts = CancellationTokenSource.CreateLinkedTokenSource(ct);
                cts.CancelAfter(TimeSpan.FromSeconds(5));
                await sock.ConnectAsync(target, cts.Token);
                lock (_lock) _sockets.Add(sock);
                _ = ReceiveTcpAsync(sock, target, ct);
            }
            catch (Exception e) { Message?.Invoke($"Socket Error: {e.Message}\n"); sock.Dispose(); }
        }
        Message?.Invoke($"Data transmission started ({cfg.IntervalMs} ms interval).\n");
        await SendLoopAsync(cfg.IntervalMs, ct, () =>
        {
            Socket[] snapshot;
            lock (_lock) snapshot = _sockets.ToArray();
            foreach (var s in snapshot)
            {
                try { s.Send(payload); Interlocked.Increment(ref _sendPkt); Interlocked.Add(ref _sendBytes, payload.Length); }
                catch { /* backpressure / closed — swallow */ }
            }
        });
    }

    private async Task ClientUdpAsync(PerfConfig cfg, IPEndPoint target, byte[] payload, CancellationToken ct)
    {
        for (int i = 0; i < cfg.Connections && !ct.IsCancellationRequested; i++)
        {
            var sock = new Socket(AddressFamily.InterNetwork, SocketType.Dgram, ProtocolType.Udp);
            sock.Bind(new IPEndPoint(IPAddress.Any, 0));
            lock (_lock) _sockets.Add(sock);
            _ = ReceiveUdpAsync(sock, ct);
        }
        Message?.Invoke($"Data transmission started ({cfg.IntervalMs} ms interval).\n");
        await SendLoopAsync(cfg.IntervalMs, ct, () =>
        {
            Socket[] snapshot;
            lock (_lock) snapshot = _sockets.ToArray();
            foreach (var s in snapshot)
            {
                try { int n = s.SendTo(payload, target); if (n > 0) { Interlocked.Increment(ref _sendPkt); Interlocked.Add(ref _sendBytes, n); } }
                catch { /* swallow */ }
            }
        });
    }

    private async Task ReceiveUdpAsync(Socket sock, CancellationToken ct)
    {
        var buf = new byte[64 * 1024];
        var any = new IPEndPoint(IPAddress.Any, 0);
        try
        {
            while (!ct.IsCancellationRequested)
            {
                var r = await sock.ReceiveFromAsync(buf, SocketFlags.None, any, ct);
                Interlocked.Increment(ref _recvPkt);
                Interlocked.Add(ref _recvBytes, r.ReceivedBytes);
            }
        }
        catch (OperationCanceledException) { }
        catch { /* socket closed */ }
    }

    private static async Task SendLoopAsync(int intervalMs, CancellationToken ct, Action sendOnce)
    {
        while (!ct.IsCancellationRequested)
        {
            sendOnce();
            await Task.Delay(Math.Max(1, intervalMs), ct);
        }
    }

    private static IPAddress ResolveBind(string host)
    {
        var h = (host ?? "").Trim();
        if (h.Length == 0 || h == "0.0.0.0" || h.Equals("any", StringComparison.OrdinalIgnoreCase))
            return IPAddress.Any;
        if (IPAddress.TryParse(h, out var ip)) return ip;
        try
        {
            var addrs = Dns.GetHostAddresses(h);
            return Array.Find(addrs, a => a.AddressFamily == AddressFamily.InterNetwork) ?? (addrs.Length > 0 ? addrs[0] : IPAddress.Any);
        }
        catch { return IPAddress.Any; }
    }
}
