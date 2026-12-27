using System.Net;
using System.Net.Sockets;
using System.Text.Json;

namespace OwOWinDeployer.App.Services.Link;

public sealed record LinkPeer(string Fingerprint, string Name, IPAddress Address, int Port);

/// <summary>Announcements supply addresses to try. Only TLS and pairing establish identity.</summary>
public interface ILinkDiscovery
{
    Task RunAsync(LinkPeer self, Action<LinkPeer> seen, CancellationToken ct);
}

public sealed class LanLinkDiscovery : ILinkDiscovery
{
    private static readonly IPAddress Group = IPAddress.Parse(LinkEdition.DiscoveryGroup);
    private const string Magic = "OwOWinDeployer-devices";
    private sealed record Beacon(string Magic, int Version, string Fingerprint, string Name, int Port);

    public async Task RunAsync(LinkPeer self, Action<LinkPeer> seen, CancellationToken ct)
    {
        while (!ct.IsCancellationRequested)
        {
            try
            {
                using var udp = new UdpClient(AddressFamily.InterNetwork);
                udp.Client.SetSocketOption(SocketOptionLevel.Socket, SocketOptionName.ReuseAddress, true);
                udp.Client.Bind(new IPEndPoint(IPAddress.Any, LinkEdition.DiscoveryPort));
                await Task.WhenAll(ListenAsync(udp, seen, ct), AnnounceAsync(udp, self, ct));
            }
            catch (SocketException) { await Task.Delay(TimeSpan.FromSeconds(2), ct); }
        }
    }

    private static async Task ListenAsync(UdpClient udp, Action<LinkPeer> seen, CancellationToken ct)
    {
        while (!ct.IsCancellationRequested)
        {
            try
            {
                var packet = await udp.ReceiveAsync(ct);
                if (packet.Buffer.Length > 1024) continue;
                var b = JsonSerializer.Deserialize<Beacon>(packet.Buffer);
                if (b is { Magic: Magic, Version: LinkEdition.Proto, Port: > 0 and <= 65535 }
                    && LinkIdentity.ValidFingerprint(b.Fingerprint))
                    seen(new(b.Fingerprint, LinkState.CleanName(b.Name), packet.RemoteEndPoint.Address, b.Port));
            }
            catch (Exception ex) when (ex is SocketException or JsonException) { }
        }
    }

    private static async Task AnnounceAsync(UdpClient receiver, LinkPeer self, CancellationToken ct)
    {
        var bytes = JsonSerializer.SerializeToUtf8Bytes(
            new Beacon(Magic, LinkEdition.Proto, self.Fingerprint, self.Name, self.Port));
        var joined = new HashSet<IPAddress>();
        while (!ct.IsCancellationRequested)
        {
            var interfaces = PeerDiscovery.LocalIPv4Interfaces(null);
            foreach (var ip in joined.Except(interfaces.Select(f => f.Ip)).ToArray())
            {
                try
                {
                    receiver.Client.SetSocketOption(SocketOptionLevel.IP, SocketOptionName.DropMembership,
                        new MulticastOption(Group, ip));
                }
                catch (SocketException) { }
                joined.Remove(ip);
            }
            foreach (var (ip, broadcast) in interfaces)
            {
                // Refresh memberships and sender addresses when Wi-Fi or VPN addresses change.
                if (!joined.Contains(ip))
                    try { receiver.JoinMulticastGroup(Group, ip); joined.Add(ip); } catch (SocketException) { }
                try
                {
                    using var sender = new UdpClient(new IPEndPoint(ip, 0)) { EnableBroadcast = true };
                    try
                    {
                        sender.Client.SetSocketOption(SocketOptionLevel.IP, SocketOptionName.MulticastInterface, ip.GetAddressBytes());
                        sender.Client.SetSocketOption(SocketOptionLevel.IP, SocketOptionName.MulticastTimeToLive, 1);
                        await sender.SendAsync(bytes, new IPEndPoint(Group, LinkEdition.DiscoveryPort), ct);
                    }
                    catch (SocketException) { }
                    await sender.SendAsync(bytes, new IPEndPoint(broadcast, LinkEdition.DiscoveryPort), ct);
                }
                catch (SocketException) { }
            }
            await Task.Delay(TimeSpan.FromSeconds(2), ct);
        }
    }
}
