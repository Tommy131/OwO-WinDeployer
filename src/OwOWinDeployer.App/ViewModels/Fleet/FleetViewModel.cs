using System.Collections.ObjectModel;
using System.IO;
using System.Net.Sockets;
using System.Windows;
using OwOWinDeployer.App.ViewModels.Deploy;
using OwOWinDeployer.Core.Engine;
using OwOWinDeployer.Core.I18n;
using OwOWinDeployer.Core.Models;

namespace OwOWinDeployer.App.ViewModels.Fleet;

/// <summary>The controller page: pair computers, send them the install center's selection, watch it happen.</summary>
public sealed class FleetViewModel : LocalizedObject
{
    private FleetController? _controller;
    private InstallCenterViewModel? _install;
    private Catalog? _catalog;
    private string _installRoot = "";
    private bool _customLocation;
    private bool _usersMayWrite;
    private Action? _openInstallCenter;
    private string _message = "";
    private bool _busy;

    public FleetViewModel()
    {
        ToggleCommand = new RelayCommand(_ => Toggle());
        PairCommand = new RelayCommand(async o => await Pair((FleetDeviceRow)o!));
        UnpairCommand = new RelayCommand(async o => await Unpair((FleetDeviceRow)o!));
        ProgramsCommand = new RelayCommand(async o => await ShowPrograms((FleetDeviceRow)o!));
        PreviewCommand = new RelayCommand(async _ => await Preview());
        DeployCommand = new RelayCommand(async _ => await Deploy());
        CancelCommand = new RelayCommand(async _ => await Cancel());
        ReportCommand = new RelayCommand(_ => Report());
        OpenInstallCommand = new RelayCommand(_ => _openInstallCenter?.Invoke());
        BrowseRootCommand = new RelayCommand(_ => BrowseRoot());
        EnableManagedCommand = new RelayCommand(async _ => await EnableManaged());
    }

    public RelayCommand ToggleCommand { get; }
    public RelayCommand PairCommand { get; }
    public RelayCommand UnpairCommand { get; }
    public RelayCommand ProgramsCommand { get; }
    public RelayCommand PreviewCommand { get; }
    public RelayCommand DeployCommand { get; }
    public RelayCommand CancelCommand { get; }
    public RelayCommand ReportCommand { get; }
    public RelayCommand EnableManagedCommand { get; }
    public RelayCommand OpenInstallCommand { get; }
    public RelayCommand BrowseRootCommand { get; }

    public ObservableCollection<FleetDeviceRow> Devices { get; } = new();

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
    public string Addresses => !IsListening ? "" : string.Join("   ", FtpServerViewModel.LocalIPv4()
        .Where(ip => ip != "127.0.0.1")
        .Select(ip => _controller!.Port == FleetWire.DefaultPort ? ip : $"{ip}:{_controller.Port}"));

    public string InstallRoot { get => _installRoot; set { if (Set(ref _installRoot, value)) RaiseDeploy(); } }
    public bool CustomLocation { get => _customLocation; set { if (Set(ref _customLocation, value)) { OnPropertyChanged(nameof(DefaultLocation)); RaiseDeploy(); } } }
    public bool DefaultLocation { get => !_customLocation; set { if (value) CustomLocation = false; } }

    /// <summary>Off (only administrators may change the installed programs) unless confirmed.</summary>
    public bool UsersMayWrite
    {
        get => _usersMayWrite;
        set
        {
            if (value == _usersMayWrite) return;
            if (value && Dialogs.Show(Localizer.T("fleet.root.openWarning"), Localizer.T("nav.fleet"),
                    MessageBoxButton.YesNo, MessageBoxImage.Warning) != MessageBoxResult.Yes)
                value = false;
            _usersMayWrite = value;
            OnPropertyChanged();
            OnPropertyChanged(nameof(AdminOnly));
        }
    }
    public bool AdminOnly { get => !_usersMayWrite; set { if (value) UsersMayWrite = false; } }

    public string Message { get => _message; set { if (Set(ref _message, value)) OnPropertyChanged(nameof(HasMessage)); } }
    public bool HasMessage => Message.Length > 0;

