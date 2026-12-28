using System.Windows;
using System.Windows.Input;
using OwOWinDeployer.App.Services;
using OwOWinDeployer.Core;
using OwOWinDeployer.Core.Config;
using OwOWinDeployer.Core.Engine;
using OwOWinDeployer.Core.Engine.Installers;
using OwOWinDeployer.Core.Export;
using OwOWinDeployer.Core.I18n;
using OwOWinDeployer.Core.Models;

namespace OwOWinDeployer.App.ViewModels.Tools;

/// <summary>The "高级工具" page (「开发与运维」场景): GUI front-ends for the professional Core features — 环境体检
/// (doctor), catalog 校验, 版本锁定 (lock.json), winget DSC 导出, 离线部署包, 迁移工具包. Dev-only.</summary>
public sealed class AdvancedToolsViewModel : LocalizedObject
{
    private Catalog? _catalog;
    private PathResolver _resolver = new(new Dictionary<string, string>());
    private string _repoRoot = "";
    private string _catalogDir = "";

    public RelayCommand DoctorCommand { get; }
    public RelayCommand ValidateCommand { get; }
    public RelayCommand LockCommand { get; }
    public RelayCommand DscCommand { get; }
    public RelayCommand OfflineCommand { get; }
    public RelayCommand MigrateExportCommand { get; }
    public RelayCommand MigrateImportCommand { get; }
    public RelayCommand EditHostsCommand { get; }
    public RelayCommand ClearCommand { get; }
    public RelayCommand CopyCommand { get; }

    public AdvancedToolsViewModel()
    {
        DoctorCommand = ToolCommand("doctor", RunDoctorAsync);
        ValidateCommand = ToolCommand("validate", RunValidateAsync);
        LockCommand = ToolCommand("lock", RunLockAsync);
        DscCommand = ToolCommand("dsc", RunDscAsync);
        OfflineCommand = ToolCommand("offline", RunOfflineAsync);
        MigrateExportCommand = ToolCommand("migrateExport", RunMigrateExportAsync);
        MigrateImportCommand = ToolCommand("migrateImport", RunMigrateImportAsync);
        EditHostsCommand = ToolCommand("editHosts", EditHostsAsync);
        ClearCommand = new RelayCommand(_ => Output = "", _ => !IsBusy && Output.Length > 0);
        CopyCommand = new RelayCommand(_ =>
        {
            try { Clipboard.SetText(Output); }
            catch (System.Runtime.InteropServices.ExternalException ex) { Append(Localizer.Format("advtools.failed", ex.Message)); }
        }, _ => Output.Length > 0);
    }

    public void Initialize(Catalog catalog, PathResolver resolver, string repoRoot, string catalogDir)
    {
        _catalog = catalog;
        _resolver = resolver;
        _repoRoot = repoRoot;
        _catalogDir = catalogDir;
    }

    private string? _runningKey;
    public bool IsBusy => _runningKey != null;
    public bool ShowOutput => IsBusy || Output.Length > 0;
    public string RunningText => _runningKey == null ? "" : Localizer.Format("advtools.running", Localizer.T(_runningKey));

    private string _output = "";
    public string Output
    {
        get => _output;
        private set
        {
            if (!Set(ref _output, value)) return;
            OnPropertyChanged(nameof(ShowOutput));
            CommandManager.InvalidateRequerySuggested();
        }
    }

    private RelayCommand ToolCommand(string tool, Func<Task> run)
        => new(_ => _ = RunToolAsync("advtools.btn." + tool, run), _ => !IsBusy);

    internal async Task RunToolAsync(string key, Func<Task> run)
    {
        if (IsBusy) return;
        SetRunning(key);
        try { await run(); }
        catch (Exception ex) { Append(Localizer.Format("advtools.failed", ex.Message)); }
        finally { SetRunning(null); }
    }

