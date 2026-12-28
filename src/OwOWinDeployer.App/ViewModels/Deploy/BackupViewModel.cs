using System.Collections.ObjectModel;
using System.ComponentModel;
using System.Diagnostics;
using System.IO;
using System.Windows;
using System.Windows.Data;
using System.Windows.Input;
using Microsoft.Win32;
using OwOWinDeployer.App.Services.Pets;
using OwOWinDeployer.Core;
using OwOWinDeployer.Core.Backup;
using OwOWinDeployer.Core.Config;
using OwOWinDeployer.Core.I18n;
using OwOWinDeployer.Core.Models;

namespace OwOWinDeployer.App.ViewModels.Deploy;

public enum BackupScreen { Home, Pick, Where, Done, Archives, Preview, Restored }

/// <summary>The backup and restore page: two guided flows of three steps each.</summary>
public sealed class BackupViewModel : LocalizedObject
{
    public static string SettingsFile => Path.Combine(SettingsStore.Folder, "backup.json");
    private static string DataFolder => SettingsStore.Folder;
    private static string UndoFolder => PendingRestore.UndoFolder(DataFolder);

    private Catalog? _catalog;
    private PathResolver _resolver = new(new Dictionary<string, string>());
    private PathTokens _tokens = new(Array.Empty<(string, string)>());
    private IReadOnlyList<Recipe> _recipes = Array.Empty<Recipe>();
    private string _repoRoot = "", _catalogDir = "";
    private BackupSettings _settings = new();

    /// <summary>Raised after a restore saves the backed-up software list as a profile.</summary>
    public event Action<string>? ProfileSaved;

    public ObservableCollection<BackupPickRow> Picks { get; } = new();
    public ICollectionView PickGroups { get; }
    public ObservableCollection<BackupArchiveRow> Archives { get; } = new();
    public ObservableCollection<RestoreRow> Items { get; } = new();
    public ICollectionView ItemGroups { get; }
    public ObservableCollection<string> Notes { get; } = new();

    public RelayCommand BackupCommand { get; }
    public RelayCommand RestoreCommand { get; }
    public RelayCommand HomeCommand { get; }
    public RelayCommand NextCommand { get; }
    public RelayCommand BackCommand { get; }
    public RelayCommand AddFilesCommand { get; }
    public RelayCommand AddFolderCommand { get; }
    public RelayCommand RemoveCommand { get; }
    public RelayCommand RenameCommand { get; }
    public RelayCommand ExcludeCommand { get; }
    public RelayCommand OpenFileCommand { get; }
    public RelayCommand BrowseDestinationCommand { get; }
    public RelayCommand StartBackupCommand { get; }
    public RelayCommand ShowFolderCommand { get; }
    public RelayCommand OpenArchiveCommand { get; }
    public RelayCommand BrowseArchiveCommand { get; }
    public RelayCommand LocateCommand { get; }
    public RelayCommand StartRestoreCommand { get; }
    public RelayCommand UndoCommand { get; }
    public RelayCommand InstructionsCommand { get; }
    public RelayCommand LegacyCommand { get; }
    public RelayCommand RestartCommand { get; }

    private bool _showInstructions;
    /// <summary>The instruction files of coding agents only mean something to the people who use such agents.</summary>
    public bool ShowInstructions { get => _showInstructions; private set => Set(ref _showInstructions, value); }
    public void SetLevel(UsageLevel level) => ShowInstructions = level == UsageLevel.Full;

