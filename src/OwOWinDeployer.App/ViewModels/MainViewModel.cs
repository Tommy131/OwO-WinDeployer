using System.Collections.ObjectModel;
using System.IO;
using System.Windows;
using System.Windows.Threading;
using OwOWinDeployer.App.Services;
using OwOWinDeployer.Core;
using OwOWinDeployer.Core.Config;
using OwOWinDeployer.Core.Engine;
using OwOWinDeployer.Core.Engine.Installers;
using OwOWinDeployer.Core.I18n;
using OwOWinDeployer.Core.Models;

namespace OwOWinDeployer.App.ViewModels;

public sealed class MainViewModel : LocalizedObject
{
    private readonly InstallEngine _engine = new();
    private PathResolver _resolver = new(new Dictionary<string, string>());
    private string _repoRoot = "";
    private Catalog? _catalog;
    private CancellationTokenSource? _cts;
    private readonly SkipSwitch _skip = new();
    private readonly SemaphoreSlim _opGate = new(1, 1);   // serialize operations so a new task queues, not replaces
    private DispatcherTimer? _installWatch;
    private readonly Dictionary<int, string?> _installPathCache = new();
    // Ids whose catalog method is github-release (captured at load, before the picker mutates the method)
    // so install always routes through the cached release-list picker.
    private readonly HashSet<string> _githubReleaseIds = new(StringComparer.OrdinalIgnoreCase);

    public ObservableCollection<NavGroupViewModel> NavGroups { get; } = new();
    public IEnumerable<NavItemViewModel> PinnedNav => AllNavItems.Where(n => n.IsPinned);
    public InstallCenterViewModel Install { get; } = new();
    public ProgressViewModel Progress { get; } = new();
    public BackupViewModel Backup { get; } = new();
    public SshToolsViewModel SshTools { get; } = new();
    public EnvVarsViewModel EnvVars { get; } = new();
    public TerminalViewModel Terminal { get; } = new();
    public ProcessManagerViewModel Processes { get; } = new();
    public StartupViewModel Startup { get; } = new();
    public LogViewModel Logs { get; } = new();
    public SettingsViewModel Settings { get; } = new();
    public AboutViewModel About { get; } = new();
    public SystemOverviewViewModel SystemOverview { get; }
    public PowerViewModel Power { get; } = new();
    public MaintenanceViewModel Maintenance { get; } = new();
    public DiskCleanViewModel DiskClean { get; } = new();
    public WslViewModel Wsl { get; } = new();
    public TweaksViewModel Tweaks { get; } = new();
    public AdvancedToolsViewModel AdvancedTools { get; } = new();
    public GnomeRemoteDesktopViewModel GnomeRemoteDesktop { get; } = new();
    public ServiceConfigViewModel ServiceConfig { get; } = new();
    public FtpViewModel Ftp { get; } = new();
    public ClipSyncViewModel ClipSync { get; }
    public ViewModels.Link.MyDevicesViewModel Devices { get; }
    public FleetViewModel Fleet { get; } = new();
    public CloudflareDdnsViewModel Cloudflare { get; } = new();
    public HostsViewModel Hosts { get; } = new();
    // Named QuickLaunch (not Launcher) to avoid shadowing the Core `Launcher` type referenced elsewhere in this VM.
    public LaunchCenterViewModel QuickLaunch { get; } = new();
    public NetworkToolsViewModel NetworkTools { get; } = new();
    public StringToolsViewModel StringTools { get; } = new();
    public TypingTestViewModel TypingTest { get; } = new();
    public QuotaViewModel Quota { get; } = new();
    public PetsViewModel Pets { get; } = new();

    // ── shell chrome ──
    public NavRail Rail { get; } = new(SettingsStore.Load().NavCollapsed, SettingsStore.SetNavCollapsed);
    public ProfileViewModel Profile { get; } = new();
    public StatusBarViewModel Status { get; }
    public GlobalSearchViewModel Search { get; }

    public string AppName => OwOWinDeployer.App.AppInfo.Name;
    public string WindowTitle => OwOWinDeployer.App.AppInfo.TitleWithRole;

    /// <summary>Window chrome that contains localized fragments (admin suffix) refreshes on language switch.</summary>
    protected override void OnCultureChanged()
    {
        OnPropertyChanged(nameof(WindowTitle));
        OnPropertyChanged(nameof(BarTitle));
        OnPropertyChanged(nameof(HiddenText));
    }

    public MainViewModel()
    {
        var devices = MyDevices.Shared;
        Devices = new(devices);
        ClipSync = new(devices, Devices);
        Settings.Devices = Devices;
        ClipSync.OpenDevicesCommand = new RelayCommand(_ => OpenDevicePage(Devices));
        Devices.OpenClipboardCommand = new RelayCommand(_ => OpenDevicePage(ClipSync));
        Devices.InstallPowerToysCommand = new RelayCommand(_ =>
        {
            Install.ResetFilterCommand.Execute(null);
            Install.SearchText = "PowerToys";
            NavigateTo(Install);
        });
        Devices.Apply();

        Install.StartRequested += OnStartRequested;
        Install.UpdateRequested += OnUpdateRequested;
        Install.UpdateAllRequested += OnUpdateAllRequested;
        Install.DetailRequested += OnDetailRequested;
        GnomeRemoteDesktop.OpenVncInstall = () =>
        {
            if (Install.Groups.SelectMany(g => g.Items).FirstOrDefault(a => a.Id == "tigervnc") is { } app) OnDetailRequested(app);
            else NavigateTo(Install);
        };
        Install.LaunchRequested += item => _ = RunQuickOpAsync(item.Model, "launch");
        Install.StopRequested += item => _ = ConfirmRiskAndRun(item.Model, "stop");
        Install.InstallCardRequested += item => _ = QuickInstallAsync(item.Model);
        Install.UninstallCardRequested += item => _ = ConfirmUninstallAndRun(item.Model);
        Install.RestartCardRequested += item => _ = ConfirmRiskAndRun(item.Model, "restart");
        Install.UpdateCardRequested += item => _ = ConfirmUpdateAndRun(item.Model);
        Install.OpenDirRequested += item => OpenInstallDir(item.Model);
        Install.OpenHomepageRequested += item => OpenHomepage(item.Model);
        Install.RefreshRequested += () => _ = DetectAllAsync();
        Backup.ProfileSaved += Install.AddProfileIfNew;
        Processes.OperationRequested += (item, op) => _ = ConfirmRiskAndRun(item, op);
        Progress.CancelRequested += () => _cts?.Cancel();
        Progress.SkipCurrentRequested += () => _skip.Skip();
        Progress.RetryRequested += OnRetryProgressRow;
        Progress.RetryFailedRequested += OnRetryFailedRows;
        Settings.Saved += () => Secrets.ExtraKeywords = SettingsViewModel.ParseKeywords(Settings.RedactKeywords);
        Settings.ChangeLevelRequested += () => ChooseLevel();
        Settings.TourRequested += StartTour;
        Settings.RefreshIconsRequested += () => _ = RefreshIconsManualAsync();
        // 快速启动页「打开桌面组件」按钮 ↔ 桌面小组件开关：点按钮开小组件，小组件开/关时同步按钮的启用态与文案。
        QuickLaunch.Programs = () => Install.Groups.SelectMany(g => g.Items)
            .Where(i => i.Installed == true)
            .OrderBy(i => i.Model.Name, StringComparer.CurrentCultureIgnoreCase)
            .Select(i => (i.Model.Name, (Func<string?>)(() => Launcher.Resolve(i.Model, _resolver))))
            .ToList();
        QuickLaunch.OpenWidgetRequested += () => Settings.ShowDesktopWidget = true;
        Settings.ShowDesktopWidgetChanged += on => QuickLaunch.IsWidgetOpen = on;
        QuickLaunch.IsWidgetOpen = SettingsStore.Load().ShowDesktopWidget;
        TempMonitor.Overheat += OnTempOverheat;
        TempMonitor.Resolved += OnTempResolved;
        SelectNavCommand = new RelayCommand(p => { if (p is not NavItemViewModel n) return; if (ReferenceEquals(n.Page, Settings)) GoToSettings(); else NavigateTo(n.Page); });
        Pets.Settings = Quota.Settings = Settings;
        Tasks = new DailyTasks(PetCare.Shared, () => Settings.ShowKeyWidget && Settings.KeyWidgetShowPet ? PetLibrary.Get(Settings.KeyWidgetPet) : null, TaskFactsNow);
        Pets.Tasks = Tasks;
        Pets.OpenPage = key => NavigateTo(AllNavItems.First(n => n.PageKey == key).Page);
        Settings.QuotasCommand = new RelayCommand(_ => GoToQuotas());
        Settings.ChoosePetCommand = new RelayCommand(_ => { Pets.ShowOptionsCommand.Execute(null); NavigateTo(Pets); });
        About.LogsCommand = new RelayCommand(_ => NavigateTo(Logs));
        Progress.OpenInstallCommand = new RelayCommand(_ => NavigateTo(Install));
        Maintenance.OpenDiskCleanCommand = new RelayCommand(_ => NavigateTo(DiskClean));
        BackCommand = new RelayCommand(_ => MoveInHistory(-1), _ => InSettings || _history.CanMove(-1, IsPageAvailable));
        ForwardCommand = new RelayCommand(_ => MoveInHistory(1), _ => _history.CanMove(1, IsPageAvailable));
        SystemOverview = new SystemOverviewViewModel
        {
            Install = Install, Devices = Devices,
            OpenCommand = new RelayCommand(key => { if (AllNavItems.FirstOrDefault(n => n.PageKey == key as string) is { } item) NavigateTo(item.Page); }),
        };
        Status = new StatusBarViewModel(Progress, Ftp, Cloudflare, ClipSync, SystemOverview, NavigateTo, Devices, GoToDevices);
        Search = new GlobalSearchViewModel(CollectSearchEntries);
        Tour = new TourViewModel(NavigateTo);
        LookTrial = new LookTrialViewModel(Settings, Tour);
        ShowHiddenCommand = new RelayCommand(_ => ChooseLevel());
        Load();

        // Read before RebuildNav: selecting the fallback page there already overwrites it.
        var lastPage = SettingsStore.Load().LastPage;
        BuildNav();
        RebuildNav();
        Devices.PropertyChanged += (_, e) =>
        {
            if (e.PropertyName == nameof(Devices.Enabled)) RebuildNav();
        };
        ApplyStartupPage(lastPage);
        // The fallback page selected on the way here was never on screen.
        _history = new NavigationHistory();
        if (Current != null) _history.Visit(Current);

        _ = CheckSelfUpdateAsync();
    }

    /// <summary>Where to land after the nav is built. 「启动时打开快速启动页」 wins; otherwise return to the page
    /// that was open last time, when it still exists and is visible. Runs after RebuildNav, which has already
    /// selected the first visible item as the fallback.</summary>
    private void ApplyStartupPage(string? lastPage)
    {
        var item = SettingsStore.Load().ShowLauncherOnStartup
            ? AllNavItems.FirstOrDefault(n => ReferenceEquals(n.Page, QuickLaunch))
            : AllNavItems.FirstOrDefault(n => n.PageKey == lastPage);
        if (item is { IsVisible: true }) SelectedNav = item;
    }

    /// <summary>Check GitHub for a newer release of the app itself; if found, ask the user to update.
    /// Best-effort and silent on failure (offline / no releases / rate-limited).</summary>
    private async Task CheckSelfUpdateAsync()
    {
        try
        {
            var r = await SelfUpdate.CheckAsync();
            if (!r.Available) return;   // up-to-date / offline / no release → stay quiet at startup
            // Respect "ignore this version": don't nag at startup for a release the user dismissed. A newer
            // release has a different tag, so it will prompt again. The manual「检查更新」button ignores this.
            if (string.Equals(r.Tag, SettingsStore.Load().IgnoredUpdateVersion, StringComparison.OrdinalIgnoreCase))
                return;
            await SelfUpdateFlow.OfferAsync(r);
        }
        catch { /* stay quiet */ }
    }

    // ── usage level ─────────────────────────────────────────────────────────────
    private UsageLevel _level = UsageLevels.Parse(SettingsStore.Load().UsageLevel) ?? UsageLevel.Basic;
    // Pages above the level the user asked to see this once; forgotten on the next level change or launch.
    private readonly HashSet<object> _peeked = new();

    public TourViewModel Tour { get; }
    public LookTrialViewModel LookTrial { get; }
    public RelayCommand ShowHiddenCommand { get; }
    public UsageLevel Level => _level;

    private int _hiddenCount;
    public bool HasHidden => _hiddenCount > 0;
    public string HiddenText => Localizer.Format("usage.hidden", _hiddenCount);

    /// <summary>Ask how the app will be used. Asked once on a first run, where closing the dialog keeps the
    /// basic level and a choice is followed by the tour.</summary>
    public void ChooseLevel(bool firstRun = false)
    {
        var dialog = new UsageLevelDialog(Application.Current.MainWindow, LevelCards(), _level, firstRun);
        var chosen = ModalWindow.Show(dialog) == true;
        if (!chosen && !firstRun) return;
        SetLevel(chosen ? dialog.Level : UsageLevel.Basic);
        if (chosen && firstRun) StartTour();
    }

