using System.Net;
using System.Net.Sockets;
using System.Security.AccessControl;
using System.Security.Principal;
using System.Text;
using OwOWinDeployer.App.Services.Fleet;
using OwOWinDeployer.App.Services.Infra;
using OwOWinDeployer.App.ViewModels.Fleet;
using OwOWinDeployer.Core;
using OwOWinDeployer.Core.Engine;
using OwOWinDeployer.Core.Engine.Installers;
using OwOWinDeployer.Core.Models;
using Xunit;

namespace OwOWinDeployer.App.Tests;

/// <summary>Controller and managed computer over loopback, with an installer that installs nothing.</summary>
public sealed class FleetTests : IDisposable
{
    private readonly string _dir = Directory.CreateTempSubdirectory("owo-fleet-").FullName;
    private readonly CancellationTokenSource _stop = new();
    private readonly List<IDisposable> _open = new();

    public void Dispose()
    {
        _stop.Cancel();
        foreach (var d in _open) d.Dispose();
        try { Directory.Delete(_dir, true); } catch (IOException) { } catch (UnauthorizedAccessException) { }
    }

    private static Catalog SampleCatalog() => CatalogLoaderFrom("""
        { "items": [
          { "id": "git", "name": "Git", "install": { "method": "winget", "id": "Git.Git" } },
          { "id": "gh", "name": "GitHub CLI", "depends": ["git"], "install": { "method": "winget", "id": "GitHub.cli" } },
          { "id": "broken", "name": "Broken", "install": { "method": "winget", "id": "No.Such" } },
          { "id": "host", "name": "Host", "install": { "method": "github-setup", "repo": "a/b" } },
          { "id": "needs-host", "name": "Needs host", "depends": ["host"], "install": { "method": "winget", "id": "X.Y" } }
        ] }
        """);

    private static Catalog CatalogLoaderFrom(string json)
        => System.Text.Json.JsonSerializer.Deserialize<Catalog>(json, CatalogLoader.Json)!;

    private sealed class FakeInstaller : IFleetInstaller
    {
        public readonly List<string> Installed = new();
        public readonly Dictionary<string, string?> Versions = new();
        public string? AlreadyThere;
        public string? FoundByWinget;
        public TaskCompletionSource? Hold;

        public Task<List<PlanItem>> PlanAsync(IEnumerable<CatalogItem> items, PathResolver paths)
            => Task.FromResult(items.Select(i => new PlanItem
            {
                Item = i, Status = i.Id == AlreadyThere ? PlanStatus.Installed : PlanStatus.ToInstall,
            }).ToList());

        public async Task ApplyAsync(List<PlanItem> plan, EngineContext ctx, Action<PlanItem> onStart, Action<RunResult> onDone)
        {
            foreach (var p in plan)
            {
                if (p.Status == PlanStatus.Installed)
                {
                    onDone(new RunResult { Item = p.Item, Status = StepStatus.Skipped, Message = "already installed" });
                    continue;
                }
                onStart(p);
                Versions[p.Item.Id] = p.Item.Version;
                if (Hold != null) await Hold.Task;
                if (p.Item.Id == FoundByWinget)
                {
                    onDone(new RunResult { Item = p.Item, Status = StepStatus.Skipped, Message = "winget exit -1978335189" });
                    continue;
                }
                var fail = p.Item.Id == "broken";
                if (!fail) Installed.Add(p.Item.Id);
                onDone(new RunResult { Item = p.Item, Status = fail ? StepStatus.Failed : StepStatus.Ok });
            }
        }
    }

    private FleetController Controller(string name = "controller")
    {
        var c = new FleetController(Path.Combine(_dir, name), name);
        _open.Add(c);
        c.Start(port: 0, discoverable: false);
        return c;
    }

    private (FleetAgent Agent, FakeInstaller Installer) Agent(string name = "agent")
    {
        var installer = new FakeInstaller();
        var agent = new FleetAgent(new FleetAgentOptions
        {
            StateDir = Path.Combine(_dir, name), DeviceName = name, LoadCatalog = SampleCatalog, RepoRoot = _dir,
            Installer = installer, TakeOwnershipOfRoot = false,
        });
        _open.Add(agent);
        return (agent, installer);
    }

