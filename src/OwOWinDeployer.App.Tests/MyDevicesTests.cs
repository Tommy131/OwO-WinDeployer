using System.Net;
using OwOWinDeployer.App.Services.Clip;
using OwOWinDeployer.App.Services.Link;
using OwOWinDeployer.App.Services.Infra;
using OwOWinDeployer.App.ViewModels.Clip;
using Xunit;

namespace OwOWinDeployer.App.Tests;

public sealed class MyDevicesTests : IDisposable
{
    [Fact]
    public void AddressesToType_LeaveOutVirtualAdapters_UnlessThereIsNothingElse()
    {
        Assert.Equal(new[] { "192.168.0.10" }, ViewModels.Link.MyDevicesViewModel.ToType(new[] { ("192.168.197.1", false), ("192.168.0.10", true) }));
        Assert.Equal(new[] { "192.168.137.1" }, ViewModels.Link.MyDevicesViewModel.ToType(new[] { ("192.168.137.1", false) }));   // two computers on one cable
    }

    private readonly string _root = Path.Combine(Path.GetTempPath(), "owo-devices-page-" + Guid.NewGuid().ToString("N"));
    private readonly CancellationTokenSource _deadline = new(TimeSpan.FromSeconds(45));
    private string A => Path.Combine(_root, "a");
    private string B => Path.Combine(_root, "b");

    private sealed class SilentDiscovery : ILinkDiscovery
    {
        public Task RunAsync(LinkPeer self, Action<LinkPeer> seen, CancellationToken ct)
            => Task.Delay(Timeout.InfiniteTimeSpan, ct);
    }

    [Fact]
    public void MasterSwitchDefaultsOffAndStartsAndStopsBeforeOpeningAPage()
    {
        var devices = new MyDevices(A, new SilentDiscovery());
        using var hub = devices.Hub;
        devices.Apply(new AppSettings().MyDevicesEnabled, port: 0);
        Assert.False(devices.Running);
        devices.Apply(true, port: 0);
        Assert.Same(hub, devices.Hub);
        Assert.True(devices.Running);
        devices.Apply(false);
        Assert.False(devices.Running);
    }

    [Fact]
    public async Task TypedAddressLearnsThePeerOnlyAfterPairingAndReconnects()
    {
        using var a = Start(A, "First");
        using var b = Start(B, "Second");
        Assert.Empty(a.Discovered);
        Assert.Equal(PairResult.RemoteUnavailable, await a.PairAddressAsync(IPAddress.Loopback, b.Port, "123456", _deadline.Token));
        Assert.Empty(a.Devices);
        var code = b.OpenPairing();
        Assert.Matches("^[0-9]{6}$", code);
        Assert.InRange(b.PairingRemaining.TotalSeconds, 1, 120);
        var wrong = code == "123456" ? "654321" : "123456";
        Assert.Equal(PairResult.CodeRejected, await a.PairAddressAsync(IPAddress.Loopback, b.Port, wrong, _deadline.Token));
        Assert.Empty(a.Devices);
        Assert.Empty(b.Devices);
        Assert.Equal(PairResult.Done, await a.PairAddressAsync(IPAddress.Loopback, b.Port, code, _deadline.Token));
        await Until(() => a.Devices.Single().Online && b.Devices.Single().Online);
        Assert.Equal(b.Fingerprint, a.Devices.Single().Fingerprint);
        Assert.Equal("Second", a.Devices.Single().Name);
        Assert.Empty(a.Devices.Single().Allowed);
        Assert.Equal(PairResult.Capacity, await a.PairAddressAsync(IPAddress.Loopback, b.Port, code, _deadline.Token));
        a.Stop();
        a.Start(0, IPAddress.Loopback);
        await Until(() => a.Devices.Single().Online);
        Assert.True(a.Unpair(b.Fingerprint));
        await Until(() => b.Devices.Count == 0);
    }

    [Fact]
    public async Task TypedAddressReconnectsAfterBothHubsRestartWithoutDiscovery()
    {
        var devices = new MyDevices(A, new SilentDiscovery());
        int port;
        using (var a = devices.Hub)
        using (var b = Start(B, "Second"))
        {
            a.Start(0, IPAddress.Loopback);
            port = b.Port;
            Assert.Equal((PairResult.Done, true), await devices.PairAddressAsync(IPAddress.Loopback, port, b.OpenPairing()));
            await Until(() => a.Devices.Single().Online);
        }
        var reopened = new MyDevices(A, new SilentDiscovery());
        using var aAgain = reopened.Hub;
        using var bAgain = new DeviceHub(B, "Second", new SilentDiscovery());
        bAgain.Start(port, IPAddress.Loopback);
        aAgain.Start(0, IPAddress.Loopback);
        await Until(() => aAgain.Devices.Single().Online);
        Assert.True(reopened.Unpair(bAgain.Fingerprint));
        Assert.False(File.Exists(Path.Combine(A, "devices-address.json")));
    }