    private List<CatalogItem> Picked => _install?.Groups.SelectMany(g => g.Items).Where(i => i.IsSelected).Select(i => i.Model).ToList() ?? new();
    private List<string> Selection => Picked.Select(i => i.Id).ToList();

    public string CountText => Localizer.Format("fleet.count", Picked.Count);
    public string SelectionPreview
    {
        get
        {
            var names = Picked.Select(i => i.Name).ToList();
            return string.Join(", ", names.Take(6)) + (names.Count > 6 ? " …" : "");
        }
    }
    public bool HasSelection => Picked.Count > 0;

    private IReadOnlyList<FleetPickRow> _fullList = [];
    private CancellationTokenSource? _versions;
    public IReadOnlyList<FleetPickRow> FullList => _fullList;

    /// <summary>The list is about to be shown: rebuild it and look up versions in the background.</summary>
    public void OpenList()
    {
        CloseList();
        if (_catalog == null) return;
        _fullList = FleetPickRow.Build(_catalog, Selection);
        _versions = new CancellationTokenSource();
        _ = FleetPickRow.LoadVersionsAsync(_fullList, DetailService.GetVersionsAsync, _versions.Token);
        OnPropertyChanged(nameof(FullList));
        OnPropertyChanged(nameof(FullListTitle));
    }

    /// <summary>Stop asking for versions nobody is looking at; those already found stay cached.</summary>
    public void CloseList()
    {
        _versions?.Cancel();
        _versions = null;
    }

    public string FullListTitle => Localizer.Format("fleet.list.title", FullList.Count);

    /// <summary>Only the spelling is taken from here: the folder is made and checked on each managed computer.</summary>
    private void BrowseRoot()
    {
        var dialog = new Microsoft.Win32.OpenFolderDialog { Title = Localizer.T("fleet.where.root") };
        if (Directory.Exists(InstallRoot)) dialog.InitialDirectory = InstallRoot;
        if (dialog.ShowDialog() == true) InstallRoot = dialog.FolderName;
    }

    /// <summary>A network folder or a whole drive is refused by every managed computer, so say it here already.</summary>
    private static bool LooksUnusable(string root)
        => root.StartsWith(@"\\") || string.Equals(Path.GetPathRoot(root)?.TrimEnd('\\'), root.TrimEnd('\\'), StringComparison.OrdinalIgnoreCase);

    private int TargetCount => Devices.Count(r => r.Selected && r.Ready);
    public string DeployText => TargetCount > 0 ? Localizer.Format("fleet.deploy.n", TargetCount) : Localizer.T("fleet.deploy");
    /// <summary>Why deploying isn't possible yet, so that a disabled button explains itself.</summary>
    public string BlockedReason => TargetCount == 0 ? Localizer.T("fleet.need.targets")
        : !HasSelection ? Localizer.T("fleet.need.software")
        : CustomLocation && Root == null ? Localizer.T("fleet.need.root")
        : Root is { } root && LooksUnusable(root) ? Localizer.T("fleet.root.path") : "";
    public bool HasBlockedReason => BlockedReason.Length > 0;
    public bool CanDeploy => !_busy && BlockedReason.Length == 0;
    public bool CanPreview => CanDeploy;
    public bool CanStop => Devices.Any(r => r.Selected && r.Device.Running);
    public bool HasResults => Devices.Any(r => r.Device.RunId != null && !r.Device.Running && r.Device.Items.Count > 0);

    private void RaiseDeploy()
    {
        foreach (var name in new[] { nameof(DeployText), nameof(BlockedReason), nameof(HasBlockedReason), nameof(CanDeploy), nameof(CanPreview), nameof(CanStop), nameof(HasResults) })
            OnPropertyChanged(name);
    }