    private void SetLevel(UsageLevel level)
    {
        _level = level;
        var settings = SettingsStore.Load();
        settings.UsageLevel = UsageLevels.Key(level);
        SettingsStore.Save(settings);
        AuditLog.Action($"使用场景：{UsageLevels.Key(level)}");
        _peeked.Clear();
        Install.SetLevel(level);
        Settings.RaiseLevel();
        Tour.Stop();
        RebuildNav();
    }

    /// <summary>What each level adds, taken from the nav and the catalog so the dialog cannot drift from them.</summary>
    private IReadOnlyList<UsageCard> LevelCards() => Enum.GetValues<UsageLevel>().Select(level => new UsageCard(
        level,
        AllNavItems.Where(n => n.Level == level && OsInfo.AtLeastBuild(n.MinBuild)).Select(n => n.Label).ToList(),
        Install.Groups.Where(g => UsageLevels.OfCategory(g.Key) == level).Select(g => g.Title).ToList())).ToList();

    private void StartTour() => Tour.Start(new (object Page, string BodyKey, UsageLevel Level)[]
    {
        (Install, "usage.tour.install", UsageLevel.Basic),
        (Progress, "usage.tour.progress", UsageLevel.Basic),
        (SystemOverview, "usage.tour.overview", UsageLevel.Basic),
        (Backup, "usage.tour.config", UsageLevel.Basic),
        (Maintenance, "usage.tour.maintenance", UsageLevel.Standard),
        (Processes, "usage.tour.processes", UsageLevel.Standard),
        (Tweaks, "usage.tour.tweaks", UsageLevel.Standard),
        (ServiceConfig, "usage.tour.services", UsageLevel.Full),
        (AdvancedTools, "usage.tour.advanced", UsageLevel.Full),
        (Settings, "usage.tour.settings", UsageLevel.Basic),
    }.Where(s => s.Level <= _level)
     .Select(s => (Item: AllNavItems.First(n => ReferenceEquals(n.Page, s.Page)), s.BodyKey))
     .Where(s => s.Item.IsVisible)
     .Select(s => new TourStep(s.Item, s.BodyKey)).ToList());

    /// <summary>A page above the level, picked in search: say what it is for and what can go wrong first.</summary>
    private void OpenHidden(NavItemViewModel item)
    {
        var dialog = new UsageGateDialog(item.Label, item.PageKey!["nav.".Length..], item.Level);
        if (ModalWindow.Show(dialog) != true) return;
        if (dialog.SwitchLevel) SetLevel(item.Level);
        else
        {
            _peeked.Add(item.Page);
            if (ReferenceEquals(item.Page, Devices) || ReferenceEquals(item.Page, ClipSync))
            {
                _peeked.Add(Devices);
                _peeked.Add(ClipSync);
            }
            RebuildNav();
        }
        NavigateTo(item.Page);
    }

    /// <summary>Services that keep running keep their page listed, so they can still be seen and stopped.</summary>
    public void GoToDevices() => OpenDevicePage(Devices);

    private void OpenDevicePage(object page)
    {
        var nav = AllNavItems.First(n => ReferenceEquals(n.Page, page));
        if (!nav.IsVisible)
        {
            _peeked.Add(page);
            RebuildNav();
        }
        NavigateTo(page);
    }

    private bool InUse(object page)
        => (ReferenceEquals(page, Ftp) && Ftp.Server.Running)
           || (ReferenceEquals(page, Cloudflare) && Cloudflare.MonitorRunning)
           || ((ReferenceEquals(page, ClipSync) || ReferenceEquals(page, Devices)) && Devices.Enabled)
           || (ReferenceEquals(page, Fleet) && Fleet.IsListening);

    // ── 硬件温度持续过高：回到应用时弹出「忽略 / 调整频率」高级提示 ──────────────────────────
    private readonly Dictionary<string, OverheatInfo> _pendingOverheat = new();
    private readonly HashSet<string> _promptedOverheat = new();
    private bool _overheatDialogOpen;

    private void OnTempOverheat(OverheatInfo info)
        => Application.Current?.Dispatcher.InvokeAsync(() => { _pendingOverheat[info.Key] = info; ScheduleOverheatPrompt(); });

    private void OnTempResolved(string key)
        => Application.Current?.Dispatcher.InvokeAsync(() => { _pendingOverheat.Remove(key); _promptedOverheat.Remove(key); });

    /// <summary>Called when the main window is activated (user returned to the app). Shows the advanced prompt
    /// for the first still-overheating device not yet prompted this episode.</summary>
    public void ShowOverheatPromptIfPending() => ScheduleOverheatPrompt();

    /// <summary>Defer the prompt to ContextIdle so a window that's mid-restore (from tray / minimized) finishes
    /// coming to the foreground first — otherwise the modal opens behind a still-minimized owner and the user
    /// can't see or answer it.</summary>
    private void ScheduleOverheatPrompt()
        => Application.Current?.Dispatcher.BeginInvoke(DispatcherPriority.ContextIdle, new Action(TryPromptOverheat));

    private void TryPromptOverheat()
    {
        if (_overheatDialogOpen) return;
        // Only prompt once the window is the active foreground window (deferred to ContextIdle so a restore from
        // tray / minimized has finished). This guarantees the modal opens on top of a real foreground owner
        // instead of behind a still-minimized window.
        var w = Application.Current?.MainWindow;
        if (w is null || !w.IsActive) return;
        var info = _pendingOverheat.Values.FirstOrDefault(i => !_promptedOverheat.Contains(i.Key));
        if (info == null) return;

        _promptedOverheat.Add(info.Key);
        _overheatDialogOpen = true;
        try
        {
            w.Activate();   // bring our window — and therefore the modal prompt — to the foreground first
            // Per-device action only: mute this device for the session. The reminder frequency is managed
            // centrally in 设置 → 硬件温度监控, not here.
            // It opens by itself: a key meant for something else must not switch the warnings off.
            var choice = Dialogs.Choose(Localizer.Format("tempmon.dlg.body", info.Device, info.Temp, info.Threshold),
                Localizer.T("tempmon.dlg.title"), MessageBoxImage.Warning,
                new DialogChoice(Localizer.T("tempmon.dlg.mute")), new DialogChoice(Localizer.T("tempmon.dlg.keep"), IsDefault: true, IsCancel: true));
            if (choice == 0) { TempMonitor.IgnoreDevice(info.Key); _pendingOverheat.Remove(info.Key); }
        }
        finally { _overheatDialogOpen = false; }
    }

    public DailyTasks Tasks { get; }
    private bool _updatesChecked;

    private TaskFacts TaskFactsNow() => new(
        key => AllNavItems.FirstOrDefault(n => n.PageKey == key) is { } n && n.Level <= _level && OsInfo.AtLeastBuild(n.MinBuild),
        QuickLaunch.Items.Count, Quota.Accounts.Count, Install.UpdatableCount, _updatesChecked);

    private bool HasUpdate(string id) => Install.Groups.SelectMany(g => g.Items).Any(i => i.Id == id && i.HasUpdate);

    /// <summary>Click a nav item to navigate to its page.</summary>
    public RelayCommand SelectNavCommand { get; }
    public RelayCommand BackCommand { get; }
    public RelayCommand ForwardCommand { get; }

    // Entries are page view-models, or the AppItemViewModel of a software detail page: the detail view-model
    // itself is disposed when it leaves the screen, so going back builds a new one.
    private NavigationHistory _history = new();

    private bool InSettings => ReferenceEquals(Current, Settings) && !Settings.IsHome;

    private void MoveInHistory(int step)
    {
        // Back leads out of a section first, as the button on the page does.
        if (step < 0 && InSettings) { Settings.Open(""); return; }
        switch (_history.Move(step, IsPageAvailable))
        {
            case AppItemViewModel item: OnDetailRequested(item); break;
            case { } page: NavigateTo(page); break;
        }
    }

    private bool IsPageAvailable(object page)
        => page is AppItemViewModel || AllNavItems.FirstOrDefault(n => ReferenceEquals(n.Page, page)) is not { IsVisible: false };

    private IEnumerable<NavItemViewModel> AllNavItems => NavGroups.SelectMany(g => g.Items);

    // ── tray-menu navigation / actions ──────────────────────────────────────────
    // Public entry points the system-tray context menu drives. Navigation prefers the matching nav item
    // (so its highlight follows); falls back to setting the page directly if that item is hidden.
    public void GoToTerminal() => NavigateTo(Terminal);
    public void GoToLogs() => NavigateTo(Logs);
    /// <summary>Always the overview of the settings.</summary>
    public void GoToSettings() { Settings.Open(""); NavigateTo(Settings); }
    public void GoToSystemOverview() => NavigateTo(SystemOverview);
    public void GoToCloudflare() => NavigateTo(Cloudflare);

    private void NavigateTo(object page)
    {
        if (ReferenceEquals(Current, EnvVars) && !ReferenceEquals(page, EnvVars) && !EnvVars.MayLeave()) return;
        var item = AllNavItems.FirstOrDefault(n => ReferenceEquals(n.Page, page));
        if (item != null && item.IsVisible) SelectedNav = item;
        // Not in the visible nav, or already selected with a detail page open on top of it.
        Current = page;
    }

    /// <summary>What the panel of the pet offers. <paramref name="showMainWindow"/> is called before anything that opens a page.</summary>
    public PetPanelViewModel CreatePetPanel(Action showMainWindow, IReadOnlyList<PanelTile> petActions, ITreatTaker? taker = null)
    {
        _showMainWindow = showMainWindow;
        var chosen = SettingsStore.Load().PanelShortcuts
            ?? new List<string> { "nav.installCenter", "nav.systemOverview", "nav.launcher", "nav.typingTest", "nav.quota", IsPageAvailable(Terminal) ? "nav.terminal" : "nav.logs" };
        var shortcuts = new PanelShortcuts(chosen, keys => { var s = SettingsStore.Load(); s.PanelShortcuts = keys.ToList(); SettingsStore.Save(s); });
        var settings = AllNavItems.First(n => ReferenceEquals(n.Page, Settings));
        var ear = MusicEar.Shared;
        ear.AskForSong();
        var playback = ear.Playback;
        var music = playback.LocalGroove;
        var moods = music == null ? Array.Empty<PanelTile>() : MoodChoice.All.Select(m => new PanelTile(m == music.Value.Mood ? "\uE73E" : "", MoodChoice.NameOf(m), () => { if (ear.Now != null) ear.Teach(m); })).ToArray();
        // The panel has no "show once", so it offers what the level shows.
        return new PetPanelViewModel(() => CollectSearchEntries().Where(e => e.HiddenAt == null), showMainWindow, shortcuts,
            new PanelTile("\uE80F", Localizer.T("panel.open"), showMainWindow),
            new PanelTile(settings.Glyph, settings.Label, () => { showMainWindow(); GoToSettings(); }), petActions, Quota, playback.RemoteText ?? (music is { } heard ? PetsViewModel.Describe(heard) : ""), moods, taker, PetCare.Shared, PetLibrary.Get(Settings.KeyWidgetPet));
    }

    private Action? _showMainWindow;

    /// <summary>A shortcut starts the software without bringing up this app; when that fails, its page tells more.</summary>
    private async Task LaunchFromPanelAsync(AppItemViewModel app)
    {
        var (ok, detail) = await Task.Run(() => (Launcher.TryLaunch(app.Model, _resolver, out var d, _ => { }), d));
        AuditLog.Action($"桌宠面板：启动 {app.Name} — {(ok ? "成功" : "失败")} {detail}".TrimEnd());
        if (ok) return;
        _showMainWindow?.Invoke();
        OnDetailRequested(app);
    }

    public void GoToTypingTest() => NavigateTo(TypingTest);
    public void GoToPets() { Pets.ShowMineCommand.Execute(null); NavigateTo(Pets); }
    public void GoToQuotas() => NavigateTo(Quota);
    /// <summary>To the pantry of the pet on the desktop.</summary>
    public void GoToPantry() { Pets.LookCommand.Execute(Pets.Current); Pets.ShowPantryCommand.Execute(null); NavigateTo(Pets); }

