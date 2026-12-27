namespace OwOWinDeployer.App.Services.Link;

public static class LinkEdition
{
    public const int MaxDevices = 2; // The local device occupies one slot.
    public const int TcpPort = 47830, DiscoveryPort = 47831;
    public const string DiscoveryGroup = "239.255.71.86";
    public const int MaxMessage = 64 * 1024 * 1024;
    internal const int Proto = 2;
    internal const int PairLimit = 5;
    internal static readonly TimeSpan PairAddressInterval = TimeSpan.FromMilliseconds(700);
    internal static readonly TimeSpan PairExchangeTimeout = TimeSpan.FromSeconds(4);
    internal static readonly TimeSpan PairLifetime = TimeSpan.FromMinutes(2);
}
