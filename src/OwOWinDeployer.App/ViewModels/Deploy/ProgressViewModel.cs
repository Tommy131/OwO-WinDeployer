using System.Collections.ObjectModel;
using System.Diagnostics;
using System.Windows;
using OwOWinDeployer.App.Services;
using OwOWinDeployer.Core.Engine;
using OwOWinDeployer.Core.I18n;

namespace OwOWinDeployer.App.ViewModels.Deploy;

/// <summary>The "运行进度" page. Operations are serialized by the host; each task is a row created via
/// <see cref="Enqueue"/> (shown 排队 while it waits), then driven by Start/Step/Live/Done against that
/// row reference — so a new task never overwrites the running one. History persists; tiles are cumulative.</summary>
public sealed class ProgressViewModel : LocalizedObject
{
    private readonly Stopwatch _sw = new();
    private ProgressItemViewModel? _currentRow;
    private string _op = RunOps.Install;
    private Func<string> _overallText = () => Localizer.T("progress.idle");
    private TimeSpan? _remaining;
    private int _runTotal, _runDone, _runOk, _runFailed, _runSkipped, _runCanceled;
    private bool _filterFailedOnly;

    public ObservableCollection<ProgressItemViewModel> Items { get; } = new();
    public IEnumerable<ProgressItemViewModel> VisibleItems =>
        _filterFailedOnly ? Items.Where(i => i.Kind is "failed" or "interrupted") : Items;

    public bool FilterFailedOnly
    {
        get => _filterFailedOnly;
        set
        {
            if (Set(ref _filterFailedOnly, value))
                OnPropertyChanged(nameof(VisibleItems));
        }
    }

    public ProgressViewModel() => LoadHistory();

    /// <summary>Populate the list from progress.jsonl so previous results survive a restart.</summary>
    private void LoadHistory()
    {
        var records = RunHistory.ReadAll();
        foreach (var rec in records.Count > 500 ? records.Skip(records.Count - 500) : records)
        {
            var kind = rec.Status switch
            {
                "成功" => "ok",
                "失败" => "failed",
                "已取消" => "canceled",
                "已中断" => "interrupted",
                _ => "skip",
            };
            var vm = new ProgressItemViewModel(rec.Name, rec.Op, rec.OpCode ?? "", legacyVerb: rec.Op)
            {
                Id = rec.Id, Kind = kind, Version = rec.Version,
            };
            // Older lines only have the text; that of an interrupted row was always ours.
            if (rec.ReasonKey == null && kind == "interrupted") vm.SetReason("progress.interruptedReason", null, null);
            else vm.SetReason(rec.ReasonKey, rec.ReasonArgs, rec.ReasonRaw ?? rec.Message);
            vm.RetryRequested += r => RetryRequested?.Invoke(r);
            var time = string.IsNullOrEmpty(rec.StartedAt) ? "" : $"{rec.StartedAt} → {rec.EndedAt}";
            TimeSpan? dur = rec.DurationMs > 0 ? TimeSpan.FromMilliseconds(rec.DurationMs) : null;
            vm.LoadHistorical(time, dur, rec.Steps);
            Items.Add(vm);
        }
        RaiseCounts();
    }

    private double _percent;
    public double Percent { get => _percent; set => Set(ref _percent, value); }

    /// <summary>Built when read, so that it follows the language.</summary>
    public string Overall => _overallText();
    private void SetOverall(Func<string> text) { _overallText = text; OnPropertyChanged(nameof(Overall)); }

    private string _current = "";
    public string Current { get => _current; set => Set(ref _current, value); }

    public string CurrentLabel => Localizer.Format("progress.currentLabel", RunOps.Label(_op));

    private string _liveProgress = "";
    public string LiveProgress { get => _liveProgress; private set => Set(ref _liveProgress, value); }
    public void OnLiveProgress(string msg) => LiveProgress = msg;

    public string Eta => _remaining is not { } r ? "" : r.TotalMinutes >= 1
        ? Localizer.Format("progress.etaMin", (int)r.TotalMinutes, r.Seconds)
        : Localizer.Format("progress.etaSec", r.Seconds);
    private void SetRemaining(TimeSpan? remaining) { _remaining = remaining; OnPropertyChanged(nameof(Eta)); }