    /// <summary>Everything the global search can open right now. Pages above the usage level are offered with
    /// an explanation first; pages the Windows build lacks are left out.</summary>
    private IEnumerable<SearchEntry> CollectSearchEntries()
    {
        foreach (var group in NavGroups)
            foreach (var n in group.Items.Where(n => n.IsVisible))
                yield return new(SearchKind.Page, n.Label, group.Title, n.Glyph,
                    $"{n.PageKey} {PageSearchKeywords(n.PageKey)}", () => NavigateTo(n.Page))
                { Key = n.PageKey ?? "", ShortTitle = ReferenceEquals(n.Page, Install) ? Localizer.T("panel.install") : null };

        SearchEntry Inside(object page, string glyph, string title, string keywords, RelayCommand select)
            => new(SearchKind.Action, title, AllNavItems.First(n => ReferenceEquals(n.Page, page)).Label, glyph, keywords,
                () => { select.Execute(null); NavigateTo(page); });
        if (IsPageAvailable(Ftp))
        {
            yield return Inside(Ftp, "\uE896", Localizer.T("ftp.tab.client"), "ftp client", Ftp.ShowClientCommand);
            yield return Inside(Ftp, "\uE968", Localizer.T("ftp.tab.server"), "ftp server", Ftp.ShowServerCommand);
            yield return Inside(Ftp, "\uE713", Localizer.T("ftp.tab.config"), "ftp server config", Ftp.ShowConfigCommand);
        }
        if (IsPageAvailable(NetworkTools))
        {
            yield return Inside(NetworkTools, "\uE9D9", Localizer.T("nettools.tab.ping"), "ping", NetworkTools.ShowPingCommand);
            yield return Inside(NetworkTools, "\uE945", Localizer.T("nettools.tab.perf"), "tcp udp performance", NetworkTools.ShowPerfCommand);
            yield return Inside(NetworkTools, "\uE72E", Localizer.T("nettools.tab.site"), "site security http", NetworkTools.ShowSiteCommand);
            yield return Inside(NetworkTools, "\uE968", Localizer.T("nettools.tab.port"), "port scan", NetworkTools.ShowPortCommand);
        }
        if (IsPageAvailable(StringTools))
        {
            yield return Inside(StringTools, "\uE943", "Base64", "encode decode", StringTools.ShowBase64Command);
            yield return Inside(StringTools, "\uE71B", "URL", "encode decode", StringTools.ShowUrlCommand);
            yield return Inside(StringTools, "\uE943", "JSON", "format", StringTools.ShowJsonCommand);
            yield return Inside(StringTools, "\uE8C8", "UUID", "guid", StringTools.ShowUuidCommand);
            yield return Inside(StringTools, "\uE72E", Localizer.T("strtools.tab.hash"), "hash md5 sha", StringTools.ShowHashCommand);
            yield return Inside(StringTools, "\uE928", Localizer.T("strtools.tab.password"), "password", StringTools.ShowPasswordCommand);
        }

        foreach (var (title, section) in SettingsViewModel.Cards)
            yield return Inside(Settings, "\uE713", Localizer.T(title), "settings " + Localizer.T("settings.section." + section), new RelayCommand(_ => Settings.Open(section)));
        yield return Inside(Pets, "\uE719", Localizer.T("pets.tab.pantry"), "pet snack food feed", Pets.ShowPantryCommand);
        yield return Inside(Pets, "\uE713", Localizer.T("pets.tab.options"), "pet keyboard widget settings", Pets.ShowOptionsCommand);

        SearchEntry Theme(string key, string extraKw, Action apply)
            => new(SearchKind.Action, Localizer.T("settings.theme." + key), Localizer.T("shell.search.theme"), "\uE790", "theme " + key + " " + extraKw, apply) { OpensWindow = false };
        yield return Theme("light", "浅色 白天 亮色 light day hell Tag", () => Settings.IsThemeLight = true);
        yield return Theme("dark", "深色 夜间模式 暗黑 dark night dunkel Nacht Dunkelmodus", () => Settings.IsThemeDark = true);
        yield return Theme("system", "跟随系统 自动 system auto automatisch wie Windows", () => Settings.IsThemeSystem = true);
        SearchEntry Look(string key, Action apply)
            => new(SearchKind.Action, Localizer.T("settings.look." + key), Localizer.T("shell.search.look"), "\uE771", "look style skin ui " + key, apply) { OpensWindow = false };
        yield return Look("classic", () => Settings.IsLookClassic = true);
        yield return Look("clear", () => Settings.IsLookClear = true);
        yield return new(SearchKind.Action, Localizer.T(Rail.IsCollapsed ? "shell.rail.expand" : "shell.rail.collapse"), "", "\uE700", "sidebar", Rail.Toggle);
        yield return new(SearchKind.Action, Localizer.T("pet.title"), Localizer.T(Settings.ShowKeyWidget ? "pet.turnOff" : "pet.turnOn"), "\uE765", "keyboard caps num lock owl cat hamster budgie pet",
            () => Settings.ShowKeyWidget = !Settings.ShowKeyWidget) { OpensWindow = false };
        yield return new(SearchKind.Action, Localizer.T("shell.search.checkUpdate"), "", "\uE895", "update",
            () => { NavigateTo(About); About.CheckUpdateCommand.Execute(null); });

        // Actions, not pages: an empty query lists only what is shown.
        foreach (var n in AllNavItems.Where(n => !n.IsVisible && OsInfo.AtLeastBuild(n.MinBuild)))
            yield return new(SearchKind.Action, n.Label, Localizer.Format("usage.search.needs", Localizer.T($"usage.{UsageLevels.Key(n.Level)}.name")),
                n.Glyph, n.PageKey ?? "", () => OpenHidden(n));

        foreach (var group in Install.Groups)
            foreach (var app in group.Items)
                yield return new(SearchKind.App, app.Name, app.Summary, app.HasIcon ? "" : "\uE74C",
                    $"{app.Id} {AppSearchKeywords(group.Key, app.Id)}", () => OnDetailRequested(app), app.IconImage)
                    {
                        Key = PanelShortcuts.AppPrefix + app.Id, Installed = app.Installed, Shortcut = () => _ = LaunchFromPanelAsync(app),
                        HiddenAt = app.Hidden ? UsageLevels.OfCategory(group.Key) : null,
                    };
    }

    internal static string PageSearchKeywords(string? pageKey) => pageKey switch
    {
        "nav.devices" => "pair pairing device PC PowerToys Mouse Without Borders koppeln Ger\u00e4te Maus ohne Grenzen \u914d\u5bf9 \u8bbe\u5907 \u65e0\u754c\u9f20\u6807",
        "nav.clip" => "clipboard sync Zwischenablage synchronisieren \u526a\u8d34\u677f \u540c\u6b65",
        "nav.installCenter" => "安装 卸载 软件 应用 商店 浏览器 install uninstall apps software installieren deinstallieren Programme Software entfernen",
        "nav.gnomeRemoteDesktop" => "远程桌面 远程连接 rdp vnc mstsc ubuntu gnome windows linux xrdp kde macos remote desktop Remotedesktop Fernzugriff",
        "nav.startup" => "开机启动 自启动 启动项 startup autostart boot Autostart Systemstart hochfahren Windows-Start",
        "nav.diskClean" => "清理 垃圾 缓存 空间 cleanup clean cache disk space aufräumen löschen Speicherplatz Festplatte voll Müll Zwischenspeicher",
        "nav.processes" => "进程 任务管理器 结束进程 process task manager kill Prozess Aufgabenmanager Task-Manager beenden abschießen",
        "nav.settings" => "设置 选项 主题 夜间模式 语言 外观 settings theme dark mode language Einstellungen Optionen Sprache Design Darstellung Dunkelmodus",
        "nav.systemOverview" => "系统 概览 硬件 温度 功耗 硬盘 内存 system hardware overview temp Rechner Übersicht Hardware Temperatur Arbeitsspeicher Festplatte Verbrauch",
        "nav.envVars" => "环境变量 path env variables Umgebungsvariable Pfad",
        "nav.maintenance" => "系统维护 修复 sfc dism 蓝屏 事件 日志 maintenance repair Wartung reparieren Bluescreen Absturz Fehler Ereignisse",
        "nav.hosts" => "hosts 域名 屏蔽 映射 Domain sperren blockieren Zuordnung",
        "nav.backup" => "备份 还原 导出 配置 sync backup restore Sicherung sichern wiederherstellen exportieren Konfiguration",
        "nav.pets" => "桌宠 宠物 喂食 日记 打字 pet feed diary Haustier Maskottchen füttern Tagebuch Tippen",
        _ => "",
    };

    internal static string AppSearchKeywords(string category, string id)
    {
        var catKw = category.ToLowerInvariant() switch
        {
            "office" => "办公软件 office 文档 表格 Büro Dokumente Tabellen Textverarbeitung",
            "browser" => "浏览器 上网 browser web Internet surfen Webbrowser",
            "media" => "影音 视频 音乐 播放器 media player video audio Musik Film Wiedergabe Abspielen",
            "games" => "游戏 娱乐 game Spiele Unterhaltung",
            "tools" => "工具 实用 tools utility Werkzeuge Hilfsprogramme",
            "dev" => "开发 编程 dev code Entwicklung Programmieren",
            _ => "",
        };
        var appKw = id.ToLowerInvariant() switch
        {
            "wechat" or "qq" or "telegram" or "discord" or "slack" or "teams" => "聊天 社交 通讯 chat messaging Nachrichten Messenger",
            "7zip" or "bandizip" or "winrar" or "nanazip" => "压缩 解压 zip archive entpacken packen Archiv",
            "snipaste" or "flameshot" or "sharex" or "pixpin" => "截图 截屏 screenshot Bildschirmfoto Bildschirmaufnahme",
            _ => "",
        };
        return catKw + " " + appKw;
    }

    /// <summary>The installed Web servers (nginx / Apache / Tomcat / PHP) that support process control, for the
    /// tray's per-service start/stop/restart submenu. Empty until the catalog is loaded.</summary>
    public IReadOnlyList<ServerInfo> InstalledWebServices()
    {
        if (_catalog == null) return Array.Empty<ServerInfo>();
        // Fully qualified: Services.Net.ServiceConfig is the static service helper, not the `ServiceConfig` page-VM property.
        try { return Services.Net.ServiceConfig.Detect(_catalog, _resolver).Where(s => s.HasService).ToList(); }
        catch { return Array.Empty<ServerInfo>(); }
    }

    /// <summary>Run a service action from the tray (no UI navigation); report the result as a toast + audit.</summary>
    public void RunWebServiceAction(ServerInfo info, SvcAction action)
    {
        var verb = action switch { SvcAction.Start => Localizer.T("verb.svcStart"), SvcAction.Stop => Localizer.T("verb.svcStop"), SvcAction.Reload => Localizer.T("verb.svcReload"), _ => Localizer.T("verb.restart") };
        try
        {
            var (ok, msg) = Services.Net.ServiceConfig.Run(info, action);
            AuditLog.Action($"托盘：{verb} {info.Name} — {(ok ? "成功" : "失败")} {msg}".TrimEnd());
            ToastService.TryShow($"{verb} {info.Name}", ok ? (string.IsNullOrWhiteSpace(msg) ? Localizer.T("ops.tray.opOk") : msg) : Localizer.Format("ops.tray.opFail", msg));
        }
        catch (Exception ex)
        {
            AuditLog.Action($"托盘：{verb} {info.Name} 异常 — {ex.Message}");
            ToastService.TryShow($"{verb} {info.Name}", Localizer.Format("ops.tray.opError", ex.Message));
        }
    }

    // ── tray: cached web-server runtime status (probed async, read synchronously by the tray menu) ──
    private readonly object _webStatusLock = new();
    private Dictionary<string, (bool Running, string Detail)> _webStatus = new(StringComparer.OrdinalIgnoreCase);
    private long _lastWebProbe;

    /// <summary>Last probed runtime status of a web server (by id) for the tray's status line; null if unprobed.</summary>
    public (bool Running, string Detail)? WebServiceStatus(string id)
    {
        lock (_webStatusLock) return _webStatus.TryGetValue(id, out var v) ? v : null;
    }

    /// <summary>Probe each installed web server's runtime status (async — Tomcat via CIM) into a cache the tray
    /// menu reads synchronously. Throttled so repeated menu opens don't spawn probes back-to-back.</summary>
    public async Task RefreshWebServiceStatusAsync(bool force = false)
    {
        var now = Environment.TickCount64;
        if (!force && now - _lastWebProbe < 1500) return;
        _lastWebProbe = now;
        var map = new Dictionary<string, (bool, string)>(StringComparer.OrdinalIgnoreCase);
        foreach (var s in InstalledWebServices())
        {
            try
            {
                var rt = await ServerManager.GetRuntimeAsync(s);
                map[s.Id] = (rt.Running, rt.Running ? Localizer.Format("ops.web.running", rt.PidText) : Localizer.T("ops.web.stopped"));
            }
            catch { map[s.Id] = (false, Localizer.T("ops.web.unknown")); }
        }
        lock (_webStatusLock) _webStatus = map;
    }

