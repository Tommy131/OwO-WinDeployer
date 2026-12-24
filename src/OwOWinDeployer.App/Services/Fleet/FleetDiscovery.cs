using System.Net;
using System.Net.Sockets;
using System.Text;

namespace OwOWinDeployer.App.Services.Fleet;

/// <summary>Finding the controller on the same subnet. The managed computer asks and the controller answers
/// the asker directly, so the managed computer needs no inbound firewall rule: Windows lets the unicast reply
/// to its own multicast/broadcast in.</summary>
public static class FleetDiscovery
{
    private static readonly IPAddress Group = IPAddress.Parse("239.255.71.85");
    private static readonly byte[] Probe = Encoding.ASCII.GetBytes(FleetWire.Magic + " who");
    private const string Answer = FleetWire.Magic + " here ";

    /// <summary>Controller: answer probes with the TCP port until cancelled.</summary>
    public static async Task AnswerAsync(int tcpPort, CancellationToken ct)
    {
        using var udp = new UdpClient(AddressFamily.InterNetwork);
        udp.Client.SetSocketOption(SocketOptionLevel.Socket, SocketOptionName.ReuseAddress, true);
        udp.Client.Bind(new IPEndPoint(IPAddress.Any, FleetWire.DiscoveryPort));
        var joined = 0;
        foreach (var (ip, _) in PeerDiscovery.LocalIPv4Interfaces(null))
            try { udp.JoinMulticastGroup(Group, ip); joined++; } catch { /* broadcast still reaches it */ }
        if (joined == 0) try { udp.JoinMulticastGroup(Group); } catch { }
        var reply = Encoding.ASCII.GetBytes(Answer + tcpPort);
        while (!ct.IsCancellationRequested)
        {
            try
            {
                var got = await udp.ReceiveAsync(ct);
                if (got.Buffer.AsSpan().SequenceEqual(Probe)) await udp.SendAsync(reply, got.RemoteEndPoint, ct);
            }
            catch (OperationCanceledException) { break; }
            catch (SocketException) { /* an earlier reply bounced; keep listening */ }
        }
    }

    /// <summary>Managed computer: ask on every interface and collect who answers within two seconds.</summary>
    public static async Task<List<(string Host, int Port)>> FindAsync(CancellationToken ct)
    {
        var found = new List<(string, int)>();
        var sockets = new List<UdpClient>();
        try
        {
            foreach (var (ip, broadcast) in PeerDiscovery.LocalIPv4Interfaces(null))
            {
                try
                {
                    var udp = new UdpClient(new IPEndPoint(ip, 0)) { EnableBroadcast = true };
                    sockets.Add(udp);
                    udp.Client.SetSocketOption(SocketOptionLevel.IP, SocketOptionName.MulticastInterface, ip.GetAddressBytes());
                    udp.Send(Probe, Probe.Length, new IPEndPoint(Group, FleetWire.DiscoveryPort));
                    udp.Send(Probe, Probe.Length, new IPEndPoint(broadcast, FleetWire.DiscoveryPort));
                }
                catch (SocketException) { /* this interface can't send */ }
            }
            using var window = CancellationTokenSource.CreateLinkedTokenSource(ct);
            window.CancelAfter(TimeSpan.FromSeconds(2));
            await Task.WhenAll(sockets.Select(async udp =>
            {
                while (true)
                {
                    try
                    {
                        var got = await udp.ReceiveAsync(window.Token);
                        var text = Encoding.ASCII.GetString(got.Buffer);
                        if (text.StartsWith(Answer) && int.TryParse(text[Answer.Length..], out var port) && port is > 0 and < 65536)
                            lock (found) found.Add((got.RemoteEndPoint.Address.ToString(), port));
                    }
                    catch (OperationCanceledException) { return; }
                    catch (SocketException) { return; }
                }
            }));
        }
        finally { foreach (var s in sockets) s.Dispose(); }
        return found.Distinct().Take(8).ToList();
    }
}