    /// <summary>A computer that loses power sends nothing; loopback can't imitate that, so look at both sockets.</summary>
    [Fact]
    public async Task BothEnds_AskWindowsToNoticeADeadPeer()
    {
        using var one = FleetIdentity.LoadOrCreate(Path.Combine(_dir, "one", "identity.bin"));
        using var two = FleetIdentity.LoadOrCreate(Path.Combine(_dir, "two", "identity.bin"));
        var listener = new TcpListener(IPAddress.Loopback, 0);
        listener.Start();
        var dialled = FleetLink.ConnectAsync("127.0.0.1", ((IPEndPoint)listener.LocalEndpoint).Port, one, _stop.Token);
        using var accepted = await FleetLink.AcceptAsync(await listener.AcceptTcpClientAsync(), two, _stop.Token);
        using var made = await dialled;
        listener.Stop();
        foreach (var link in new[] { made, accepted })
        {
            var socket = ((TcpClient)typeof(FleetLink).GetField("_client", System.Reflection.BindingFlags.NonPublic | System.Reflection.BindingFlags.Instance)!.GetValue(link)!).Client;
            int Option(SocketOptionLevel level, SocketOptionName name) => (int)socket.GetSocketOption(level, name)!;
            Assert.NotEqual(0, Option(SocketOptionLevel.Socket, SocketOptionName.KeepAlive));
            Assert.InRange(Option(SocketOptionLevel.Tcp, SocketOptionName.TcpKeepAliveTime)
                + Option(SocketOptionLevel.Tcp, SocketOptionName.TcpKeepAliveInterval) * Option(SocketOptionLevel.Tcp, SocketOptionName.TcpKeepAliveRetryCount), 1, 90);
        }
    }

    private void Connect(FleetAgent agent, int port) => _ = Task.Run(() => agent.ServeAsync("127.0.0.1", port, _stop.Token));

    private static async Task<T> Until<T>(Func<T?> look, string what) where T : class
    {
        for (var i = 0; i < 400; i++)
        {
            if (look() is { } found) return found;
            await Task.Delay(25);
        }
        throw new TimeoutException(what);
    }

    private static Task<FleetDevice> Seen(FleetController c, Func<FleetDevice, bool>? that = null)
        => Until(() => c.Devices.FirstOrDefault(d => d.Online && (that?.Invoke(d) ?? true)), "no device");

    private static string Wrong(string code) => code == "000000" ? "000001" : "000000";

    private async Task<(FleetController, FleetAgent, FakeInstaller, FleetDevice)> Paired()
    {
        var controller = Controller();
        var (agent, installer) = Agent();
        Connect(agent, controller.Port);
        var device = await Seen(controller);
        Assert.True(await controller.PairAsync(device, agent.PairingCode!));
        await Until(() => agent.IsPaired ? agent : null, "agent not paired");
        return (controller, agent, installer, device);
    }

    [Fact]
    public async Task PairsOnlyWithTheCodeOnTheScreen()
    {
        var controller = Controller();
        var (agent, _) = Agent();
        Connect(agent, controller.Port);
        var device = await Seen(controller);

        Assert.False(await controller.PairAsync(device, Wrong(agent.PairingCode!)));
        Assert.False(agent.IsPaired);
        Assert.False(device.Paired);

        Assert.True(await controller.PairAsync(device, agent.PairingCode!));
        await Until(() => agent.IsPaired ? agent : null, "agent not paired");
        Assert.Null(agent.PairingCode);
        Assert.Equal("controller", agent.ControllerName);
    }

    [Fact]
    public async Task FiveWrongCodesClosePairing()
    {
        var controller = Controller();
        var (agent, _) = Agent();
        Connect(agent, controller.Port);
        var device = await Seen(controller);
        var code = agent.PairingCode!;

        for (var i = 0; i < 5; i++) Assert.False(await controller.PairAsync(device, Wrong(code)));

        Assert.Null(agent.PairingCode);
        Assert.False(await controller.PairAsync(device, code));
        Assert.False(agent.IsPaired);
        agent.OpenPairing();
        Assert.NotNull(agent.PairingCode);
    }

