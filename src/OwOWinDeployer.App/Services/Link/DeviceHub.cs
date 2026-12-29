using System.IO;
using System.Net;
using System.Net.Sockets;

namespace OwOWinDeployer.App.Services.Link;

public sealed record LinkDevice(string Fingerprint, string Name, bool Online,
    IReadOnlyList<string> Allowed, IReadOnlyList<string> RemoteAllowed, IReadOnlyList<string> Active)
{
    internal Guid PairingInstance { get; init; }
    internal bool TypingConsent { get; init; }
    internal bool TypingPaused { get; init; }
    internal Guid ClipboardGrant { get; init; }
    internal CancellationToken InputPermission { get; init; }
    internal CancellationToken ProfilePermission { get; init; }
}

/// <summary>Device trust and transport. Events run on worker threads and are ordered within each peer feature.</summary>
public sealed partial class DeviceHub : IDisposable
{
    private sealed class Run(TcpListener listener)
    {
        private readonly CancellationTokenSource _stop = new();
        public CancellationToken Token => _stop.Token;
        public TcpListener Listener { get; } = listener;
        public List<(TcpClient Client, IPAddress Address)> Incoming { get; } = [];
        public Dictionary<string, Retry> Retries { get; } = new(StringComparer.Ordinal);

        public void Stop()
        {
            _stop.Cancel();
            Listener.Stop();
        }
    }

    private sealed class Retry
    {
        public bool Dialing, RetryNow;
        public int Failures;
        public long Last;
    }

    private readonly object _gate = new();
    private readonly LinkIdentity _identity;
    private readonly string _name, _stateFile;
    private readonly ILinkDiscovery _discovery;
    private readonly TimeProvider _clock;
    private readonly DeviceConnection _connection;
    private readonly Dictionary<string, LinkTrust> _trust;
    private readonly Dictionary<string, LinkSession> _sessions = new(StringComparer.Ordinal);
    private readonly Dictionary<LinkPeer, long> _seen = new();
    private readonly Dictionary<string, LinkPeer> _lastWorking = new(StringComparer.Ordinal);
    private Run? _run;
    private bool _disposed;

    public DeviceHub(string stateDir, string? name = null, ILinkDiscovery? discovery = null)
        : this(stateDir, name, discovery, TimeProvider.System) { }

    internal DeviceHub(string stateDir, string? name, ILinkDiscovery? discovery, TimeProvider clock)
    {
        stateDir = Path.GetFullPath(stateDir);
        _identity = LinkIdentity.Open(stateDir);
        _stateFile = Path.Combine(stateDir, "devices.json");
        _trust = LinkState.Load(_stateFile, Fingerprint);
        _name = LinkState.CleanName(name ?? Environment.MachineName);
        _discovery = discovery ?? new LanLinkDiscovery();
        _clock = clock;
        _connection = new(clock);
    }

    public event Action? Changed;
    public event Action<LinkDevice, string, byte[]>? Received;
    public event Action<LinkDevice, string>? Opened;
    public event Action<LinkDevice, string>? Closed;

    public string Fingerprint => _identity.Fingerprint;
    public int Port { get { lock (_gate) return (_run?.Listener.LocalEndpoint as IPEndPoint)?.Port ?? 0; } }
    public IReadOnlyList<LinkPeer> Discovered
    {
        get { lock (_gate) return _seen.OrderByDescending(p => p.Value).Select(p => p.Key).DistinctBy(p => p.Fingerprint).ToArray(); }
    }
    public IReadOnlyList<LinkDevice> Devices { get { lock (_gate) return _trust.Values.Select(Snapshot).ToArray(); } }
    internal DeviceConnectionStatus Connection { get { lock (_gate) return _connection.Status; } }
    internal DeviceConnectionNotice? TakeNotice(bool enabled, bool mayDisturb)
    {
        lock (_gate) return _connection.TakeNotice(enabled, mayDisturb);
    }

    private LinkDevice Snapshot(LinkTrust peer)
    {
        var link = _sessions.GetValueOrDefault(peer.Fingerprint);
        return new(peer.Fingerprint, peer.Name, link != null, LinkFeatures.List(peer.Allowed),
            LinkFeatures.List(link?.RemoteAllowed ?? 0), LinkFeatures.List(link?.Open ?? 0))
        {
            ClipboardGrant = peer.ClipboardGrant,
            PairingInstance = peer.PairingInstance,
            TypingConsent = peer.TypingConsent,
            TypingPaused = peer.TypingPaused,
            InputPermission = link?.PermissionIfOpen(InputIndex) ?? default,
            ProfilePermission = link?.PermissionIfOpen(ProfileIndex) ?? default,
        };
    }

