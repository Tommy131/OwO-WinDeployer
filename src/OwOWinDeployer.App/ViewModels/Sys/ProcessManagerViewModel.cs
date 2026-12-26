using System.Collections.ObjectModel;
using System.Diagnostics;
using System.IO;
using System.Windows;
using System.Windows.Media;
using System.Windows.Media.Imaging;
using System.Windows.Threading;
using OwOWinDeployer.App.Services;
using OwOWinDeployer.Core;
using OwOWinDeployer.Core.I18n;
using OwOWinDeployer.Core.Models;

namespace OwOWinDeployer.App.ViewModels.Sys;

/// <summary>One process row (live-updated memory + CPU%). Carries its exe path so the row's right-click
/// menu (打开文件位置 / 属性) works per-process — including a group's sub-processes.</summary>
public sealed class ProcRowViewModel : ObservableObject
{
    public int Pid { get; }
    public string Name { get; }

    public ProcRowViewModel(int pid, string name, long memBytes, double cpu, string? path)
    {
        Pid = pid;
        Name = name;
        Path = path;
        Update(memBytes, cpu);
    }

    /// <summary>Full module path of the process, or null when it couldn't be read (protected / denied).</summary>
    public string? Path { get; private set; }
    public bool HasPath => !string.IsNullOrEmpty(Path);

    public long MemBytes { get; private set; }
    public double Cpu { get; private set; }
    public ProcLevel Level { get; init; }
    /// <summary>False for what Windows cannot run without; ending it is not offered.</summary>
    public bool CanEnd => Level != ProcLevel.Critical;

    private string _mem = "—";
    public string MemText { get => _mem; private set => Set(ref _mem, value); }

    private string _cpu = "0.0%";
    public string CpuText { get => _cpu; private set => Set(ref _cpu, value); }

    public void Update(long memBytes, double cpu)
    {
        MemBytes = memBytes;
        Cpu = cpu;
        MemText = memBytes > 0 ? $"{memBytes / 1024.0 / 1024:0.0} MB" : "—";
        CpuText = $"{cpu:0.0}%";
    }

    /// <summary>Fill in the path once it becomes readable (e.g. resolved on a later tick).</summary>
    public void EnsurePath(string? path)
    {
        if (HasPath || string.IsNullOrEmpty(path)) return;
        Path = path;
        OnPropertyChanged(nameof(Path));
        OnPropertyChanged(nameof(HasPath));
    }
}

/// <summary>A process group (a catalog app, or — in 全部进程 mode — any process by name), its icon, and
/// its running processes (expand/collapse).</summary>
public sealed class AppProcGroupViewModel : ObservableObject
{
    /// <summary>The catalog item this group maps to, or null for a generic (non-catalog) process group.</summary>
    public CatalogItem? Model { get; }
    public string Key { get; }
    public string Name { get; }
    public bool IsCatalog => Model != null;
    public ObservableCollection<ProcRowViewModel> Processes { get; } = new();
    public RelayCommand ToggleCommand { get; }

    public AppProcGroupViewModel(string key, string name, CatalogItem? model, string repoRoot)
    {
        Key = key;
        Name = name;
        Model = model;
        ToggleCommand = new RelayCommand(_ => IsExpanded = !IsExpanded);
        LoadIcon(repoRoot);
    }

    private bool _isExpanded = true;
    public bool IsExpanded
    {
        get => _isExpanded;
        set { if (Set(ref _isExpanded, value)) { OnPropertyChanged(nameof(ExpandGlyph)); OnPropertyChanged(nameof(ExpandMenuLabel)); } }
    }
    public string ExpandGlyph => _isExpanded ? "▼" : "▶";
    /// <summary>Header right-click label for the toggle item — mirrors <see cref="ExpandGlyph"/>.</summary>
    public string ExpandMenuLabel => _isExpanded ? Localizer.T("proc.group.collapse") : Localizer.T("proc.group.expand");