    [Fact]
    public async Task ReconnectsWithoutACode_AndAnotherControllerIsTurnedAway()
    {
        var (controller, agent, _, device) = await Paired();
        controller.Stop();
        await Until(() => agent.Connected ? null : agent, "still connected");

        controller.Start(port: 0, discoverable: false);
        Connect(agent, controller.Port);
        var again = await Seen(controller, d => d.Paired);
        Assert.Equal(device.Fingerprint, again.Fingerprint);

        var stranger = Controller("stranger");
        await agent.ServeAsync("127.0.0.1", stranger.Port, _stop.Token);   // returns: wrong key
        Assert.DoesNotContain(stranger.Devices, d => d.Paired);
        Assert.Equal("controller", agent.ControllerName);
    }

    [Fact]
    public async Task ARelayWithItsOwnCertificatesCannotPair()
    {
        var controller = Controller();
        var (agent, _) = Agent();
        using var relayKey = FleetIdentity.LoadOrCreate(Path.Combine(_dir, "relay.bin"));
        var listener = new TcpListener(IPAddress.Loopback, 0);
        listener.Start();
        _ = Task.Run(async () =>
        {
            using var fromAgent = await FleetLink.AcceptAsync(await listener.AcceptTcpClientAsync(), relayKey, _stop.Token);
            using var toController = await FleetLink.ConnectAsync("127.0.0.1", controller.Port, relayKey, _stop.Token);
            async Task Pump(FleetLink from, FleetLink to)
            {
                while (await from.ReadAsync(FleetWire.MaxMessage, _stop.Token) is { } m) await to.SendAsync(m, _stop.Token);
            }
            await Task.WhenAny(Pump(fromAgent, toController), Pump(toController, fromAgent));
        });
        Connect(agent, ((IPEndPoint)listener.LocalEndpoint).Port);
        var device = await Seen(controller);

        Assert.False(await controller.PairAsync(device, agent.PairingCode!));
        Assert.False(agent.IsPaired);
        listener.Stop();
    }

    [Fact]
    public async Task AnUnpairedControllerCannotStartAnInstall()
    {
        var controller = Controller();
        var (agent, installer) = Agent();
        Connect(agent, controller.Port);
        var device = await Seen(controller);

        await Assert.ThrowsAsync<InvalidOperationException>(() => controller.RunAsync(device, ["git"], null, true));

        // ...and a controller that skips that check gets cut off.
        using var key = FleetIdentity.LoadOrCreate(Path.Combine(_dir, "rogue.bin"));
        var listener = new TcpListener(IPAddress.Loopback, 0);
        listener.Start();
        var serving = agent.ServeAsync("127.0.0.1", ((IPEndPoint)listener.LocalEndpoint).Port, _stop.Token);
        using var rogue = await FleetLink.AcceptAsync(await listener.AcceptTcpClientAsync(), key, _stop.Token);
        await rogue.ReadAsync(FleetWire.MaxUntrusted, _stop.Token);
        await rogue.SendAsync(new FleetMessage { Kind = FleetKind.Run, RunId = "x", Ids = ["git"] });
        await serving.WaitAsync(TimeSpan.FromSeconds(10));
        listener.Stop();
        Assert.Empty(installer.Installed);
    }

    [Fact]
    public async Task InstallsWhatTheCatalogAllows_AndReportsEachItem()
    {
        var (controller, _, installer, device) = await Paired();
        string[] ids = ["gh", "broken", "host", "needs-host", "nope"];

        var (plan, problem) = await controller.PlanAsync(device, ids, null, true);
        Assert.Null(problem);
        Assert.Equal(FleetItemStatus.ToInstall, plan.Single(i => i.Id == "git").Status);   // pulled in by gh
        Assert.All(plan.Where(i => i.Id is "host" or "needs-host" or "nope"), i => Assert.Equal(FleetItemStatus.Blocked, i.Status));
        Assert.Empty(installer.Installed);

        await controller.RunAsync(device, ids, null, true);
        await Until(() => !device.Running ? device : null, "run not finished");

        Assert.Equal(["git", "gh"], installer.Installed);

        installer.FoundByWinget = "git";   // detection missed it; winget says it is there
        await controller.RunAsync(device, ["git"], null, true);
        await Until(() => !device.Running ? device : null, "second run not finished");
        Assert.Equal(FleetItemStatus.Installed, device.Items.Single().Status);
        installer.FoundByWinget = null;
        await controller.RunAsync(device, ids, null, true);
        await Until(() => !device.Running ? device : null, "third run not finished");
        Assert.Equal(FleetItemStatus.Ok, device.Items.Single(i => i.Id == "gh").Status);
        Assert.Equal(FleetItemStatus.Failed, device.Items.Single(i => i.Id == "broken").Status);
        Assert.True(device.Took > TimeSpan.Zero);
    }

