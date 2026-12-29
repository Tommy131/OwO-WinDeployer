using System.Collections.ObjectModel;
using System.IO;
using System.Net.Sockets;
using System.Windows;
using OwOWinDeployer.App.ViewModels.Deploy;
using OwOWinDeployer.Core.I18n;
using OwOWinDeployer.Core.Models;

namespace OwOWinDeployer.App.ViewModels.Fleet;

/// <summary>Which computers the list shows.</summary>
public enum FleetFilter { All, Online, Running, Attention }

/// <summary>What is pulled down over the page; one at a time.</summary>
public enum FleetPanel { None, Software, Location, Pair }

/// <summary>The controller page: pair computers, send them the install center's selection, watch it happen.</summary>
public sealed class FleetViewModel : LocalizedObject
{
    private FleetController? _controller;
    private InstallCenterViewModel? _install;
    private Catalog? _catalog;
    private string _installRoot = "";
    private bool _customLocation;
    private bool _usersMayWrite;
    private bool _savedCustomLocation;
    private string _savedInstallRoot = "";
    private bool _savedUsersMayWrite;
    private string _locationError = "";
    private Action? _openInstallCenter;
    private string _message = "";
    private bool _busy;
    private FleetFilter _filter;
    private FleetPanel _panel;
    private FleetDeviceRow? _current;
    private bool _syncing;
    private bool _pairing;
    private string _addresses = "";

    public FleetViewModel()
    {
        ToggleCommand = new RelayCommand(_ => Toggle());
        PairCommand = new RelayCommand(o => { Current = (FleetDeviceRow)o!; Open(FleetPanel.Pair); });
        FilterCommand = new RelayCommand(o =>
        {
            var asked = Enum.Parse<FleetFilter>((string)o!);
            Filter = asked == Filter ? FleetFilter.All : asked;
        });
        OpenPanelCommand = new RelayCommand(o => Open(Enum.Parse<FleetPanel>((string)o!)));
        ClosePanelCommand = new RelayCommand(_ => CancelPanel());
        ConfirmLocationCommand = new RelayCommand(_ => ConfirmLocation());
        UnpairCommand = new RelayCommand(async o => await Unpair((FleetDeviceRow)o!));
        ProgramsCommand = new RelayCommand(async o => await ShowPrograms((FleetDeviceRow)o!));
        PreviewCommand = new RelayCommand(async _ => await Preview());
        DeployCommand = new RelayCommand(async _ => await Deploy());
        CancelCommand = new RelayCommand(async _ => await Cancel());
        ReportCommand = new RelayCommand(_ => Report());
        DismissRoundCommand = new RelayCommand(_ => { _roundSeen = true; OnPropertyChanged(nameof(ShowRoundDone)); });
        OpenInstallCommand = new RelayCommand(_ => _openInstallCenter?.Invoke());
        BrowseRootCommand = new RelayCommand(_ => BrowseRoot());
        EnableManagedCommand = new RelayCommand(async _ => await EnableManaged());
    }

    public RelayCommand ToggleCommand { get; }
    public RelayCommand PairCommand { get; }
    public RelayCommand FilterCommand { get; }
    public RelayCommand OpenPanelCommand { get; }
    public RelayCommand ClosePanelCommand { get; }
    public RelayCommand ConfirmLocationCommand { get; }
    public event Action? FocusInstallRootRequested;
    public RelayCommand UnpairCommand { get; }
    public RelayCommand ProgramsCommand { get; }
    public RelayCommand PreviewCommand { get; }
    public RelayCommand DeployCommand { get; }
    public RelayCommand CancelCommand { get; }
    public RelayCommand ReportCommand { get; }
    public RelayCommand DismissRoundCommand { get; }
    public RelayCommand EnableManagedCommand { get; }
    public RelayCommand OpenInstallCommand { get; }
    public RelayCommand BrowseRootCommand { get; }

    public ObservableCollection<FleetDeviceRow> Devices { get; } = new();
    /// <summary>The devices the filter lets through. Changed in place: the list keeps its selection and focus.</summary>
    public ObservableCollection<FleetDeviceRow> Shown { get; } = new();

