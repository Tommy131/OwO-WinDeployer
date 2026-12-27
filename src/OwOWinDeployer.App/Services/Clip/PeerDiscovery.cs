using System.Collections.Concurrent;
using System.Net;
using System.Net.NetworkInformation;
using System.Net.Sockets;
using OwOWinDeployer.Core.I18n;

namespace OwOWinDeployer.App.Services.Clip;

/// <summary>The UDP presence beacon: periodically announces "I'm here" (instance id, device name, TCP
/// pairing port, version) and listens for the same from other OwO! OwOWinDeployer instances on the LAN, so only
/// devices actually running the app surface as peers. Discovery reveals presence only — no clipboard data
/// crosses this channel; that requires PIN pairing over the TCP link.
///
/// Robustness on real Windows boxes: a dev machine usually has several NICs (Wi-Fi/Ethernet plus virtual
/// adapters from VMware / Hyper-V / WSL / VirtualBox / Docker). A single socket on the OS "default"
/// interface frequently picks a virtual adapter, so peers never see each other. We therefore JOIN the group
/// and SEND on EVERY interface. For the broadcast fallback we send the per-interface DIRECTED subnet
/// broadcast (e.g. 192.168.0.255) — Windows routes that out the right NIC, unlike the limited 255.255.255.255
/// which it tends to push out a single (often virtual) adapter regardless of the socket's bound address.</summary>
public sealed class PeerDiscovery : IDisposable
{
    // Admin-scoped multicast group. Stays on the local subnet (multicast TTL 1).
    private static readonly IPAddress Group = IPAddress.Parse("239.255.71.84");
    // Stop a UDP receive from throwing (WSAECONNRESET) when a prior send drew an ICMP port-unreachable.
    private const int SIO_UDP_CONNRESET = -1744830452;   // 0x9800000C

    private readonly ConcurrentDictionary<string, ClipPeer> _peers = new();
    private UdpClient? _rx;                                       // bound to the discovery port, joined on every NIC
    private readonly List<(UdpClient Tx, IPEndPoint Bcast)> _tx = new();   // one sender per NIC + its directed broadcast
    private CancellationTokenSource? _cts;
    private volatile string _selfId = "";
    private readonly string _sessionId;
    private readonly TimeProvider _clock;
    private (string Session, long FirstSeen, long Sequence)? _collision;
    private long _sequence;
    private string _selfName = "";
    private string _version = "";
    private int _tcpPort;
    private int _port;

    /// <summary>Raised (on a background thread) whenever the peer set changes — marshal to the UI.</summary>
    public event Action? PeersChanged;
    public event Action<string>? Log;
    internal Func<string, string?>? RenewIdentity { get; set; }

    public PeerDiscovery() : this(Guid.NewGuid().ToString("N"), TimeProvider.System) { }

    internal PeerDiscovery(string sessionId, TimeProvider clock)
    {
        _sessionId = sessionId;
        _clock = clock;
    }

    internal void SetIdentity(string instanceId)
    {
        _selfId = instanceId;
        _collision = null;
    }

    public bool Running { get; private set; }
    public IReadOnlyList<ClipPeer> Peers => _peers.Values.OrderBy(p => p.DeviceName, StringComparer.OrdinalIgnoreCase).ToList();

    public void Start(ClipSyncConfig cfg, string instanceId, string version)
    {
        if (Running) return;
        SetIdentity(instanceId);
        _selfName = cfg.DeviceName;
        _version = version;
        _tcpPort = cfg.Port;
        _port = cfg.DiscoveryPort;

        var ifaces = LocalIPv4Interfaces(cfg.DiscoveryInterface);

        // ── receiver: one socket on the port, joined to the group on EVERY interface ──
        var rx = new UdpClient(AddressFamily.InterNetwork);
        rx.Client.SetSocketOption(SocketOptionLevel.Socket, SocketOptionName.ReuseAddress, true);
        try { rx.Client.IOControl(SIO_UDP_CONNRESET, new byte[4], null); } catch { /* not fatal */ }
        rx.EnableBroadcast = true;
        rx.Client.Bind(new IPEndPoint(IPAddress.Any, _port));
        var joined = 0;
        foreach (var f in ifaces)
            try { rx.JoinMulticastGroup(Group, f.Ip); joined++; } catch { /* this NIC can't multicast — broadcast still covers it */ }
        if (joined == 0) try { rx.JoinMulticastGroup(Group); } catch { /* fall back to the default interface */ }
        _rx = rx;

        // ── senders: one per interface so beacons leave EVERY NIC (multicast + directed subnet broadcast) ──
        foreach (var f in ifaces)
        {
            try
            {
                var tx = new UdpClient(new IPEndPoint(f.Ip, 0)) { EnableBroadcast = true };
                try { tx.Client.SetSocketOption(SocketOptionLevel.IP, SocketOptionName.MulticastInterface, f.Ip.GetAddressBytes()); } catch { }
                try { tx.Client.SetSocketOption(SocketOptionLevel.IP, SocketOptionName.MulticastTimeToLive, 1); } catch { }
                _tx.Add((tx, new IPEndPoint(f.Bcast, _port)));
            }
            catch { /* skip a NIC we can't bind a sender on */ }
        }
        if (_tx.Count == 0)
            try { _tx.Add((new UdpClient { EnableBroadcast = true }, new IPEndPoint(IPAddress.Broadcast, _port))); } catch { }

        _cts = new CancellationTokenSource();
        var ct = _cts.Token;
        Running = true;
        _ = ReceiveLoopAsync(ct);
        _ = BeaconLoopAsync(ct);
        var ifaceList = ifaces.Count > 0 ? string.Join(", ", ifaces.Select(f => $"{f.Ip}→{f.Bcast}")) : Localizer.T("clip.log.noNics");
        Log?.Invoke(Localizer.Format("clip.log.discoveryStarted", $"{Group}:{_port}", ifaceList));
    }