    [Fact]
    public async Task AChosenVersionIsInstalled_AndABadOneIsBlockedNotReplaced()
    {
        var (controller, _, installer, device) = await Paired();
        installer.AlreadyThere = "broken";
        var versions = new Dictionary<string, string> { ["gh"] = "2.40.1", ["broken"] = "1.0", ["needs-host"] = "1" };

        await controller.RunAsync(device, ["gh", "broken"], null, true, versions);
        await Until(() => !device.Running ? device : null, "run not finished");
        Assert.Equal("2.40.1", installer.Versions["gh"]);
        Assert.Null(installer.Versions["git"]);                                    // not chosen: the newest
        Assert.Equal("2.40.1", device.Items.Single(i => i.Id == "gh").Version);
        var kept = device.Items.Single(i => i.Id == "broken");
        Assert.Equal((FleetItemStatus.Installed, "fleet.why.keeps"), (kept.Status, kept.Message));

        var (plan, _) = await controller.PlanAsync(device, ["gh"], null, true, new() { ["git"] = "--override calc" });
        Assert.All(plan, i => Assert.Equal(FleetItemStatus.Blocked, i.Status));    // gh depends on git
        Assert.Equal("fleet.why.version", plan.Single(i => i.Id == "git").Message);
    }

    [Fact]
    public async Task AnAgentThatWouldIgnoreVersionsIsNotAskedToInstall()
    {
        var (controller, _, installer, device) = await Paired();
        device.TakesVersions = false;
        await Assert.ThrowsAsync<InvalidOperationException>(() => controller.RunAsync(device, ["gh"], null, true, new() { ["gh"] = "2.0" }));
        Assert.False(device.Running);
        Assert.Empty(installer.Installed);
    }

    [Theory]
    [InlineData("py314_26.10.0-0", true)]
    [InlineData("17.0.12 (LTS)", true)]
    [InlineData("-1.0", false)]
    [InlineData("1.0\n", false)]
    [InlineData("1.0\" --silent", false)]
    [InlineData("1.0;calc", false)]
    [InlineData("", false)]
    public void VersionRules(string text, bool ok) => Assert.Equal(ok, FleetPolicy.IsVersion(text));

    [Fact]
    public async Task ARunGoesOnWithoutTheController_AndIsReportedAfterReconnecting()
    {
        var (controller, agent, installer, device) = await Paired();
        installer.Hold = new TaskCompletionSource();
        await controller.RunAsync(device, ["git"], null, true);
        await Until(() => agent.Running ? agent : null, "not started");

        controller.Stop();
        await Until(() => agent.Connected ? null : agent, "still connected");
        installer.Hold.SetResult();
        await Until(() => agent.Running ? null : agent, "still running");

        controller.Start(port: 0, discoverable: false);
        Connect(agent, controller.Port);
        await Until(() => !device.Running ? device : null, "no report");
        Assert.Equal(FleetItemStatus.Ok, device.Items.Single().Status);
    }

    [Fact]
    public async Task AnInstallRootIsUsedPerApp_OrRefusedOutright()
    {
        var (controller, _, installer, device) = await Paired();
        var root = Path.Combine(_dir, "apps");

        var (plan, problem) = await controller.PlanAsync(device, ["git"], root, true);
        Assert.Null(problem);
        Assert.Equal(Path.Combine(root, "Git"), plan.Single().Location);

        var (_, refused) = await controller.PlanAsync(device, ["git"], @"\\server\share\apps", true);
        Assert.Equal("fleet.root.path", refused);
        await controller.RunAsync(device, ["git"], @"C:\Windows\Apps", true);
        await Until(() => !device.Running ? device : null, "run not finished");
        Assert.Equal("fleet.root.system", device.Error);
        Assert.Empty(installer.Installed);
    }