    /// <summary>The computer on the right.</summary>
    public FleetDeviceRow? Current
    {
        get => _current;
        set
        {
            if (_syncing || value == null) return;   // the list clears its selection while rows come and go
            if (Set(ref _current, value)) OnPropertyChanged(nameof(HasCurrent));
        }
    }
    public bool HasCurrent => _current != null;

    public FleetFilter Filter
    {
        get => _filter;
        set { _filter = value; Show(); OnPropertyChanged(string.Empty); }
    }
    public bool FilterOnline => _filter == FleetFilter.Online;
    public bool FilterRunning => _filter == FleetFilter.Running;
    public bool FilterAttention => _filter == FleetFilter.Attention;
    public int OnlineCount => Devices.Count(r => r.Device.Online);
    public int RunningCount => Devices.Count(r => r.Device.Running);
    public int AttentionCount => Devices.Count(r => r.NeedsAttention);
    public bool AnyAttention => AttentionCount > 0;
    public bool NothingShown => HasDevices && Shown.Count == 0;

    private void Show()
    {
        var wanted = Devices.Where(r => _filter switch
        {
            FleetFilter.Online => r.Device.Online,
            FleetFilter.Running => r.Device.Running,
            FleetFilter.Attention => r.NeedsAttention,
            _ => true,
        }).OrderBy(r => r.Name, StringComparer.OrdinalIgnoreCase).ToList();
        _syncing = true;
        for (var i = Shown.Count - 1; i >= 0; i--)
            if (!wanted.Contains(Shown[i])) Shown.RemoveAt(i);
        for (var i = 0; i < wanted.Count; i++)
        {
            if (i < Shown.Count && Shown[i] == wanted[i]) continue;
            Shown.Remove(wanted[i]);
            Shown.Insert(i, wanted[i]);
        }
        _syncing = false;
        if (_current == null || !Shown.Contains(_current)) _current = Shown.FirstOrDefault();
    }

    public FleetPanel Panel => _panel;
    public bool IsPanelOpen => _panel != FleetPanel.None;
    public bool IsSoftwarePanel => _panel == FleetPanel.Software;
    public bool IsLocationPanel => _panel == FleetPanel.Location;
    public bool IsPairPanel => _panel == FleetPanel.Pair;
    public string PanelTitle => _panel switch
    {
        FleetPanel.Software => FullListTitle,
        FleetPanel.Location => Localizer.T("fleet.where"),
        FleetPanel.Pair => Localizer.Format("fleet.pair.title", _current?.Name ?? ""),
        _ => "",
    };

    private void Open(FleetPanel panel)
    {
        if (panel == FleetPanel.Pair && _current?.CanPair != true) return;
        if (panel == FleetPanel.Pair) { _current!.Code = ""; _current.Notice = ""; }
        if (panel == FleetPanel.Location)
        {
            var valid = _customLocation && FleetPolicy.CheckInstallRootName(_installRoot) == null;
            _savedCustomLocation = valid;
            _savedInstallRoot = valid ? _installRoot.Trim() : "";
            _savedUsersMayWrite = valid && _usersMayWrite;
            _locationError = "";
        }
        _panel = panel;
        if (panel == FleetPanel.Software) OpenList(); else CloseList();
        OnPropertyChanged(string.Empty);
    }

    private void CancelPanel()
    {
        if (_panel == FleetPanel.Location)
        {
            var valid = _savedCustomLocation && FleetPolicy.CheckInstallRootName(_savedInstallRoot) == null;
            _customLocation = valid;
            _installRoot = valid ? _savedInstallRoot : "";
            _usersMayWrite = valid && _savedUsersMayWrite;
            _locationError = "";
        }
        Open(FleetPanel.None);
    }

    private void ConfirmLocation()
    {
        if (_customLocation)
        {
            if (FleetPolicy.CheckInstallRootName(_installRoot) is { } why)
            {
                LocationError = Localizer.T(why);
                FocusInstallRootRequested?.Invoke();
                return;
            }
            _installRoot = _installRoot.Trim();
            _savedCustomLocation = true;
            _savedInstallRoot = _installRoot;
            _savedUsersMayWrite = _usersMayWrite;
        }
        else
        {
            _savedCustomLocation = false;
            _savedInstallRoot = "";
            _savedUsersMayWrite = false;
        }
        _locationError = "";
        Open(FleetPanel.None);
    }