    private bool _canSkip;
    /// <summary>The running step is one that can be skipped; set by the host around each step of a batch.</summary>
    public bool CanSkip
    {
        get => _canSkip;
        set { if (Set(ref _canSkip, value)) System.Windows.Input.CommandManager.InvalidateRequerySuggested(); }
    }

    private string _log = "";
    public string Log { get => _log; set { if (Set(ref _log, value)) OnPropertyChanged(nameof(HasLog)); } }
    public bool HasLog => _log.Length > 0;

    /// <summary>Shown on the empty page; set by the shell.</summary>
    public RelayCommand? OpenInstallCommand { get; set; }

    private bool _isRunning;
    public bool IsRunning { get => _isRunning; set { if (Set(ref _isRunning, value)) OnPropertyChanged(nameof(HasReport)); } }

    public event Action? CancelRequested;
    public event Action? SkipCurrentRequested;
    public event Action<ProgressItemViewModel>? RetryRequested;
    public event Action? RetryFailedRequested;

    public RelayCommand CancelCommand => _cancelCommand ??= new RelayCommand(_ => CancelRequested?.Invoke(), _ => IsRunning);
    private RelayCommand? _cancelCommand;
    public RelayCommand SkipCurrentCommand => _skipCommand ??= new RelayCommand(_ => SkipCurrentRequested?.Invoke(), _ => IsRunning && CanSkip);
    private RelayCommand? _skipCommand;
    public RelayCommand ToggleFailedFilterCommand => _toggleFailedFilter ??= new RelayCommand(_ => FilterFailedOnly = !FilterFailedOnly);
    private RelayCommand? _toggleFailedFilter;
    public RelayCommand RetryFailedCommand => _retryFailed ??= new RelayCommand(_ => RetryFailedRequested?.Invoke(), _ => !IsRunning && Items.Any(i => i.CanRetry));
    private RelayCommand? _retryFailed;

    public RelayCommand OpenTotalLogCommand => _openTotal ??= new RelayCommand(_ => RunHistory.Open());
    private RelayCommand? _openTotal;
    public RelayCommand ClearRecordsCommand => _clearRecords ??= new RelayCommand(_ => ClearRecords(), _ => Items.Count > 0 && !IsRunning);
    private RelayCommand? _clearRecords;

    // Cumulative tiles over the full history (reset only by 清空历史).
    public int OkCount => Items.Count(i => i.Kind == "ok");
    public int FailedCount => Items.Count(i => i.Kind is "failed" or "interrupted");
    public int RunningCount => Items.Count(i => i.Kind == "running");
    public int QueuedCount => Items.Count(i => i.Kind == "queued");
    public bool HasFailedOrInterrupted => FailedCount > 0;
    public bool LastRunHadFailures => _runFailed > 0 && !IsRunning;

    /// <summary>Add a 排队 row immediately (before the op acquires the run lock). Returns the row.</summary>
    public ProgressItemViewModel Enqueue(string id, string name, string method, string op, string? version = null)
    {
        var vm = new ProgressItemViewModel(name, method, op) { Id = id, Kind = "queued", Version = version };
        vm.RetryRequested += r => RetryRequested?.Invoke(r);
        Items.Add(vm);
        OnPropertyChanged(nameof(VisibleItems));
        RaiseCounts();
        return vm;
    }

    public void BeginRun(string op, int total)
    {
        _op = op;
        _runTotal = total; _runDone = 0; _runOk = 0; _runFailed = 0; _runSkipped = 0; _runCanceled = 0;
        IsRunning = true;
        Report = null;
        Percent = 0; Current = ""; SetRemaining(null); LiveProgress = "";
        SetOverall(() => Localizer.Format("progress.progressN", _runDone, _runTotal));
        if (Items.Count > total) Append("");
        Append($"── {DateTime.Now:HH:mm:ss} {RunOps.Label(op)} ──");
        _sw.Restart();
        OnPropertyChanged(nameof(CurrentLabel));
        OnPropertyChanged(nameof(LastRunHadFailures));
        RaiseCounts();
    }

    public void Start(ProgressItemViewModel row)
    {
        _currentRow = row;
        row.Kind = "running"; row.MarkStarted();
        Current = row.Name;
        LiveProgress = "";
        Append($"→ {row.Verb} {row.Name} …");
        RaiseCounts();
    }

    /// <summary>A granular step for the running row + the log.</summary>
    public void OnStep(string msg)
    {
        _currentRow?.AddDetail($"{DateTime.Now:HH:mm:ss}  {msg}");
        Append($"   · {msg}");
    }

