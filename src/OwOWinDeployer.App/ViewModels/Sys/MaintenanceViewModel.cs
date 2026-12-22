using System.Collections.ObjectModel;
using System.Windows;
using OwOWinDeployer.App.Services;
using OwOWinDeployer.Core.I18n;

namespace OwOWinDeployer.App.ViewModels.Sys;

public sealed class RepairRowViewModel
{
    public RepairAction Action { get; }
    public RepairRowViewModel(RepairAction a) { Action = a; }
    public string Title => Action.Title;
    public string Detail => Action.Detail;
    public bool NeedsAdmin => Action.Elevate;
    public bool Risky => Action.Risky;
}

/// <summary>The "系统维护" page: one-click Windows repair commands (SFC/DISM/chkdsk/network/…),
/// a link to disk cleanup, and a recent-error / crash log triage — the repair technician's bench.</summary>
public sealed class MaintenanceViewModel : LocalizedObject
{
    public ObservableCollection<RepairRowViewModel> Repairs { get; } = new();
    public ObservableCollection<EventRow> Events { get; } = new();

    public RelayCommand RunRepairCommand { get; }
    public RelayCommand RefreshEventsCommand { get; }
    /// <summary>Set by the shell, which owns navigation.</summary>
    public RelayCommand? OpenDiskCleanCommand { get; set; }

    public MaintenanceViewModel()
    {
        foreach (var a in RepairCommands.All) Repairs.Add(new RepairRowViewModel(a));
        RunRepairCommand = new RelayCommand(p => { if (p is RepairRowViewModel r) RunRepair(r); });
        RefreshEventsCommand = new RelayCommand(_ => _ = LoadEventsAsync(), _ => !IsLoadingEvents);
    }

    // ── Repair ────────────────────────────────────────────────────────────
    private void RunRepair(RepairRowViewModel r)
    {
        if (r.Risky && Dialogs.Show(Localizer.Format("maint.repair.riskyConfirm", r.Title, r.Detail),
                Localizer.T("maint.titleBox"), MessageBoxButton.YesNo, MessageBoxImage.Warning) != MessageBoxResult.Yes) return;
        var (ok, msg) = RepairCommands.Run(r.Action);
        if (!ok) Dialogs.Show(msg, r.Title, MessageBoxButton.OK, MessageBoxImage.Warning);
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
        var crashes = rows.Count(r => r.IsCrash);
        EventNote = rows.Count == 0
            ? Localizer.T("maint.event.none")
            : Localizer.Format("maint.event.summary", rows.Count) + (crashes > 0 ? Localizer.Format("maint.event.summaryCrash", crashes) : "");
    }
}