    public void Initialize(Catalog catalog, InstallCenterViewModel install, Action? openInstallCenter = null)
    {
        _catalog = catalog;
        _install = install;
        _openInstallCenter = openInstallCenter;
    }

    public bool IsListening => _controller?.Running == true;
    public bool IsStopped => !IsListening;
    public bool HasDevices => Devices.Count > 0;
    /// <summary>Before that, the page only offers its two ways in.</summary>
    public bool HasWorkspace => IsListening || HasDevices;
    public bool IsHome => !HasWorkspace;
    public bool IsWaiting => IsListening && !HasDevices;
    /// <summary>What a managed computer can be told to connect to: listed as on the FTP page, without the loopback one.</summary>
    public string Addresses => _addresses;

    private void ReadAddresses() => _addresses = !IsListening ? "" : string.Join("   ", FtpServerViewModel.LocalIPv4()
        .Where(ip => ip != "127.0.0.1")
        .Select(ip => _controller!.Port == FleetWire.DefaultPort ? ip : $"{ip}:{_controller.Port}"));

    public string InstallRoot { get => _installRoot; set { if (Set(ref _installRoot, value)) { LocationError = ""; RaiseDeploy(); } } }
    public bool CustomLocation { get => _customLocation; set { if (Set(ref _customLocation, value)) { LocationError = ""; OnPropertyChanged(nameof(DefaultLocation)); RaiseDeploy(); } } }
    public bool DefaultLocation { get => !_customLocation; set { if (value) CustomLocation = false; } }
    public string LocationError { get => _locationError; private set { if (Set(ref _locationError, value)) OnPropertyChanged(nameof(HasLocationError)); } }
    public bool HasLocationError => _locationError.Length > 0;

    /// <summary>Off (only administrators may change the installed programs) unless confirmed.</summary>
    public bool UsersMayWrite
    {
        get => _usersMayWrite;
        set
        {
            if (value == _usersMayWrite) return;
            if (value && !Dialogs.ConfirmDanger(Localizer.T("fleet.root.openWarning"), Localizer.T("nav.fleet"), Localizer.T("common.allowAnyway")))
                value = false;
            _usersMayWrite = value;
            OnPropertyChanged();
            OnPropertyChanged(nameof(AdminOnly));
            RaiseDeploy();
        }
    }
    public bool AdminOnly { get => !_usersMayWrite; set { if (value) UsersMayWrite = false; } }

    public string Message { get => _message; set { if (Set(ref _message, value)) OnPropertyChanged(nameof(HasMessage)); } }
    public bool HasMessage => Message.Length > 0;

    private List<CatalogItem> Picked => _install?.Groups.SelectMany(g => g.Items).Where(i => i.IsSelected).Select(i => i.Model).ToList() ?? new();
    private List<string> Selection => Picked.Select(i => i.Id).ToList();

    public string CountText => Localizer.Format("fleet.count", Picked.Count);
    public string LocationText => Root ?? Localizer.T(CustomLocation ? "fleet.where.custom" : "fleet.where.default");
    public bool LocationIsOpen => CustomLocation && UsersMayWrite;
    public bool HasSelection => Picked.Count > 0;
    public bool NoSelection => !HasSelection;

    private IReadOnlyList<FleetPickRow> _fullList = [];
    private CancellationTokenSource? _versions;
    public IReadOnlyList<FleetPickRow> FullList => _fullList;

    /// <summary>The list is about to be shown: rebuild it and look up versions in the background.</summary>
    public void OpenList()
    {
        CloseList();
        if (_catalog == null) return;
        _fullList = FleetPickRow.Build(_catalog, Selection);
        var ticked = _install!.Groups.SelectMany(g => g.Items).Where(i => i.IsSelected).ToDictionary(i => i.Id, StringComparer.OrdinalIgnoreCase);
        foreach (var row in _fullList)
            if (ticked.TryGetValue(row.Id, out var item))
                row.OnKeep = keep => { item.IsSelected = keep; Reconsider(); };
        _versions = new CancellationTokenSource();
        _ = FleetPickRow.LoadVersionsAsync(_fullList, DetailService.GetVersionsAsync, _versions.Token);
        OnPropertyChanged(nameof(FullList));
        OnPropertyChanged(nameof(FullListTitle));
    }