    public string CountText => Localizer.Format("proc.count", Processes.Count);
    public double TotalCpu => Processes.Sum(p => p.Cpu);
    public long TotalMem => Processes.Sum(p => p.MemBytes);
    public string TotalText => Localizer.Format("proc.total", $"{TotalCpu:0.0}%", $"{TotalMem / 1024.0 / 1024:0.0} MB");
    public bool CanEnd => Processes.Any(p => p.CanEnd);
    public void RaiseCount()
    {
        OnPropertyChanged(nameof(CountText));
        OnPropertyChanged(nameof(TotalText));
        OnPropertyChanged(nameof(CanEnd));
    }

    private bool _isShown = true;
    /// <summary>False while the search leaves this group out.</summary>
    public bool IsShown { get => _isShown; set => Set(ref _isShown, value); }

    /// <summary>True when this group's processes all run outside the interactive session (services / SYSTEM)
    /// — used to place it in the 系统进程 section. Only meaningful in 全部进程 mode.</summary>
    public bool IsSystemGroup { get; set; }

    private bool _showSectionHeader;
    public bool ShowSectionHeader { get => _showSectionHeader; private set => Set(ref _showSectionHeader, value); }

    private string _sectionLabel = "";
    public string SectionLabel { get => _sectionLabel; private set => Set(ref _sectionLabel, value); }

    /// <summary>Set the Task-Manager-style section divider rendered above this group (only the first group of
    /// each section shows one).</summary>
    public void SetSection(bool show, string label)
    {
        ShowSectionHeader = show;
        SectionLabel = label;
    }

    public ImageSource? IconImage { get; private set; }
    public bool HasIcon => IconImage != null;
    public bool ShowLetter => IconImage == null;
    public string Badge => Name.Length > 0 ? Name[..1].ToUpperInvariant() : "?";

    private void LoadIcon(string repoRoot) => IconImage = Model != null ? IconResolver.FromCatalogId(Model.Id) : null;

    /// <summary>If no bundled icon was found, extract the running app's real icon from its .exe. Catalog
    /// groups stay embedded-only (never overwrite a brand icon with a blank shell icon); generic (non-catalog)
    /// process groups take ANY icon — embedded, else the shell's associated icon — so they're recognizable.</summary>
    public void EnsureIconFromExe(string? exePath)
    {
        if (IconImage != null || string.IsNullOrWhiteSpace(exePath)) return;
        try
        {
            IconImage = IsCatalog ? IconExtractor.FromExe(exePath) : IconExtractor.FromExeAnyIcon(exePath);
            OnPropertyChanged(nameof(IconImage));
            OnPropertyChanged(nameof(HasIcon));
            OnPropertyChanged(nameof(ShowLetter));
        }
        catch { /* letter fallback */ }
    }
}

/// <summary>The "进程管理" page: a task-manager scoped to the catalog. Per-software icon + expandable
/// process tree, live (2 s) memory / CPU%, end one / end all / restart, and a shortcut to Windows
/// Task Manager. End-all / restart route through the run-progress page; single ends are immediate.</summary>
public sealed class ProcessManagerViewModel : LocalizedObject
{
    private Catalog? _catalog;
    private PathResolver _resolver = new(new Dictionary<string, string>());
    private string _repoRoot = "";

    private readonly Dictionary<string, (string Proc, string? Dir)> _targets = new();
    private readonly Dictionary<int, (TimeSpan Cpu, DateTime T)> _prevCpu = new();
    private readonly Dictionary<int, string?> _pathCache = new();
    private readonly Dictionary<string, AppProcGroupViewModel> _groups = new();
    private DispatcherTimer? _timer;
    private bool _scanning;

    public ObservableCollection<AppProcGroupViewModel> Groups { get; } = new();

