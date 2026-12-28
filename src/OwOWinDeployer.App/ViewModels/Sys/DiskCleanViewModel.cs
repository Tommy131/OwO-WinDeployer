using System.Collections.ObjectModel;
using System.IO;
using System.Windows;
using System.Windows.Input;
using OwOWinDeployer.Core.DiskClean;
using OwOWinDeployer.Core.I18n;

namespace OwOWinDeployer.App.ViewModels.Sys;

/// <summary>The disk cleanup page: known caches and leftovers on one tab, what builds and coding agents leave
/// inside project folders on the other. Nothing is deleted without a scan, a selection and a confirmation.</summary>
public sealed class DiskCleanViewModel : LocalizedObject
{
    public ObservableCollection<DriveRow> Drives { get; } = new();
    public ObservableCollection<CacheGroupRow> Groups { get; } = new();
    public ObservableCollection<ArtifactRow> Artifacts { get; } = new();

    public ICommand ShowCachesCommand { get; }
    public ICommand ShowProjectsCommand { get; }
    /// <summary>These two act on the tab one is at.</summary>
    public ICommand ScanCommand { get; }
    public ICommand CleanCommand { get; }
    public ICommand SelectSafeCommand { get; }
    public ICommand SelectNoneCommand { get; }
    public ICommand BrowseCommand { get; }
    public ICommand SelectIdleCommand { get; }
    public ICommand OpenFolderCommand { get; }
    public ICommand CancelCommand { get; }
    public ICommand RelaunchAdminCommand { get; }

    private CancellationTokenSource? _scan;

    public DiskCleanViewModel()
    {
        ShowCachesCommand = new RelayCommand(_ => IsProjectTab = false);
        ShowProjectsCommand = new RelayCommand(_ => IsProjectTab = true);
        ScanCommand = new RelayCommand(_ => _ = IsProjectTab ? ScanProjectsAsync() : ScanCachesAsync(), _ => !IsBusy);
        CleanCommand = new RelayCommand(_ => _ = IsProjectTab ? CleanProjectsAsync() : CleanCachesAsync(), _ => !IsBusy && Rows.Any(r => r.IsSelected));
        SelectSafeCommand = new RelayCommand(_ => Select(CacheRows, r => r.IsSafe && (IsElevated || !r.NeedsAdmin)));
        SelectNoneCommand = new RelayCommand(_ => Select(Rows, _ => false));
        BrowseCommand = new RelayCommand(_ => Browse(), _ => !IsBusy);
        SelectIdleCommand = new RelayCommand(p =>
        {
            var days = int.Parse((string)p!);
            Select(Artifacts, r => r.IdleDays >= days);
        });
        OpenFolderCommand = new RelayCommand(p =>
        {
            if (p is ArtifactRow row && Directory.Exists(row.Path))
                System.Diagnostics.Process.Start("explorer.exe", $"\"{row.Path}\"");
        });
        CancelCommand = new RelayCommand(_ => _scan?.Cancel());
        RelaunchAdminCommand = new RelayCommand(_ => App.RelaunchElevated("nav.diskClean"));

        var devRoot = SettingsStore.Load().DevRoot is { Length: > 0 } saved ? saved : "%USERPROFILE%/dev";
        devRoot = Environment.ExpandEnvironmentVariables(devRoot).Replace('/', '\\');
        _scanRoot = Directory.Exists(devRoot) ? devRoot : "";
        RefreshDrives();
    }

    protected override void OnCultureChanged()
    {
        base.OnCultureChanged();
        foreach (var g in Groups)
        {
            g.RaiseAllPropertiesChanged();
            foreach (var r in g.Rows) r.RaiseAllPropertiesChanged();
        }
        foreach (var r in Artifacts) r.RaiseAllPropertiesChanged();
        RefreshDrives();
        _cacheNote = _projectNote = null;   // said in the earlier language
        RaisePane();
    }

    private IEnumerable<CacheRow> CacheRows => Groups.SelectMany(g => g.Rows);
    private IEnumerable<CleanRow> Rows => IsProjectTab ? Artifacts : CacheRows;
    public bool IsElevated => AppInfo.IsAdministrator;
    public bool ShowAdminHint => !IsElevated;

    private bool _projectTab;
    public bool IsProjectTab
    {
        get => _projectTab;
        set { _projectTab = value; OnPropertyChanged(); OnPropertyChanged(nameof(IsCacheTab)); RaisePane(); }
    }
    public bool IsCacheTab { get => !_projectTab; set => IsProjectTab = !value; }

    private bool _busy;
    public bool IsBusy
    {
        get => _busy;
        private set { if (Set(ref _busy, value)) CommandManager.InvalidateRequerySuggested(); }
    }