    /// <summary>A tick changed: dependencies may have gone or stayed with it. Rows remain, so it can be undone.</summary>
    private void Reconsider()
    {
        var (allowed, blocked) = FleetPolicy.Resolve(_catalog!, Selection);
        var ids = allowed.Select(i => i.Id).Concat(blocked.Select(b => b.Id)).ToHashSet(StringComparer.OrdinalIgnoreCase);
        foreach (var row in _fullList) row.Needed = ids.Contains(row.Id);
        foreach (var name in new[] { nameof(HasSelection), nameof(NoSelection), nameof(FullListTitle), nameof(PanelTitle) }) OnPropertyChanged(name);
        RaiseDeploy();
    }

    /// <summary>Stop asking for versions nobody is looking at; those already found stay cached.</summary>
    public void CloseList()
    {
        _versions?.Cancel();
        _versions = null;
    }

    public string FullListTitle => Localizer.Format("fleet.list.title", FullList.Count(r => r.Needed));

    /// <summary>Only the spelling is taken from here: the folder is made and checked on each managed computer.</summary>
    private void BrowseRoot()
    {
        var dialog = new Microsoft.Win32.OpenFolderDialog { Title = Localizer.T("fleet.where.root") };
        if (Directory.Exists(InstallRoot)) dialog.InitialDirectory = InstallRoot;
        if (dialog.ShowDialog() == true) InstallRoot = dialog.FolderName;
    }

    private int TargetCount => Devices.Count(r => r.Selected && r.Ready);
    public string DeployText => TargetCount > 0 ? Localizer.Format("fleet.deploy.n", TargetCount) : Localizer.T("fleet.deploy");
    /// <summary>Why deploying isn't possible yet, so that a disabled button explains itself.</summary>
    public string BlockedReason => TargetCount == 0 ? Localizer.T("fleet.need.targets")
        : !HasSelection ? Localizer.T("fleet.need.software")
        : CustomLocation && FleetPolicy.CheckInstallRootName(InstallRoot) is { } why ? Localizer.T(why) : "";
    public bool HasBlockedReason => BlockedReason.Length > 0;
    public bool CanDeploy => !_busy && BlockedReason.Length == 0;
    public bool CanPreview => CanDeploy;
    public bool CanStop => Devices.Any(r => r.Selected && r.Device.Running);
    public bool HasResults => _round != null || Devices.Any(r => r.HasRun);

    private void RaiseDeploy()
    {
        foreach (var name in new[] { nameof(DeployText), nameof(BlockedReason), nameof(HasBlockedReason), nameof(CanDeploy), nameof(CanPreview), nameof(CanStop), nameof(HasResults),
                     nameof(CountText), nameof(LocationText), nameof(LocationIsOpen) })
            OnPropertyChanged(name);
    }

    /// <summary>The selection lives on another page, so re-read it when this one is shown.</summary>
    public void Refresh()
    {
        ReadAddresses();
        Show();
        OnPropertyChanged(string.Empty);
    }

    private static string StateDir => Path.Combine(AppPaths.DataRoot, "fleet-controller");

    private void Toggle()
    {
        try
        {
            if (IsListening) _controller!.Stop();
            else
            {
                if (_controller == null)
                {
                    _controller = new FleetController(StateDir, Environment.MachineName);
                    _controller.Changed += () => Application.Current?.Dispatcher.BeginInvoke(Sync);
                }
                _controller.Start();
                AuditLog.Action("批量部署：开始管理");
            }
            Message = "";
        }
        catch (Exception ex) when (ex is SocketException or IOException or UnauthorizedAccessException
                                       or System.Security.Cryptography.CryptographicException)
        {
            Message = Localizer.Format("fleet.startFailed", ex.Message);
        }
        ReadAddresses();
        Sync();
    }