    public void Start(int port = LinkEdition.TcpPort, IPAddress? bindAddress = null)
    {
        lock (_gate)
        {
            ObjectDisposedException.ThrowIf(_disposed, this);
            if (_run != null) return;
            var listener = new TcpListener(bindAddress ?? IPAddress.Any, port);
            listener.Start();
            var run = _run = new(listener);
            var self = new LinkPeer(Fingerprint, _name, bindAddress ?? IPAddress.Any, ((IPEndPoint)listener.LocalEndpoint).Port);
            _ = Task.Run(() => AcceptAsync(run));
            _ = Task.Run(() => DiscoverAsync(run, self));
            _ = Task.Run(() => ReconnectAsync(run));
            NotifyChanged();
        }
    }

    public void Stop()
    {
        lock (_gate)
        {
            var run = _run;
            if (run == null) return;
            _run = null;
            ClosePairingCore(PairingStatus.ClosedByUser);
            _seen.Clear();
            run.Stop();
            foreach (var incoming in run.Incoming) incoming.Client.Dispose();
            run.Incoming.Clear();
            foreach (var session in _sessions.Values.ToArray())
            {
                Detach(session, retry: false);
                session.Close();
            }
            NotifyChanged();
        }
    }

    private async Task AcceptAsync(Run run)
    {
        while (!run.Token.IsCancellationRequested)
        {
            try
            {
                var client = await run.Listener.AcceptTcpClientAsync(run.Token);
                lock (_gate)
                {
                    if (_run != run) { client.Dispose(); return; }
                    var address = SourceAddress(((IPEndPoint)client.Client.RemoteEndPoint!).Address);
                    var same = run.Incoming.Where(p => p.Address.Equals(address)).Take(4).ToArray();
                    var oldest = same.Length == 4 ? same[0] : run.Incoming.Count >= 16
                        ? run.Incoming.GroupBy(p => p.Address).MaxBy(g => g.Count())!.First() : default;
                    if (oldest.Client != null)
                    {
                        run.Incoming.Remove(oldest);
                        oldest.Client.Dispose();
                    }
                    run.Incoming.Add((client, address));
                }
                _ = Task.Run(() => AcceptOneAsync(run, client));
            }
            catch (InvalidOperationException) when (run.Token.IsCancellationRequested) { break; }
            catch (Exception ex) when (LinkWire.IsLinkError(ex))
            {
                if (!run.Token.IsCancellationRequested)
                    try { await Task.Delay(TimeSpan.FromMilliseconds(200), run.Token); }
                    catch (OperationCanceledException) { }
            }
        }
    }

    private async Task AcceptOneAsync(Run run, TcpClient client)
    {
        LinkWire? wire = null;
        LinkSession? session = null;
        try
        {
            using var deadline = Deadline(run.Token, LinkWire.HandshakeTimeout);
            wire = await LinkWire.AcceptAsync(client, _identity, deadline.Token);
            var hello = await wire.ReadHelloAsync(deadline.Token);
            if (hello.Kind == LinkKind.PairStart)
                await AnswerPairAsync(run, wire, hello, deadline.Token);
            else if (hello.Kind == LinkKind.Files)
            {
                lock (_gate) run.Incoming.RemoveAll(p => p.Client == client);
                // With a token it is the connection this side asked for, to send over; without, the peer sends.
                if (hello.Proof is { } token) await TakeCallbackAsync(wire, token);
                else await AcceptFilesAsync(wire);
            }
            else if (hello.Kind == LinkKind.Connect && Trusted(run, wire.PeerFingerprint) is { } trusted)
            {
                session = await AttachAsync(run, wire, trusted, hello, deadline.Token);
                if (session != null) await wire.WriteHelloAsync(new(LinkKind.Ready, Credits: hello.Credits, Port: Port), deadline.Token);
            }
            else if (hello.Kind == LinkKind.Connect && WasUnpaired(run, wire.PeerFingerprint))
                await wire.WriteHelloAsync(new(LinkKind.Unpair), deadline.Token);
        }
        catch (Exception ex) when (LinkWire.IsLinkError(ex))
        {
            if (session != null)
            {
                lock (_gate) Detach(session, retry: false);
                session.Close();
                session = null;
            }
        }
        finally
        {
            lock (_gate) run.Incoming.RemoveAll(p => p.Client == client);
            if (session == null) { wire?.Dispose(); client.Dispose(); }
        }
        if (session != null)
        {
            lock (_gate) MarkConnected(run, session, null);
            await RunSessionAsync(run, session);
        }
    }

