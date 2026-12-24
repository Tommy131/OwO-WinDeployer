using System.IO;
using System.Windows;
using System.Windows.Threading;
using OwOWinDeployer.Core;
using OwOWinDeployer.Core.I18n;

namespace OwOWinDeployer.App.ViewModels.Fleet;

/// <summary>The managed computer's status window: who manages it, what is being installed, and the way out.</summary>
public sealed class FleetAgentViewModel : LocalizedObject
{
    private readonly FleetAgent _agent;
    private readonly CancellationTokenSource _stop = new();
    private readonly DispatcherTimer _timer;
    private readonly string _stateDir;
    private string _address;

    public FleetAgentViewModel() : this(CreateAgent(out var stateDir), stateDir, run: true) { }

    internal FleetAgentViewModel(FleetAgent agent, string stateDir, bool run)
    {
        _agent = agent;
        _stateDir = stateDir;
        _address = agent.ControllerAddress ?? "";
        agent.Changed += () => Application.Current?.Dispatcher.BeginInvoke(() => OnPropertyChanged(string.Empty));

        SaveAddressCommand = new RelayCommand(_ => _agent.ControllerAddress = _address);
        ReopenCommand = new RelayCommand(_ => _agent.OpenPairing());
        StopRunCommand = new RelayCommand(_ => _agent.CancelRun());
        UnpairCommand = new RelayCommand(_ => Unpair());
        LeaveCommand = new RelayCommand(_ => Leave());

        // the code expires and connections come and go without an event for each
        _timer = new DispatcherTimer { Interval = TimeSpan.FromSeconds(3) };
        _timer.Tick += (_, _) => OnPropertyChanged(string.Empty);
        _timer.Start();
        if (run) _ = Task.Run(() => _agent.RunAsync(_stop.Token));
    }

    private static FleetAgent CreateAgent(out string stateDir)
    {
        stateDir = Path.Combine(AppPaths.DataRoot, "fleet-agent");
        FleetPolicy.LockToAdministrators(stateDir);
        var catalogDir = CatalogLoader.FindCatalogDir(AppContext.BaseDirectory)
            ?? throw new FileNotFoundException("catalog not found");
        return new FleetAgent(new FleetAgentOptions
        {
            StateDir = stateDir,
            DeviceName = Environment.MachineName,
            LoadCatalog = () => CatalogLoader.Load(Path.Combine(catalogDir, "catalog.json")),
            RepoRoot = Path.GetDirectoryName(catalogDir)!,
            OwnDirs = [AppContext.BaseDirectory],
            Audit = AuditLog.Action,
        });
    }

    public RelayCommand SaveAddressCommand { get; }
    public RelayCommand ReopenCommand { get; }
    public RelayCommand StopRunCommand { get; }
    public RelayCommand UnpairCommand { get; }
    public RelayCommand LeaveCommand { get; }

    public string ThisPc => Localizer.Format("fleet.thisPc", Environment.MachineName);
    public FleetTone Tone => !_agent.IsPaired ? (ShowCode ? FleetTone.Attention : FleetTone.Neutral)
        : _agent.Running ? FleetTone.Running : _agent.Connected ? FleetTone.Info : FleetTone.Neutral;
    public string Glyph => !_agent.IsPaired ? "\uE72E" : _agent.Running ? "\uE896" : _agent.Connected ? "\uE73E" : "\uE8CD";

    /// <summary>Six digits read better in two groups.</summary>
    public string CodeText => Code.Length == 6 ? Code.Insert(3, " ") : Code;
    private bool _showAddress;
    public bool ShowAddress { get => _showAddress; set => Set(ref _showAddress, value); }

    private FleetProgress Progress => FleetProgress.Of(_agent.Items);
    public bool HasItems => _agent.Items.Count > 0;
    public bool NoTask => IsPaired && !HasItems;
    public double Percent => Progress.Percent;
    public string Summary => Progress.RunText;

    public bool IsPaired => _agent.IsPaired;
    public bool IsUnpaired => !_agent.IsPaired;
    public string Code => _agent.PairingCode ?? "";
    public bool ShowCode => _agent.PairingCode != null;
    public bool CanReopen => !_agent.IsPaired && _agent.PairingCode == null;
    public string Status => !_agent.IsPaired ? Localizer.T(ShowCode ? "fleet.agent.waiting" : "fleet.agent.closed")
        : Localizer.Format(_agent.Connected ? "fleet.agent.managedBy" : "fleet.agent.lost", _agent.ControllerName ?? "");
    public bool Running => _agent.Running;
    public string RootText => _agent.Root is { } r ? Localizer.Format(r.AdminOnly ? "fleet.root.lockedAt" : "fleet.root.openAt", r.Path) : "";
    public bool HasRoot => _agent.Root != null;
    public IReadOnlyList<FleetItemRow> Items => _agent.Items.Select(i => new FleetItemRow(i, _agent.Running)).OrderBy(r => r.Order).ToList();
    public string Address { get => _address; set => Set(ref _address, value); }

    private void Unpair()
    {
        if (Dialogs.Show(Localizer.T("fleet.agent.unpairConfirm"), Localizer.T("fleet.agent.title"),
                MessageBoxButton.YesNo, MessageBoxImage.Question) == MessageBoxResult.Yes)
            _agent.Unpair();
    }

    private void Leave()
    {
        if (Dialogs.Show(Localizer.T("fleet.agent.leaveConfirm"), Localizer.T("fleet.agent.title"),
                MessageBoxButton.YesNo, MessageBoxImage.Warning) != MessageBoxResult.Yes) return;
        _stop.Cancel();
        _timer.Stop();
        _agent.Unpair();
        _agent.Dispose();
        FleetSetup.Disable(_stateDir);
        AuditLog.Action("受管代理：已退出受管模式");
        Application.Current.Shutdown();
    }
}