    public BackupViewModel()
    {
        PickGroups = CollectionViewSource.GetDefaultView(Picks);
        PickGroups.GroupDescriptions.Add(new PropertyGroupDescription(nameof(BackupPickRow.Group)));
        ItemGroups = CollectionViewSource.GetDefaultView(Items);
        ItemGroups.GroupDescriptions.Add(new PropertyGroupDescription(nameof(RestoreRow.Name)));

        bool Idle(object? _) => !IsBusy;
        BackupCommand = new RelayCommand(async _ => await StartPickAsync(), Idle);
        RestoreCommand = new RelayCommand(_ => ShowArchives(), Idle);
        HomeCommand = new RelayCommand(_ => Screen = BackupScreen.Home, Idle);
        NextCommand = new RelayCommand(_ => { SaveSettings(); Screen = BackupScreen.Where; OnPropertyChanged(nameof(ConfirmText)); },
            _ => !IsBusy && Picks.Any(p => p.IsChecked));
        BackCommand = new RelayCommand(_ => Screen = Screen switch
        {
            BackupScreen.Where => BackupScreen.Pick,
            BackupScreen.Preview => BackupScreen.Archives,
            _ => BackupScreen.Home,
        }, Idle);
        AddFilesCommand = new RelayCommand(async _ => await AddFilesAsync(), Idle);
        AddFolderCommand = new RelayCommand(async _ => await AddFolderAsync(), Idle);
        RemoveCommand = new RelayCommand(p => Remove((BackupPickRow)p!), Idle);
        RenameCommand = new RelayCommand(async p => await RenameAsync((BackupPickRow)p!), Idle);
        ExcludeCommand = new RelayCommand(async p => await ExcludeAsync((BackupPickRow)p!), Idle);
        OpenFileCommand = new RelayCommand(p => OpenFile((string)p!));
        BrowseDestinationCommand = new RelayCommand(_ => BrowseDestination(), Idle);
        StartBackupCommand = new RelayCommand(async _ => await RunBackupAsync(), Idle);
        ShowFolderCommand = new RelayCommand(_ => ShowInExplorer());
        OpenArchiveCommand = new RelayCommand(async p => await PreviewAsync(((BackupArchiveRow)p!).File), Idle);
        BrowseArchiveCommand = new RelayCommand(async _ => await BrowseArchiveAsync(), Idle);
        LocateCommand = new RelayCommand(async p => await LocateAsync((RestoreRow)p!), Idle);
        StartRestoreCommand = new RelayCommand(async _ => await RunRestoreAsync(), _ => !IsBusy && Items.Any(i => i.IsChecked));
        UndoCommand = new RelayCommand(async _ => await UndoAsync(), _ => !IsBusy && CanUndo);
        RestartCommand = new RelayCommand(_ => (Application.Current.MainWindow as MainWindow)?.RestartToApply(), Idle);
        InstructionsCommand = new RelayCommand(_ => ModalWindow.Show(new AgentInstructionsWindow()));
        LegacyCommand = new RelayCommand(async _ => await ApplyLegacyAsync(), Idle);
        _ = LoadScheduleStateAsync();
    }

    public void Initialize(Catalog catalog, PathResolver resolver, string repoRoot, string catalogDir)
    {
        _catalog = catalog;
        _resolver = resolver;
        _repoRoot = repoRoot;
        _catalogDir = catalogDir;
        _tokens = PathTokens.ForMachine(resolver, DataFolder);
        _recipes = RecipeList.Load(catalogDir);
        _settings = BackupSettings.Load(SettingsFile);
        RefreshUndo();
        OnPropertyChanged(string.Empty);
    }

    protected override void OnCultureChanged()
    {
        base.OnCultureChanged();
        foreach (var p in Picks) p.RaiseAllPropertiesChanged();
        foreach (var i in Items) i.RaiseAllPropertiesChanged();
        PickGroups.Refresh();   // the headings are made when the rows are grouped
        ItemGroups.Refresh();
    }

    // ── where we are ────────────────────────────────────────────────────────────
    private BackupScreen _screen;
    public BackupScreen Screen
    {
        get => _screen;
        set
        {
            if (!Set(ref _screen, value)) return;
            foreach (var name in new[] { nameof(IsHome), nameof(IsPick), nameof(IsWhere), nameof(IsDone), nameof(IsArchives), nameof(IsPreview), nameof(IsRestored), nameof(CanGoBack), nameof(StepText), nameof(ScreenTitle), nameof(HasLegacy), nameof(LastBackupText) })
                OnPropertyChanged(name);
            CommandManager.InvalidateRequerySuggested();
        }
    }

    public bool IsHome => Screen == BackupScreen.Home;
    public bool CanGoBack => Screen is BackupScreen.Pick or BackupScreen.Where or BackupScreen.Archives or BackupScreen.Preview;
    public bool IsPick => Screen == BackupScreen.Pick;
    public bool IsWhere => Screen == BackupScreen.Where;
    public bool IsDone => Screen == BackupScreen.Done;
    public bool IsArchives => Screen == BackupScreen.Archives;
    public bool IsPreview => Screen == BackupScreen.Preview;
    public bool IsRestored => Screen == BackupScreen.Restored;

    public string StepText => Screen switch
    {
        BackupScreen.Pick or BackupScreen.Archives => Localizer.Format("backup.step", 1, 3),
        BackupScreen.Where or BackupScreen.Preview => Localizer.Format("backup.step", 2, 3),
        BackupScreen.Done or BackupScreen.Restored => Localizer.Format("backup.step", 3, 3),
        _ => "",
    };

    public string ScreenTitle => Screen switch
    {
        BackupScreen.Pick => Localizer.T("backup.pick.title"),
        BackupScreen.Where => Localizer.T("backup.where.title"),
        BackupScreen.Done => Localizer.T("backup.done.title"),
        BackupScreen.Archives => Localizer.T("backup.archives.title"),
        BackupScreen.Preview => Localizer.T("backup.preview.title"),
        BackupScreen.Restored => Localizer.T("backup.restored.title"),
        _ => "",
    };