    /// <summary>The selection lives on another page, so re-read it when this one is shown.</summary>
    public void Refresh() => OnPropertyChanged(string.Empty);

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
        Sync();
        OnPropertyChanged(string.Empty);
    }

    private void Sync()
    {
        var devices = _controller?.Devices ?? [];
        foreach (var gone in Devices.Where(r => !devices.Contains(r.Device)).ToList()) Devices.Remove(gone);
        foreach (var d in devices)
            if (Devices.All(r => r.Device != d)) Devices.Add(new FleetDeviceRow(d, RaiseDeploy));
        foreach (var row in Devices) row.RaiseAllPropertiesChanged();
        OnPropertyChanged(string.Empty);
    }

    private async Task Pair(FleetDeviceRow row)
    {
        if (row.Code.Trim().Length != 6) { row.Notice = Localizer.T("fleet.code.short"); return; }
        row.Notice = Localizer.T("fleet.code.checking");
        var ok = await _controller!.PairAsync(row.Device, row.Code);
        row.Code = "";
        row.Notice = ok ? "" : Localizer.T("fleet.code.wrong");
        if (ok) AuditLog.Action($"批量部署：已配对 {row.Name}");
        Sync();
    }

    private async Task Unpair(FleetDeviceRow row)
    {
        if (Dialogs.Show(Localizer.Format("fleet.unpair.confirm", row.Name), Localizer.T("nav.fleet"),
                MessageBoxButton.YesNo, MessageBoxImage.Question) != MessageBoxResult.Yes) return;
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
            row.Notice = Localizer.Format("fleet.failed", ex.Message);
        }
    }

    private List<FleetDeviceRow> Targets() => Devices.Where(r => r.Selected && r.Ready).ToList();

    private string? Root => !CustomLocation || string.IsNullOrWhiteSpace(InstallRoot) ? null : InstallRoot.Trim();

    /// <summary>An agent from before versions were sent would silently install the newest instead.</summary>
    private static bool TooOld(FleetDeviceRow row, Dictionary<string, string> versions)
    {
        if (versions.Count == 0 || row.Device.TakesVersions) { row.Notice = ""; return false; }
        row.Notice = Localizer.T("fleet.tooOld");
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
        finally { _busy = false; RaiseDeploy(); }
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
        }
        Sync();
    }

    private async Task Cancel()
    {
        foreach (var row in Devices.Where(r => r.Selected && r.Device.Running).ToList())
            await Guard(row, () => _controller!.CancelAsync(row.Device));
    }

    private void Report()
    {
        var done = Devices.Where(r => r.Device.RunId != null && !r.Device.Running && r.Device.Items.Count > 0).ToList();
        if (done.Count == 0) { Message = Localizer.T("fleet.report.none"); return; }
        var pick = new Microsoft.Win32.OpenFolderDialog { Title = Localizer.T("fleet.report") };
        if (pick.ShowDialog() != true) return;
        var byId = _catalog!.Items.ToDictionary(i => i.Id, StringComparer.OrdinalIgnoreCase);
        try
        {
            foreach (var row in done)
            {
                var summary = new RunSummary();
                foreach (var item in row.Device.Items)
                    summary.Results.Add(new RunResult
                    {
                        Item = byId.GetValueOrDefault(item.Id) ?? new CatalogItem { Id = item.Id, Name = item.Name },
                        Status = item.Status switch
                        {
                            FleetItemStatus.Ok => StepStatus.Ok,
                            FleetItemStatus.Failed or FleetItemStatus.Blocked => StepStatus.Failed,
                            _ => StepStatus.Skipped,
                        },
                        Message = new FleetItemRow(item).Detail,
                    });
                var name = string.Concat(row.Name.Split(Path.GetInvalidFileNameChars()));
                File.WriteAllText(Path.Combine(pick.FolderName, $"fleet-{name}-{DateTime.Now:yyyyMMdd-HHmm}.html"),
                    DeployReport.ToHtml(summary, row.RootNote == null ? row.Name : $"{row.Name} · {row.RootNote}", DateTime.Now));
            }
            Message = Localizer.Format("fleet.report.saved", done.Count, pick.FolderName);
        }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException)
        {
            Message = Localizer.Format("fleet.failed", ex.Message);
        }
    }

    private async Task EnableManaged()
    {
        if (Dialogs.Show(Localizer.T("fleet.managed.confirm"), Localizer.T("nav.fleet"),
                MessageBoxButton.YesNo, MessageBoxImage.Warning) != MessageBoxResult.Yes) return;
        var result = await FleetSetup.RequestEnableAsync();
        AuditLog.Action($"批量部署：开启受管模式 → {result}");
        Message = Localizer.T("fleet.managed." + result);
    }
}