    /// <summary>One of three things is in the middle of the page: the button to start, the progress, or what was found.</summary>
    public bool IsScanning => _scan != null;
    public bool HasFound => !IsScanning && Rows.Any();
    public bool ShowStart => !IsScanning && !HasFound;
    public string StartTitle => (IsProjectTab ? _projectNote : _cacheNote) ?? Localizer.T(IsProjectTab ? "clean.project.start" : "clean.empty.title");
    public string FoundText => Localizer.Format("clean.found", Size(Rows.Sum(r => r.Bytes)));
    public string SelectedText => Rows.Count(r => r.IsSelected) is > 0 and var n ? Localizer.Format("clean.selected", n) : Localizer.T("clean.selected.none");
    public string CleanLabel => Rows.Any(r => r.IsSelected) ? Localizer.Format("clean.cleanSize", Size(Rows.Where(r => r.IsSelected).Sum(r => r.Bytes))) : Localizer.T("clean.clean");

    private void RaisePane()
    {
        foreach (var name in new[] { nameof(IsScanning), nameof(HasFound), nameof(ShowStart), nameof(StartTitle), nameof(FoundText) }) OnPropertyChanged(name);
        RaiseSelection();
    }

    private void RaiseSelection()
    {
        if (_selecting) return;
        OnPropertyChanged(nameof(SelectedText));
        OnPropertyChanged(nameof(CleanLabel));
        CommandManager.InvalidateRequerySuggested();
    }

    private bool _selecting;
    private void Select<T>(IEnumerable<T> rows, Func<T, bool> wanted) where T : CleanRow
    {
        _selecting = true;
        foreach (var r in rows) r.IsSelected = wanted(r);
        _selecting = false;
        RaiseSelection();
    }

    private string _progress = "";
    public string Progress { get => _progress; private set => Set(ref _progress, value); }

    // How the last scan ended, where it found nothing to show.
    private string? _cacheNote, _projectNote;

    private string _scanRoot;
    public string ScanRoot { get => _scanRoot; set => Set(ref _scanRoot, value); }

    private void RefreshDrives()
    {
        Drives.Clear();
        foreach (var d in DriveInfo.GetDrives())
        {
            try
            {
                if (d.DriveType == DriveType.Fixed && d.IsReady)
                    Drives.Add(new DriveRow { Name = d.Name.TrimEnd('\\'), Total = d.TotalSize, Free = d.AvailableFreeSpace });
            }
            catch (IOException) { }
        }
    }

    // ── caches ─────────────────────────────────────────────────────────────
    private async Task ScanCachesAsync()
    {
        Groups.Clear();
        _cacheNote = null;
        var ct = BeginScan();
        try
        {
            var progress = new Progress<string>(id => Progress = Localizer.T($"clean.item.{id}.name"));
            var rows = await Task.Run(() => MeasureCaches(progress, ct), ct);
            foreach (var group in rows.GroupBy(r => r.Group).OrderBy(g => g.Key))
            {
                var node = new CacheGroupRow(group.Key);
                foreach (var row in group.OrderByDescending(r => r.Bytes))
                {
                    row.SelectionChanged += RaiseSelection;
                    node.Rows.Add(row);
                }
                Groups.Add(node);
            }
            if (rows.Count == 0) _cacheNote = Localizer.T("clean.cache.empty");
        }
        catch (OperationCanceledException) { _cacheNote = Localizer.T("clean.cancelled"); }
        catch (Exception e) { _cacheNote = Failed(e); }
        finally { EndScan(); }
    }

    private static List<CacheRow> MeasureCaches(IProgress<string> progress, CancellationToken ct)
    {
        var rows = new List<CacheRow>();
        var now = DateTime.UtcNow;
        foreach (var item in CacheCatalog.Build(CleanRoots.Current()))
        {
            progress.Report(item.Id);
            var bytes = item.Measure(now, ct).Bytes;
            if (bytes > 0) rows.Add(new CacheRow(item, bytes));
        }
        var bin = RecycleBin.Query();
        if (bin.Bytes > 0) rows.Add(new CacheRow("recycle-bin", CacheGroup.System, CacheSafety.Personal, bin.Bytes));
        return rows;
    }

    private async Task CleanCachesAsync()
    {
        var sel = CacheRows.Where(r => r.IsSelected).ToList();
        if (sel.Count == 0) return;
        var body = Localizer.Format("clean.confirm.cache", sel.Count, Size(sel.Sum(r => r.Bytes)), Names(sel.Select(r => r.Name)));
        var personal = sel.Where(r => r.IsPersonal).Select(r => r.Name).ToList();
        if (personal.Count > 0) body += "\n\n" + Localizer.Format("clean.confirm.personal", Names(personal));
        if (!Confirm(body, personal.Count > 0)) return;

        var result = await RunBusy(sel.Count, () =>
        {
            var total = default(DeleteResult);
            var now = DateTime.UtcNow;
            foreach (var row in sel)
            {
                if (row.Item != null) total += row.Item.Clean(now);
                else if (RecycleBin.Empty()) total += new DeleteResult(row.Bytes, 1, 0);
            }
            return total;
        });
        Report(result, "缓存清理", string.Join(", ", sel.Select(r => r.Id)));
        await ScanCachesAsync();
    }

