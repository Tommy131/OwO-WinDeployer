using System.Net;
using OwOWinDeployer.App.Services.Clip;
using OwOWinDeployer.App.Services.Link;
using OwOWinDeployer.App.Services.Infra;
using OwOWinDeployer.App.ViewModels.Clip;
using OwOWinDeployer.App.ViewModels.Link;
using Xunit;

namespace OwOWinDeployer.App.Tests;

public sealed class MyDevicesTests : IDisposable
{
    [Fact]
    public void InputConsentIsSavedOnlyAfterApprovalAndRemembered()
    {
        var settings = new AppSettings();
        AppSettings? reloaded = null;
        Assert.False(InputShareViewModel.ConfirmOnce(settings, "a", () => false, _ => throw new InvalidOperationException()));
        Assert.Null(settings.InputSharingConsentPeer);
        Assert.True(InputShareViewModel.ConfirmOnce(settings, "a", () => true, value =>
            reloaded = System.Text.Json.JsonSerializer.Deserialize<AppSettings>(System.Text.Json.JsonSerializer.Serialize(value))));
        Assert.NotNull(reloaded);
        Assert.True(InputShareViewModel.ConfirmOnce(reloaded, "a", () => throw new InvalidOperationException(),
            _ => throw new InvalidOperationException()));
        // Another computer is a new decision.
        Assert.False(InputShareViewModel.ConfirmOnce(reloaded, "b", () => false, _ => { }));
        Assert.Equal("a", reloaded.InputSharingConsentPeer);
    }

    [Fact]
    public void FailedInputConsentSaveLeavesConfirmationPending()
    {
        var settings = new AppSettings();
        Assert.Throws<IOException>(() => InputShareViewModel.ConfirmOnce(settings, "a", () => true, _ => throw new IOException()));
        Assert.Null(settings.InputSharingConsentPeer);
    }

    [Theory]
    [InlineData(false, false, "clip.board.disabled", null, true)]
    [InlineData(false, true, "devices.clipWaiting", null, false)]
    [InlineData(true, true, "clip.board.empty.title", "clip.board.empty", false)]
    public void ClipboardEmptyStateFollowsSharing(bool running, bool allowed, string title, string? hint, bool canEnable)
        => Assert.Equal((title, hint, canEnable), ClipBoardViewModel.BoardEmptyState(running, allowed));

    [Fact]
    public void NetworkCategoriesOfThisComputerCanBeRead()
    {
        // The real Windows interface: a wrong call here once emptied the whole page.
        var adapters = System.Net.NetworkInformation.NetworkInterface.GetAllNetworkInterfaces()
            .Select(n => Guid.TryParse(n.Id, out var id) ? id : Guid.Empty).ToHashSet();
        var categories = DeviceNetworkSnapshot.Categories();
        Assert.All(categories, c => { Assert.Contains(c.Key, adapters); Assert.True(Enum.IsDefined(c.Value)); });
        Assert.NotNull(DeviceNetworkSnapshot.Read().Addresses);
    }

    [Fact]
    public void NetworkWarningFollowsTheShownAddresses()
    {
        var physical = Guid.NewGuid();
        var virtualNic = Guid.NewGuid();
        var categories = new Dictionary<Guid, DeviceNetworkCategory>
        {
            [physical] = DeviceNetworkCategory.Private,
            [virtualNic] = DeviceNetworkCategory.Public,
        };
        var snapshot = DeviceNetworkSnapshot.Select(
            [("192.168.197.1", false, virtualNic), ("192.168.0.10", true, physical)], categories);
        Assert.Equal("192.168.0.10", Assert.Single(snapshot.Addresses));
        Assert.False(snapshot.HasPublic);

        snapshot = DeviceNetworkSnapshot.Select([("192.168.137.1", false, virtualNic)], categories);
        Assert.Equal("192.168.137.1", Assert.Single(snapshot.Addresses));
        Assert.True(snapshot.HasPublic);
        Assert.False(DeviceNetworkSnapshot.Select([("192.168.0.10", true, Guid.NewGuid())], categories).HasPublic);
    }

    private sealed class FirewallClock : TimeProvider
    {
        public long Seconds;
        public override long TimestampFrequency => 1;
        public override long GetTimestamp() => Seconds;
    }

    [Fact]
    public void FirewallCardReturnsOnlyAfterThePairedPeerHasBeenOfflineForThirtySeconds()
    {
        var clock = new FirewallClock();
        var state = new DeviceFirewallState(clock);
        var peer = new LinkDevice("peer", "Computer", true, [], [], []);
        Assert.False(state.Update(false, null));
        Assert.True(state.Update(true, null));
        Assert.False(state.Update(true, peer));
        Assert.False(state.Update(true, peer with { Online = false }));
        clock.Seconds = 29;
        Assert.False(state.Update(true, peer with { Online = false }));
        clock.Seconds = 30;
        Assert.True(state.Update(true, peer with { Online = false }));
        Assert.False(state.Update(true, peer));
        Assert.False(state.Update(true, peer with { Online = false }));
        clock.Seconds = 60;
        Assert.True(state.Update(true, peer with { Online = false }));
        Assert.False(state.Update(false, peer with { Online = false }));
    }