    private bool _isBusy;
    public bool IsBusy
    {
        get => _isBusy;
        private set { if (Set(ref _isBusy, value)) CommandManager.InvalidateRequerySuggested(); }
    }

    private async Task BusyAsync(Func<Task> work)
    {
        IsBusy = true;
        try { await work(); }
        catch (Exception e)
        {
            AuditLog.App($"备份与恢复出错：{e.Message}");
            Dialogs.Show(Localizer.Format("backup.error", e.Message), Localizer.T("backup.title"), MessageBoxButton.OK, MessageBoxImage.Warning);
        }
        finally { IsBusy = false; }
    }

    public string LastBackupText
    {
        get
        {
            var newest = ArchiveFiles().FirstOrDefault();
            return newest is null ? Localizer.T("backup.home.never") : Localizer.Format("backup.home.last", newest.LastWriteTime.ToString("g"));
        }
    }

    public static string Size(long bytes) => bytes < 1024 ? $"{bytes} B" : bytes < 1024 * 1024 ? $"{bytes / 1024.0:0.0} KB" : $"{bytes / 1048576.0:0.0} MB";

    // ── step 1: what to back up ─────────────────────────────────────────────────
    public bool IncludeSecrets
    {
        get => _includeSecrets;
        set { if (Set(ref _includeSecrets, value)) { OnPropertyChanged(nameof(ConfirmText)); Fill(Picks.Select(p => p.Found).ToList()); } }
    }
    private bool _includeSecrets;

    public bool IncludeSoftware
    {
        get => _settings.IncludeSoftware;
        set { _settings.IncludeSoftware = value; OnPropertyChanged(); SaveSettings(); }
    }

    private Task StartPickAsync() => BusyAsync(async () =>
    {
        Picks.Clear();
        _includeSecrets = false;
        OnPropertyChanged(nameof(IncludeSecrets));
        Screen = BackupScreen.Pick;
        Fill(await Task.Run(() => AppData.Scan(DataFolder).Concat(BackupRunner.Scan(_recipes, _settings.Custom, _tokens)).ToList()));
    });

    private void Fill(IReadOnlyList<Collected> found)
    {
        var skipped = _settings.Skipped.ToHashSet();
        Picks.Clear();
        foreach (var f in found.Where(f => f.Custom is not null || f.Any(IncludeSecrets)))
        {
            var row = new BackupPickRow
            {
                Found = f,
                IncludeSecrets = IncludeSecrets,
                Changed = () => { CommandManager.InvalidateRequerySuggested(); OnPropertyChanged(nameof(ConfirmText)); },
            };
            row.IsChecked = !skipped.Contains(f.Source);
            Picks.Add(row);
        }
        CommandManager.InvalidateRequerySuggested();
    }

    private void SaveSettings()
    {
        // Only what was shown can change its mind: a program not found today keeps the earlier choice.
        foreach (var p in Picks)
        {
            _settings.Skipped.Remove(p.Found.Source);
            if (!p.IsChecked) _settings.Skipped.Add(p.Found.Source);
        }
        try { _settings.Save(SettingsFile); }
        catch (Exception e) when (e is IOException or UnauthorizedAccessException) { AuditLog.App($"保存备份设置失败：{e.Message}"); }
    }

    private Task AddFilesAsync()
    {
        var dialog = new OpenFileDialog { Multiselect = true, Title = Localizer.T("backup.add.files"), DereferenceLinks = true };
        return dialog.ShowDialog() == true ? AddPathsAsync(dialog.FileNames) : Task.CompletedTask;
    }

    private Task AddFolderAsync()
    {
        var dialog = new OpenFolderDialog { Multiselect = true, Title = Localizer.T("backup.add.folder") };
        return dialog.ShowDialog() == true ? AddPathsAsync(dialog.FolderNames) : Task.CompletedTask;
    }

