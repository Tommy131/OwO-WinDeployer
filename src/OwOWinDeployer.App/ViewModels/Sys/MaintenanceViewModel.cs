using System.Collections.ObjectModel;
using System.Windows;
using System.Windows.Input;
using OwOWinDeployer.App.Services;
using OwOWinDeployer.Core.I18n;

namespace OwOWinDeployer.App.ViewModels.Sys;

public sealed class RepairRowViewModel : ObservableObject
{
    public RepairAction Action { get; }
    public RepairRowViewModel(RepairAction a) { Action = a; }
    public string Title => Action.Title;
    public string Detail => Action.Detail;
    public bool NeedsAdmin => Action.Elevate;
    public bool Risky => Action.Risky;
    public bool CanCheck => Action.Check != null;
    public string RunText => Localizer.T(Action.Check != null && Action.Id != "dism-clean" ? "maint.repair.fix" : "maint.repair.run");
    public string RunTip => string.Join(Environment.NewLine, Action.Steps.Select(step => step.Command));
    public string? CheckTip => Action.Check;
    /// <summary>One sentence for the names that say nothing to most people.</summary>
    public string Help => Action.Id switch
    {
        "dism" => Localizer.T("maint.repair.help.dism"),
        "gpupdate" => Localizer.T("maint.repair.help.gpupdate"),
        _ => "",
    };
    public bool HasHelp => Help.Length > 0;
}

/// <summary>The "系统维护" page: one-click Windows repair commands (SFC/DISM/chkdsk/network/…),
/// a link to disk cleanup, and a recent-error / crash log triage — the repair technician's bench.</summary>
public sealed class MaintenanceViewModel : LocalizedObject
{
    public ObservableCollection<RepairRowViewModel> Repairs { get; } = new();
    public ObservableCollection<EventRow> Events { get; } = new();

    public RelayCommand RunRepairCommand { get; }
    public RelayCommand CheckCommand { get; }
    public RelayCommand RefreshEventsCommand { get; }
    public RelayCommand RelaunchAdminCommand { get; }
    /// <summary>Set by the shell, which owns navigation.</summary>
    public RelayCommand? OpenDiskCleanCommand { get; set; }

    public bool ShowAdminHint => !AppInfo.IsAdministrator;
    private readonly Func<Task<List<EventRow>>> _readEvents;

    public MaintenanceViewModel() : this(() => EventLogReader.RecentAsync()) { }

    internal MaintenanceViewModel(Func<Task<List<EventRow>>> readEvents)
    {
        _readEvents = readEvents;
        foreach (var a in RepairCommands.All) Repairs.Add(new RepairRowViewModel(a));
        RunRepairCommand = new RelayCommand(p => { if (p is RepairRowViewModel r) RunRepair(r); });
        CheckCommand = new RelayCommand(p => { if (p is RepairRowViewModel r) Start(r, checkOnly: true); });
        RefreshEventsCommand = new RelayCommand(_ => _ = LoadEventsAsync(), _ => !IsLoadingEvents);
        RelaunchAdminCommand = new RelayCommand(_ => App.RelaunchElevated("nav.maintenance"));
    }

    // ── Repair ────────────────────────────────────────────────────────────
    private void RunRepair(RepairRowViewModel r)
    {
        var agreed = r.Risky ? Dialogs.ConfirmDanger(r.Action.Before, r.Title, r.RunText)
            : Dialogs.Show(r.Action.Before, r.Title, MessageBoxButton.OKCancel, MessageBoxImage.Information, r.RunText) == MessageBoxResult.OK;
        if (agreed) Start(r, checkOnly: false);
    }

    private static void Start(RepairRowViewModel r, bool checkOnly)
    {
        var (ok, msg) = RepairCommands.Run(r.Action, checkOnly);
        if (!ok) Dialogs.Show(msg, r.Title, MessageBoxButton.OK, MessageBoxImage.Warning);
    }

    public bool HasLoadedEvents { get; private set; }

    protected override void OnCultureChanged()
    {
        base.OnCultureChanged();
        foreach (var r in Repairs) r.RaiseAllPropertiesChanged();
    }

    // ── Event log ─────────────────────────────────────────────────────────
    private bool _isLoadingEvents;
    public bool IsLoadingEvents => _isLoadingEvents;
    public bool ShowInitialReading => IsLoadingEvents && !HasLoadedEvents;
    public string EventNote
    {
        get
        {
            if (IsLoadingEvents) return Localizer.T("maint.event.reading");
            if (Events.Count == 0) return Localizer.T("maint.event.none");
            var crashes = Events.Count(e => e.IsCrash);
            return Localizer.Format("maint.event.summary", Events.Count) +
                (crashes > 0 ? Localizer.Format("maint.event.summaryCrash", crashes) : "");
        }
    }

    internal async Task LoadEventsAsync()
    {
        if (IsLoadingEvents) return;
        SetLoading(true);
        try
        {
            var rows = await _readEvents();
            Events.Clear();
            foreach (var row in rows) Events.Add(row);
            HasLoadedEvents = true;
            OnPropertyChanged(nameof(HasLoadedEvents));
        }
        finally { SetLoading(false); }
    }

    private void SetLoading(bool loading)
    {
        Set(ref _isLoadingEvents, loading, nameof(IsLoadingEvents));
        OnPropertyChanged(nameof(EventNote));
        OnPropertyChanged(nameof(ShowInitialReading));
        CommandManager.InvalidateRequerySuggested();
    }
}
