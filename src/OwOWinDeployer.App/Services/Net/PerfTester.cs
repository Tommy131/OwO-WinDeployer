using System.Diagnostics;
using System.Net;
using System.Net.Sockets;
using OwOWinDeployer.Core.I18n;

namespace OwOWinDeployer.App.Services.Net;

/// <summary>Activity since the previous snapshot, taken once per second. <paramref name="IsRemainder"/> marks the last
/// one of a run, which covers less than a second: it counts towards the totals but is no rate.</summary>
public readonly record struct PerfSnapshot(long SendPkt, long ReceivePkt, long SendBytes, long ReceiveBytes, bool IsRemainder);

/// <summary>Settings of one run. A client stops by itself after <paramref name="Seconds"/> or once it has sent
/// <paramref name="LimitBytes"/>, so a forgotten test cannot keep loading someone's network.</summary>
public sealed record PerfConfig(string Host, int Port, bool Udp, bool Server,
    int Connections = 0, int IntervalMs = 0, int SizeBytes = 0, int Seconds = 0, long LimitBytes = 0);

/// <summary>TCP/UDP load generator (client) and traffic counter (server) behind the 性能测试 tab. Everything runs
/// on background tasks; events are raised from them. One instance is one run at a time.</summary>
public sealed class PerfTester
{
    public event Action<string>? Message;
    public event Action<PerfSnapshot>? Tick;
    /// <summary>The run ended by itself: a limit was reached (null) or it failed (the reason).</summary>
    public event Action<string?>? Ended;

    private static readonly TimeSpan ConnectTimeout = TimeSpan.FromSeconds(5);

    private long _sendPkt, _recvPkt, _sendBytes, _recvBytes, _totalSent;
    private CancellationTokenSource? _run;

    public bool IsRunning => _run != null;

    public void Start(PerfConfig cfg)
    {
        if (_run != null) return;
        _sendPkt = _recvPkt = _sendBytes = _recvBytes = _totalSent = 0;
        var run = _run = new CancellationTokenSource();
        _ = Task.Run(() => RunAsync(cfg, run));
    }

    /// <summary>Stop without raising <see cref="Ended"/>.</summary>
    public void Stop() => Interlocked.Exchange(ref _run, null)?.Cancel();

    private async Task RunAsync(PerfConfig cfg, CancellationTokenSource run)
    {
        var ct = run.Token;
        string? error = null;
        var ticks = TickAsync(ct);
        try
        {
            if (cfg.Server) await (cfg.Udp ? UdpServerAsync(cfg, ct) : TcpServerAsync(cfg, ct));
            else await ClientAsync(cfg, ct);
        }
        catch (OperationCanceledException) { }
        catch (Exception e) { error = e.Message; }

        // Only the run that is still current reports its end; after Stop() the caller already knows.
        if (Interlocked.CompareExchange(ref _run, null, run) != run) return;
        run.Cancel();
        await ticks;
        Snapshot(isRemainder: true);
        Ended?.Invoke(error);
    }

    private async Task TickAsync(CancellationToken ct)
    {
        using var timer = new PeriodicTimer(TimeSpan.FromSeconds(1));
        try { while (await timer.WaitForNextTickAsync(ct)) Snapshot(); }
        catch (OperationCanceledException) { }
    }

    private void Snapshot(bool isRemainder = false) => Tick?.Invoke(new(
        Interlocked.Exchange(ref _sendPkt, 0), Interlocked.Exchange(ref _recvPkt, 0),
        Interlocked.Exchange(ref _sendBytes, 0), Interlocked.Exchange(ref _recvBytes, 0), isRemainder));

    // ── server ───────────────────────────────────────────────────────────────
    private async Task TcpServerAsync(PerfConfig cfg, CancellationToken ct)
    {
        using var listener = await BindAsync(cfg, SocketType.Stream, ProtocolType.Tcp, ct);
        listener.Listen(128);
        Message?.Invoke(Localizer.Format("nettools.perf.listening", listener.LocalEndPoint));
        while (true)
        {
            var client = await listener.AcceptAsync(ct);
            _ = ServeAsync(client);
        }

        async Task ServeAsync(Socket client)
        {
            using (client)
            {
                var from = client.RemoteEndPoint;
                Message?.Invoke(Localizer.Format("nettools.perf.connected", from));
                await ReceiveAsync(client, ct);
                if (!ct.IsCancellationRequested) Message?.Invoke(Localizer.Format("nettools.perf.disconnected", from));
            }
        }
    }