    /// <summary>Adds picked or dropped paths, asking about anything that looks like a secret.</summary>
    public async Task AddPathsAsync(IEnumerable<string> paths)
    {
        if (Screen != BackupScreen.Pick || IsBusy) return;
        foreach (var path in paths)
        {
            var isFolder = Directory.Exists(path);
            if (!isFolder && !File.Exists(path)) continue;
            var title = Localizer.T("backup.add.title");
            if (!isFolder && Protected.IsAgentLogin(path))
            {
                Dialogs.Show(Localizer.Format("backup.add.agentLogin", Path.GetFileName(path)), title, MessageBoxButton.OK, MessageBoxImage.Warning);
                continue;
            }

            var entry = new CustomEntry
            {
                Name = Path.GetFileName(path.TrimEnd('\\')) is { Length: > 0 } n ? n : path,
                Path = _tokens.Tokenize(path),
                IsFolder = isFolder,
            };
            if (_settings.Custom.Any(c => c.Path.Equals(entry.Path, StringComparison.OrdinalIgnoreCase))) continue;

            Collected found = null!;
            var secrets = new List<string>();
            await BusyAsync(() => Task.Run(() =>
            {
                found = BackupScanner.Scan(entry, _tokens);
                secrets = found.Files.Where(f => Protected.LooksSecret(f.Path) || HoldsSecret(f)).Select(f => Path.GetFileName(f.Path)).Distinct().ToList();
            }));
            if (found is null) continue;

            if (found.Size(true) > 200L * 1024 * 1024
                && Dialogs.Show(Localizer.Format("backup.add.large", entry.Name, Size(found.Size(true))), title,
                    MessageBoxButton.YesNo, MessageBoxImage.Warning) != MessageBoxResult.Yes) continue;

            if (secrets.Count > 0)
            {
                var answer = Dialogs.Show(Localizer.Format("backup.add.secret", entry.Name, string.Join("\n", secrets.Take(8))), title,
                    MessageBoxButton.YesNoCancel, MessageBoxImage.Warning);
                if (answer == MessageBoxResult.Cancel) continue;
                if (answer == MessageBoxResult.No)
                {
                    if (!isFolder) continue;
                    entry.Exclude.AddRange(secrets);
                    found = BackupScanner.Scan(entry, _tokens);
                }
            }

            _settings.Custom.Add(entry);
            var row = new BackupPickRow
            {
                Found = found, IncludeSecrets = IncludeSecrets,
                Changed = () => CommandManager.InvalidateRequerySuggested(),
            };
            row.IsChecked = true;
            Picks.Add(row);
            SaveSettings();
        }
        CommandManager.InvalidateRequerySuggested();
    }

    private static bool HoldsSecret(FoundFile file)
    {
        if (file.Size > 1024 * 1024 || !Secrets.IsTextConfig(Path.GetFileName(file.Path))) return false;
        try { return Secrets.Redact(File.ReadAllText(file.Path)).Count > 0; }
        catch (Exception e) when (e is IOException or UnauthorizedAccessException) { return false; }
    }

    private void Remove(BackupPickRow row)
    {
        _settings.Custom.RemoveAll(c => c.Id == row.Found.Custom!.Id);
        _settings.Skipped.Remove(row.Found.Source);
        Picks.Remove(row);
        SaveSettings();
    }

    private async Task RenameAsync(BackupPickRow row)
    {
        var entry = row.Found.Custom!;
        var dialog = new InputDialog(Localizer.T("backup.rename"), Localizer.T("backup.rename.prompt"), initial: entry.Name);
        if (ModalWindow.Show(dialog) != true) return;
        entry.Name = dialog.Value;
        await ReplaceAsync(row, entry);
    }

    private async Task ExcludeAsync(BackupPickRow row)
    {
        var entry = row.Found.Custom!;
        var dialog = new InputDialog(Localizer.T("backup.exclude"), Localizer.T("backup.exclude.prompt"), initial: string.Join(", ", entry.Exclude), allowEmpty: true);
        if (ModalWindow.Show(dialog) != true) return;
        entry.Exclude = dialog.Value.Split(new[] { ',', '，' }, StringSplitOptions.RemoveEmptyEntries | StringSplitOptions.TrimEntries).ToList();
        await ReplaceAsync(row, entry);
    }

    private Task ReplaceAsync(BackupPickRow row, CustomEntry entry) => BusyAsync(async () =>
    {
        var found = await Task.Run(() => BackupScanner.Scan(entry, _tokens));
        var replacement = new BackupPickRow { Found = found, IncludeSecrets = IncludeSecrets, Changed = row.Changed };
        replacement.IsChecked = row.IsChecked;
        Picks[Picks.IndexOf(row)] = replacement;
        SaveSettings();
    });

    private static void OpenFile(string path)
    {
        if (!File.Exists(path)) return;
        // Opened in Notepad, never by file association: a .ps1 or .cmd must not run.
        Process.Start(new ProcessStartInfo("notepad.exe") { ArgumentList = { path }, UseShellExecute = false });
    }

    // ── step 2 and 3: where, then go ────────────────────────────────────────────
    public string Destination
    {
        get => _settings.Destination;
        set { _settings.Destination = value.Trim(); OnPropertyChanged(); OnPropertyChanged(nameof(ConfirmText)); }
    }

    public string ConfirmText => Localizer.Format("backup.confirm", Picks.Count(p => p.IsChecked))
        + (IncludeSecrets ? " " + Localizer.T("backup.confirm.secrets") : "");

    private void BrowseDestination()
    {
        var dialog = new OpenFolderDialog { Title = Localizer.T("backup.where.title") };
        if (dialog.ShowDialog() == true) Destination = dialog.FolderName;
    }

