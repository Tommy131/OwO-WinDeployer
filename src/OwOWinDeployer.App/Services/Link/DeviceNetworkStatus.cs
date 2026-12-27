using System.Collections;
using System.Net;
using System.Net.NetworkInformation;
using System.Net.Sockets;
using System.Runtime.InteropServices;

namespace OwOWinDeployer.App.Services.Link;

internal enum DeviceNetworkCategory { Unknown = -1, Public = 0, Private = 1, Domain = 2 }

internal sealed record DeviceNetworkSnapshot(string[] Addresses, bool HasPublic)
{
    internal static readonly DeviceNetworkSnapshot Empty = new([], false);

    internal static DeviceNetworkSnapshot Read()
    {
        try
        {
            var adapters = NetworkInterface.GetAllNetworkInterfaces()
                .Where(n => n.OperationalStatus == OperationalStatus.Up && n.NetworkInterfaceType != NetworkInterfaceType.Loopback)
                .SelectMany(n =>
                {
                    var p = n.GetIPProperties();
                    var gateway = p.GatewayAddresses.Any(g => g.Address.AddressFamily == AddressFamily.InterNetwork && !g.Address.Equals(IPAddress.Any));
                    var id = Guid.TryParse(n.Id, out var guid) ? guid : Guid.Empty;
                    return p.UnicastAddresses.Where(a => a.Address.AddressFamily == AddressFamily.InterNetwork)
                        .Select(a => (Ip: a.Address.ToString(), HasGateway: gateway, Adapter: id));
                })
                .ToArray();
            return Select(adapters, Categories());
        }
        catch (NetworkInformationException) { return Empty; }
    }

    internal static DeviceNetworkSnapshot Select(IReadOnlyCollection<(string Ip, bool HasGateway, Guid Adapter)> adapters,
        IReadOnlyDictionary<Guid, DeviceNetworkCategory> categories)
    {
        // Use the very same adapters for the addresses and their network warning.
        var shown = (adapters.Any(a => a.HasGateway) ? adapters.Where(a => a.HasGateway) : adapters).ToArray();
        return new(shown.Select(a => a.Ip).Distinct().ToArray(),
            shown.Any(a => categories.GetValueOrDefault(a.Adapter, DeviceNetworkCategory.Unknown) == DeviceNetworkCategory.Public));
    }

    internal static Dictionary<Guid, DeviceNetworkCategory> Categories()
    {
        var result = new Dictionary<Guid, DeviceNetworkCategory>();
        object? manager = null;
        try
        {
            var type = Type.GetTypeFromCLSID(new Guid("DCB00C01-570F-4A9B-8D69-199FDBA5723B"), throwOnError: true)!;
            manager = Activator.CreateInstance(type);
            if (manager == null) return result;
            // Typed on purpose: a late-bound call cannot return the adapter's Guid and throws.
            foreach (INetworkConnection connection in (IEnumerable)((INetworkListManager)manager).GetNetworkConnections())
            {
                var adapter = connection.GetAdapterId();
                var category = (DeviceNetworkCategory)connection.GetNetwork().GetCategory();
                if (Enum.IsDefined(category)) result[adapter] = category;
            }
        }
        catch (Exception ex) when (ex is COMException or InvalidCastException or ArgumentException or UnauthorizedAccessException)
        {
            // Profile lookup is advisory. Missing or inaccessible profiles stay unknown.
        }
        finally
        {
            if (manager != null && Marshal.IsComObject(manager)) Marshal.ReleaseComObject(manager);
        }
        return result;
    }

    // Only the members up to the last one used; their order is the COM layout.
    [ComImport, Guid("DCB00000-570F-4A9B-8D69-199FDBA5723B"), InterfaceType(ComInterfaceType.InterfaceIsDual)]
    private interface INetworkListManager
    {
        [return: MarshalAs(UnmanagedType.IUnknown)] object GetNetworks(int flags);
        INetwork GetNetwork(Guid id);
        [return: MarshalAs(UnmanagedType.IUnknown)] object GetNetworkConnections();
    }

    [ComImport, Guid("DCB00002-570F-4A9B-8D69-199FDBA5723B"), InterfaceType(ComInterfaceType.InterfaceIsDual)]
    private interface INetwork
    {
        [return: MarshalAs(UnmanagedType.BStr)] string GetName();
        void SetName([MarshalAs(UnmanagedType.BStr)] string name);
        [return: MarshalAs(UnmanagedType.BStr)] string GetDescription();
        void SetDescription([MarshalAs(UnmanagedType.BStr)] string description);
        Guid GetNetworkId();
        int GetDomainType();
        [return: MarshalAs(UnmanagedType.IUnknown)] object GetNetworkConnections();
        void GetTimeCreatedAndConnected(out uint createdLow, out uint createdHigh, out uint connectedLow, out uint connectedHigh);
        bool IsConnectedToInternet { get; }
        bool IsConnected { get; }
        int GetConnectivity();
        int GetCategory();
    }

    [ComImport, Guid("DCB00005-570F-4A9B-8D69-199FDBA5723B"), InterfaceType(ComInterfaceType.InterfaceIsDual)]
    private interface INetworkConnection
    {
        INetwork GetNetwork();
        bool IsConnectedToInternet { get; }
        bool IsConnected { get; }
        int GetConnectivity();
        Guid GetConnectionId();
        Guid GetAdapterId();
    }
}

internal sealed class DeviceFirewallState(TimeProvider clock)
{
    private string? _offlinePeer;
    private long _offlineSince;

    internal bool Update(bool running, LinkDevice? peer)
    {
        if (!running || peer?.Online != false)
        {
            _offlinePeer = null;
            return running && peer == null;
        }

        if (_offlinePeer != peer.Fingerprint)
        {
            _offlinePeer = peer.Fingerprint;
            _offlineSince = clock.GetTimestamp();
        }
        return clock.GetElapsedTime(_offlineSince) >= TimeSpan.FromSeconds(30);
    }
}