    // Stand-ins so that tests end no process and show no window.
    internal Func<int, KillResult> Kill { get; set; } = ProcessControl.Kill;
    internal Func<string, string, bool> Confirm { get; set; } = (body, title) => Dialogs.ConfirmDanger(body, title, title);
    internal Action<string, string> Tell { get; set; } = (body, title) => Dialogs.Show(body, title, MessageBoxButton.OK, MessageBoxImage.Warning);

    private string _search = "";
    public string SearchText
    {
        get => _search;
        set { if (Set(ref _search, value)) { OnPropertyChanged(nameof(HasNoMatch)); Arrange(); } }
    }
    public bool HasNoMatch => Groups.Count > 0 && !Groups.Any(g => g.IsShown);

    private int _sort;
    /// <summary>0 memory, 1 CPU (both largest first), 2 name.</summary>
    public int SortIndex { get => _sort; set { if (Set(ref _sort, value)) Arrange(resort: true); } }

    /// <summary>Set while the mouse is over the list: rows then stay where they are, so that a click hits what was aimed at.</summary>
    public bool HoldOrder { get; set; }
    public RelayCommand RefreshCommand { get; }
    public RelayCommand EndProcessCommand { get; }
    public RelayCommand EndAllCommand { get; }
    public RelayCommand RestartCommand { get; }
    public RelayCommand OpenTaskManagerCommand { get; }
    public RelayCommand ToggleAllCommand { get; }
    public RelayCommand ExpandCollapseAllCommand { get; }
    public RelayCommand OpenFileLocationCommand { get; }
    public RelayCommand ShowPropertiesCommand { get; }
    public RelayCommand OpenGroupFileLocationCommand { get; }
    public RelayCommand ShowGroupPropertiesCommand { get; }

    /// <summary>Group-level 结束全部 / 重启 — (item, "stop" | "restart"). Only fires for catalog groups.</summary>
    public event Action<CatalogItem, string>? OperationRequested;

    private bool _showAll;
    /// <summary>When true, show every running process (grouped by name); else only catalog-software processes.</summary>
    public bool ShowAll { get => _showAll; private set { if (Set(ref _showAll, value)) OnPropertyChanged(nameof(ToggleAllLabel)); } }
    public string ToggleAllLabel => _showAll ? Localizer.T("proc.toggle.lib") : Localizer.T("proc.toggle.all");

    private bool _allExpanded = true;
    public string ExpandAllLabel => _allExpanded ? Localizer.T("proc.expandAll.collapse") : Localizer.T("proc.expandAll.expand");

    public ProcessManagerViewModel()
    {
        RefreshCommand = new RelayCommand(_ => _ = RefreshAsync(resolveTargets: true));
        EndProcessCommand = new RelayCommand(p => { if (p is ProcRowViewModel r) EndOne(r); },
                                             p => p is not ProcRowViewModel { CanEnd: false });
        EndAllCommand = new RelayCommand(p => { if (p is AppProcGroupViewModel g) EndAll(g); });
        RestartCommand = new RelayCommand(p => { if (p is AppProcGroupViewModel { Model: { } m }) OperationRequested?.Invoke(m, "restart"); });
        OpenTaskManagerCommand = new RelayCommand(_ => OpenTaskManager());
        OpenFileLocationCommand = new RelayCommand(p => { if (p is ProcRowViewModel r) ShellOps.RevealInExplorer(r.Path); },
                                                  p => p is ProcRowViewModel { HasPath: true });
        ShowPropertiesCommand = new RelayCommand(p => { if (p is ProcRowViewModel r) ShellOps.ShowProperties(r.Path); },
                                                 p => p is ProcRowViewModel { HasPath: true });
        // Group-header (main process) variants — act on the group's primary path-bearing process.
        OpenGroupFileLocationCommand = new RelayCommand(p => { if (p is AppProcGroupViewModel g) ShellOps.RevealInExplorer(PrimaryPath(g)); },
                                                        p => p is AppProcGroupViewModel g && PrimaryPath(g) != null);
        ShowGroupPropertiesCommand = new RelayCommand(p => { if (p is AppProcGroupViewModel g) ShellOps.ShowProperties(PrimaryPath(g)); },
                                                      p => p is AppProcGroupViewModel g && PrimaryPath(g) != null);
        ToggleAllCommand = new RelayCommand(_ =>
        {
            ShowAll = !ShowAll;
            Groups.Clear(); _groups.Clear(); _prevCpu.Clear();
            OnPropertyChanged(nameof(HasNoMatch));
            _ = RefreshAsync(resolveTargets: true);
        });
        ExpandCollapseAllCommand = new RelayCommand(_ =>
        {
            _allExpanded = !_allExpanded;
            foreach (var g in Groups) g.IsExpanded = _allExpanded;
            OnPropertyChanged(nameof(ExpandAllLabel));
        });
    }