    private void Sync()
    {
        var devices = _controller?.Devices ?? [];
        foreach (var gone in Devices.Where(r => !devices.Contains(r.Device)).ToList()) Devices.Remove(gone);
        foreach (var d in devices)
            if (Devices.All(r => r.Device != d)) Devices.Add(new FleetDeviceRow(d, RaiseDeploy, async row => await Pair(row)));
        foreach (var row in Devices) row.RaiseAllPropertiesChanged();
        CheckRound();
        var pairing = IsPairPanel ? _current : null;
        Show();
        // paired, gone, or no longer taking codes
        if (pairing != null && (pairing != _current || !pairing.CanPair)) _panel = FleetPanel.None;
        OnPropertyChanged(string.Empty);
    }

    private async Task Pair(FleetDeviceRow row)
    {
        if (_pairing) return;
        IsPairing = true;
        row.Notice = Localizer.T("fleet.code.checking");
        var ok = await _controller!.PairAsync(row.Device, row.Code);
        IsPairing = false;
        row.Code = "";
        if (ok) row.Notice = ""; else row.Fail(Localizer.T("fleet.code.wrong"));
        if (ok) AuditLog.Action($"批量部署：已配对 {row.Name}");
        Sync();
    }

    public bool IsPairing { get => _pairing; private set => Set(ref _pairing, value); }

    private async Task Unpair(FleetDeviceRow row)
    {
        if (!Dialogs.ConfirmDanger(Localizer.Format("fleet.unpair.confirm", row.Name), Localizer.T("nav.fleet"), Localizer.T("fleet.unpair"))) return;
        await Guard(row, () => _controller!.UnpairAsync(row.Device));
        AuditLog.Action($"批量部署：解除配对 {row.Name}");
        Sync();
    }

    private async Task ShowPrograms(FleetDeviceRow row)
    {
        if (row.HasPrograms) { row.Programs = ""; return; }
        await Guard(row, async () =>
        {
            var list = await _controller!.InventoryAsync(row.Device);
            row.Programs = string.Join(Environment.NewLine, list.Select(p => $"{p.Name}  {p.Version}"));
        });
    }

    private async Task Guard(FleetDeviceRow row, Func<Task> work)
    {
        try { await work(); }
        catch (Exception ex) when (ex is IOException or SocketException or TimeoutException or ObjectDisposedException or InvalidOperationException)
        {
            row.Fail(Localizer.Format("fleet.failed", ex.Message));
        }
    }

    private List<FleetDeviceRow> Targets() => Devices.Where(r => r.Selected && r.Ready).ToList();

    private string? Root => !CustomLocation || string.IsNullOrWhiteSpace(InstallRoot) ? null : InstallRoot.Trim();

    /// <summary>An agent from before versions were sent would silently install the newest instead.</summary>
    private static bool TooOld(FleetDeviceRow row, Dictionary<string, string> versions)
    {
        if (versions.Count == 0 || row.Device.TakesVersions) { row.Notice = ""; return false; }
        row.Fail(Localizer.T("fleet.tooOld"));
        return true;
    }

    private async Task Preview()
    {
        _busy = true;
        RaiseDeploy();
        Message = "";
        try
        {
            var ids = Selection;
            var versions = FleetPickRow.ChosenVersions(_catalog!, ids);
            foreach (var row in Targets())
            {
                if (TooOld(row, versions)) continue;
                row.Notice = Localizer.T("fleet.planning");
                await Guard(row, async () =>
                {
                    await _controller!.PlanAsync(row.Device, ids, Root, AdminOnly, versions);
                    row.Notice = "";
                });
                row.RaiseAllPropertiesChanged();
            }
        }
        finally { _busy = false; Sync(); }
    }

    private async Task Deploy()
    {
        var targets = Targets();
        var ids = Selection;
        if (targets.Count == 0 || !CanDeploy) return;
        var versions = FleetPickRow.ChosenVersions(_catalog!, ids);
        Message = "";
        var where = Root == null ? Localizer.T("fleet.root.default")
            : Localizer.Format(AdminOnly ? "fleet.root.lockedAt" : "fleet.root.openAt", Root);
        if (Dialogs.Show(Localizer.Format("fleet.deploy.confirm", targets.Count, ids.Count, where), Localizer.T("nav.fleet"),
                MessageBoxButton.YesNo, MessageBoxImage.Question) != MessageBoxResult.Yes) return;
        AuditLog.Action($"批量部署：向 {string.Join(", ", targets.Select(t => t.Name))} 下发 {ids.Count} 项；{where}" +
            (versions.Count == 0 ? "" : "；指定版本 " + string.Join(", ", versions.Select(v => $"{v.Key} {v.Value}"))));
        foreach (var row in targets)
        {
            if (TooOld(row, versions)) continue;
            row.RootNote = Root == null ? null : where;
            await Guard(row, () => _controller!.RunAsync(row.Device, ids, Root, AdminOnly, versions));
            if (!row.Device.Running) continue;
            // Started while others are still at it: the same round.
            if (_round is not { Finished: null }) _round = new Round();
            if (!_round.Rows.Contains(row)) _round.Rows.Add(row);
        }
        Sync();
    }

