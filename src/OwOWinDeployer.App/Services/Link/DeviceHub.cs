using System.IO;
using System.Net;
using System.Net.Sockets;

namespace OwOWinDeployer.App.Services.Link;

public sealed record LinkDevice(string Fingerprint, string Name, bool Online,
    IReadOnlyList<string> Allowed, IReadOnlyList<string> RemoteAllowed, IReadOnlyList<string> Active);

/// <summary>Device trust and transport. Events run on a worker thread.</summary>
public sealed partial class DeviceHub : IDisposable
{
    private sealed class Run(TcpListener listener)
    {
        private readonly CancellationTokenSource _stop = new();
        public CancellationToken Token => _stop.Token;
        public TcpListener Listener { get; } = listener;
        public SemaphoreSlim Incoming { get; } = new(16, 16);
        public Dictionary<string, Retry> Retries { get; } = new(StringComparer.Ordinal);

        public void Stop()
        {
            _stop.Cancel();
            Listener.Stop();
        }
    }

    private sealed class Retry
    {
        public bool Dialing;
        public int Failures, Candidate;
        public long Last;
    }

    private readonly object _gate = new();
    private readonly LinkIdentity _identity;
    private readonly string _name, _stateFile;
    private readonly ILinkDiscovery _discovery;
    private readonly TimeProvider _clock;
    private readonly Dictionary<string, LinkTrust> _trust;
    private readonly Dictionary<string, LinkSession> _sessions = new(StringComparer.Ordinal);
    private readonly Dictionary<LinkPeer, long> _seen = new();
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
    }

    public event Action? Changed;
    public event Action<LinkDevice, string, byte[]>? Received;
    public event Action<LinkDevice, string>? Opened;
    public event Action<LinkDevice, string>? Closed;

    public string Fingerprint => _identity.Fingerprint;
    public int Port { get { lock (_gate) return (_run?.Listener.LocalEndpoint as IPEndPoint)?.Port ?? 0; } }
    public IReadOnlyList<LinkPeer> Discovered { get { lock (_gate) return _seen.Keys.DistinctBy(p => p.Fingerprint).ToArray(); } }
    public IReadOnlyList<LinkDevice> Devices { get { lock (_gate) return _trust.Values.Select(Snapshot).ToArray(); } }

    private LinkDevice Snapshot(LinkTrust peer)
    {
        var link = _sessions.GetValueOrDefault(peer.Fingerprint);
        return new(peer.Fingerprint, peer.Name, link != null, LinkFeatures.List(peer.Allowed),
            LinkFeatures.List(link?.RemoteAllowed ?? 0), LinkFeatures.List(link?.Open ?? 0));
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
            ClosePairingCore();
            _seen.Clear();
            run.Stop();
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
                if (run.Incoming.Wait(0)) _ = Task.Run(() => AcceptOneAsync(run, client));
                else client.Dispose();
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
            else if (hello.Kind == LinkKind.Connect && Trusted(run, wire.PeerFingerprint) is { } trusted)
            {
                await wire.WriteHelloAsync(new(LinkKind.Ready), deadline.Token);
                session = Attach(run, wire, trusted);
            }
        }
        catch (Exception ex) when (LinkWire.IsLinkError(ex)) { }
        finally
        {
            run.Incoming.Release();
            if (session == null) { wire?.Dispose(); client.Dispose(); }
        }
        if (session != null) await RunSessionAsync(run, session);
    }

    private async Task DiscoverAsync(Run run, LinkPeer self)
    {
        try { await _discovery.RunAsync(self, peer => Seen(run, peer), run.Token); }
        catch (Exception ex) when (LinkWire.IsLinkError(ex)) { }
    }

    private void Seen(Run run, LinkPeer peer)
    {
        if (!ValidPeer(peer)) return;
        peer = peer with { Name = LinkState.CleanName(peer.Name) };
        lock (_gate)
        {
            if (_run != run) return;
            var previous = _seen.Keys.FirstOrDefault(p => p.Fingerprint == peer.Fingerprint
                && p.Address.Equals(peer.Address) && p.Port == peer.Port);
            if (previous != null) _seen.Remove(previous);
            else if (_seen.Count >= 64)
            {
                var oldest = _seen.Where(p => !_trust.ContainsKey(p.Key.Fingerprint)).MinBy(p => p.Value).Key;
                if (oldest == null) return;
                _seen.Remove(oldest);
            }
            _seen[peer] = _clock.GetTimestamp();
            if (previous != peer) NotifyChanged();
        }
    }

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
                    if (_window != null && WindowExpired(_window)) { ClosePairingCore(); NotifyChanged(); }
                    var expired = _seen.Where(p => _clock.GetElapsedTime(p.Value) > TimeSpan.FromSeconds(10)).Select(p => p.Key).ToArray();
                    foreach (var peer in expired) _seen.Remove(peer);
                    if (expired.Length > 0) NotifyChanged();
                    foreach (var trust in _trust.Values)
                    {
                        if (!ShouldDial(trust.Fingerprint)) continue;
                        if (!run.Retries.TryGetValue(trust.Fingerprint, out var retry))
                            run.Retries[trust.Fingerprint] = retry = new();
                        if (retry.Dialing || retry.Failures > 0 && _clock.GetElapsedTime(retry.Last) < RetryDelay(retry.Failures)) continue;
                        var candidates = _seen.Keys.Where(p => p.Fingerprint == trust.Fingerprint)
                            .OrderBy(p => p.Address.ToString(), StringComparer.Ordinal).ThenBy(p => p.Port).ToArray();
                        if (candidates.Length == 0) continue;
                        retry.Candidate %= candidates.Length;
                        var peer = candidates[retry.Candidate++];
                        retry.Dialing = true;
                        _ = Task.Run(() => DialAsync(run, trust, peer, retry));
                    }
                }
            }
        }
        catch (OperationCanceledException) { }
    }

    internal static TimeSpan RetryDelay(int failures)
        => TimeSpan.FromSeconds(Math.Min(30, 1 << Math.Clamp(failures - 1, 0, 5)));

    private bool PreferOutbound(string peer) => StringComparer.Ordinal.Compare(Fingerprint, peer) < 0;

    private bool ShouldDial(string peer) => !_sessions.TryGetValue(peer, out var s) || !s.Preferred && PreferOutbound(peer);

    private async Task DialAsync(Run run, LinkTrust trust, LinkPeer peer, Retry retry)
    {
        LinkWire? wire = null;
        LinkSession? session = null;
        try
        {
            using var deadline = Deadline(run.Token, LinkWire.HandshakeTimeout);
            wire = await LinkWire.DialAsync(peer, _identity, deadline.Token);
            if (!ReferenceEquals(Trusted(run, peer.Fingerprint), trust)) return;
            await wire.WriteHelloAsync(new(LinkKind.Connect), deadline.Token);
            await wire.ExpectAsync(LinkKind.Ready, deadline.Token);
            session = Attach(run, wire, trust);
        }
        catch (Exception ex) when (LinkWire.IsLinkError(ex)) { }
        finally
        {
            if (session == null) wire?.Dispose();
            lock (_gate)
            {
                retry.Dialing = false;
                if (session == null && ShouldDial(peer.Fingerprint)) BackOff(retry);
            }
        }
        if (session != null) await RunSessionAsync(run, session);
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
            _identity.Dispose();
        }
    }
}