    [Fact]
    public void FirewallScriptScopesBlockCleanupAndVerifiesEffectivePrivateRules()
    {
        var script = MyDevices.FirewallScript(@"C:\Apps\Deployer.exe");
        Assert.Contains("ExpandEnvironmentVariables([string]$filter.Program)", script);
        Assert.Contains("[IO.Path]::GetFullPath($candidate)", script);
        Assert.Contains("[StringComparison]::OrdinalIgnoreCase", script);
        Assert.Contains("$_.Direction -eq 'Inbound' -and $_.Action -eq 'Block'", script);
        Assert.Contains("$_.Enabled -eq 'True' -and (Test-ThisProgram $_)", script);
        Assert.Contains("Find-ProgramBlocks (Get-NetFirewallRule -PolicyStore PersistentStore)", script);
        Assert.Contains("Disable-NetFirewallRule -InputObject $rule", script);
        Assert.Contains("!(Test-ThisProgram $rule)) { throw 'Firewall rule name conflict' }", script);
        Assert.Contains("Get-NetFirewallRule -PolicyStore ActiveStore", script);
        Assert.Contains("Find-ProgramBlocks $activeRules", script);
        Assert.Contains("Test-DeviceRule 'OwOWinDeployer-MyDevices-TCP' TCP 6 47830", script);
        Assert.Contains("Test-DeviceRule 'OwOWinDeployer-MyDevices-UDP' UDP 17 47831", script);
        Assert.Contains("throw 'Private firewall rules are not effective'", script);
        Assert.Contains("-Profile Private", script);
        Assert.DoesNotContain("-Profile Public", script);
        Assert.DoesNotContain("-Profile Domain", script);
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
        var created = 0;
        var ownerThread = Environment.CurrentManagedThreadId;
        using var devices = new MyDevices(A, new SilentDiscovery(), hub =>
        {
            Assert.Equal(ownerThread, Environment.CurrentManagedThreadId);
            Assert.Equal(0, hub.Port);
            created++;
        });
        devices.Apply(new AppSettings().MyDevicesEnabled, port: 0);
        Assert.False(devices.Running);
        Assert.Null(devices.Hub);
        Assert.False(Directory.Exists(A));
        devices.Apply(true, port: 0);
        var hub = Assert.IsType<DeviceHub>(devices.Hub);
        devices.Apply(true, port: 0);
        Assert.Same(hub, devices.Hub);
        Assert.Equal(1, created);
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
        await Until(() => !b.Devices.Single().Online);
        a.Start(0, IPAddress.Loopback);
        // Both have to hold the new connection: one that only this side has accepted cannot carry the notice (docs/TODO.md).
        await Until(() => a.Devices.Single().Online && b.Devices.Single().Online);
        Assert.True(a.Unpair(b.Fingerprint));
        await Until(() => b.Devices.Count == 0);
    }

    /// <summary>Unpaired while the other computer is off: it learns that when it comes back, and can be paired again.</summary>
    [Fact]
    public async Task UnpairedWhileTheOtherWasOffline_IsToldOnItsReturn()
    {
        using var a = Start(A, "First");
        using var b = Start(B, "Second");
        Assert.Equal(PairResult.Done, await b.PairAddressAsync(IPAddress.Loopback, a.Port, a.OpenPairing(), _deadline.Token));
        await Until(() => a.Devices.Single().Online && b.Devices.Single().Online);
        b.Stop();
        await Until(() => !a.Devices.Single().Online);
        Assert.True(a.Unpair(b.Fingerprint));
        Assert.Single(b.Devices);
        b.Start(0, IPAddress.Loopback);
        await Until(() => b.Devices.Count == 0);

        Assert.Equal(PairResult.Done, await b.PairAddressAsync(IPAddress.Loopback, a.Port, a.OpenPairing(), _deadline.Token));
        await Until(() => a.Devices.Single().Online && b.Devices.Single().Online);
    }