    private async Task UdpServerAsync(PerfConfig cfg, CancellationToken ct)
    {
        using var socket = await BindAsync(cfg, SocketType.Dgram, ProtocolType.Udp, ct);
        Message?.Invoke(Localizer.Format("nettools.perf.listening", socket.LocalEndPoint));
        var buffer = new byte[64 * 1024];
        var any = new IPEndPoint(socket.AddressFamily == AddressFamily.InterNetworkV6 ? IPAddress.IPv6Any : IPAddress.Any, 0);
        while (true)
        {
            // Windows reports an earlier reply that could not be delivered as an error on the next receive.
            try { CountReceived((await socket.ReceiveFromAsync(buffer, SocketFlags.None, any, ct)).ReceivedBytes); }
            catch (SocketException e) when (e.SocketErrorCode == SocketError.ConnectionReset) { }
        }
    }

    private static async Task<Socket> BindAsync(PerfConfig cfg, SocketType type, ProtocolType protocol, CancellationToken ct)
    {
        var address = await PortScanner.ResolveAsync(cfg.Host, ct);
        var socket = new Socket(address.AddressFamily, type, protocol);
        try { socket.Bind(new IPEndPoint(address, cfg.Port)); return socket; }
        catch { socket.Dispose(); throw; }
    }

    // ── client ───────────────────────────────────────────────────────────────
    private async Task ClientAsync(PerfConfig cfg, CancellationToken ct)
    {
        var target = new IPEndPoint(await PortScanner.ResolveAsync(cfg.Host, ct), cfg.Port);
        var sockets = new List<Socket>();
        try
        {
            var clock = Stopwatch.StartNew();
            string? lastError = null;
            for (var i = 0; i < cfg.Connections; i++)
            {
                var socket = new Socket(target.AddressFamily, cfg.Udp ? SocketType.Dgram : SocketType.Stream, cfg.Udp ? ProtocolType.Udp : ProtocolType.Tcp);
                try
                {
                    using var limit = CancellationTokenSource.CreateLinkedTokenSource(ct);
                    limit.CancelAfter(ConnectTimeout);
                    await socket.ConnectAsync(target, limit.Token);
                    sockets.Add(socket);
                }
                catch (Exception e) when (!ct.IsCancellationRequested)
                {
                    socket.Dispose();
                    lastError = e is OperationCanceledException ? Localizer.T("nettools.perf.connectTimeout") : e.Message;
                    if (sockets.Count == 0) break;   // the target is not there; do not wait for the rest one by one
                }
            }
            if (sockets.Count == 0) throw new InvalidOperationException(lastError);
            Message?.Invoke(cfg.Udp
                ? Localizer.Format("nettools.perf.sendingUdp", target, sockets.Count)
                : Localizer.Format("nettools.perf.sendingTcp", target, sockets.Count, cfg.Connections, (clock.Elapsed.TotalMilliseconds / cfg.Connections).ToString("0.0")));

            using var end = CancellationTokenSource.CreateLinkedTokenSource(ct);
            end.CancelAfter(TimeSpan.FromSeconds(cfg.Seconds));
            var payload = new byte[cfg.SizeBytes];
            foreach (var socket in sockets) _ = ReceiveAsync(socket, end.Token);
            await Task.WhenAll(sockets.Select(s => SendAsync(s, payload, cfg, end)));
            if (!end.IsCancellationRequested) throw new InvalidOperationException(Localizer.T("nettools.perf.allClosed"));
        }
        finally { foreach (var socket in sockets) socket.Dispose(); }
    }

    private async Task SendAsync(Socket socket, byte[] payload, PerfConfig cfg, CancellationTokenSource end)
    {
        try
        {
            while (!end.IsCancellationRequested)
            {
                if (Interlocked.Add(ref _totalSent, payload.Length) > cfg.LimitBytes) { end.Cancel(); return; }
                try
                {
                    var sent = 0;
                    while (sent < payload.Length) sent += await socket.SendAsync(payload.AsMemory(sent), SocketFlags.None, end.Token);
                    Interlocked.Increment(ref _sendPkt);
                    Interlocked.Add(ref _sendBytes, sent);
                }
                // UDP: nobody is listening on the target port. The next packet may still arrive.
                catch (SocketException e) when (cfg.Udp && e.SocketErrorCode == SocketError.ConnectionReset) { }
                await Task.Delay(cfg.IntervalMs, end.Token);
            }
        }
        catch (OperationCanceledException) { }
        catch (Exception e) when (!end.IsCancellationRequested) { Message?.Invoke(e.Message); }
        catch { /* closed while stopping */ }
    }

    private async Task ReceiveAsync(Socket socket, CancellationToken ct)
    {
        var buffer = new byte[64 * 1024];
        try
        {
            while (true)
            {
                var n = await socket.ReceiveAsync(buffer, SocketFlags.None, ct);
                if (n == 0) return;
                CountReceived(n);
            }
        }
        catch { /* the peer closed the connection or the run was stopped */ }
    }

    private void CountReceived(int bytes)
    {
        Interlocked.Increment(ref _recvPkt);
        Interlocked.Add(ref _recvBytes, bytes);
    }
}
