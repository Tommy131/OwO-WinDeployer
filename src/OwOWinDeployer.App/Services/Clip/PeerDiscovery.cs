using System.Net;
using System.Net.NetworkInformation;
using System.Net.Sockets;

namespace OwOWinDeployer.App.Services.Clip;

internal static class PeerDiscovery
{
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

}