    [Fact]
    public async Task TheListShowsTheVersionsThatWillReallyBeInstalled()
    {
        var catalog = SampleCatalog();
        catalog.Items.Single(i => i.Id == "broken").Version = "2.4";   // picked on the detail page
        var rows = FleetPickRow.Build(catalog, ["gh", "broken", "host"]);

        Assert.True(rows[0].Blocked);                                  // host: shown first, no version
        Assert.Equal("", rows[0].Version);
        Assert.Equal("2.4", rows.Single(r => r.Name == "Broken").Version);   // chosen: not looked up

        await FleetPickRow.LoadVersionsAsync(rows, id => Task.FromResult<IReadOnlyList<string>>(id == "GitHub.cli" ? ["2.90", "2.89"] : []), default);
        Assert.Equal("2.90", rows.Single(r => r.Name == "GitHub CLI").Version);
        var git = rows.Single(r => r.Name == "Git");                   // a dependency, and winget has no answer
        Assert.True(git.HasNote);
        Assert.Equal(OwOWinDeployer.Core.I18n.Localizer.T("fleet.list.latest"), git.Version);
    }

    [Fact]
    public void SomethingLeftOutButStillNeededSaysSo()
    {
        var rows = FleetPickRow.Build(SampleCatalog(), ["gh", "git"]);
        var git = rows.Single(r => r.Id == "git");
        Assert.False(git.HasNote);
        git.OnKeep = _ => git.Needed = true;   // gh still depends on it
        git.Keep = false;
        Assert.False(git.Keep);
        Assert.True(git.HasNote);
        git.Needed = false;                    // gh went as well
        Assert.False(git.HasNote);

        var dependency = FleetPickRow.Build(SampleCatalog(), ["gh"]).Single(r => r.Id == "git");
        Assert.False(dependency.CanDrop);
        dependency.Keep = false;               // no effect: it comes and goes with gh
        Assert.True(dependency.Keep);
        dependency.Needed = false;
        Assert.False(dependency.Keep);
    }

    [Fact]
    public void ThePairingCodeTakesDigitsAndIsSentOnce()
    {
        var sent = new List<string>();
        var row = new FleetDeviceRow(new FleetDevice { Fingerprint = "x" }, () => { }, r => sent.Add(r.Code));
        row.Code = "12a";
        Assert.Equal("12", row.Code);
        Assert.Equal(2, row.CodeCells.ToList().FindIndex(c => c.IsNext));
        Assert.Empty(sent);
        row.Code = "123 4567";
        Assert.Equal(["123456"], sent);
        row.Code = "1234567";                  // a seventh key changes nothing
        Assert.Single(sent);
    }

    [Fact]
    public async Task ARunThatNeverReachedTheComputerIsNotShownAsRunning()
    {
        var (controller, agent, _, device) = await Paired();
        controller.Stop();
        await Until(() => agent.Connected ? null : agent, "still connected");
        await Until(() => device.Online ? null : device, "still online");

        await Assert.ThrowsAsync<IOException>(() => controller.RunAsync(device, ["git"], null, true));
        Assert.False(device.Running);
        Assert.Null(device.RunId);
    }

    private static FleetReport.Data Sample(params FleetReportDevice[] devices)
        => new("OPS", new DateTime(2026, 1, 2, 3, 4, 0), new DateTime(2026, 1, 2, 3, 9, 5), true, devices);

    private static FleetReportDevice Computer(string name, params FleetItem[] items) => new(name, "10.0.0.1", null, TimeSpan.FromSeconds(65), false, null, items);

    [Fact]
    public void TheReportShowsTextFromOtherComputersAsText()
    {
        var html = FleetReport.ToHtml(Sample(Computer("<script>alert(1)</script>",
            new FleetItem { Id = "x", Name = "<img src=x>", Status = FleetItemStatus.Failed, Message = "\"><b>boom</b>", Version = "<i>1" })), UiStyle.Clear, dark: true);
        Assert.DoesNotContain("<script", html);
        Assert.DoesNotContain("<img", html);
        Assert.DoesNotContain("<b>boom", html);
        Assert.DoesNotContain("<i>1", html);
        Assert.Contains("default-src 'none'", html);
        Assert.DoesNotContain("http://", html);
        Assert.DoesNotContain("https://", html);
    }