    private async Task DiscoverAsync(Run run, LinkPeer self)
    {
        try { await _discovery.RunAsync(self, peer => Seen(run, peer), run.Token); }
        catch (Exception ex) when (LinkWire.IsLinkError(ex)) { }
    }

    private void Seen(Run run, LinkPeer peer)
    {
        if (!ValidPeer(peer)) return;
        peer = peer with { Name = LinkState.CleanName(peer.Name), Address = SourceAddress(peer.Address) };
        lock (_gate)
        {
            if (_run != run) return;
            var previous = _seen.Keys.FirstOrDefault(p => p.Fingerprint == peer.Fingerprint
                && p.Address.Equals(peer.Address) && p.Port == peer.Port);
            if (previous != null) _seen.Remove(previous);
            else
            {
                var matching = _seen.Where(p => p.Key.Fingerprint == peer.Fingerprint).ToArray();
                var sameSource = _seen.Where(p => p.Key.Address.Equals(peer.Address)).ToArray();
                var samePeerAndSource = matching.Where(p => p.Key.Address.Equals(peer.Address)).ToArray();
                if (samePeerAndSource.Length >= 2) _seen.Remove(samePeerAndSource.MinBy(p => p.Value).Key);
                else if (matching.Length >= 4) EvictSeen(matching, peer.Address);
                if (_seen.Count >= 64 && sameSource.Length < 8) EvictSeen(_seen, peer.Address);
                if (sameSource.Length >= 8 && _seen.Count(p => p.Key.Address.Equals(peer.Address)) >= 8)
                    _seen.Remove(sameSource.MinBy(p => p.Value).Key);
            }
            _seen[peer] = _clock.GetTimestamp();
            if (previous != peer) NotifyChanged(discovery: true);
        }
    }

    private void EvictSeen(IEnumerable<KeyValuePair<LinkPeer, long>> candidates, IPAddress source)
    {
        var busiest = candidates.GroupBy(p => p.Key.Address)
            .OrderByDescending(g => g.Count()).ThenByDescending(g => g.Key.Equals(source)).First();
        _seen.Remove(busiest.MinBy(p => p.Value).Key);
    }

    private static IPAddress SourceAddress(IPAddress address) => address.IsIPv4MappedToIPv6 ? address.MapToIPv4() : address;

    private bool ValidPeer(LinkPeer peer) => LinkIdentity.ValidFingerprint(peer.Fingerprint)
        && peer.Fingerprint != Fingerprint && peer.Address != null && peer.Port is > 0 and <= 65535;

    private async Task ReconnectAsync(Run run)
    {
        using var timer = new PeriodicTimer(TimeSpan.FromMilliseconds(200));
        try
        {
            while (await timer.WaitForNextTickAsync(run.Token))
            {
                lock (_gate)
                {
                    if (_run != run) return;
                    if (_window != null && WindowExpired(_window)) ClosePairingCore(PairingStatus.Expired);
                    var expired = _seen.Where(p => _clock.GetElapsedTime(p.Value) > TimeSpan.FromSeconds(10)).Select(p => p.Key).ToArray();
                    foreach (var peer in expired) _seen.Remove(peer);
                    if (expired.Length > 0 || _discoveryChanged) NotifyChanged(discovery: true);
                    DialReady(run);
                }
            }
        }
        catch (OperationCanceledException) { }
    }

    internal void ReconnectNow(bool checkConnection = false)
    {
        lock (_gate)
        {
            if (_run is not { } run) return;
            foreach (var retry in run.Retries.Values)
            {
                retry.Failures = 0;
                retry.RetryNow = retry.Dialing;
            }
            if (checkConnection)
                foreach (var session in _sessions.Values.Where(s => s.Ready && !s.CheckingNetwork))
                {
                    session.CheckingNetwork = true;
                    _ = Task.Run(() => CheckConnectionAsync(run, session, networkCheck: true));
                }
            DialReady(run);
        }
    }