    protected override void OnCultureChanged()
    {
        base.OnCultureChanged();
        if (_summary != null) UpdateSummary();
        OnPropertyChanged(nameof(ToggleAllLabel));
        OnPropertyChanged(nameof(ExpandAllLabel));
        // Re-localize live group / process rows (count text, expand label, section divider).
        foreach (var g in Groups)
        {
            g.RaiseAllPropertiesChanged();
            foreach (var p in g.Processes) p.RaiseAllPropertiesChanged();
        }
    }

    public void Initialize(Catalog catalog, PathResolver resolver, string repoRoot)
    {
        _catalog = catalog;
        _resolver = resolver;
        _repoRoot = repoRoot;
    }

    // Null until the first scan is in.
    private string? _summary;
    public string Summary { get => _summary ?? Localizer.T("proc.scanning"); private set => Set(ref _summary, value); }
    public bool IsEmpty => Groups.Count == 0;

    /// <summary>Start the live 2-second refresh (call when the page becomes visible).</summary>
    public void StartLive()
    {
        _timer ??= new DispatcherTimer { Interval = TimeSpan.FromSeconds(2) };
        _timer.Tick -= OnTick;
        _timer.Tick += OnTick;
        _ = RefreshAsync(resolveTargets: true);
        _timer.Start();
    }

    public void StopLive() => _timer?.Stop();

    private void OnTick(object? sender, EventArgs e) => _ = RefreshAsync(resolveTargets: false);

    public async Task RefreshAsync(bool resolveTargets)
    {
        if (_catalog == null || _scanning) return;
        _scanning = true;
        try
        {
            List<(string Key, string Name, CatalogItem? Model, List<ProcItem> Procs)> grouped;
            var cache = _pathCache;

            if (_showAll)
            {
                var flat = await Task.Run(() => ProcessControl.AllProcesses(cache));
                grouped = flat
                    .GroupBy(x => x.Name)
                    .Select(g => (Key: g.Key, Name: g.Key, Model: (CatalogItem?)null, Procs: g.ToList()))
                    .ToList();
            }
            else
            {
                if (resolveTargets)
                {
                    var items = _catalog.Items.ToList();
                    var pr = _resolver;
                    var resolved = await Task.Run(() =>
                    {
                        var d = new Dictionary<string, (string, string?)>();
                        foreach (var it in items)
                        {
                            try { var rt = ProcessControl.ResolveTarget(it, pr); if (rt != null) d[it.Id] = rt.Value; }
                            catch { /* skip */ }
                        }
                        return d;
                    });
                    _targets.Clear();
                    foreach (var kv in resolved) _targets[kv.Key] = kv.Value;
                }

                var targetList = _targets.Select(kv => (kv.Key, kv.Value.Proc, kv.Value.Dir)).ToList();
                var flat = await Task.Run(() => ProcessControl.ScanAll(targetList, cache));
                grouped = flat
                    .GroupBy(x => x.Id)
                    .Select(g =>
                    {
                        var item = _catalog!.Items.FirstOrDefault(i => i.Id == g.Key);
                        return (Key: g.Key, Name: item?.Name ?? g.Key, Model: item, Procs: g.Select(x => x.Proc).ToList());
                    })
                    .ToList();
            }
            ApplySample(grouped);
        }
        finally { _scanning = false; }
    }