    [Fact]
    public async Task TypedAddressReconnectsAfterBothHubsRestartWithoutDiscovery()
    {
        var devices = new MyDevices(A, new SilentDiscovery());
        int port;
        devices.Apply(true, port: 0);
        using (var a = Assert.IsType<DeviceHub>(devices.Hub))
        using (var b = Start(B, "Second"))
        {
            port = b.Port;
            Assert.Equal((PairResult.Done, true), await devices.PairAddressAsync(IPAddress.Loopback, port, b.OpenPairing()));
            await Until(() => a.Devices.Single().Online);
        }
        var reopened = new MyDevices(A, new SilentDiscovery());
        reopened.Apply(true, port: 0);
        using var aAgain = Assert.IsType<DeviceHub>(reopened.Hub);
        using var bAgain = new DeviceHub(B, "Second", new SilentDiscovery());
        bAgain.Start(port, IPAddress.Loopback);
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
        first.AddText("before consent");
        Assert.Empty(first.Board);
        Assert.Empty(second.Board);
        Assert.True(b.Allow(a.Fingerprint, "pets", true));
        Assert.True(b.Allow(a.Fingerprint, "music", true));
        Assert.True(b.Allow(a.Fingerprint, "clipboard", true));
        await Until(() => first.Running && second.Running);
        first.AddText("history");
        await Until(() => second.Board.Any(e => e.Text == "history"));
        Assert.DoesNotContain(second.Board, entry => entry.Text == "before consent");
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

    [Theory]
    [InlineData(false)]
    [InlineData(true)]
    public async Task RePairNeverSharesPreviousBoardAndKeepsSavedHistory(bool persist)
    {
        ClipConfigStore.Save(A, new ClipSyncConfig { PersistHistory = persist });
        using var a = Start(A, "First");
        using var b = Start(B, "Second");
        using var c = Start(Path.Combine(_root, "c"), "Third");
        using var first = new ClipSyncManager(A, a);
        using var third = new ClipSyncManager(Path.Combine(_root, "board-c"), c);
        await Agree(a, b);
        await Until(() => first.Running);
        first.AddText("previous");
        Assert.True(a.Allow(b.Fingerprint, "clipboard", false));
        await Until(() => !first.Running && first.Board.Count == (persist ? 1 : 0));
        Assert.True(a.Unpair(b.Fingerprint));
        await Agree(a, c);
        await Until(() => first.Running && third.Running);
        first.AddText("new");
        await Until(() => third.Board.Any(e => e.Text == "new"));
        Assert.Equal("new", Assert.Single(third.Board).Text);
        if (persist)
        {
            using var reloaded = new ClipSyncManager(A);
            Assert.Contains(reloaded.Board, e => e.Text == "previous");
        }
    }

    [Fact]
    public async Task AgreedClipboardCapturesAcrossRestartWhilePeerIsOffline()
    {
        using var devices = new MyDevices(A, new SilentDiscovery());
        devices.Apply(true, port: 0);
        var a = Assert.IsType<DeviceHub>(devices.Hub);
        using var b = Start(B, "Second");
        var port = b.Port;
        Assert.Equal((PairResult.Done, true), await devices.PairAddressAsync(IPAddress.Loopback, port, b.OpenPairing()));
        Assert.True(a.Allow(b.Fingerprint, "clipboard", true));
        Assert.True(b.Allow(a.Fingerprint, "clipboard", true));
        await Until(() => a.Devices.Single().ClipboardGrant != Guid.Empty && b.Devices.Single().ClipboardGrant != Guid.Empty);
        b.Stop();
        devices.Dispose();

        using var restarted = new MyDevices(A, new SilentDiscovery());
        restarted.Apply(true, port: 0);
        using var first = new ClipSyncManager(A, restarted.Hub);
        using var second = new ClipSyncManager(B, b);
        Assert.True(first.Running);
        Assert.False(first.Connected);
        first.AddText("offline copy");
        b.Start(port, IPAddress.Loopback);
        await Until(() => second.Board.Any(e => e.Text == "offline copy"));
    }

    [Fact]
    public void IdentityFailureLeavesHubUncreatedAndCanBeRetried()
    {
        var blocked = Path.Combine(A, "devices.dat");
        Directory.CreateDirectory(blocked);
        using var devices = new MyDevices(A, new SilentDiscovery());
        devices.Apply(false);
        Assert.Null(devices.Hub);
        Assert.Throws<UnauthorizedAccessException>(() => devices.Apply(true, port: 0));
        Assert.Null(devices.Hub);
        Directory.Delete(blocked);
        devices.Apply(true, port: 0);
        Assert.True(devices.Running);
    }

    [Theory]
    [InlineData(true)]
    [InlineData(false)]
    [InlineData(null)]
    public void DisabledFeatureShowsNeutralTextRegardlessOfPeer(bool? remote)
        => Assert.Equal("devices.consentOff", ViewModels.Link.MyDevicesViewModel.ConsentKey(false, remote));

    [Fact]
    public void FirewallScriptDoublesStraightAndSmartApostrophes()
    {
        const string quotes = "'\u2018\u2019\u201A\u201B";
        var script = MyDevices.FirewallScript(@"C:\Test" + quotes + @"\OwO.exe");
        Assert.Contains("$program='C:\\Test" + string.Concat(quotes.Select(c => new string(c, 2))) + "\\OwO.exe';", script);
    }

    private async Task Agree(DeviceHub a, DeviceHub b)
    {
        Assert.Equal(PairResult.Done, await a.PairAddressAsync(IPAddress.Loopback, b.Port, b.OpenPairing(), _deadline.Token));
        Assert.True(a.Allow(b.Fingerprint, "clipboard", true));
        Assert.True(b.Allow(a.Fingerprint, "clipboard", true));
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