    public void Stop()
    {
        if (!Running) return;
        Running = false;
        try { _cts?.Cancel(); } catch { }
        try { _rx?.Dispose(); } catch { }
        _rx = null;
        foreach (var (tx, _) in _tx) { try { tx.Dispose(); } catch { } }
        _tx.Clear();
        _peers.Clear();
        PeersChanged?.Invoke();
        Log?.Invoke(Localizer.T("clip.log.discoveryStopped"));
    }

    /// <summary>Update the advertised device name without a restart (the user renamed this device).</summary>
    public void UpdateName(string name) => _selfName = name;

    private async Task BeaconLoopAsync(CancellationToken ct)
    {
        var mcast = new IPEndPoint(Group, _port);
        var limited = new IPEndPoint(IPAddress.Broadcast, _port);
        while (!ct.IsCancellationRequested)
        {
            try
            {
                // Presence beacon — decoupled from the pairing handshake; carries only id/name/TCP port/version.
                var beacon = CreateBeacon();
                foreach (var (tx, bcast) in _tx)
                {
                    try { tx.Send(beacon, beacon.Length, mcast); } catch { }      // multicast
                    try { tx.Send(beacon, beacon.Length, bcast); } catch { }      // directed subnet broadcast (per NIC)
                    if (!bcast.Address.Equals(IPAddress.Broadcast))
                        try { tx.Send(beacon, beacon.Length, limited); } catch { }   // limited broadcast — extra insurance
                }
            }
            catch { /* transient send error — keep beaconing */ }

            Prune();
            try { await Task.Delay(3000, ct); } catch (OperationCanceledException) { break; }
        }
    }

    private async Task ReceiveLoopAsync(CancellationToken ct)
    {
        while (!ct.IsCancellationRequested && _rx != null)
        {
            UdpReceiveResult res;
            try { res = await _rx.ReceiveAsync(ct); }
            catch (OperationCanceledException) { break; }
            catch (ObjectDisposedException) { break; }
            catch (SocketException) { continue; }   // transient — keep listening

            try
            {
                if (!ct.IsCancellationRequested) HandleBeacon(res.Buffer, res.RemoteEndPoint.Address);
            }
            catch { /* not one of ours / malformed — ignore */ }
        }
    }

    internal byte[] CreateBeacon() => ClipProtocol.ToJson(new ClipBeacon
    {
        Id = _selfId, SessionId = _sessionId, Name = _selfName, Port = _tcpPort, Version = _version,
        Sequence = Interlocked.Increment(ref _sequence),
    });

    internal void HandleBeacon(byte[] payload, IPAddress address)
    {
        var b = ClipProtocol.FromJson<ClipBeacon>(payload);
        if (b == null || b.Magic != ClipEdition.Magic || string.IsNullOrEmpty(b.Id) || b.SessionId == _sessionId) return;
        var selfId = _selfId;
        if (b.Id == selfId)
        {
            if (!ShouldRenewIdentity(b, address) || RenewIdentity?.Invoke(selfId) is not { } renewed) return;
            SetIdentity(renewed);
        }
        else if (_collision is { } pending && pending.Session == b.SessionId) _collision = null;

        var addr = address.ToString();
        var isNew = !_peers.ContainsKey(b.Id);
        var peer = _peers.GetOrAdd(b.Id, _ => new ClipPeer { InstanceId = b.Id });
        var changed = isNew || peer.DeviceName != b.Name || peer.Address != addr || peer.Port != b.Port || peer.Proto != b.Proto;
        peer.DeviceName = b.Name;
        peer.Address = addr;
        peer.Port = b.Port;
        peer.Version = b.Version;
        peer.Proto = b.Proto;
        peer.LastSeen = DateTime.Now;
        if (isNew) Log?.Invoke(Localizer.Format("clip.log.peerFound", b.Name, $"{addr}:{b.Port}"));
        if (changed) PeersChanged?.Invoke();
    }