    public void Done(ProgressItemViewModel row, StepStatus status, string? message)
    {
        var given = message;
        message = WingetErrors.Explain(message);
        row.Kind = status switch
        {
            StepStatus.Ok => "ok",
            StepStatus.Failed => "failed",
            _ => "skip",
        };
        SetReason(row, status, given);
        row.MarkEnded();
        PersistRecord(row, row.Kind, message);

        if (message != "already installed")
        {
            _runDone++;
            if (status == StepStatus.Failed) { _runFailed++; Append($"✗ {row.Name}: {message}"); }
            else if (status == StepStatus.Skipped) { _runSkipped++; Append($"↷ {row.Name}" + (string.IsNullOrEmpty(message) ? "" : $" — {message}")); }
            else { _runOk++; Append(string.IsNullOrEmpty(message) ? $"✓ {row.Name}" : $"✓ {row.Name} — {message}"); }
            Percent = _runTotal == 0 ? 100 : Math.Round(_runDone * 100.0 / _runTotal);
            SetRemaining(EstimateRemaining());
        }
        OnPropertyChanged(nameof(Overall));
        OnPropertyChanged(nameof(VisibleItems));
        RaiseCounts();
    }

    /// <summary>Mark an unstarted queued row as canceled (not failed). <paramref name="inRun"/> is false for a row
    /// whose run never began, so that the counts of another run stay as they are.</summary>
    public void MarkCanceled(ProgressItemViewModel row, bool inRun = true)
    {
        row.Kind = "canceled";
        row.SetReason(null, null, null);
        row.MarkEnded();
        if (inRun) { _runDone++; _runCanceled++; }
        PersistRecord(row, "canceled", Localizer.T("progress.kind.canceled"));
        Append($"○ {row.Name} — {Localizer.T("progress.kind.canceled")}");
        OnPropertyChanged(nameof(VisibleItems));
        RaiseCounts();
    }

    /// <summary>Called when the user exits mid-run so pending/running tasks appear as interrupted next launch.</summary>
    public void MarkInterruptedOnExit()
    {
        foreach (var row in Items.Where(r => r.Kind is "running" or "queued").ToList())
        {
            row.Kind = "interrupted";
            row.SetReason("progress.interruptedReason", null, null);
            row.MarkEnded();
            PersistRecord(row, "interrupted", row.Reason);
        }
        RaiseCounts();
    }

    /// <summary>Add an already-running row for a QUICK (non-queued) op — independent of the active run,
    /// so process-level start/stop/restart never wait behind a long install/update.</summary>
    public ProgressItemViewModel AddRunningRow(string id, string name, string method, string op)
    {
        var vm = new ProgressItemViewModel(name, method, op) { Id = id, Kind = "running" };
        vm.RetryRequested += r => RetryRequested?.Invoke(r);
        vm.MarkStarted();
        Items.Add(vm);
        Append($"→ {vm.Verb} {name} …");
        OnPropertyChanged(nameof(VisibleItems));
        RaiseCounts();
        return vm;
    }

    /// <summary>Finish a quick-op row independently of the active run.</summary>
    public void FinishRow(ProgressItemViewModel row, StepStatus status, string? message)
    {
        var given = message;
        message = WingetErrors.Explain(message);
        row.Kind = status switch
        {
            StepStatus.Ok => "ok",
            StepStatus.Failed => "failed",
            _ => "skip",
        };
        SetReason(row, status, given);
        row.MarkEnded();
        PersistRecord(row, row.Kind, message);
        if (status == StepStatus.Failed) Append($"✗ {row.Name}: {message}");
        else Append(string.IsNullOrEmpty(message) ? $"✓ {row.Name}" : $"✓ {row.Name} — {message}");
        OnPropertyChanged(nameof(VisibleItems));
        RaiseCounts();
    }