    private void DialReady(Run run)
    {
        foreach (var trust in _trust.Values)
        {
            if (!ShouldDial(trust.Fingerprint)) continue;
            if (!run.Retries.TryGetValue(trust.Fingerprint, out var retry))
                run.Retries[trust.Fingerprint] = retry = new();
            if (retry.Dialing || retry.Failures > 0 && _clock.GetElapsedTime(retry.Last) < RetryDelay(retry.Failures)) continue;
            var candidates = Candidates(trust.Fingerprint);
            if (candidates.Length == 0) continue;
            retry.Dialing = true;
            _ = Task.Run(() => DialAsync(run, trust, candidates, retry));
        }
    }

    internal static TimeSpan RetryDelay(int failures)
        => TimeSpan.FromSeconds(Math.Min(30, 1 << Math.Clamp(failures - 1, 0, 5)));

    private bool PreferOutbound(string peer) => StringComparer.Ordinal.Compare(Fingerprint, peer) < 0;

    private bool ShouldDial(string peer) => !_sessions.TryGetValue(peer, out var s) || !s.Preferred && PreferOutbound(peer);

    private LinkPeer[] Candidates(string fingerprint, LinkPeer? selected = null)
        => new[] { _lastWorking.GetValueOrDefault(fingerprint), selected }.OfType<LinkPeer>()
            .Concat(_seen.Where(p => p.Key.Fingerprint == fingerprint).OrderByDescending(p => p.Value).Select(p => p.Key))
            .DistinctBy(p => (p.Address, p.Port)).ToArray();

    private async Task<LinkWire> DialCandidateAsync(LinkPeer peer, CancellationToken ct)
    {
        using var limit = Deadline(ct, TimeSpan.FromSeconds(2));
        return await LinkWire.DialAsync(peer, _identity, limit.Token);
    }

    private async Task DialAsync(Run run, LinkTrust trust, LinkPeer[] candidates, Retry retry)
    {
        LinkWire? wire = null;
        LinkSession? session = null;
        try
        {
            foreach (var peer in candidates)
            {
                if (!ReferenceEquals(Trusted(run, peer.Fingerprint), trust)) return;
                try
                {
                    using var deadline = Deadline(run.Token, LinkWire.HandshakeTimeout);
                    wire = await DialCandidateAsync(peer, deadline.Token);
                    await wire.WriteHelloAsync(new(LinkKind.Connect, Credits: true, Port: Port), deadline.Token);
                    var ready = await wire.ReadHelloAsync(deadline.Token);
                    if (ready.Kind == LinkKind.Unpair)
                    {
                        // The other computer, proven by its certificate, was told to unpair while this one could not hear it.
                        lock (_gate)
                            if (ReferenceEquals(Trusted(run, peer.Fingerprint), trust) && Forget(trust.Fingerprint)) NotifyChanged();
                        return;
                    }
                    if (ready.Kind != LinkKind.Ready) throw new IOException("Unexpected device handshake message");
                    session = await AttachAsync(run, wire, trust, ready, deadline.Token);
                    if (session == null) continue;
                    lock (_gate) MarkConnected(run, session, peer);
                    break;
                }
                catch (Exception ex) when (LinkWire.IsLinkError(ex)) { }
                finally { if (session == null) { wire?.Dispose(); wire = null; } }
            }
        }
        finally
        {
            lock (_gate)
            {
                retry.Dialing = false;
                if (!retry.RetryNow && session == null && ShouldDial(trust.Fingerprint)) BackOff(retry);
                retry.RetryNow = false;
            }
        }
        if (session != null) await RunSessionAsync(run, session);
    }

    private void MarkConnected(Run run, LinkSession session, LinkPeer? address)
    {
        if (_run != run || !Current(session)) return;
        session.Ready = true;
        if (address != null) _lastWorking[session.Trust.Fingerprint] = address;
        if (run.Retries.TryGetValue(session.Trust.Fingerprint, out var retry)) retry.Failures = 0;
        NotifyChanged();
    }

    private void BackOff(Retry retry)
    {
        retry.Last = _clock.GetTimestamp();
        retry.Failures = Math.Min(6, retry.Failures + 1);
    }

    private LinkTrust? Trusted(Run run, string fingerprint)
    {
        lock (_gate) return _run == run ? _trust.GetValueOrDefault(fingerprint) : null;
    }

    private static CancellationTokenSource Deadline(CancellationToken ct, TimeSpan timeout)
    {
        var deadline = CancellationTokenSource.CreateLinkedTokenSource(ct);
        deadline.CancelAfter(timeout);
        return deadline;
    }

    public void Dispose()
    {
        lock (_gate)
        {
            if (_disposed) return;
            _disposed = true;
            Stop();
            FileTransfers?.Dispose();
            _identity.Dispose();
        }
    }
}