    private string _resultText = "";
    public string ResultText { get => _resultText; private set => Set(ref _resultText, value); }
    private string _resultFile = "";

    private Task RunBackupAsync() => BusyAsync(async () =>
    {
        if (Destination.Length == 0) Destination = BackupSettings.DefaultDestination;
        SaveSettings();
        Notes.Clear();
        var sources = Picks.Where(p => p.IsChecked).Select(p => p.Found).ToList();
        // The pets are saved now and then: what happened just now goes into the backup too.
        if (sources.Any(s => s.Source == AppData.Pets)) PetCare.Shared.Save();
        var report = await BackupRunner.RunAsync(_settings, sources, _tokens, _catalog, _resolver, IncludeSecrets, automatic: false);
        _resultFile = report.File;
        ResultText = Localizer.Format("backup.done.summary", report.Manifest.Files.Count, report.Manifest.Software.Count, report.File);
        if (report.Redacted > 0) Notes.Add(Localizer.Format("backup.done.redacted", report.Redacted));
        foreach (var (path, reason) in report.Skipped)
            Notes.Add(Localizer.Format("backup.done.skipped", path, reason switch
            {
                "tooLarge" => Localizer.T("backup.tooLarge"),
                "unreadable" => Localizer.T("backup.unreadable"),
                "appData" => Localizer.T("backup.appData"),
                _ => reason,
            }));
        AuditLog.Action($"备份配置：{report.Manifest.Files.Count} 个文件 → {report.File}" + (IncludeSecrets ? "（含密钥）" : ""));
        AppEvents.Report(AppEvent.BackupMade);
        Screen = BackupScreen.Done;
    });

    private void ShowInExplorer()
    {
        if (File.Exists(_resultFile)) Process.Start("explorer.exe", $"/select,\"{_resultFile}\"");
    }

    // ── scheduled backup ────────────────────────────────────────────────────────
    private bool _loadingSchedule;
    private bool _scheduleEnabled;
    public bool ScheduleEnabled
    {
        get => _scheduleEnabled;
        set { if (Set(ref _scheduleEnabled, value) && !_loadingSchedule) _ = ApplyScheduleAsync(); }
    }

    private int _scheduleFreqIndex;   // 0 daily · 1 weekly · 2 on logon
    public int ScheduleFreqIndex
    {
        get => _scheduleFreqIndex;
        set { if (Set(ref _scheduleFreqIndex, value) && !_loadingSchedule && _scheduleEnabled) _ = ApplyScheduleAsync(); }
    }

    private string _scheduleNote = "";
    public string ScheduleNote { get => _scheduleNote; private set => Set(ref _scheduleNote, value); }

    private async Task LoadScheduleStateAsync()
    {
        var on = await ScheduledExport.IsRegisteredAsync();
        _loadingSchedule = true;
        ScheduleEnabled = on;
        _loadingSchedule = false;
    }

    private async Task ApplyScheduleAsync()
    {
        if (_scheduleEnabled)
        {
            var exe = Environment.ProcessPath;
            if (string.IsNullOrEmpty(exe) || _repoRoot.Length == 0) { ScheduleNote = Localizer.T("backup.schedule.fail"); return; }
            SaveSettings();
            var freq = (ScheduledExport.Frequency)_scheduleFreqIndex;
            var (ok, msg) = await ScheduledExport.RegisterAsync(exe, _repoRoot, freq);
            ScheduleNote = ok ? Localizer.T("backup.schedule.on") : Localizer.Format("backup.schedule.failMsg", msg);
            if (ok) AuditLog.Action($"已登记定时备份任务（{freq}）");
        }
        else
        {
            var (ok, msg) = await ScheduledExport.UnregisterAsync();
            ScheduleNote = ok ? Localizer.T("backup.schedule.off") : Localizer.Format("backup.schedule.failMsg", msg);
            if (ok) AuditLog.Action("已移除定时备份任务");
        }
    }

    // ── restore ─────────────────────────────────────────────────────────────────
    private IEnumerable<FileInfo> ArchiveFiles()
    {
        try
        {
            return _settings.Destination.Length > 0 && Directory.Exists(_settings.Destination)
                ? new DirectoryInfo(_settings.Destination).GetFiles("OwO-*.zip").OrderByDescending(f => f.LastWriteTimeUtc)
                : Enumerable.Empty<FileInfo>();
        }
        catch (Exception e) when (e is IOException or UnauthorizedAccessException) { return Enumerable.Empty<FileInfo>(); }
    }