    /// <summary>Build the grouped, collapsible nav. An item shows from its usage level up, and only on a
    /// high-enough Windows build. Built once; visibility toggled live.</summary>
    private void BuildNav()
    {
        NavGroups.Clear();
        var open = SettingsStore.Load().NavOpenGroups ?? new List<string> { "nav.group.software" };

        var software = new NavGroupViewModel("nav.group.software");
        software.Items.Add(new("\uE71D", "nav.installCenter", Install, pageKey: "nav.installCenter"));
        software.Items.Add(new("\uE777", "nav.backup", Backup, pageKey: "nav.backup"));
        software.Items.Add(new("", "nav.progress", Progress, pageKey: "nav.progress"));
        software.Items.Add(new("", "nav.launcher", QuickLaunch, pageKey: "nav.launcher"));

        var system = new NavGroupViewModel("nav.group.system");
        system.Items.Add(new("", "nav.systemOverview", SystemOverview, pageKey: "nav.systemOverview"));
        system.Items.Add(new("\uE945", "nav.power", Power, UsageLevel.Standard, pageKey: "nav.power"));
        system.Items.Add(new("", "nav.processes", Processes, UsageLevel.Standard, pageKey: "nav.processes"));
        system.Items.Add(new("", "nav.startup", Startup, UsageLevel.Standard, pageKey: "nav.startup"));

        var upkeep = new NavGroupViewModel("nav.group.upkeep");
        upkeep.Items.Add(new("", "nav.maintenance", Maintenance, UsageLevel.Standard, pageKey: "nav.maintenance"));
        upkeep.Items.Add(new("\uE74D", "nav.diskClean", DiskClean, UsageLevel.Standard, pageKey: "nav.diskClean"));
        upkeep.Items.Add(new("", "nav.tweaks", Tweaks, UsageLevel.Standard, pageKey: "nav.tweaks"));
        upkeep.Items.Add(new("", "nav.envVars", EnvVars, UsageLevel.Standard, pageKey: "nav.envVars"));

        var devices = new NavGroupViewModel("nav.group.devices");
        devices.Items.Add(new("\uE772", "devices.title", Devices, UsageLevel.Standard, pageKey: "nav.devices"));
        devices.Items.Add(new("", "nav.clip", ClipSync, UsageLevel.Standard, pageKey: "nav.clip"));
        devices.Items.Add(new("\uE8AF", "nav.gnomeRemoteDesktop", GnomeRemoteDesktop, UsageLevel.Full, pageKey: "nav.gnomeRemoteDesktop"));
        devices.Items.Add(new("", "nav.ftp", Ftp, UsageLevel.Full, pageKey: "nav.ftp"));
        devices.Items.Add(new("\uE7F4", "nav.fleet", Fleet, UsageLevel.Full, pageKey: "nav.fleet"));
        devices.Items.Add(new("\uE8D7", "nav.sshTools", SshTools, UsageLevel.Standard, pageKey: "nav.sshTools"));

        var dev = new NavGroupViewModel("nav.group.dev");
        dev.Items.Add(new("", "nav.terminal", Terminal, UsageLevel.Full, pageKey: "nav.terminal"));
        dev.Items.Add(new("\uE977", "nav.wsl", Wsl, UsageLevel.Full, minBuild: OsInfo.Win10_1607, pageKey: "nav.wsl"));
        dev.Items.Add(new("", "nav.serviceConfig", ServiceConfig, UsageLevel.Full, pageKey: "nav.serviceConfig"));
        dev.Items.Add(new("", "nav.advancedTools", AdvancedTools, UsageLevel.Full, pageKey: "nav.advancedTools"));

        var network = new NavGroupViewModel("nav.group.network");
        network.Items.Add(new("\uE839", "nav.networkTools", NetworkTools, UsageLevel.Standard, pageKey: "nav.networkTools"));
        network.Items.Add(new("\uE774", "nav.hosts", Hosts, UsageLevel.Standard, pageKey: "nav.hosts"));
        network.Items.Add(new("", "Cloudflare DDNS", Cloudflare, UsageLevel.Full, pageKey: "nav.cloudflare"));

        var tools = new NavGroupViewModel("nav.group.tools");
        tools.Items.Add(new("\uEB52", "nav.pets", Pets, pageKey: "nav.pets"));
        tools.Items.Add(new("\uE765", "nav.typingTest", TypingTest, pageKey: "nav.typingTest"));
        tools.Items.Add(new("\uEC4A", "nav.quota", Quota, pageKey: "nav.quota"));
        tools.Items.Add(new("\uE943", "nav.stringTools", StringTools, UsageLevel.Standard, pageKey: "nav.stringTools"));

        // At the foot of the rail. The log has no entry of its own: it is opened from "About" and found by the search.
        var misc = new NavGroupViewModel("nav.group.misc");
        misc.Items.Add(new("", "nav.logs", Logs, pageKey: "nav.logs") { IsUnlisted = true });
        misc.Items.Add(new("\uE946", "nav.about", About, pageKey: "nav.about") { IsPinned = true });
        misc.Items.Add(new("", "nav.settings", Settings, pageKey: "nav.settings") { IsPinned = true });

        foreach (var g in new[] { software, system, upkeep, devices, dev, network, tools, misc })
        {
            g.IsExpanded = open.Contains(g.Key);
            g.Toggled += () => SettingsStore.SetNavOpenGroups(NavGroups.Where(n => n.IsExpanded).Select(n => n.Key).ToList());
            NavGroups.Add(g);
        }
    }

    /// <summary>Recompute each item's visibility (usage level + OS build) and each group's visibility,
    /// keeping the current page selected if still visible (else select the first visible item).</summary>
    private void RebuildNav()
    {
        foreach (var g in NavGroups)
        {
            foreach (var n in g.Items)
            {
                var reached = n.Level <= _level;
                var inUse = !reached && InUse(n.Page);
                var peeked = !reached && _peeked.Contains(n.Page);
                n.IsVisible = (reached || inUse || peeked) && OsInfo.AtLeastBuild(n.MinBuild);
                n.SetTag(inUse ? "usage.tag.inUse" : peeked ? "usage.tag.peeked" : "");
            }
            // The basic level shows about a dozen pages: too few to need headings.
            g.HasHeader = _level != UsageLevel.Basic;
            g.RaiseVisibility();
        }
        _hiddenCount = AllNavItems.Count(n => !n.IsVisible && OsInfo.AtLeastBuild(n.MinBuild));
        OnPropertyChanged(nameof(HasHidden));
        OnPropertyChanged(nameof(HiddenText));
        var visible = AllNavItems.Where(i => i.IsVisible).ToList();
        SystemOverview.SetPages(visible);
        if (_selectedNav == null || !_selectedNav.IsVisible)
            SelectedNav = visible.FirstOrDefault();
    }

    private NavItemViewModel? _selectedNav;
    public NavItemViewModel? SelectedNav
    {
        get => _selectedNav;
        set
        {
            if (!Set(ref _selectedNav, value)) return;
            HighlightNav(value);
            if (value != null) Current = value.Page;
            // Remember the page so the next launch can return to it. Only keyed pages count; a transient
            // page (a software detail opened from a card) must not overwrite the one the user navigated to.
            if (value?.PageKey != null) SettingsStore.SetLastPage(value.PageKey);
        }
    }

    private void HighlightNav(NavItemViewModel? item)
    {
        _selectedNav = item;
        foreach (var n in AllNavItems) n.IsSelected = ReferenceEquals(n, item);
        foreach (var g in NavGroups) g.HoldsPage = item != null && g.Items.Contains(item);
        OnPropertyChanged(nameof(BarTitle));
    }

    /// <summary>The name of the page, for the bar above it (clear look).</summary>
    public string BarTitle => _selectedNav?.Label ?? "";

    /// <summary>Reads the page in view again; null where there is nothing to read.</summary>
    public RelayCommand? PageRefresh => Current switch
    {
        InstallCenterViewModel p => p.RefreshCommand,
        ServiceConfigViewModel { Current: ServerListViewModel p } => p.RefreshCommand,
        LogViewModel p => p.RefreshCommand,
        PowerViewModel p => p.RefreshCommand,
        ProcessManagerViewModel p => p.RefreshCommand,
        StartupViewModel p => p.RefreshCommand,
        SystemOverviewViewModel p => p.RefreshCommand,
        QuotaViewModel p => p.RefreshCommand,
        TweaksViewModel p => p.RefreshCommand,
        WslViewModel p => p.RefreshCommand,
        _ => null,
    };

    private object? _current;
    public object? Current
    {
        get => _current;
        set
        {
            // DetailViewModel is created per card-click (a LocalizedObject); dispose the outgoing one so it
            // doesn't stay rooted on the static CultureChanged event for the app's lifetime (memory leak).
            if (_current is DetailViewModel old && !ReferenceEquals(old, value)) old.Dispose();
            // Leaving 网络工具 → stop any running ping/perf/port-scan so sockets and the ping process are released.
            if (_current is NetworkToolsViewModel net && !ReferenceEquals(net, value)) net.Deactivate();
            if (!Set(ref _current, value)) return;
            OnPropertyChanged(nameof(PageRefresh));
            UpdateInstallWatch();
            if (value != null) _history.Visit(value is DetailViewModel detail ? detail.Item : value);
        }
    }

    /// <summary>Run a 2-second running-state scan only while the install center is the visible page,
    /// so cards can show 运行中 / toggle ▶↔■ live.</summary>
    private void UpdateInstallWatch()
    {
        if (ReferenceEquals(_current, Install))
        {
            _installWatch ??= new DispatcherTimer { Interval = TimeSpan.FromSeconds(2) };
            _installWatch.Tick -= OnInstallWatch;
            _installWatch.Tick += OnInstallWatch;
            _ = UpdateInstallRunningAsync();
            _installWatch.Start();
        }
        else _installWatch?.Stop();
    }

    private void OnInstallWatch(object? sender, EventArgs e) => _ = UpdateInstallRunningAsync();

    private async Task UpdateInstallRunningAsync()
    {
        var items = Install.Groups.SelectMany(g => g.Items).Where(i => i.IsInstalled).Select(i => i.Model).ToList();
        if (items.Count == 0)
        {
            foreach (var vm in Install.Groups.SelectMany(g => g.Items)) vm.HasRunningProc = false;
            return;
        }
        var pr = _resolver;
        var cache = _installPathCache;
        var running = await Task.Run(() =>
        {
            var targets = new List<(string Id, string Proc, string? Dir)>();
            foreach (var it in items)
            {
                try { var t = ProcessControl.ResolveTarget(it, pr); if (t != null) targets.Add((it.Id, t.Value.Proc, t.Value.Dir)); }
                catch { /* skip */ }
            }
            return ProcessControl.ScanAll(targets, cache).Select(x => x.Id).ToHashSet();
        });
        foreach (var vm in Install.Groups.SelectMany(g => g.Items))
            vm.HasRunningProc = vm.IsInstalled && running.Contains(vm.Id);
    }

    private void Load()
    {
        var dir = CatalogLoader.FindCatalogDir(AppContext.BaseDirectory)
                  ?? CatalogLoader.FindCatalogDir(Environment.CurrentDirectory);
        if (dir == null) { Install.LoadError = Localizer.T("ops.loadError.noCatalog"); Install.IsLoading = false; return; }

        var path = Path.Combine(dir, "catalog.json");
        _repoRoot = Path.GetDirectoryName(dir)!;
        // Terminal starts in the user's home folder by default (see TerminalViewModel.WorkingDir).
        try { _catalog = CatalogLoader.Load(path); }
        catch (Exception ex) { Install.LoadError = ex.Message; Install.IsLoading = false; return; }

        // Preload localized software summaries (en/de) so install cards switch language without a reload.
        foreach (var lang in new[] { "en", "de" })
            CatalogLoader.ApplyLocalizedSummaries(_catalog, dir, lang);

        var settings = SettingsStore.Load();
        var vars = new Dictionary<string, string>(_catalog.PathVars, StringComparer.OrdinalIgnoreCase);
        if (!string.IsNullOrWhiteSpace(settings.DevRoot)) vars["DevRoot"] = settings.DevRoot!;
        if (!string.IsNullOrWhiteSpace(settings.ToolsDir)) vars["ToolsDir"] = settings.ToolsDir!;
        vars["DownloadDir"] = string.IsNullOrWhiteSpace(settings.DownloadDir) ? "%USERPROFILE%/Downloads/OwOWinDeployer" : settings.DownloadDir!;
        _resolver = new PathResolver(vars);
        Secrets.ExtraKeywords = SettingsViewModel.ParseKeywords(settings.RedactKeywords);

        // Restore custom install locations so portable/git apps installed outside their default folder
        // are still detected, launchable, and process-matched after a restart.
        if (settings.InstallPaths is { Count: > 0 } paths)
        {
            // Migrate away mis-set shared base dirs: a path used by 2+ items isn't a real per-app location
            // (e.g. several winget apps all pointed at D:\Tools\System). Such a broad dir makes process
            // matching catch unrelated neighbours, so drop those entries (revert to default detection).
            var shared = paths.GroupBy(kv => (kv.Value ?? "").TrimEnd('\\', '/'), StringComparer.OrdinalIgnoreCase)
                              .Where(grp => grp.Key.Length > 0 && grp.Count() > 1)
                              .SelectMany(grp => grp.Select(kv => kv.Key)).ToList();
            foreach (var badId in shared) { paths.Remove(badId); SettingsStore.SetInstallPath(badId, null); }

            foreach (var item in _catalog.Items)
                if (paths.TryGetValue(item.Id, out var p) && !string.IsNullOrWhiteSpace(p))
                    item.InstallPathOverride = p;
        }

        foreach (var i in _catalog.Items)
            if (i.Install.Method == "github-release") _githubReleaseIds.Add(i.Id);

        IconResolver.Init(_catalog, _repoRoot);
        Install.Initialize(_catalog, dir);
        if (Install.Groups.SelectMany(group => group.Items).FirstOrDefault(item => item.Id == "powertoys") is { } powerToys)
            powerToys.InstalledChanged += () => Devices.PowerToysInstalled = powerToys.IsInstalled;
        Fleet.Initialize(_catalog, Install, () => NavigateTo(Install));
        Backup.Initialize(_catalog, _resolver, _repoRoot, dir);
        SshTools.Initialize(_repoRoot);
        Processes.Initialize(_catalog, _resolver, _repoRoot);
        AdvancedTools.Initialize(_catalog, _resolver, _repoRoot, dir);
        ServiceConfig.Initialize(_catalog, _resolver);
        _ = DetectAllAsync();
    }