    internal void ApplySample(List<(string Key, string Name, CatalogItem? Model, List<ProcItem> Procs)> sampled)
    {
        var now = DateTime.Now;
        var seen = new HashSet<string>();
        var newCpu = new Dictionary<int, (TimeSpan, DateTime)>();

        foreach (var (key, name, model, procs) in sampled)
        {
            seen.Add(key);

            if (!_groups.TryGetValue(key, out var g))
            {
                g = new AppProcGroupViewModel(key, name, model, _repoRoot) { IsExpanded = _allExpanded };
                g.EnsureIconFromExe(procs.FirstOrDefault(p => p.Path != null)?.Path);   // exe fallback when no bundled icon
                _groups[key] = g;
                Groups.Add(g);
            }

            // A group is "system-level" only when none of its processes run in the interactive session.
            g.IsSystemGroup = !procs.Any(p => p.SessionId == ProcessControl.CurrentSessionId);

            var livePids = procs.Select(p => p.Pid).ToHashSet();
            for (var i = g.Processes.Count - 1; i >= 0; i--)
                if (!livePids.Contains(g.Processes[i].Pid)) g.Processes.RemoveAt(i);

            foreach (var p in procs)
            {
                double cpu = 0;
                if (_prevCpu.TryGetValue(p.Pid, out var prev))
                {
                    var dt = (now - prev.T).TotalMilliseconds;
                    if (dt > 0)
                        cpu = Math.Clamp((p.CpuTime - prev.Cpu).TotalMilliseconds / (dt * Environment.ProcessorCount) * 100, 0, 100);
                }
                newCpu[p.Pid] = (p.CpuTime, now);

                var row = g.Processes.FirstOrDefault(r => r.Pid == p.Pid);
                if (row == null) g.Processes.Add(new ProcRowViewModel(p.Pid, p.Name, p.MemBytes, cpu, p.Path)
                    { Level = ProcessControl.Level(p.Pid, p.Name, p.Path, p.SessionId) });
                else { row.Update(p.MemBytes, cpu); row.EnsurePath(p.Path); }
            }
            g.RaiseCount();
        }

        foreach (var id in _groups.Keys.ToList())
            if (!seen.Contains(id)) { Groups.Remove(_groups[id]); _groups.Remove(id); }

        Arrange();

        _prevCpu.Clear();
        foreach (var kv in newCpu) _prevCpu[kv.Key] = kv.Value;

        UpdateSummary();
        OnPropertyChanged(nameof(IsEmpty));
    }

    private void UpdateSummary()
    {
        var procCount = Groups.Sum(x => x.Processes.Count);
        Summary = _showAll
            ? Localizer.Format("proc.summary.all", Groups.Count(g => !g.IsSystemGroup), Groups.Count(g => g.IsSystemGroup), procCount)
            : (Groups.Count == 0 ? Localizer.T("proc.summary.allEmpty")
                                 : Localizer.Format("proc.summary.lib", Groups.Count, procCount));
    }