    [Theory]
    [InlineData(UiStyle.Classic, false)]
    [InlineData(UiStyle.Classic, true)]
    [InlineData(UiStyle.Clear, false)]
    [InlineData(UiStyle.Clear, true)]
    public void TheReportWearsTheChosenLook_AndDefinesEveryColourItUses(UiStyle style, bool dark)
    {
        var html = FleetReport.ToHtml(Sample(Computer("A", new FleetItem { Id = "git", Name = "Git", Status = FleetItemStatus.Ok })), style, dark);
        var accent = (style == UiStyle.Clear ? Skin.Clear : Skin.Classic).Single(c => c.Key == "Accent");
        Assert.Contains($":root{{", html);
        Assert.Contains($"--Accent:{(dark ? accent.Dark : accent.Light)};", html);
        foreach (System.Text.RegularExpressions.Match use in System.Text.RegularExpressions.Regex.Matches(html, @"var\((--[\w]+)\)"))
            Assert.Contains(use.Groups[1].Value + ":", html);
    }

    [Fact]
    public void AHundredPercentMeansNothingIsMissing()
    {
        var items = Enumerable.Range(0, 300).Select(i => new FleetItem { Id = "p" + i, Name = "P" + i, Status = i == 0 ? FleetItemStatus.Failed : FleetItemStatus.Ok }).ToArray();
        Assert.Contains("<b>99%</b>", FleetReport.ToHtml(Sample(Computer("A", items)), UiStyle.Classic, false));
        Assert.False(Computer("A", items).Complete);
        Assert.True(Computer("A", items[1..]).Complete);
    }