    [Fact]
    public async Task ClipboardWaitsForMutualConsentAndExchangesBoardChangesOverTheHub()
    {
        using var a = Start(A, "First");
        using var b = Start(B, "Second");
        using var first = new ClipSyncManager(A, a);
        using var second = new ClipSyncManager(B, b);
        Assert.Equal(PairResult.Done, await a.PairAddressAsync(IPAddress.Loopback, b.Port, b.OpenPairing(), _deadline.Token));
        await Until(() => a.Devices.Single().Online && b.Devices.Single().Online);
        Assert.True(a.Allow(b.Fingerprint, "clipboard", true));
        await Until(() => b.Devices.Single().RemoteAllowed.Contains("clipboard"));
        Assert.Equal("First", b.Devices.Single().Name);
        Assert.True(b.Devices.Single().Online);
        Assert.Equal("clipboard", Assert.Single(b.Devices.Single().RemoteAllowed));
        Assert.False(first.Connected);
        Assert.Empty(b.Devices.Single().Active);
        first.AddText("history");
        Assert.Empty(second.Board);
        Assert.True(b.Allow(a.Fingerprint, "pets", true));
        Assert.True(b.Allow(a.Fingerprint, "music", true));
        Assert.True(b.Allow(a.Fingerprint, "clipboard", true));
        await Until(() => second.Board.Any(e => e.Text == "history"));
        Assert.Equal(new[] { "clipboard" }, a.Devices.Single().Active);
        first.AddText("live");
        await Until(() => second.Board.Any(e => e.Text == "live"));
        first.Delete(first.Board.Single(e => e.Text == "history").Id);
        await Until(() => second.Board.Count == 1);
        second.ClearLocal();
        Assert.True(a.Allow(b.Fingerprint, "clipboard", false));
        await Until(() => !second.Connected);
        Assert.True(a.Allow(b.Fingerprint, "clipboard", true));
        await Until(() => second.Connected);
        first.AddText("after clear");
        await Until(() => second.Board.Any(e => e.Text == "after clear"));
        Assert.Equal("after clear", Assert.Single(second.Board).Text);
    }

    [Fact]
    public async Task CatchupSendsLargeImagesIndividuallyOverTheHub()
    {
        ClipConfigStore.Save(A, new ClipSyncConfig { PersistHistory = true });
        ClipConfigStore.SaveHistory(A, new[] { "a", "b" }.Select(id => new ClipEntry
        {
            Id = id, Kind = ClipKind.Image, Image = new byte[13 * 1024 * 1024],
            ImageW = 1, ImageH = 1, CreatedAtUnix = 1,
        }));
        using var a = Start(A, "First");
        using var b = Start(B, "Second");
        using var first = new ClipSyncManager(A, a);
        using var second = new ClipSyncManager(B, b);
        Assert.Equal(PairResult.Done, await a.PairAddressAsync(IPAddress.Loopback, b.Port, b.OpenPairing(), _deadline.Token));
        Assert.True(a.Allow(b.Fingerprint, "clipboard", true));
        Assert.True(b.Allow(a.Fingerprint, "clipboard", true));
        await Until(() => second.Board.Count == 2);
        Assert.All(second.Board, entry => Assert.Equal(13 * 1024 * 1024, entry.Image!.Length));
    }

    [Fact]
    public void MigrationNoticeAppearsOnlyForExistingClipboardProfilesThatHaveNotSeenIt()
    {
        Assert.False(ClipSyncViewModel.NeedsMigrationNotice(new ClipSyncConfig(), seen: false));
        var legacy = new ClipSyncConfig { InstanceId = "legacy" };
        Assert.True(ClipSyncViewModel.NeedsMigrationNotice(legacy, seen: false));
        Assert.False(ClipSyncViewModel.NeedsMigrationNotice(legacy, seen: true));
    }

    private static DeviceHub Start(string root, string name)
    {
        var hub = new DeviceHub(root, name, new SilentDiscovery());
        hub.Start(0, IPAddress.Loopback);
        return hub;
    }

    private async Task Until(Func<bool> done)
    {
        while (!done()) await Task.Delay(25, _deadline.Token);
    }

    public void Dispose()
    {
        _deadline.Dispose();
        if (Directory.Exists(_root)) Directory.Delete(_root, recursive: true);
    }
}