    private void ShowArchives()
    {
        Archives.Clear();
        foreach (var file in ArchiveFiles().Take(30))
        {
            try
            {
                var manifest = BackupWriter.ReadManifest(file.FullName);
                Archives.Add(new BackupArchiveRow
                {
                    File = file.FullName,
                    Title = $"{manifest.Machine} · {manifest.CreatedAt:g}",
                    Detail = Localizer.Format("backup.archives.detail", manifest.Files.Count, Size(file.Length), file.Name),
                });
            }
            catch (Exception e) when (e is IOException or InvalidDataException or System.Text.Json.JsonException or UnauthorizedAccessException) { }
        }
        Screen = BackupScreen.Archives;
    }

    private Task BrowseArchiveAsync()
    {
        var dialog = new OpenFileDialog { Filter = Localizer.T("backup.archives.filter"), Title = Localizer.T("backup.archives.title") };
        return dialog.ShowDialog() == true ? PreviewAsync(dialog.FileName) : Task.CompletedTask;
    }

    private string _archive = "";
    private BackupManifest _manifest = new();
    private readonly Dictionary<string, string> _moved = new();

    private Task PreviewAsync(string file) => BusyAsync(async () =>
    {
        if (file != _archive) _moved.Clear();
        _archive = file;
        _manifest = await Task.Run(() => BackupWriter.ReadManifest(file));
        var plan = await Task.Run(() => Restore.Plan(file, _recipes, _tokens, _moved).Where(i => !AppData.IsApp(i.Source)).ToList());
        var own = await Task.Run(() => AppRestore.Plan(file, DataFolder));
        Items.Clear();
        foreach (var group in own)
            Items.Add(new RestoreRow
            {
                Name = "OwO! Win Deployer",
                App = group,
                WithoutSecrets = !_manifest.IncludesSecrets,
                Changed = () => CommandManager.InvalidateRequerySuggested(),
                Item = new RestoreItem
                {
                    Source = group.Group, StoredPath = "", Target = DataFolder, Status = group.Status,
                    Selected = group.Status is RestoreStatus.New or RestoreStatus.Changed,
                    BackupTime = group.BackupTime, LocalTime = group.LocalTime,
                },
            });
        foreach (var item in plan.OrderBy(i => i.Status == RestoreStatus.Same))
            Items.Add(new RestoreRow { Item = item, Name = SourceName(item.Source), Changed = () => CommandManager.InvalidateRequerySuggested() });
        InstallExtensions = _manifest.Extensions.Count > 0;
        SaveSoftware = _manifest.Software.Count > 0;
        OnPropertyChanged(nameof(PreviewText));
        OnPropertyChanged(nameof(HasExtensions));
        OnPropertyChanged(nameof(HasSoftware));
        OnPropertyChanged(nameof(ExtensionsText));
        OnPropertyChanged(nameof(SoftwareText));
        Screen = BackupScreen.Preview;
    });

    private string SourceName(string source)
        => _recipes.FirstOrDefault(r => r.Id == source)?.Name
           ?? _manifest.Custom.FirstOrDefault(c => BackupScanner.CustomPrefix + c.Id == source)?.Name
           ?? source;

    public string PreviewText => Localizer.Format("backup.preview.summary",
        Items.Count(i => i.Item.Status == RestoreStatus.New), Items.Count(i => i.Item.Status == RestoreStatus.Changed),
        Items.Count(i => i.Item.Status == RestoreStatus.Same));

    public bool HasExtensions => _manifest.Extensions.Count > 0;
    public bool HasSoftware => _manifest.Software.Count > 0;
    public string ExtensionsText => Localizer.Format("backup.preview.extensions", _manifest.Extensions.Sum(e => e.Ids.Count));
    public string SoftwareText => Localizer.Format("backup.preview.software", _manifest.Software.Count);

    private bool _installExtensions;
    public bool InstallExtensions { get => _installExtensions; set => Set(ref _installExtensions, value); }
    private bool _saveSoftware;
    public bool SaveSoftware { get => _saveSoftware; set => Set(ref _saveSoftware, value); }

    private Task LocateAsync(RestoreRow row)
    {
        var id = row.Item.Source[BackupScanner.CustomPrefix.Length..];
        if (_manifest.Custom.FirstOrDefault(c => c.Id == id) is not { } entry) return Task.CompletedTask;
        string? chosen = null;
        if (entry.IsFolder)
        {
            var dialog = new OpenFolderDialog { Title = Localizer.Format("backup.locate", entry.Name) };
            if (dialog.ShowDialog() == true) chosen = dialog.FolderName;
        }
        else
        {
            var dialog = new SaveFileDialog { Title = Localizer.Format("backup.locate", entry.Name), FileName = Path.GetFileName(entry.Path), OverwritePrompt = false };
            if (dialog.ShowDialog() == true) chosen = dialog.FileName;
        }
        if (chosen is null) return Task.CompletedTask;
        _moved[id] = chosen;
        return PreviewAsync(_archive);
    }

    private string? _lastUndo;
    private bool _restorePending, _anyPending;