    [Fact]
    public void InstallRootRules()
    {
        string? Check(string root, params string[] used) => FleetPolicy.CheckInstallRoot(root, [@"C:\Program Files\OwO"], used, d => d != @"E:\");

        Assert.Null(Check(Path.Combine(_dir, "fresh")));
        foreach (var bad in new[] { "apps", @"C:\", @"\\?\C:\apps", @"D:\a\..\b", @"D:\%TEMP%", @"D:\${DevRoot}", @"C:\Windows.", "D:/apps", @"D:\a:b" })
            Assert.Equal("fleet.root.path", Check(bad));
        Assert.Equal("fleet.root.drive", Check(@"E:\apps"));
        Assert.Equal("fleet.root.system", Check(@"C:\Windows\System32\x"));
        Assert.Equal("fleet.root.system", Check(@"C:\Program Files\OwO\x"));
        Assert.Equal("fleet.root.system", Check(@"C:\Program Files"));

        var full = Directory.CreateDirectory(Path.Combine(_dir, "full")).FullName;
        File.WriteAllText(Path.Combine(full, "a.txt"), "x");
        Assert.Equal("fleet.root.notEmpty", Check(full));
        Assert.Null(Check(full, full));   // prepared by us before
    }

    [Fact]
    public void InstallRootNameChecksWithoutLocalDisk()
    {
        Assert.Equal("fleet.need.root", FleetPolicy.CheckInstallRootName(""));
        Assert.Equal("fleet.need.root", FleetPolicy.CheckInstallRootName("   "));
        foreach (var bad in new[] { @"\\server\share\apps", @"C:\", @"D:", "apps", "D:/apps", @"D:\a\..\b", @"C:\Windows.", @"D:\%TEMP%" })
            Assert.Equal("fleet.root.path", FleetPolicy.CheckInstallRootName(bad));
        Assert.Equal("fleet.root.system", FleetPolicy.CheckInstallRootName(@"C:\Windows"));
        Assert.Equal("fleet.root.system", FleetPolicy.CheckInstallRootName(@"C:\Windows\Apps"));
        Assert.Equal("fleet.root.system", FleetPolicy.CheckInstallRootName(@"C:\Program Files"));
        // A drive or folder that does not exist on the controller is still allowed for managed computers.
        Assert.Null(FleetPolicy.CheckInstallRootName(@"Z:\ManagedApps"));
        Assert.Null(FleetPolicy.CheckInstallRootName(@"  Z:\ManagedApps  "));
    }

    [Fact]
    public void LocationPanel_ValidatesOnDone_AndRevertsOnCancel()
    {
        var vm = new FleetViewModel();
        var focusCount = 0;
        vm.FocusInstallRootRequested += () => focusCount++;

        // Open, choose custom, leave empty -> Done keeps panel open, shows error, requests focus.
        vm.OpenPanelCommand.Execute("Location");
        Assert.True(vm.IsLocationPanel);
        vm.CustomLocation = true;
        vm.InstallRoot = "";
        vm.ConfirmLocationCommand.Execute(null);
        Assert.True(vm.IsLocationPanel);
        Assert.Equal(OwOWinDeployer.Core.I18n.Localizer.T("fleet.need.root"), vm.LocationError);
        Assert.Equal(1, focusCount);

        // Editing clears the error immediately.
        vm.InstallRoot = @"\\server\share\apps";
        Assert.Equal("", vm.LocationError);

        // Invalid path keeps panel open with fleet.root.path.
        vm.ConfirmLocationCommand.Execute(null);
        Assert.True(vm.IsLocationPanel);
        Assert.Equal(OwOWinDeployer.Core.I18n.Localizer.T("fleet.root.path"), vm.LocationError);
        Assert.Equal(2, focusCount);

        // Closing via X / Esc / outside reverts to default (since no prior valid location existed).
        vm.ClosePanelCommand.Execute(null);
        Assert.False(vm.IsPanelOpen);
        Assert.False(vm.CustomLocation);
        Assert.Equal("", vm.InstallRoot);
        Assert.Equal("", vm.LocationError);

        // Commit a valid custom location (even on a drive that may not exist locally).
        vm.OpenPanelCommand.Execute("Location");
        vm.CustomLocation = true;
        vm.InstallRoot = @"  Z:\TeamApps  ";
        vm.ConfirmLocationCommand.Execute(null);
        Assert.False(vm.IsPanelOpen);
        Assert.True(vm.CustomLocation);
        Assert.Equal(@"Z:\TeamApps", vm.InstallRoot);

        // Reopen, enter an invalid system folder, then cancel -> reverts to the last valid location.
        vm.OpenPanelCommand.Execute("Location");
        vm.InstallRoot = @"C:\Windows\Temp";
        vm.ConfirmLocationCommand.Execute(null);
        Assert.True(vm.IsLocationPanel);
        Assert.Equal(OwOWinDeployer.Core.I18n.Localizer.T("fleet.root.system"), vm.LocationError);
        vm.ClosePanelCommand.Execute(null);
        Assert.False(vm.IsPanelOpen);
        Assert.True(vm.CustomLocation);
        Assert.Equal(@"Z:\TeamApps", vm.InstallRoot);
    }

    [Theory]
    [InlineData(true, FileSystemRights.Write, false)]
    [InlineData(false, FileSystemRights.Write, true)]
    public void PreparedRootGivesUsersOnlyWhatWasChosen(bool adminOnly, FileSystemRights asked, bool granted)
    {
        var root = Path.Combine(_dir, "root-" + adminOnly);
        FleetPolicy.PrepareRoot(root, adminOnly, takeOwnership: false);
        var info = new DirectoryInfo(root);
        var security = info.GetAccessControl();
        var users = new SecurityIdentifier(WellKnownSidType.BuiltinUsersSid, null);
        var rule = security.GetAccessRules(true, true, typeof(SecurityIdentifier)).Cast<FileSystemAccessRule>()
            .Single(r => r.IdentityReference.Equals(users));
        Assert.True(security.AreAccessRulesProtected);
        Assert.Equal(granted, (rule.FileSystemRights & asked) == asked);

        security.SetAccessRuleProtection(false, false);   // so the test can delete it again
        info.SetAccessControl(security);
    }

    [Theory]
    [InlineData("""{"Kind":"Execute","Text":"calc"}""")]
    [InlineData("""{"Kind":99}""")]
    [InlineData("not json")]
    public void UnknownMessagesAreRejected(string wire)
        => Assert.Throws<IOException>(() => FleetWire.Parse(Encoding.UTF8.GetBytes(wire)));
}