    private bool ShouldRenewIdentity(ClipBeacon beacon, IPAddress address)
    {
        if (string.IsNullOrEmpty(beacon.SessionId)) return !IsLocalAddress(address);
        if (!Guid.TryParseExact(beacon.SessionId, "N", out _)) return false;
        if (StringComparer.Ordinal.Compare(_sessionId, beacon.SessionId) > 0) return true;
        // Give the elected side time to rotate. Continued beacons also recover one-way discovery.
        if (_collision is { } pending && pending.Session == beacon.SessionId)
        {
            if (beacon.Proto >= 4 && beacon.Sequence <= pending.Sequence) return false;
            _collision = (pending.Session, pending.FirstSeen, beacon.Sequence);
            return _clock.GetElapsedTime(pending.FirstSeen) >= TimeSpan.FromSeconds(12);
        }
        _collision = (beacon.SessionId, _clock.GetTimestamp(), beacon.Sequence);
        return false;
    }

    private static bool IsLocalAddress(IPAddress address)
        => IPAddress.IsLoopback(address) || LocalIPv4Interfaces(null).Any(nic => nic.Ip.Equals(address));

    /// <summary>Drop peers whose beacon has gone silent (offline / left the network).</summary>
    private void Prune()
    {
        var cutoff = DateTime.Now.AddSeconds(-12);
        var removed = false;
        foreach (var kv in _peers)
            if (kv.Value.LastSeen < cutoff && _peers.TryRemove(kv.Key, out _)) removed = true;
        if (removed) PeersChanged?.Invoke();
    }

    /// <summary>Every up, non-loopback IPv4 interface with its directed subnet broadcast address. Multicast
    /// join is attempted per-NIC (failures skipped); the directed broadcast still reaches NICs that can't
    /// multicast. A missing/zero mask falls back to the limited broadcast.</summary>
    internal static List<(IPAddress Ip, IPAddress Bcast)> LocalIPv4Interfaces(string? onlyIp)
    {
        var list = new List<(IPAddress, IPAddress)>();
        try
        {
            foreach (var ni in NetworkInterface.GetAllNetworkInterfaces())
            {
                if (ni.OperationalStatus != OperationalStatus.Up) continue;
                if (ni.NetworkInterfaceType == NetworkInterfaceType.Loopback) continue;
                foreach (var ua in ni.GetIPProperties().UnicastAddresses)
                {
                    if (ua.Address.AddressFamily != AddressFamily.InterNetwork) continue;
                    if (IPAddress.IsLoopback(ua.Address)) continue;
                    list.Add((ua.Address, DirectedBroadcast(ua.Address, ua.IPv4Mask) ?? IPAddress.Broadcast));
                }
            }
        }
        catch { /* best effort */ }
        // Pin to a single chosen NIC when set (and still present); otherwise use them all.
        if (!string.IsNullOrWhiteSpace(onlyIp))
        {
            var pinned = list.Where(f => f.Item1.ToString() == onlyIp).ToList();
            if (pinned.Count > 0) return pinned;
        }
        return list;
    }

    /// <summary>Up, non-loopback IPv4 interfaces (address + friendly adapter name) for the NIC picker.</summary>
    public static IReadOnlyList<(string Ip, string Name)> ListInterfaces()
    {
        var list = new List<(string, string)>();
        try
        {
            foreach (var ni in NetworkInterface.GetAllNetworkInterfaces())
            {
                if (ni.OperationalStatus != OperationalStatus.Up) continue;
                if (ni.NetworkInterfaceType == NetworkInterfaceType.Loopback) continue;
                foreach (var ua in ni.GetIPProperties().UnicastAddresses)
                    if (ua.Address.AddressFamily == AddressFamily.InterNetwork && !IPAddress.IsLoopback(ua.Address))
                        list.Add((ua.Address.ToString(), ni.Name));
            }
        }
        catch { /* best effort */ }
        return list;
    }

    /// <summary>ip | ~mask → the subnet's directed broadcast address (null if the mask is unusable).</summary>
    private static IPAddress? DirectedBroadcast(IPAddress ip, IPAddress? mask)
    {
        try
        {
            if (mask == null) return null;
            var ipb = ip.GetAddressBytes();
            var mb = mask.GetAddressBytes();
            if (ipb.Length != 4 || mb.Length != 4) return null;
            var bb = new byte[4];
            for (var i = 0; i < 4; i++) bb[i] = (byte)(ipb[i] | (byte)~mb[i]);
            var b = new IPAddress(bb);
            return b.Equals(ip) ? null : b;   // /32 has no useful broadcast
        }
        catch { return null; }
    }

    public void Dispose() => Stop();
}

/// <summary>The UDP beacon payload — presence only (no clipboard data).</summary>
public sealed class ClipBeacon
{
    public string Magic { get; set; } = ClipEdition.Magic;
    public int Proto { get; set; } = ClipEdition.Proto;
    public string Id { get; set; } = "";
    public string? SessionId { get; set; }
    public long Sequence { get; set; }
    public string Name { get; set; } = "";
    public int Port { get; set; }
    public string Version { get; set; } = "";
}