    private void SetRunning(string? key)
    {
        _runningKey = key;
        OnPropertyChanged(nameof(IsBusy));
        OnPropertyChanged(nameof(RunningText));
        OnPropertyChanged(nameof(ShowOutput));
        CommandManager.InvalidateRequerySuggested();
    }

    private void Append(string line) => Output += (Output.Length == 0 ? "" : "\n") + line;
    private void Section(string title) => Append((Output.Length == 0 ? "" : "\n") + $"── {title} ──");

    // ③ doctor
    private async Task RunDoctorAsync()
    {
        if (_catalog == null) return;
        Section(Localizer.T("advtools.doctor.section"));
        var findings = await Doctor.RunAsync(_catalog, _resolver);
        foreach (var f in findings)
        {
            var tag = f.Level switch { HealthLevel.Error => "✗", HealthLevel.Warn => "!", _ => "✓" };
            Append($"{tag} {f.Title} — {f.Detail.Replace("\n", Localizer.T("common.listSep"))}");
            if (f.Fix != null) Append($"    → {f.Fix}");
        }
        Append(Localizer.Format("advtools.doctor.done", findings.Count(f => f.Level == HealthLevel.Error), findings.Count(f => f.Level == HealthLevel.Warn)));
    }

    // ④ validate
    private async Task RunValidateAsync()
    {
        if (_catalog == null) return;
        Section(Localizer.T("advtools.validate.section"));
        var catalog = _catalog;
        var issues = await Task.Run(() => CatalogValidator.Validate(catalog, _repoRoot));
        if (issues.Count == 0) Append(Localizer.T("advtools.validate.passed"));
        foreach (var i in issues.OrderBy(i => i.Level))
            Append($"{(i.Level == IssueLevel.Error ? "✗" : "!")} [{i.ItemId}] {i.Message}");
        Append(Localizer.Format("advtools.validate.summary", issues.Count(i => i.Level == IssueLevel.Error), issues.Count(i => i.Level == IssueLevel.Warn)));
    }

    // ① lock
    private async Task RunLockAsync()
    {
        if (_catalog == null) return;
        Section(Localizer.T("advtools.lock.section"));
        Append(Localizer.T("advtools.lock.capturing"));
        var lf = await Lockfile.CaptureAsync(_catalog, DateTime.Now.ToString("yyyy-MM-dd HH:mm:ss"));
        lf.Save(_catalogDir);
        AuditLog.Action($"生成 lock.json：{lf.Versions.Count} 个版本");
        Append(Localizer.Format("advtools.lock.done", Lockfile.DefaultPath(_catalogDir), lf.Versions.Count));
        Append(Localizer.T("advtools.lock.hint"));
    }

    // ⑥ DSC export
    private async Task RunDscAsync()
    {
        if (_catalog == null) return;
        var dlg = new Microsoft.Win32.SaveFileDialog { Title = Localizer.T("advtools.dsc.saveTitle"), FileName = "owowindeployer.dsc.yaml", Filter = "YAML (*.yaml)|*.yaml" };
        if (dlg.ShowDialog() != true) return;
        var items = Selection.Resolve(_catalog, null, null, all: true, null);
        await System.IO.File.WriteAllTextAsync(dlg.FileName, DscExport.Build(items));
        Section(Localizer.T("advtools.dsc.section"));
        Append(Localizer.Format("advtools.dsc.exported", dlg.FileName));
        Append(Localizer.Format("advtools.dsc.cmd", dlg.FileName));
    }