    /// <summary>Detect every item (throttled-parallel) and check update availability BEFORE revealing
    /// the list (the blue loading state), then prefetch detail. Re-runnable from the 刷新 button.</summary>
    private async Task DetectAllAsync()
    {
        Install.IsLoading = true;
        Detection.ResetCache();
        Arp.Refresh();
        UpdateChecker.Reset();

        var items = Install.Groups.SelectMany(g => g.Items).ToList();
        try
        {
            _ = FetchIconCacheAsync(items);   // 联网补全缺失图标到本地缓存（与检测并行，先行启动）
            using var gate = new SemaphoreSlim(8);
            var tasks = items.Select(async vm =>
            {
                await gate.WaitAsync();
                try { vm.Installed = await Detection.IsInstalledAsync(vm.Model, _resolver); }
                catch { vm.Installed = false; }
                finally { gate.Release(); }
            });
            await Task.WhenAll(tasks);

            Install.DetectionWarning = Detection.WingetReachable
                ? null
                : Localizer.Format("install.wingetUnavailable", Detection.WingetError ?? "winget");

            // Store / MSIX apps (no ARP / winget id) — detect via Get-StartApps so ▶启动 appears.
            try
            {
                var store = await Task.Run(() => StoreApps.All());
                if (store.Count > 0)
                    foreach (var vm in items.Where(i => i.Installed != true))
                        if (StoreApps.HasMsixApp(vm.Model.Name)) vm.Installed = true;
            }
            catch { /* StartApps unavailable */ }

            // Toolchains exposed via an env var (GOROOT/JAVA_HOME/PHP_HOME/LUA_HOME/GCC_HOME/CATALINA_HOME):
            // if the var points to an existing dir, treat as installed and use it as the install path so
            // 打开目录 / 进程状态 / 启动 all work, even if it was installed outside this tool.
            foreach (var vm in items)
            {
                var ev = vm.Model.Detect?.EnvVar;
                if (string.IsNullOrEmpty(ev)) continue;
                var envDir = Detection.EnvVarDir(ev);
                if (envDir == null) continue;
                vm.Installed = true;
                if (string.IsNullOrEmpty(vm.Model.InstallPathOverride))
                {
                    vm.Model.InstallPathOverride = envDir;
                    SettingsStore.SetInstallPath(vm.Model.Id, envDir);
                }
            }

            // Portable/git apps installed to a custom folder the catalog/settings don't know about
            // (e.g. cc-switch under D:\Tools): locate the real .exe (ARP / install-spec / Run key / Start menu)
            // and remember its directory so detection, launch, and process status all work afterwards.
            foreach (var vm in items.Where(i => i.Installed != true
                         && i.Model.Install.Method is "portable" or "git" or "exe" or "manual" or "github-release"))
            {
                try
                {
                    var exe = await Task.Run(() => Launcher.ResolveExePath(vm.Model, _resolver));
                    if (exe == null) continue;
                    vm.Installed = true;
                    BackfillInstallPath(vm.Model, exe);
                }
                catch { /* skip */ }
            }

            await RunUpdateCheckAsync(items);   // badge installed apps that have an upgrade
        }
        finally
        {
            // Guarantee the loading state clears even if a step above throws unexpectedly (e.g. offline
            // network calls timing out) — otherwise the install center is stuck showing its loading screen.
            Install.IsLoading = false;
        }

        _ = PrefetchDetailsAsync(items);
        _ = RefreshIconsAsync(items);
    }

    /// <summary>Manual 联网刷新软件图标 from Settings: fetch missing icons behind a busy dialog, then report.</summary>
    private async Task RefreshIconsManualAsync()
    {
        var items = Install.Groups.SelectMany(g => g.Items).ToList();
        Settings.IconNote = Localizer.T("ops.icon.fetching");
        var n = await BusyDialog.RunAsync(Localizer.T("ops.icon.busyTitle"),
            Localizer.T("ops.icon.busyBody"), () => FetchIconCacheAsync(items, force: true));
        Settings.IconNote = n > 0 ? Localizer.Format("ops.icon.doneN", n) : Localizer.T("ops.icon.none");
    }

    /// <summary>Batch-download HD brand icons for items that have no bundled icon, cache them under
    /// %LOCALAPPDATA%, then adopt them — so missing icons don't leave letter badges. Best-effort.</summary>
    private async Task<int> FetchIconCacheAsync(IReadOnlyList<AppItemViewModel> items, bool force = false)
    {
        try
        {
            var need = items.Where(vm => !vm.HasIcon)
                            .Select(vm => (vm.Model.Id, vm.Model.Homepage, vm.Model.Name)).ToList();
            if (need.Count == 0) return 0;
            var n = await IconCache.FetchMissingAsync(need, _repoRoot, force);
            if (n > 0)
            {
                await Application.Current.Dispatcher.InvokeAsync(() => { foreach (var vm in items) vm.ReloadFromCache(); });
                AuditLog.Action($"软件图标缓存：联网补全 {n} 个");
            }
            return n;
        }
        catch { return 0; /* best-effort; letter badge remains */ }
    }

    /// <summary>For installed items, replace the bundled icon with the app's real icon from its .exe.</summary>
    private async Task RefreshIconsAsync(IReadOnlyList<AppItemViewModel> items)
    {
        foreach (var vm in items)
        {
            if (!vm.IsInstalled) continue;
            string? exe = null;
            try { exe = await Task.Run(() => Launcher.ResolveExePath(vm.Model, _resolver)); }
            catch { /* skip */ }
            if (exe != null) vm.SetIconFromExe(exe);
        }
    }

    /// <summary>One `winget upgrade` pass → flag installed items that have an available upgrade.</summary>
    private async Task RunUpdateCheckAsync(IReadOnlyList<AppItemViewModel>? items = null)
    {
        items ??= Install.Groups.SelectMany(g => g.Items).ToList();
        var upgrades = WingetPackages.ParseUpgrades(await UpdateChecker.WingetUpgradeOutputAsync(force: true));
        var releases = new List<(AppItemViewModel Vm, string Repo, string Installed)>();
        foreach (var vm in items)
        {
            var matched = WingetPackages.Match(vm.Model, upgrades);
            // An upgrade row proves the app is there, even one detection missed (a Store install, say).
            if (matched.Count > 0) vm.Installed = true;
            vm.ShowUpdate(matched, null);
            if (matched.Count == 0 && vm.IsInstalled && _githubReleaseIds.Contains(vm.Id)
                && (GitHubRepoFromUrl(vm.Model.Install.Repo) ?? GitHubRepoFromUrl(vm.Model.Homepage)) is { } repo
                && Arp.Find(vm.Model.Detect?.Arp, vm.Model.Name)?.DisplayVersion is { } installed)
                releases.Add((vm, repo, installed));
        }
        _updatesChecked = true;
        Install.RefreshUpdateState();
        // Not awaited: an unreachable GitHub must not hold up the install center.
        _ = CheckReleasesAsync(releases);
    }

    /// <summary>GitHub allows 60 anonymous requests an hour, so only installed items winget does not cover are asked.</summary>
    private async Task CheckReleasesAsync(List<(AppItemViewModel Vm, string Repo, string Installed)> releases)
    {
        var latest = await Task.WhenAll(releases.Select(r => GitHub.LatestReleaseAsync(r.Repo)));
        for (var i = 0; i < releases.Count; i++)
            if (latest[i] is { } release && UpdateChecker.IsNewerRelease(release.Tag, releases[i].Installed))
                releases[i].Vm.ShowUpdate(Array.Empty<WingetUpgrade>(), release.Tag);
        if (releases.Count > 0) Install.RefreshUpdateState();
    }

    /// <summary>Cache registry detail for every item. <c>winget show</c> stays on the card the user actually opens.</summary>
    private static Task PrefetchDetailsAsync(IReadOnlyList<AppItemViewModel> items)
        => Task.Run(() =>
        {
            foreach (var vm in items)
                try { DetailService.RememberBasic(vm.Model); } catch { /* one bad registry entry skips that card */ }
        });

    private void OnStartRequested()
    {
        if (_catalog == null || !Install.CanStart) return;
        var (installs, updates) = Install.GetSelectedActions();

        var action = InstallCenterViewModel.ActionLabel(installs.Count, updates.Count);
        var sections = new List<string>();
        if (installs.Count > 0) sections.Add(InstallCenterViewModel.ActionLabel(installs.Count, 0) + "\n" + SoftwarePreview(installs));
        if (updates.Count > 0)
        {
            sections.Add(InstallCenterViewModel.ActionLabel(0, updates.Count) + "\n" + SoftwarePreview(updates));
            sections.Add(Localizer.T("install.updateCloseWarning"));
        }
        var body = string.Join("\n\n", sections);
        if (!Detection.WingetReachable)
            body = Localizer.Format("install.wingetUnavailable", Detection.WingetError ?? "winget") + "\n\n" + body;
        if (Dialogs.Show(body, action, MessageBoxButton.OKCancel,
                Detection.WingetReachable ? MessageBoxImage.Question : MessageBoxImage.Warning, action) != MessageBoxResult.OK)
            return;

        SelectedNav = AllNavItems.First(n => ReferenceEquals(n.Page, Progress));
        _ = RunSelectedActionsAsync(installs, updates);
    }

    private async Task RunSelectedActionsAsync(List<CatalogItem> installs, List<CatalogItem> updates)
    {
        if (installs.Count > 0 && !await RunAsync(installs)) return;
        if (updates.Count > 0) await UpdateManyAsync(updates);
    }

    internal static string SoftwarePreview(IReadOnlyList<CatalogItem> items)
    {
        var names = string.Join(Localizer.T("common.nameSep"), items.Take(10).Select(i => i.NameFor(Localizer.Current)));
        return items.Count <= 10 ? names : names + "\n" + Localizer.Format("install.previewMore", items.Count - 10);
    }

    private void OnDetailRequested(AppItemViewModel item)
    {
        var vm = new DetailViewModel(item, _resolver, back: () => Current = Install);
        vm.InstallRequested += m => _ = DispatchInstall(m);
        vm.UpdateRequested += m => _ = ConfirmUpdateAndRun(m);
        vm.DowngradeRequested += m => _ = ConfirmDowngradeAndRun(m);
        vm.UninstallRequested += (m, purge) => _ = RunOpAsync(m, "uninstall", purge);
        vm.LaunchRequested += m => _ = RunQuickOpAsync(m, "launch");
        vm.StopRequested += m => _ = ConfirmRiskAndRun(m, "stop");
        vm.RestartRequested += m => _ = ConfirmRiskAndRun(m, "restart");
        vm.EnvVarsRequested += () => SelectedNav = AllNavItems.First(n => ReferenceEquals(n.Page, EnvVars));
        HighlightNav(AllNavItems.First(n => ReferenceEquals(n.Page, Install)));
        Current = vm;
    }

    /// <summary>Route an install by item: MinGW / GitHub-release pickers, else the standard install.</summary>
    private Task DispatchInstall(CatalogItem m) => m.Id switch
    {
        "mingw" => InstallMinGwAsync(m),
        "mingw-builds" => InstallMingwBuildsAsync(m),
        "php" => InstallPhpAsync(m),
        _ when _githubReleaseIds.Contains(m.Id) => InstallFromGitHubReleaseAsync(m),
        _ => RunOpAsync(m, "install"),
    };

    // PHP has no winget package and ships many parallel versions; offer a picker and install each to its
    // own ${ToolsDir}/php/<version> folder so versions coexist.
    private static readonly (string Label, string Version, string Url)[] PhpVersions =
    {
        ("PHP 8.4.3  (VS17 x64)",  "8.4.3",  "https://windows.php.net/downloads/releases/archives/php-8.4.3-Win32-vs17-x64.zip"),
        ("PHP 8.3.14 (VS16 x64)",  "8.3.14", "https://windows.php.net/downloads/releases/archives/php-8.3.14-Win32-vs16-x64.zip"),
        ("PHP 8.2.26 (VS16 x64)",  "8.2.26", "https://windows.php.net/downloads/releases/archives/php-8.2.26-Win32-vs16-x64.zip"),
        ("PHP 8.1.31 (VS16 x64)",  "8.1.31", "https://windows.php.net/downloads/releases/archives/php-8.1.31-Win32-vs16-x64.zip"),
        ("PHP 7.4.33 (VC15 x64)",  "7.4.33", "https://windows.php.net/downloads/releases/archives/php-7.4.33-Win32-vc15-x64.zip"),
    };