    /// <summary>Sorts, filters and (in 全部进程 mode) divides the groups Task-Manager style: user processes first.
    /// While <see cref="HoldOrder"/> is on, only a changed sort order moves anything.</summary>
    private void Arrange(bool resort = false)
    {
        if (resort || !HoldOrder)
        {
            var groups = Sorted(Groups, g => g.Name, g => g.TotalCpu, g => g.TotalMem);
            if (_showAll) groups = groups.OrderBy(g => g.IsSystemGroup);   // stable: keeps the order within each section
            Reorder(Groups, groups.ToList());
            foreach (var g in Groups) Reorder(g.Processes, Sorted(g.Processes, p => p.Name, p => p.Cpu, p => p.MemBytes).ToList());
        }

        var text = _search.Trim();
        bool userHeader = false, sysHeader = false;
        foreach (var g in Groups)
        {
            g.IsShown = text.Length == 0 || g.Name.Contains(text, StringComparison.CurrentCultureIgnoreCase)
                || g.Processes.Any(p => p.Name.Contains(text, StringComparison.OrdinalIgnoreCase) || p.Pid.ToString() == text);
            if (_showAll && g.IsShown && !g.IsSystemGroup && !userHeader) { g.SetSection(true, Localizer.T("proc.section.user")); userHeader = true; }
            else if (_showAll && g.IsShown && g.IsSystemGroup && !sysHeader) { g.SetSection(true, Localizer.T("proc.section.system")); sysHeader = true; }
            else g.SetSection(false, "");
        }
        OnPropertyChanged(nameof(HasNoMatch));
    }

    private IEnumerable<T> Sorted<T>(IEnumerable<T> items, Func<T, string> name, Func<T, double> cpu, Func<T, long> mem) => _sort switch
    {
        1 => items.OrderByDescending(cpu),
        2 => items.OrderBy(name, StringComparer.CurrentCultureIgnoreCase),
        _ => items.OrderByDescending(mem),
    };

    private static void Reorder<T>(ObservableCollection<T> list, List<T> desired)
    {
        for (var i = 0; i < desired.Count; i++)
        {
            var at = list.IndexOf(desired[i]);
            if (at != i) list.Move(at, i);
        }
    }

    private void EndAll(AppProcGroupViewModel g)
    {
        if (g.Model is { } m) { OperationRequested?.Invoke(m, "stop"); return; }
        var rows = g.Processes.Where(r => r.CanEnd).ToList();
        if (rows.Count == 0) return;
        var body = Localizer.Format("proc.endAll.confirm", g.Name, rows.Count);
        if (rows.Any(r => r.Level == ProcLevel.System)) body = Localizer.Format("proc.system.warn", body);
        var title = Localizer.T("proc.endAll.title");
        if (!Confirm(body, title)) return;
        var results = rows.Select(r => Kill(r.Pid))
            .Concat(g.Processes.Where(r => !r.CanEnd).Select(_ => KillResult.Protected)).ToList();
        var n = results.Count(ProcessControl.IsDone);
        AuditLog.Action($"结束全部进程：{g.Name} — 结束 {n}/{results.Count} 个");
        if (n < results.Count) Tell(Localizer.Format("proc.partial", n, results.Count, ProcessControl.DescribeFailures(results)), title);
        _ = RefreshAsync(resolveTargets: false);
    }

    /// <summary>The path of the group's primary (first path-bearing) process — backs the header right-click
    /// 打开文件位置 / 属性. Null when no process in the group exposed a readable module path.</summary>
    private static string? PrimaryPath(AppProcGroupViewModel g) => g.Processes.FirstOrDefault(r => r.HasPath)?.Path;

    private void EndOne(ProcRowViewModel r)
    {
        if (!r.CanEnd) return;
        var body = Localizer.Format("proc.endOne.confirm", r.Name, r.Pid);
        if (r.Level == ProcLevel.System) body = Localizer.Format("proc.system.warn", body);
        var title = Localizer.T("proc.endOne.title");
        if (!Confirm(body, title)) return;
        var result = Kill(r.Pid);
        AuditLog.Action($"结束进程 {r.Name} (PID {r.Pid})：{(result == KillResult.Ended ? "成功" : $"失败（{result}）")}");
        if (result != KillResult.Ended) Tell(Localizer.Format("proc.endOne.failed", r.Name, ProcessControl.Describe(result)), title);
        _ = RefreshAsync(resolveTargets: false);
    }

    private void OpenTaskManager()
    {
        try { Process.Start(new ProcessStartInfo("taskmgr.exe") { UseShellExecute = true }); }
        catch { /* ignore */ }
    }
}