    public void EndRun()
    {
        IsRunning = false;
        CanSkip = false;
        _currentRow = null;
        Current = ""; SetRemaining(null); LiveProgress = "";
        Percent = _runCanceled > 0 || _runSkipped > 0 || _runFailed > 0
            ? (_runTotal == 0 ? 100 : Math.Min(100, Math.Round(_runDone * 100.0 / _runTotal)))
            : 100;
        SetOverall(() =>
            _runFailed > 0 ? Localizer.Format("progress.doneSummaryFailed", _runOk, _runFailed, _runSkipped + _runCanceled)
            : _runSkipped + _runCanceled > 0 ? Localizer.Format("progress.doneSummarySkipped", _runOk, _runSkipped + _runCanceled)
            : Localizer.Format("progress.doneSummary", _runOk, _runFailed));
        Append(Localizer.T("progress.logEnd"));
        OnPropertyChanged(nameof(LastRunHadFailures));
        RaiseCounts();
    }

    private string? _report;
    /// <summary>The report of the last run.</summary>
    public string? Report { get => _report; set { if (Set(ref _report, value)) OnPropertyChanged(nameof(HasReport)); } }
    public bool HasReport => _report != null && !IsRunning;
    public RelayCommand OpenReportCommand => _openReport ??= new RelayCommand(_ => OpenReport());
    private RelayCommand? _openReport;

    private void OpenReport()
    {
        try { if (_report != null) System.Diagnostics.Process.Start(new System.Diagnostics.ProcessStartInfo(_report) { UseShellExecute = true }); }
        catch (Exception e) when (e is System.ComponentModel.Win32Exception or System.IO.FileNotFoundException)
        {
            Dialogs.Show(Localizer.Format("install.report.failOpen", e.Message), Localizer.T("install.report.title"), MessageBoxButton.OK, MessageBoxImage.Warning);
        }
    }

    private void ClearRecords()
    {
        if (!Dialogs.ConfirmDanger(Localizer.T("progress.clearConfirmBody"), Localizer.T("progress.clearConfirmTitle"), Localizer.T("log.clear"))) return;
        Items.Clear();
        _currentRow = null;
        Log = "";
        Percent = 0; SetOverall(() => Localizer.T("progress.idle")); Current = ""; SetRemaining(null);
        Report = null;
        RunHistory.Clear();
        RaiseCounts();
    }

    private static void SetReason(ProgressItemViewModel row, StepStatus status, string? message)
    {
        if (status != StepStatus.Failed) { row.SetReason(null, null, null); return; }
        var (key, args) = ReasonText.Find(message);
        row.SetReason(key, args, message);
    }

    private void PersistRecord(ProgressItemViewModel row, string kind, string? message)
    {
        try
        {
            RunHistory.Append(new RunRecord
            {
                Time = DateTime.Now.ToString("yyyy-MM-dd HH:mm:ss"),
                Op = row.Verb,
                OpCode = RunOps.IsKnown(row.Op) ? row.Op : null,
                Version = row.Version,
                ReasonKey = row.ReasonKey,
                ReasonArgs = row.ReasonArgs,
                ReasonRaw = row.ReasonRaw,
                Id = row.Id,
                Name = row.Name,
                Status = kind switch
                {
                    "ok" => "成功",
                    "failed" => "失败",
                    "canceled" => "已取消",
                    "interrupted" => "已中断",
                    _ => "跳过",
                },
                Message = message,
                StartedAt = row.StartTime?.ToString("HH:mm:ss") ?? "",
                EndedAt = row.EndTime?.ToString("HH:mm:ss") ?? "",
                DurationMs = row.StartTime != null && row.EndTime != null ? (long)(row.EndTime.Value - row.StartTime.Value).TotalMilliseconds : 0,
                Steps = row.Details.ToList(),
            });
        }
        catch { /* logging must not break the run */ }
    }

    private TimeSpan? EstimateRemaining()
        => _runDone == 0 || _runDone >= _runTotal ? null
            : TimeSpan.FromSeconds(_sw.Elapsed.TotalSeconds / _runDone * (_runTotal - _runDone));

    private void Append(string line) => Log += line + Environment.NewLine;

    private void RaiseCounts()
    {
        OnPropertyChanged(nameof(OkCount));
        OnPropertyChanged(nameof(FailedCount));
        OnPropertyChanged(nameof(RunningCount));
        OnPropertyChanged(nameof(QueuedCount));
        OnPropertyChanged(nameof(HasFailedOrInterrupted));
        OnPropertyChanged(nameof(VisibleItems));
    }

    /// <summary>The page's own lines are computed and refresh via the blanket notify; the rows are told one by one.</summary>
    protected override void OnCultureChanged()
    {
        foreach (var row in Items) row.RaiseAllPropertiesChanged();
        base.OnCultureChanged();
    }
}