    /// <summary>PHP version picker: install the chosen version to ${ToolsDir}/php/&lt;version&gt; (versions
    /// coexist), then point PHP_HOME + PATH at it (the active version). Re-run to add or switch versions.</summary>
    private async Task InstallPhpAsync(CatalogItem item)
    {
        var labels = PhpVersions.Select(v => v.Label + (IsPhpVersionInstalled(v.Version) ? Localizer.T("ops.status.installed") : "")).ToList();
        var dlg = new ChoiceDialog(Localizer.T("ops.php.pickTitle"),
            Localizer.T("ops.php.pickBody"),
            labels, 0);
        if (ModalWindow.Show(dlg) != true || dlg.SelectedIndex < 0) return;
        var v = PhpVersions[dlg.SelectedIndex];

        item.Install.Method = "portable";
        item.Install.Url = v.Url;
        item.Install.ExtractTo = $"${{ToolsDir}}/php/{v.Version}";
        item.Install.Strip = 0;
        item.Install.Sha256 = null;
        item.Install.Path = new List<string> { $"${{ToolsDir}}/php/{v.Version}" };
        item.InstallPathOverride = null;
        await RunOpAsync(item, "install");

        // Make the just-installed version the active one (overwrite PHP_HOME; ensure its dir is on PATH).
        try
        {
            var dir = _resolver.Resolve($"${{ToolsDir}}/php/{v.Version}");
            if (Directory.Exists(dir))
            {
                OwOWinDeployer.Core.Util.EnvPath.SetUserVar("PHP_HOME", dir);
                Environment.SetEnvironmentVariable("PHP_HOME", dir);
                OwOWinDeployer.Core.Util.EnvPath.AddToUserPath(dir);
                item.InstallPathOverride = dir;
                SettingsStore.SetInstallPath(item.Id, dir);
                AuditLog.Action($"PHP：活动版本设为 {v.Version}（PHP_HOME={dir}）");
            }
        }
        catch { /* best effort */ }
    }

    private bool IsPhpVersionInstalled(string version)
    {
        try { return Directory.Exists(_resolver.Resolve($"${{ToolsDir}}/php/{version}")); }
        catch { return false; }
    }

    /// <summary>Right-click「快速安装到默认路径」: install into a category-based root + 软件名 (tools → ${ToolsDir},
    /// ai → %LOCALAPPDATA%/ai_workspace, others → installer default), unless a path is already set.</summary>
    private async Task QuickInstallAsync(CatalogItem m)
    {
        if (string.IsNullOrEmpty(m.InstallPathOverride))
        {
            try
            {
                // 默认安装根目录按类别：实用工具 → ${ToolsDir}；AI 工具 → %LOCALAPPDATA%/ai_workspace；
                // 其他 → 不指定（用安装包默认位置 Program Files，由安装包自动决定 x86/x64）。
                string? baseDir = m.Category switch
                {
                    "tools" => _resolver.Resolve("${ToolsDir}"),
                    "ai" => Environment.ExpandEnvironmentVariables(@"%LOCALAPPDATA%\ai_workspace"),
                    _ => null,
                };
                if (!string.IsNullOrWhiteSpace(baseDir) && !baseDir.Contains("${"))
                    m.InstallPathOverride = InstallCenterViewModel.ComposeInstallPath(baseDir, m.Name);
            }
            catch { /* fall back to the method's default location */ }
        }
        await DispatchInstall(m);
    }

    private async Task ConfirmUninstallAndRun(CatalogItem item)
    {
        if (UninstallPrompt.Ask(item, _resolver) is { } purge) await RunOpAsync(item, "uninstall", purge);
    }

    private void OpenInstallDir(CatalogItem item)
    {
        string? dir = null;
        try
        {
            var exe = Launcher.ResolveExePath(item, _resolver);
            if (exe != null) dir = Path.GetDirectoryName(exe);
            if (string.IsNullOrEmpty(dir) && ProcessControl.ResolveTarget(item, _resolver) is { } t) dir = t.Dir;
        }
        catch { /* ignore */ }
        if (!string.IsNullOrEmpty(dir) && Directory.Exists(dir))
        {
            try { System.Diagnostics.Process.Start(new System.Diagnostics.ProcessStartInfo(dir) { UseShellExecute = true }); }
            catch { /* ignore */ }
        }
        else Dialogs.Show(Localizer.Format("ops.openDir.fail", item.Name), Localizer.T("install.ctx.openDir"), MessageBoxButton.OK, MessageBoxImage.Information);
    }

    /// <summary>Open the software's homepage. Every item supports this: prefer the catalog homepage, then a
    /// GitHub repo URL (for git-installed apps), and finally fall back to a web search of the name — so the
    /// 「前往官网」menu entry is never a dead click, even for items without a configured homepage.</summary>
    private static void OpenHomepage(CatalogItem item)
    {
        var url = FirstHttpUrl(item.Homepage, item.Install?.Repo)
                  ?? "https://www.bing.com/search?q=" + Uri.EscapeDataString((item.Name + Localizer.T("ops.homepageSearchSuffix")).Trim());
        try { System.Diagnostics.Process.Start(new System.Diagnostics.ProcessStartInfo(url) { UseShellExecute = true }); }
        catch { /* ignore */ }
    }

    private static string? FirstHttpUrl(params string?[] candidates)
        => candidates.FirstOrDefault(c => !string.IsNullOrWhiteSpace(c) && c.StartsWith("http", StringComparison.OrdinalIgnoreCase));

    private async Task ConfirmRiskAndRun(CatalogItem item, string op)
    {
        var verb = RunOps.Label(op);
        var detail = op == "stop" ? Localizer.T("ops.risk.stopDetail") : op == "restart" ? Localizer.T("ops.risk.restartDetail") : "";
        if (!Dialogs.ConfirmDanger(Localizer.Format("ops.risk.body", verb, item.Name, detail).TrimEnd(), verb, verb)) return;
        await RunQuickOpAsync(item, op);
    }

    private async Task ConfirmUpdateAndRun(CatalogItem item)
    {
        // The release picker asks which file to take, so it is its own confirmation.
        if (NeedsReleasePick(item)) { await InstallFromGitHubReleaseAsync(item); return; }
        var action = Localizer.T("verb.update");
        if (Dialogs.Show(Localizer.Format("ops.update.confirmBody", item.Name),
                action, MessageBoxButton.OKCancel, MessageBoxImage.Question, action) != MessageBoxResult.OK) return;
        await RunOpAsync(item, "update");
    }

    private Task InstallMinGwAsync(CatalogItem item)
        => ChooseToolchainAsync(item, "MinGW-w64 (WinLibs)", WinLibs.GetVariantsAsync);

    private Task InstallMingwBuildsAsync(CatalogItem item)
        => ChooseToolchainAsync(item, "MinGW-builds (niXman)", WinLibs.GetMingwBuildsAsync);

    /// <summary>Fetch the latest release (cached), filter by arch, let the user pick a compiler build
    /// (posix recommended), then portable-install the chosen archive. extractTo/strip/path come from the catalog.</summary>
    private async Task ChooseToolchainAsync(CatalogItem item, string title, Func<bool, Task<List<WinLibsVariant>>> fetch)
    {
        List<WinLibsVariant> variants;
        try { variants = await fetch(Environment.Is64BitOperatingSystem); }
        catch (Exception ex)
        {
            Dialogs.Show(Localizer.Format("ops.toolchain.fetchFail", title, ex.Message),
                title, MessageBoxButton.OK, MessageBoxImage.Warning);
            return;
        }
        if (variants.Count == 0)
        {
            Dialogs.Show(Localizer.Format("ops.toolchain.noArch", title), title, MessageBoxButton.OK, MessageBoxImage.Warning);
            return;
        }

        var labels = variants.Select(v => v.Label + (v.Recommended ? Localizer.T("ops.status.recommended") : "")).ToList();
        var rec = variants.FindIndex(v => v.Recommended);
        var arch = Environment.Is64BitOperatingSystem ? Localizer.T("ops.arch.x64") : Localizer.T("ops.arch.x86");
        var dlg = new ChoiceDialog(Localizer.Format("ops.toolchain.pickTitle", title),
            Localizer.Format("ops.toolchain.pickBody", arch),
            labels, rec);
        if (ModalWindow.Show(dlg) != true || dlg.SelectedIndex < 0) return;

        item.Install.Method = "portable";
        item.Install.Url = variants[dlg.SelectedIndex].Url;
        await RunOpAsync(item, "install");
    }

    /// <summary>Pick a GitHub release tag (all tags, cached), then an asset, then download + install it:
    /// zip/7z → portable-extract to ${ToolsDir}/&lt;id&gt;; otherwise run the downloaded installer.</summary>
    private async Task InstallFromGitHubReleaseAsync(CatalogItem item)
    {
        var repo = GitHubRepoFromUrl(item.Install.Repo) ?? GitHubRepoFromUrl(item.Homepage);
        if (repo == null)
        {
            Dialogs.Show(Localizer.Format("ops.gh.badRepo", item.Install.Repo ?? item.Homepage ?? ""), item.Name,
                MessageBoxButton.OK, MessageBoxImage.Warning);
            return;
        }

        List<GhRelease> releases;
        try { releases = await GitHub.ReleasesAsync(repo); }
        catch (Exception ex)
        {
            Dialogs.Show(Localizer.Format("ops.gh.relFail", item.Name, ex.Message),
                item.Name, MessageBoxButton.OK, MessageBoxImage.Warning);
            return;
        }
        if (releases.Count == 0)
        {
            Dialogs.Show(Localizer.Format("ops.gh.noReleases", item.Name, repo), item.Name, MessageBoxButton.OK, MessageBoxImage.Warning);
            return;
        }

        var tagLabels = releases.Select(r =>
            r.Tag + (r.Prerelease ? Localizer.T("ops.gh.prerelease") : "") +
            (string.IsNullOrWhiteSpace(r.Name) || r.Name == r.Tag ? "" : "  · " + r.Name)).ToList();
        var dlgTag = new ChoiceDialog(Localizer.Format("ops.gh.pickTagTitle", item.Name),
            Localizer.Format("ops.gh.pickTagBody", repo, releases.Count),
            tagLabels, 0);
        if (ModalWindow.Show(dlgTag) != true || dlgTag.SelectedIndex < 0) return;
        var rel = releases[dlgTag.SelectedIndex];

        if (rel.Assets.Count == 0)
        {
            Dialogs.Show(Localizer.Format("ops.gh.noAssets", rel.Tag), item.Name, MessageBoxButton.OK, MessageBoxImage.Warning);
            return;
        }

        // 按系统平台过滤掉用不上的发行版（如 x64 机器上的 arm64）；过滤后为空则全部列出。
        // 再按当前 CPU 架构排序：匹配当前架构的排最前，作为默认选中项。
        var assets = rel.Assets.Where(a => OwOWinDeployer.Core.Util.Arch.AssetUsable(a.Name)).ToList();
        if (assets.Count == 0) assets = rel.Assets.ToList();
        assets = assets.OrderBy(a => OwOWinDeployer.Core.Util.Arch.PreferScore(a.Name)).ToList();

        var assetLabels = assets.Select(a => Localizer.Format("ops.assetLabel", a.Name, Mb(a.Size))).ToList();
        var dlgAsset = new ChoiceDialog(Localizer.Format("ops.gh.pickAssetTitle", rel.Tag),
            Localizer.T("ops.gh.pickAssetBody"),
            assetLabels, 0);
        if (ModalWindow.Show(dlgAsset) != true || dlgAsset.SelectedIndex < 0) return;
        var asset = assets[dlgAsset.SelectedIndex];

        var name = asset.Name.ToLowerInvariant();
        var isInstaller = (name.EndsWith(".exe") || name.EndsWith(".msi")) && name.Contains("setup");
        if (isInstaller)
        {
            item.Install.Method = "exe";   // a real installer decides its own location
            item.Install.Url = asset.Url;
        }
        else
        {
            // archive → extract; standalone portable file → copied in. Both honor InstallPathOverride.
            item.Install.Method = "portable";
            item.Install.Url = asset.Url;
            item.Install.ExtractTo = $"${{ToolsDir}}/{item.Id}";
            item.Install.Strip = 0;
            item.Install.Path = null;
            item.Install.Sha256 = null;
        }
        await RunOpAsync(item, "install");
    }

    /// <summary>"https://github.com/owner/repo/releases" → "owner/repo", or null.</summary>
    private static string? GitHubRepoFromUrl(string? url)
    {
        if (string.IsNullOrWhiteSpace(url)) return null;
        var m = System.Text.RegularExpressions.Regex.Match(url, @"github\.com/([^/]+)/([^/#?]+)",
            System.Text.RegularExpressions.RegexOptions.IgnoreCase);
        return m.Success ? $"{m.Groups[1].Value}/{m.Groups[2].Value}" : null;
    }

    private async Task ConfirmDowngradeAndRun(CatalogItem item)
    {
        if (!Dialogs.ConfirmDanger(Localizer.Format("ops.downgrade.body", item.Name, item.Version ?? ""), Localizer.T("verb.downgrade"), Localizer.T("verb.downgrade"))) return;
        await RunOpAsync(item, "downgrade");
    }

    private static string Zh(StepStatus s) => s switch
    {
        StepStatus.Ok => "成功", StepStatus.Failed => "失败", _ => "跳过",
    };