    // ── project folders ────────────────────────────────────────────────────
    private void Browse()
    {
        var dialog = new Microsoft.Win32.OpenFolderDialog { Title = Localizer.T("clean.project.pick") };
        if (Directory.Exists(ScanRoot)) dialog.InitialDirectory = ScanRoot;
        if (dialog.ShowDialog() == true) ScanRoot = dialog.FolderName;
    }

    private async Task ScanProjectsAsync()
    {
        var root = ScanRoot.Trim();
        if (!Path.IsPathFullyQualified(root) || !Directory.Exists(root))
        {
            Artifacts.Clear();   // what is listed was found somewhere else
            _projectNote = Localizer.T("clean.project.badRoot");
            RaisePane();
            return;
        }
        Artifacts.Clear();
        _projectNote = null;
        var ct = BeginScan();
        try
        {
            var toolsDir = Environment.ExpandEnvironmentVariables(SettingsStore.Load().ToolsDir ?? "%LOCALAPPDATA%/tools").Replace('/', '\\');
            var progress = new Progress<string>(dir => Progress = dir);
            var found = await Task.Run(() => ProjectScanner.Scan(root, [toolsDir], progress: progress, ct: ct), ct);
            foreach (var artifact in found)
            {
                var row = new ArtifactRow(artifact);
                row.SelectionChanged += RaiseSelection;
                Artifacts.Add(row);
            }
            if (found.Count == 0) _projectNote = Localizer.T("clean.project.empty");
        }
        catch (OperationCanceledException) { _projectNote = Localizer.T("clean.cancelled"); }
        catch (Exception e) { _projectNote = Failed(e); }
        finally { EndScan(); }
    }

    private async Task CleanProjectsAsync()
    {
        var sel = Artifacts.Where(r => r.IsSelected).ToList();
        if (sel.Count == 0) return;
        var body = Localizer.Format("clean.confirm.project", sel.Count, Size(sel.Sum(r => r.Bytes)), Names(sel.Select(r => r.Path)));
        if (!Confirm(body, warn: true)) return;

        var result = await RunBusy(sel.Count, () =>
        {
            var total = default(DeleteResult);
            // Build output inside a worktree goes before the worktree itself.
            foreach (var row in sel.OrderByDescending(r => r.Path.Length)) total += ProjectScanner.Delete(row.Artifact);
            return total;
        });
        Report(result, "项目产物清理", string.Join(", ", sel.Select(r => r.Path)));
        await ScanProjectsAsync();
    }

    // ── shared ─────────────────────────────────────────────────────────────
    private CancellationToken BeginScan()
    {
        _scan = new CancellationTokenSource();
        IsBusy = true;
        RaisePane();
        return _scan.Token;
    }

    private void EndScan()
    {
        IsBusy = false;
        Progress = "";
        _scan?.Dispose();
        _scan = null;
        RaisePane();
    }

    private async Task<DeleteResult> RunBusy(int count, Func<DeleteResult> work)
    {
        IsBusy = true;
        try
        {
            var result = await BusyDialog.RunAsync(Localizer.T("clean.busy.title"),
                Localizer.Format("clean.busy.body", count), () => Task.Run(work));
            AppEvents.Report(AppEvent.DiskCleaned);
            return result;
        }
        catch (Exception e)
        {
            Dialogs.Show(Failed(e), Localizer.T("clean.title"), MessageBoxButton.OK, MessageBoxImage.Warning);
            return default;
        }
        finally { IsBusy = false; }
    }

    private static string Failed(Exception e)
    {
        AuditLog.App($"磁盘清理失败：{e}");
        return Localizer.Format("clean.failed", e.Message);
    }

    private static bool Confirm(string body, bool warn)
        => Dialogs.ConfirmDanger(body, Localizer.T("clean.title"), Localizer.T("common.delete"), warn ? MessageBoxImage.Warning : MessageBoxImage.Question);

    private void Report(DeleteResult result, string what, string targets)
    {
        AuditLog.Action($"{what}：释放 {Size(result.Freed)}，删除 {result.Deleted} 个文件，跳过 {result.Skipped} 个 · {targets}");
        RefreshDrives();
        var body = Localizer.Format("clean.done", Size(result.Freed), result.Deleted);
        if (result.Denied > 0 || result.InUse > 0)
            body += "\n\n" + Localizer.Format("clean.done.skippedDetail", result.Skipped, result.Denied, result.InUse);
        else if (result.Skipped > 0)
            body += "\n\n" + Localizer.Format("clean.done.skipped", result.Skipped);
        Dialogs.Show(body, Localizer.T("clean.title"), MessageBoxButton.OK, MessageBoxImage.Information);
    }

    private static string Names(IEnumerable<string> names)
    {
        var all = names.ToList();
        var shown = string.Join("\n", all.Take(10).Select(n => "• " + n));
        return all.Count > 10 ? shown + "\n" + Localizer.Format("clean.confirm.more", all.Count - 10) : shown;
    }

    public static string Size(long bytes) => bytes >= 1024L * 1024 * 1024
        ? $"{bytes / 1024.0 / 1024 / 1024:0.0} GB" : $"{bytes / 1024.0 / 1024:0.0} MB";
}