    /// <summary>Something of the app's own data waits for a restart.</summary>
    public bool HasPending => _anyPending;
    public bool CanUndo => _restorePending || _lastUndo is not null;

    private void RefreshUndo()
    {
        var (_, consumes, restores) = PendingRestore.Info(DataFolder);
        (_restorePending, _anyPending) = (restores, PendingRestore.Exists(DataFolder));
        _lastUndo = Directory.Exists(UndoFolder)
            ? new DirectoryInfo(UndoFolder).GetFiles("undo-*.zip").Where(f => !consumes.Contains(f.Name)).OrderByDescending(f => f.Name).FirstOrDefault()?.FullName
            : null;
        OnPropertyChanged(nameof(HasPending));
        OnPropertyChanged(nameof(CanUndo));
        CommandManager.InvalidateRequerySuggested();
    }

    private Task RunRestoreAsync()
    {
        var chosen = Items.Where(i => i.IsChecked).ToList();
        var own = chosen.Where(i => i.App is not null).Select(i => i.App!).ToList();
        var keepPetSave = false;
        if (AppRestore.PetConflict(own.FirstOrDefault(g => g.Group == AppData.Pets), DataFolder) is { } pets)
        {
            var answer = Dialogs.Choose(Localizer.Format("backup.pets.conflict", Describe(pets.Local), Describe(pets.Backup)),
                Localizer.T("backup.pets.conflict.title"), MessageBoxImage.Question,
                new DialogChoice(Localizer.T("backup.pets.keep"), IsDefault: true),
                new DialogChoice(Localizer.T("backup.pets.use"), IsDanger: true),
                new DialogChoice(Localizer.T("common.cancel"), IsCancel: true));
            if (answer is not (0 or 1)) return Task.CompletedTask;
            keepPetSave = answer == 0;
        }
        var overwrite = chosen.Count(i => i.Item.Status == RestoreStatus.Changed);
        if (!Dialogs.ConfirmDanger(Localizer.Format("backup.restore.confirm", chosen.Count, overwrite), Localizer.T("backup.restore.title"), Localizer.T("backup.restore.start"))) return Task.CompletedTask;

        return BusyAsync(async () =>
        {
            Notes.Clear();
            var plan = Items.Where(i => i.App is null).Select(i => i.Item).ToList();
            var report = await Task.Run(() => Restore.Apply(plan, UndoFolder));
            var waiting = await Task.Run(() => AppRestore.ToStage(own, DataFolder, keepPetSave, AppRestore.OtherComputer(_manifest)));
            if (waiting.Count > 0)
            {
                PendingRestore.Stage(DataFolder, waiting, link: report.UndoFile is { } undo ? Path.GetFileName(undo) : null);
                Notes.Add(Localizer.Format("backup.restored.pending", waiting.Count(w => w.Content is not null)));
            }
            RefreshUndo();
            foreach (var path in report.NeedSecrets) Notes.Add(Localizer.Format("backup.restored.secrets", path));
            foreach (var (path, reason) in report.Failed) Notes.Add(Localizer.Format("backup.restored.failed", path, reason));

            // The custom picks come along, so this machine backs them up from now on.
            foreach (var entry in _manifest.Custom.Where(c => _settings.Custom.All(x => x.Id != c.Id)))
            {
                if (_moved.TryGetValue(entry.Id, out var place)) entry.Path = _tokens.Tokenize(place);
                _settings.Custom.Add(entry);
            }
            _settings.Save(SettingsFile);

            if (InstallExtensions)
                foreach (var list in _manifest.Extensions)
                    if (_recipes.FirstOrDefault(r => r.Id == list.Source)?.Extensions is { } editor)
                    {
                        var (installed, failed) = await EditorExtensions.InstallAsync(editor, list.Ids);
                        Notes.Add(Localizer.Format("backup.restored.extensions", SourceName(list.Source), installed));
                        if (failed.Count > 0) Notes.Add(Localizer.Format("backup.restored.failed", SourceName(list.Source), string.Join(", ", failed)));
                    }

            if (SaveSoftware) SaveProfile();
            ResultText = Localizer.Format("backup.restored.summary", report.Written, report.Links);
            AuditLog.Action($"恢复配置：写入 {report.Written} 个文件、{report.Links} 个链接，来源 {_archive}");
            Screen = BackupScreen.Restored;
        });
    }

    private void SaveProfile()
    {
        var invalid = Path.GetInvalidFileNameChars();
        var name = new string(_manifest.Machine.Where(c => !invalid.Contains(c)).ToArray()).Trim().Trim('.');
        if (name.Length == 0) name = "backup";
        // Never on top of a profile the user already has.
        for (var (stem, n) = (name, 2); CatalogLoader.ProfileExists(_catalogDir, name); n++) name = $"{stem}-{n}";
        CatalogLoader.SaveProfile(_catalogDir, new Profile { Name = name, Select = _manifest.Software });
        Notes.Add(Localizer.Format("backup.restored.profile", name));
        ProfileSaved?.Invoke(name);
    }