    /// <summary>Run ONE operation, mirrored on the 运行进度 page (auto-navigated to). Cancellable;
    /// a cancelled install cleans its residue, and a successful uninstall offers leftover cleanup.</summary>
    private async Task RunOpAsync(CatalogItem item, string op, bool purge = false)
    {
        SelectedNav = AllNavItems.First(n => ReferenceEquals(n.Page, Progress));
        var verb = RunOps.Label(op);
        var row = Progress.Enqueue(item.Id, item.Name, item.Install.Method, op, item.Version);   // 排队 until the lock frees

        await _opGate.WaitAsync();
        try
        {
            // A program with a release to pick is updated by installing it.
            var wasUpdate = op is "install" or "update" && HasUpdate(item.Id);
            var ctx = NewCtx(out var ct);
            Progress.BeginRun(op, 1);
            Progress.Start(row);
            var preCandidates = op == "uninstall" ? LeftoverScanner.Candidates(item, _resolver) : null;

            StepOutcome outcome;
            var cancelled = false;
            try
            {
                outcome = op switch
                {
                    "install" => await _engine.RunOneAsync(item, ctx),
                    "update" => await Updater.UpdateAsync(item, ctx),
                    "downgrade" => await Updater.DowngradeAsync(item, ctx),
                    "uninstall" => await Uninstaller.UninstallAsync(item, _resolver, purge, ct, ctx.Report),
                    _ => StepOutcome.Fail(Localizer.T("ops.result.unknownOp")),
                };
            }
            catch (OperationCanceledException) { cancelled = true; ctx.Step(Localizer.T("ops.step.userCancelled")); outcome = StepOutcome.Fail(Localizer.T("ops.result.cancelled")); }
            catch (Exception ex) { ctx.Step(Localizer.Format("ops.step.error", ex.Message)); outcome = StepOutcome.Fail(ex.Message); }

            if (cancelled && op == "install")
            {
                var freed = Cleanup.RemoveInstallResidue(item);
                var msg = freed > 0 ? Localizer.Format("ops.cancel.cleaned", Mb(freed)) : Localizer.T("ops.cancel.noResidue");
                ctx.Step(msg);
                outcome = StepOutcome.Fail(msg);
            }

            if (op == "install" && outcome.Status == StepStatus.Ok)
                ApplyToolEnv(item, ctx);

            AuditLog.Action($"{verb} {item.Name}：{Zh(outcome.Status)} {outcome.Message}".TrimEnd());
            Progress.Done(row, outcome.Status, outcome.Message);
            Progress.EndRun();
            if (wasUpdate && outcome.Status == StepStatus.Ok) AppEvents.Report(AppEvent.ProgramUpdated);

            if (op is "install" or "update" or "uninstall" or "downgrade")
            {
                if (outcome.Status == StepStatus.Ok)
                {
                    if (op is "install" or "uninstall") Install.Settle(item.Id);
                    if (op == "uninstall")
                    {
                        item.InstallPathOverride = null;   // or the folder it was in still counts as "installed"
                        SettingsStore.SetInstallPath(item.Id, null);
                    }
                    else PersistInstallPath(item);
                }
                Detection.ResetCache();
                Arp.Refresh();
                DetailService.Invalidate(item.Id);
                UpdateChecker.Reset();
                await RefreshInstalledFlag(item);
                await RunUpdateCheckAsync();
            }

            if (op == "uninstall" && !cancelled && outcome.Status == StepStatus.Ok && preCandidates != null)
                PromptLeftoverCleanup(item, preCandidates);
        }
        finally { _opGate.Release(); }
    }

    /// <summary>Process-level ops (启动 / 结束 / 重启) run IMMEDIATELY — they don't take the operation
    /// lock and don't touch the active run, so they never wait behind a long install/update.</summary>
    private async Task RunQuickOpAsync(CatalogItem item, string op)
    {
        SelectedNav = AllNavItems.First(n => ReferenceEquals(n.Page, Progress));
        var verb = RunOps.Label(op);
        var row = Progress.AddRunningRow(item.Id, item.Name, item.Install.Method, op);
        var ctx = QuickCtx(row);

        StepOutcome outcome;
        try
        {
            outcome = op switch
            {
                "launch" => await Task.Run(() => LaunchOp(item, ctx)),
                "stop" => await Task.Run(() => StopOp(item, ctx)),
                "restart" => await RestartOp(item, ctx),
                _ => StepOutcome.Fail(Localizer.T("ops.result.unknownOp")),
            };
        }
        catch (Exception ex) { outcome = StepOutcome.Fail(ex.Message); }

        AuditLog.Action($"{verb} {item.Name}：{Zh(outcome.Status)} {outcome.Message}".TrimEnd());
        Progress.FinishRow(row, outcome.Status, outcome.Message);
    }

    /// <summary>Context whose step log targets a specific quick-op row (not the active run's row).</summary>
    private EngineContext QuickCtx(ProgressItemViewModel row)
    {
        var disp = Application.Current.Dispatcher;
        return new EngineContext
        {
            Path = _resolver,
            RepoRoot = _repoRoot,
            Ct = CancellationToken.None,
            Report = msg => disp.Invoke(() => row.AddDetail($"{DateTime.Now:HH:mm:ss}  {msg}")),
        };
    }

    private EngineContext NewCtx(out CancellationToken ct)
    {
        _cts?.Dispose();
        _cts = new CancellationTokenSource();
        ct = _cts.Token;
        var disp = Application.Current.Dispatcher;
        return new EngineContext
        {
            Path = _resolver,
            RepoRoot = _repoRoot,
            Ct = ct,
            DownloadDir = ResolveDownloadDir(),
            Report = msg => disp.Invoke(() => Progress.OnStep(msg)),
            Progress = msg => disp.Invoke(() => Progress.OnLiveProgress(msg)),
        };
    }

    private string? ResolveDownloadDir()
    {
        try
        {
            var d = _resolver.Resolve("${DownloadDir}");
            return string.IsNullOrWhiteSpace(d) || d.Contains("${") ? null : d;
        }
        catch { return null; }
    }

    private void PromptLeftoverCleanup(CatalogItem item, List<string> candidates)
    {
        var junk = LeftoverScanner.Scan(candidates);
        if (junk.Count == 0) return;
        var dlg = new LeftoversDialog(item.Name, junk);
        if (ModalWindow.Show(dlg) != true || dlg.Chosen.Count == 0) return;
        var (count, freed) = LeftoverScanner.Delete(dlg.Chosen);
        AuditLog.Action($"清理残留 {item.Name}：移到回收站 {count} / {dlg.Chosen.Count} 处，共 {Mb(freed)}");
        Dialogs.Show(Localizer.Format("ops.leftover.done", count, Mb(freed)), Localizer.T("ops.leftover.title"),
            MessageBoxButton.OK, MessageBoxImage.Information);
    }

    private static string Mb(long bytes) => bytes >= 1024L * 1024 * 1024
        ? $"{bytes / 1024.0 / 1024 / 1024:0.0} GB"
        : $"{bytes / 1024.0 / 1024:0.0} MB";

    private StepOutcome LaunchOp(CatalogItem item, EngineContext ctx)
    {
        var ok = Launcher.TryLaunch(item, _resolver, out var detail, ctx.Step);
        return ok ? StepOutcome.Done(Localizer.Format("ops.toolchain.launched", detail)) : StepOutcome.Fail(detail);
    }

    private StepOutcome StopOp(CatalogItem item, EngineContext ctx)
    {
        var procs = ProcessControl.Find(item, _resolver);
        ctx.Step(Localizer.Format("ops.step.foundProcs", procs.Count));
        var results = new List<KillResult>();
        foreach (var p in procs)
        {
            var r = ProcessControl.Kill(p.Pid);
            results.Add(r);
            ctx.Step(ProcessControl.IsDone(r)
                ? Localizer.Format("ops.step.killed", p.Name, p.Pid)
                : Localizer.Format("ops.step.killFail", p.Name, p.Pid, ProcessControl.Describe(r)));
        }
        var n = results.Count(ProcessControl.IsDone);
        if (n < results.Count)
            return StepOutcome.Fail(Localizer.Format("proc.partial", n, results.Count, ProcessControl.DescribeFailures(results)));
        return StepOutcome.Done(n > 0 ? Localizer.Format("ops.stop.done", n) : Localizer.T("ops.stop.none"));
    }

    private async Task<StepOutcome> RestartOp(CatalogItem item, EngineContext ctx)
    {
        var results = await Task.Run(() => ProcessControl.Find(item, _resolver).Select(p => ProcessControl.Kill(p.Pid)).ToList());
        var n = results.Count(ProcessControl.IsDone);
        ctx.Step(Localizer.Format("ops.step.killedN", n));
        if (n < results.Count) ctx.Step(Localizer.Format("proc.partial", n, results.Count, ProcessControl.DescribeFailures(results)));
        await Task.Delay(600);
        var (ok, detail) = await Task.Run(() =>
        {
            var r = Launcher.TryLaunch(item, _resolver, out var d, ctx.Step);
            return (r, d);
        });
        return ok
            ? StepOutcome.Done(Localizer.Format("ops.restart.done", n))
            : StepOutcome.Fail(Localizer.Format("ops.restart.fail", detail));
    }

    /// <summary>On first install of a toolchain with a catalog <c>detect.envVar</c> (GCC_HOME / GOROOT /
    /// JAVA_HOME / PHP_HOME / LUA_HOME / CATALINA_HOME …), set that env var to the install root and add its
    /// bin to PATH. Skips if the var is already set (respects the user). Driven by the same field detection
    /// uses, so detect ↔ auto-set stay in sync.</summary>
    private void ApplyToolEnv(CatalogItem item, EngineContext? ctx = null)
    {
        var varName = item.Detect?.EnvVar;
        if (string.IsNullOrEmpty(varName)) return;
        if (!string.IsNullOrEmpty(Environment.GetEnvironmentVariable(varName, EnvironmentVariableTarget.User)))
            return;   // 首次安装才设置；已存在则尊重用户现有配置

        var home = ResolveToolHome(item);
        if (home == null) { ctx?.Step(Localizer.Format("ops.env.noPath", varName)); return; }

        OwOWinDeployer.Core.Util.EnvPath.SetUserVar(varName, home);
        Environment.SetEnvironmentVariable(varName, home);   // reflect into this process
        var bin = Path.Combine(home, "bin");
        var addedPath = Directory.Exists(bin) && OwOWinDeployer.Core.Util.EnvPath.AddToUserPath(bin);
        AuditLog.Action($"环境变量：{varName}={home}" + (addedPath ? $"；已加入 PATH：{bin}" : ""));
        ctx?.Step(Localizer.Format("ops.env.set", varName, home) + (addedPath ? Localizer.T("ops.env.andPath") : ""));
    }

    /// <summary>The install root for a toolchain: the portable extract dir, else the folder above the
    /// tool's bin (found on the registry PATH or common roots after a winget install).</summary>
    private string? ResolveToolHome(CatalogItem item)
    {
        try
        {
            if (item.Install.Method == "portable" && item.Install.ExtractTo != null)
            {
                var d = _resolver.Resolve(item.InstallPathOverride ?? item.Install.ExtractTo);
                if (Directory.Exists(d)) return d.TrimEnd('\\', '/');
            }

            var cmd = item.Detect?.Cmd;
            if (string.IsNullOrWhiteSpace(cmd)) return null;
            var exe = FindToolExe(cmd!, item.Id);
            if (exe == null) return null;
            var dir = Path.GetDirectoryName(exe);
            if (dir == null) return null;
            return string.Equals(Path.GetFileName(dir), "bin", StringComparison.OrdinalIgnoreCase)
                ? Path.GetDirectoryName(dir) : dir;
        }
        catch { return null; }
    }

    /// <summary>Find a tool's exe right after a winget install: registry PATH (Machine+User, where winget
    /// writes — the current process env is stale), then common install roots for go / java.</summary>
    private static string? FindToolExe(string cmd, string id)
    {
        foreach (var target in new[] { EnvironmentVariableTarget.Machine, EnvironmentVariableTarget.User, EnvironmentVariableTarget.Process })
        {
            var path = Environment.GetEnvironmentVariable("PATH", target) ?? "";
            foreach (var dir in path.Split(';', StringSplitOptions.RemoveEmptyEntries | StringSplitOptions.TrimEntries))
            {
                try { var p = Path.Combine(Environment.ExpandEnvironmentVariables(dir), cmd + ".exe"); if (File.Exists(p)) return p; }
                catch { /* bad path entry */ }
            }
        }

        var roots = id == "go"
            ? new[] { @"C:\Program Files\Go" }
            : new[] { @"C:\Program Files\Java", @"C:\Program Files\Eclipse Adoptium", @"C:\Program Files\Microsoft" };
        foreach (var root in roots)
        {
            try
            {
                if (File.Exists(Path.Combine(root, "bin", cmd + ".exe"))) return Path.Combine(root, "bin", cmd + ".exe");
                if (!Directory.Exists(root)) continue;
                foreach (var sub in Directory.GetDirectories(root))
                {
                    var p = Path.Combine(sub, "bin", cmd + ".exe");
                    if (File.Exists(p)) return p;
                }
            }
            catch { /* skip */ }
        }
        return null;
    }

    /// <summary>Persist (or clear) an item's custom install location after a successful install/update so
    /// it survives a restart. Only methods that have a meaningful install folder are remembered.</summary>
    private static void PersistInstallPath(CatalogItem item)
    {
        if (item.Install.Method is "portable" or "git" or "winget")
            SettingsStore.SetInstallPath(item.Id, item.InstallPathOverride);
    }