    // ⑩ offline kit
    private async Task RunOfflineAsync()
    {
        if (_catalog == null) return;
        var fd = new Microsoft.Win32.OpenFolderDialog { Title = Localizer.T("advtools.offline.folderTitle") };
        if (fd.ShowDialog() != true) return;
        Section(Localizer.T("advtools.offline.section"));
        var items = Selection.Resolve(_catalog, null, null, false, null);   // 默认预选项
        Append(Localizer.Format("advtools.offline.predownload", items.Count, fd.FolderName));
        var ctx = new EngineContext
        {
            Path = _resolver, RepoRoot = _repoRoot, Ct = System.Threading.CancellationToken.None,
            Report = msg => Application.Current.Dispatcher.Invoke(() => Append("  " + msg)),
        };
        var results = await OfflineKit.DownloadAsync(items, fd.FolderName, ctx);
        foreach (var r in results)
            Append($"{(r.Status == StepStatus.Failed ? "✗" : r.Status == StepStatus.Skipped ? "·" : "✓")} {r.Name} — {r.Message}");
        Append(Localizer.Format("advtools.offline.done", fd.FolderName));
    }

    // ⑯ migration kit export
    private async Task RunMigrateExportAsync()
    {
        if (_catalog == null) return;
        var fd = new Microsoft.Win32.OpenFolderDialog { Title = Localizer.T("advtools.migrateExport.folderTitle") };
        if (fd.ShowDialog() != true) return;
        Section(Localizer.T("advtools.migrateExport.section"));
        var ctx = new EngineContext { Path = _resolver, RepoRoot = _repoRoot, Ct = System.Threading.CancellationToken.None };
        var results = await MigrationKit.ExportAsync(_catalog, ctx, fd.FolderName, it => Detection.IsInstalledAsync(it, _resolver));
        foreach (var r in results) Append($"{(r.Status == StepStatus.Ok ? "✓" : "·")} {r.Name} — {r.Message}");
        AuditLog.Action($"导出迁移工具包 → {fd.FolderName}");
        Append(Localizer.Format("advtools.migrateExport.done", fd.FolderName));
    }

    // ⑯ migration kit import
    private async Task RunMigrateImportAsync()
    {
        var fd = new Microsoft.Win32.OpenFolderDialog { Title = Localizer.T("advtools.migrateImport.folderTitle") };
        if (fd.ShowDialog() != true) return;
        var folder = fd.FolderName;
        var repoRoot = _repoRoot;
        var title = Localizer.T("advtools.btn.migrateImport");
        if (!Dialogs.ConfirmDanger(Localizer.Format("advtools.migrateImport.confirm", folder, System.IO.Path.GetFullPath(System.IO.Path.Combine(repoRoot, "configs"))),
            title, Localizer.T("advtools.action.migrateImport"))) return;
        Section(Localizer.T("advtools.migrateImport.section"));
        var (results, manifest) = await Task.Run(() => MigrationKit.Import(folder, repoRoot));
        foreach (var r in results) Append($"{(r.Status == StepStatus.Ok ? "✓" : "·")} {r.Name} — {r.Message}");
        if (manifest is { InstalledIds.Count: > 0 })
            Append(Localizer.Format("advtools.migrateImport.restoreHint", string.Join(",", manifest.InstalledIds)));
        AuditLog.Action($"还原迁移工具包 ← {fd.FolderName}");
    }

    // ⑪ hosts.json editor
    private Task EditHostsAsync()
    {
        try
        {
            var path = HostProfiles.FilePath(_catalogDir);
            Section(Localizer.T("advtools.hosts.section"));
            if (!System.IO.File.Exists(path))
            {
                var example = System.IO.Path.Combine(_catalogDir, "hosts.example.json");
                if (System.IO.File.Exists(example)) System.IO.File.Copy(example, path);
                else System.IO.File.WriteAllText(path, "{\n  \"" + Environment.MachineName + "\": \"dev\",\n  \"*\": \"dev\"\n}\n");
                Append(Localizer.Format("advtools.hosts.created", path));
            }
            System.Diagnostics.Process.Start(new System.Diagnostics.ProcessStartInfo(path) { UseShellExecute = true });
            Append(Localizer.Format("advtools.hosts.opened", path));
        }
        catch (Exception ex) { Append(Localizer.Format("advtools.hosts.openFailed", ex.Message)); }
        return Task.CompletedTask;
    }
}
