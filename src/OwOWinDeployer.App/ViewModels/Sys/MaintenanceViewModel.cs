using System.Collections.ObjectModel;
using System.Windows;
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

    public MaintenanceViewModel()
    {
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

    private bool _hasLoadedEvents;

    protected override void OnCultureChanged()
    {
        base.OnCultureChanged();
        foreach (var r in Repairs) r.RaiseAllPropertiesChanged();
        if (!_hasLoadedEvents) EventNote = Localizer.T("maint.event.note");
    }

    // ── Event log ─────────────────────────────────────────────────────────
    private bool _isLoadingEvents;
    public bool IsLoadingEvents { get => _isLoadingEvents; set => Set(ref _isLoadingEvents, value); }

    private string _eventNote = Localizer.T("maint.event.note");
    public string EventNote { get => _eventNote; set => Set(ref _eventNote, value); }

    private async Task LoadEventsAsync()
    {
        IsLoadingEvents = true;
        EventNote = Localizer.T("maint.event.reading");
        var rows = await EventLogReader.RecentAsync();
        Events.Clear();
        foreach (var e in rows) Events.Add(e);
        IsLoadingEvents = false;
        _hasLoadedEvents = true;
        var crashes = rows.Count(r => r.IsCrash);
        EventNote = rows.Count == 0
            ? Localizer.T("maint.event.none")
            : Localizer.Format("maint.event.summary", rows.Count) + (crashes > 0 ? Localizer.Format("maint.event.summaryCrash", crashes) : "");
    }
}