    private static string Describe(PetSaveSummary save)
    {
        var pets = save.Days < 0 ? Localizer.T("backup.unreadable")
            : Localizer.Format("backup.pets.summary", string.Join(", ", save.Pets.Select(p => $"{p.Name} Lv.{p.Level}")), save.Days);
        return $"{pets} · {save.Saved.ToLocalTime():g}";
    }

    private Task UndoAsync()
    {
        var waiting = PendingRestore.Info(DataFolder);
        var file = _lastUndo;
        if (!CanUndo || !Dialogs.ConfirmDanger(Localizer.T(waiting.Restores ? "backup.undo.pending" : "backup.undo.confirm"),
            Localizer.T("backup.undo"), Localizer.T("common.undo"))) return Task.CompletedTask;
        return BusyAsync(async () =>
        {
            var failed = new List<(string Path, string Reason)>();
            var later = new List<PendingFile>();
            // Before the restart nothing of the app's own has changed: it only stops waiting.
            if (waiting.Restores) PendingRestore.Discard(DataFolder);
            foreach (var undo in waiting.Restores ? waiting.Links.Select(l => Path.Combine(UndoFolder, Path.GetFileName(l))).Where(File.Exists) : new[] { file! })
            {
                var deferred = new List<PendingFile>();
                var problems = await Task.Run(() => Restore.Undo(undo, (path, content) =>
                {
                    if (!_tokens.InAppData(path)) return false;
                    deferred.Add(new PendingFile(Path.GetRelativePath(DataFolder, path), content, Exact: true));
                    return true;
                }));
                failed.AddRange(problems);
                // The app's own files go back at the next start; the undo file stays until then.
                if (deferred.Count > 0) PendingRestore.Stage(DataFolder, deferred, consume: Path.GetFileName(undo));
                else if (problems.Count == 0) File.Delete(undo);
                later.AddRange(deferred);
            }
            RefreshUndo();
            AuditLog.Action("撤销了上一次配置恢复");
            var message = failed.Count > 0 ? string.Join("\n", failed.Select(f => $"{f.Path}: {f.Reason}"))
                : Localizer.T(later.Count > 0 ? "backup.undo.restart" : "backup.undo.done");
            Dialogs.Show(message, Localizer.T("backup.undo"), MessageBoxButton.OK, failed.Count == 0 ? MessageBoxImage.Information : MessageBoxImage.Warning);
        });
    }

    // ── configs/ captured by versions before the backup archive ─────────────────
    /// <summary>Shown only when something was captured here; the templates that ship with the app do not count.</summary>
    public bool HasLegacy
    {
        get
        {
            if (_repoRoot.Length == 0) return false;
            var configs = Path.Combine(_repoRoot, "configs");
            return new[] { "claude", "codex", "ssh", "gnupg", "git-creds", "openssh" }
                       .Select(d => Path.Combine(configs, d))
                       .Any(d => Directory.Exists(d) && Directory.EnumerateFiles(d, "*", SearchOption.AllDirectories).Any(f => !f.EndsWith(".gitkeep")))
                   || File.Exists(Path.Combine(configs, "git", ".gitconfig"))
                   || File.Exists(Path.Combine(configs, "vscode", "settings.json"));
        }
    }

    private Task ApplyLegacyAsync()
    {
        if (_catalog is not { } catalog) return Task.CompletedTask;
        var drift = EnvCapture.PreviewApply(_repoRoot);
        var changed = drift.Count(e => e.Status == EnvCapture.DriftStatus.Changed);
        if (!Dialogs.ConfirmDanger(Localizer.Format("backup.legacy.confirm", changed), Localizer.T("backup.legacy"), Localizer.T("common.overwrite"))) return Task.CompletedTask;

        return BusyAsync(async () =>
        {
            var context = new OwOWinDeployer.Core.Engine.Installers.EngineContext { Path = _resolver, RepoRoot = _repoRoot, Ct = CancellationToken.None };
            var results = await Task.Run(() => new ConfigEngine().ApplyAsync(catalog, context,
                item => OwOWinDeployer.Core.Engine.Detection.IsInstalledAsync(item, _resolver), includeAsk: false));
            results.AddRange(await Task.Run(() => EnvCapture.Apply(_repoRoot)));
            AuditLog.Action("套用了旧版 configs 目录");
            Dialogs.Show(string.Join("\n", results.Select(r => $"{r.Name}: {r.Message}")), Localizer.T("backup.legacy"),
                MessageBoxButton.OK, MessageBoxImage.Information);
        });
    }
}