    private async Task Cancel()
    {
        foreach (var row in Devices.Where(r => r.Selected && r.Device.Running).ToList())
            await Guard(row, () => _controller!.CancelAsync(row.Device));
    }

    // ── one round: from the first computer that starts until none is installing any more ──

    private sealed class Round
    {
        public DateTime Started { get; } = DateTime.Now;
        public DateTime? Finished { get; set; }
        public List<FleetDeviceRow> Rows { get; } = new();
    }

    private Round? _round;
    private bool _roundSeen = true;

    /// <summary>A round has ended and the user hasn't put the note away yet.</summary>
    public bool ShowRoundDone => _round?.Finished != null && !_roundSeen;
    public string RoundText => _round == null ? "" : Localizer.Format("fleet.round.done", FleetReport.Headline(ReportDevices()));
    public bool RoundIsComplete => _round != null && ReportDevices().All(d => d.Complete);
    public bool RoundHasGaps => !RoundIsComplete;

    private void CheckRound()
    {
        // A computer that was unpaired meanwhile won't report any more.
        if (_round is not { Finished: null } round || round.Rows.Any(r => r.Device.Running && Devices.Contains(r))) return;
        round.Finished = DateTime.Now;
        _roundSeen = false;
        AuditLog.Action("批量部署：" + FleetReport.Headline(ReportDevices()));
    }

    /// <summary>This round's computers; after a restart of the app, all that still have a result.</summary>
    private List<FleetReportDevice> ReportDevices()
        => (_round?.Rows ?? Devices.Where(r => r.HasRun).ToList())
            .Select(r => new FleetReportDevice(r.Name, r.About, r.RootNote, r.Device.Took, r.Device.Running, r.Device.Error, r.Device.Items)).ToList();

    internal string ReportHtml()
        => FleetReport.ToHtml(new(Environment.MachineName, _round?.Started, _round?.Finished ?? DateTime.Now, _round?.Finished != null, ReportDevices()),
            ThemeManager.Style, ThemeManager.IsDark);

    private void Report()
    {
        if (!HasResults) return;
        var pick = new Microsoft.Win32.SaveFileDialog
        {
            Title = Localizer.T("fleet.report"), Filter = "HTML|*.html", DefaultExt = ".html",
            FileName = $"{Localizer.T("fleet.report.title")} {_round?.Finished ?? DateTime.Now:yyyy-MM-dd HHmm}.html",
        };
        if (pick.ShowDialog() != true) return;
        try
        {
            File.WriteAllText(pick.FileName, ReportHtml());
            _roundSeen = true;
            Message = Localizer.Format("fleet.report.saved", pick.FileName);
            AuditLog.Action("批量部署：导出报告 " + pick.FileName);
            OnPropertyChanged(nameof(ShowRoundDone));
            System.Diagnostics.Process.Start(new System.Diagnostics.ProcessStartInfo(pick.FileName) { UseShellExecute = true });
        }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException or System.ComponentModel.Win32Exception)
        {
            Message = Localizer.Format("fleet.failed", ex.Message);
        }
    }

    private async Task EnableManaged()
    {
        if (!Dialogs.ConfirmDanger(Localizer.T("fleet.managed.confirm"), Localizer.T("nav.fleet"), Localizer.T("fleet.managed.enable"))) return;
        var result = await FleetSetup.RequestEnableAsync();
        AuditLog.Action($"批量部署：开启受管模式 → {result}");
        Message = Localizer.T("fleet.managed." + result);
    }
}