    /// <summary>Remember where a custom-located app actually lives (its exe's folder), discovered at
    /// detection time, so detection / launch / process-status keep working on later launches.</summary>
    private static void BackfillInstallPath(CatalogItem item, string exePath)
    {
        try
        {
            var dir = Path.GetDirectoryName(exePath);
            if (string.IsNullOrWhiteSpace(dir)) return;
            if (string.Equals(item.InstallPathOverride, dir, StringComparison.OrdinalIgnoreCase)) return;
            item.InstallPathOverride = dir;
            SettingsStore.SetInstallPath(item.Id, dir);
        }
        catch { /* best effort */ }
    }

    private async Task RefreshInstalledFlag(CatalogItem item)
    {
        var vm = Install.Groups.SelectMany(g => g.Items).FirstOrDefault(i => i.Id == item.Id);
        if (vm == null) return;
        try
        {
            var installed = await Detection.IsInstalledAsync(item, _resolver);
            if (!installed) installed = await Task.Run(() => StoreApps.HasMsixApp(item.Name));
            vm.Installed = installed;
            if (installed)
            {
                var exe = await Task.Run(() => Launcher.ResolveExePath(item, _resolver));
                if (exe != null) vm.SetIconFromExe(exe);
            }
        }
        catch { /* leave as-is */ }
    }

    private async Task<bool> RunAsync(List<CatalogItem> selected)
    {
        var dispatcher = Application.Current.Dispatcher;
        AuditLog.Action($"开始安装 {selected.Count} 项：{string.Join(", ", selected.Select(s => s.Id))}");
        var rows = selected.GroupBy(s => s.Id).ToDictionary(g => g.Key, g => Progress.Enqueue(g.Key, g.First().Name, g.First().Install.Method, RunOps.Install, g.First().Version));

        // Optional safety net: create a System Restore point before a batch install (opt-in in Settings).
        if (SettingsStore.Load().RestorePointBeforeApply && !await TryCreateRestorePointAsync())
        {
            // Nothing was started: the rows must not stay queued.
            foreach (var row in rows.Values) Progress.MarkCanceled(row, inRun: false);
            return false;
        }

        RunSummary? summary = null;
        CancellationToken ct;
        await _opGate.WaitAsync();
        try
        {
            var ctx = NewCtx(out ct);
            var plan = await _engine.BuildPlanAsync(selected, _resolver);
            foreach (var p in plan.Where(p => p.Status == PlanStatus.ToInstall)) await WinLibs.FillAsync(p.Item);
            Progress.BeginRun(RunOps.Install, plan.Count(p => p.Status == PlanStatus.ToInstall));

            CatalogItem? current = null;
            summary = await _engine.ApplyAsync(plan, ctx, dryRun: false,
                onStart: pi =>
                {
                    current = pi.Item;
                    dispatcher.Invoke(() =>
                    {
                        if (rows.TryGetValue(pi.Item.Id, out var r)) Progress.Start(r);
                        Progress.CanSkip = SkipSwitch.Supports(pi.Item);
                    });
                },
                onDone: r =>
                {
                    dispatcher.Invoke(() => Progress.CanSkip = false);
                    if (r.SkippedByUser) RemoveSkippedResidue(r.Item);
                    // The installer that "cancel all" interrupted says so in the runtime's own words.
                    else if (r.Status == StepStatus.Failed && ct.IsCancellationRequested) r.Message = Localizer.T("ops.result.cancelled");
                    if (r.Message != "already installed")
                        AuditLog.Action($"安装 {r.Item.Name}：{Zh(r.Status)} {r.Message}".TrimEnd());
                    if (r.Status == StepStatus.Ok) { PersistInstallPath(r.Item); ApplyToolEnv(r.Item); }
                    dispatcher.Invoke(() => { if (rows.TryGetValue(r.Item.Id, out var row)) Progress.Done(row, r.Status, r.Message); });
                },
                skip: _skip);

            if (ct.IsCancellationRequested && current != null)
            {
                var freed = Cleanup.RemoveInstallResidue(current);
                AuditLog.Action($"已取消安装 {current.Name}" + (freed > 0 ? $"，清理残留 {Mb(freed)}" : ""));
            }

            // Persist any rows abandoned by cancellation (still 排队/运行中) as canceled, not failed.
            foreach (var row in rows.Values.Where(r => r.Kind is "queued" or "running"))
                dispatcher.Invoke(() => Progress.MarkCanceled(row));

            AuditLog.Action($"安装结束 · 成功 {summary.Ok} · 失败 {summary.Failed} · 跳过 {summary.Skipped}");
            Progress.EndRun();

            Detection.ResetCache();
            Arp.Refresh();
            UpdateChecker.Reset();
            foreach (var it in selected)
            {
                if (summary.Results.Any(r => r.Item.Id == it.Id && (r.Status == StepStatus.Ok || r.Message == "already installed")))
                    Install.Settle(it.Id);
                await RefreshInstalledFlag(it);
            }
            await RunUpdateCheckAsync();
        }
        finally { _opGate.Release(); }

        // An HTML report, but only when something actually ran (not when everything was already installed).
        if (summary is { } s && s.Ok + s.Failed > 0) WriteDeployReport(s);
        return !ct.IsCancellationRequested;
    }

    private static void RemoveSkippedResidue(CatalogItem item)
    {
        var freed = Cleanup.RemoveInstallResidue(item);
        AuditLog.Action($"已跳过 {item.Name}" + (freed > 0 ? $"，清理残留 {Mb(freed)}" : ""));
    }

    /// <summary>Create a System Restore point before applying. On failure, ask whether to proceed anyway
    /// (it needs admin + System Restore enabled). Returns true to continue with the install.</summary>
    private async Task<bool> TryCreateRestorePointAsync()
    {
        var (ok, msg) = await BusyDialog.RunAsync(
            Localizer.T("settings.restorePoint"), Localizer.T("ops.restore.creating"),
            () => RestorePoint.CreateAsync($"OwO! Win Deployer · {DateTime.Now:yyyy-MM-dd HH:mm}"));
        if (ok) { AuditLog.Action($"已创建系统还原点：{msg}"); return true; }

        AuditLog.App($"创建系统还原点失败：{msg}");
        return Dialogs.ConfirmDanger(Localizer.Format("ops.restore.failBody", msg), Localizer.T("settings.restorePoint"), Localizer.T("ops.restore.goOn"));
    }

    /// <summary>Write the run summary as an HTML report under the app data folder. The progress page links to it; a dialog
    /// would take the keyboard from whatever the user is typing in by then.</summary>
    private void WriteDeployReport(RunSummary summary)
    {
        try
        {
            var dir = Path.Combine(SettingsStore.Folder, "reports");
            Directory.CreateDirectory(dir);
            var path = Path.Combine(dir, $"deploy-{DateTime.Now:yyyyMMdd-HHmmss}.html");
            File.WriteAllText(path, DeployReport.ToHtml(summary, Environment.MachineName, DateTime.Now));
            AuditLog.App($"已生成部署报告：{path}");
            Progress.Report = path;
        }
        catch (Exception ex) { AuditLog.App($"生成部署报告失败：{ex.Message}"); }
    }

    private void OnUpdateRequested()
    {
        if (_catalog == null) return;
        var items = Install.Groups.SelectMany(g => g.Items)
            .Where(i => i.IsSelected && i.CanUpdate)
            .Select(i => i.Model).ToList();
        if (items.Count == 0) return;
        var action = Localizer.T("verb.update");
        if (Dialogs.Show(Localizer.Format("ops.update.confirmManyBody", items.Count), action,
                MessageBoxButton.OKCancel, MessageBoxImage.Question, action) != MessageBoxResult.OK) return;

        SelectedNav = AllNavItems.First(n => ReferenceEquals(n.Page, Progress));
        _ = UpdateManyAsync(items);
    }

    /// <summary>Items that update silently run as one batch; a GitHub release needs the user to pick a file, so
    /// those open their picker one after another afterwards.</summary>
    private async Task UpdateManyAsync(List<CatalogItem> items)
    {
        var silent = items.Where(i => !NeedsReleasePick(i)).ToList();
        var picked = items.Where(NeedsReleasePick).ToList();
        if (silent.Count > 0 && !await RunUpdatesAsync(silent)) return;
        foreach (var item in picked) await InstallFromGitHubReleaseAsync(item);
    }

    private bool NeedsReleasePick(CatalogItem item) => item.PendingUpgrades.Count == 0 && _githubReleaseIds.Contains(item.Id);

    /// <summary>更新全部可更新：忽略当前勾选，直接更新每一个已检测到有可用更新的已安装软件。</summary>
    private void OnUpdateAllRequested()
    {
        if (_catalog == null) return;
        var items = Install.Groups.SelectMany(g => g.Items)
            .Where(i => i.HasUpdate)
            .Select(i => i.Model).ToList();
        if (items.Count == 0) return;
        var action = Localizer.T("install.updateAllAction");
        var body = Localizer.Format("ops.update.confirmAllBody", items.Count, SoftwarePreview(items))
            + "\n\n" + Localizer.T("install.updateCloseWarning");
        if (Dialogs.Show(body, action, MessageBoxButton.OKCancel, MessageBoxImage.Question, action) != MessageBoxResult.OK) return;

        SelectedNav = AllNavItems.First(n => ReferenceEquals(n.Page, Progress));
        _ = UpdateManyAsync(items);
    }

    private async Task<bool> RunUpdatesAsync(List<CatalogItem> items)
    {
        var dispatcher = Application.Current.Dispatcher;
        AuditLog.Action($"开始更新 {items.Count} 项：{string.Join(", ", items.Select(i => i.Id))}");
        var rows = items.GroupBy(i => i.Id).ToDictionary(g => g.Key, g => Progress.Enqueue(g.Key, g.First().Name, g.First().Install.Method, RunOps.Update));

        await _opGate.WaitAsync();
        try
        {
            var ctx = NewCtx(out var ct);
            Progress.BeginRun(RunOps.Update, items.Count);
            var ok = 0; var failed = 0;
            foreach (var item in items)
            {
                if (ct.IsCancellationRequested) break;
                var row = rows[item.Id];
                var wasUpdate = HasUpdate(item.Id);
                dispatcher.Invoke(() =>
                {
                    Progress.Start(row);
                    Progress.CanSkip = SkipSwitch.Supports(item);
                });
                var (outcome, skipped) = await _skip.RunAsync(ct, async token =>
                {
                    try { return await Updater.UpdateAsync(item, ctx.WithCancellation(token)); }
                    catch (OperationCanceledException) { return StepOutcome.Fail(Localizer.T("ops.result.cancelled")); }
                });
                Progress.CanSkip = false;
                if (skipped) RemoveSkippedResidue(item);
                if (outcome.Status == StepStatus.Failed) failed++; else if (!skipped) ok++;
                AuditLog.Action($"更新 {item.Name}：{Zh(outcome.Status)} {outcome.Message}".TrimEnd());
                dispatcher.Invoke(() => Progress.Done(row, outcome.Status, outcome.Message));
                if (wasUpdate && !skipped && outcome.Status == StepStatus.Ok) dispatcher.Invoke(() => AppEvents.Report(AppEvent.ProgramUpdated));
            }

            foreach (var row in rows.Values.Where(r => r.Kind is "queued" or "running"))
                dispatcher.Invoke(() => Progress.MarkCanceled(row));

            Detection.ResetCache();
            Arp.Refresh();
            foreach (var i in items) DetailService.Invalidate(i.Id);
            UpdateChecker.Reset();
            AuditLog.Action($"更新结束 · 成功 {ok} · 失败 {failed}");
            Progress.EndRun();

            foreach (var i in items) await RefreshInstalledFlag(i);
            await RunUpdateCheckAsync();
            return !ct.IsCancellationRequested;
        }
        finally { _opGate.Release(); }
    }

    private void OnRetryProgressRow(ProgressItemViewModel row) => _ = RetryAsync(new[] { row });

    private void OnRetryFailedRows() => _ = RetryAsync(RunRetry.Pick(Progress.Items));

    private Task RetryAsync(IReadOnlyList<ProgressItemViewModel> rows)
    {
        if (_catalog == null) return Task.CompletedTask;
        return RunRetry.RunAsync(rows, id => _catalog.Items.FirstOrDefault(i => i.Id == id), new RetryActions(
            Install: RetryInstallAsync,
            Update: items => UpdateManyAsync(items.ToList()),
            Uninstall: ConfirmUninstallAndRun,
            Downgrade: (item, version) => { item.Version = version; return ConfirmDowngradeAndRun(item); },
            Control: (item, op) => op == RunOps.Launch ? RunQuickOpAsync(item, op) : ConfirmRiskAndRun(item, op)));
    }

    /// <summary>One batch, except for what asks which file to take first.</summary>
    private async Task RetryInstallAsync(IReadOnlyList<CatalogItem> items)
    {
        bool Picks(CatalogItem m) => m.Id is "mingw" or "mingw-builds" or "php" || _githubReleaseIds.Contains(m.Id);
        var batch = items.Where(m => !Picks(m)).ToList();
        if (batch.Count > 0) await RunAsync(batch);
        foreach (var item in items.Where(Picks)) await DispatchInstall(item);
    }
}
