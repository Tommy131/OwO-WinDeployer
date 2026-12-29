using System.Collections.ObjectModel;
using System.IO;
using System.Windows.Input;
using OwOWinDeployer.App.Services;
using OwOWinDeployer.Core;
using OwOWinDeployer.Core.Engine;
using OwOWinDeployer.Core.I18n;
using OwOWinDeployer.Core.Models;

namespace OwOWinDeployer.App.ViewModels.Deploy;

/// <summary>Install-state filter for the card list: show every item, only installed, or only not-installed.</summary>
public enum InstallStateFilter { All, Installed, NotInstalled }

/// <summary>The "软件安装中心" page: grouped, icon-forward, per-item selectable software cards.</summary>
public sealed partial class InstallCenterViewModel : LocalizedObject
{
    private readonly AppSettings _settings;
    private readonly Action<AppSettings> _saveSettings;
    private UsageLevel _level;

    /// <summary>Whether the category has anything listed at the current usage level.</summary>
    public bool CategoryVisible(string key) => Groups.Any(g => g.Key == key && g.Items.Any(i => !i.Hidden));

    /// <summary>Lists what the level shows and preselects for it. What is hidden stays unticked, unless the user
    /// ticked it while it was hidden (see <see cref="TickChoice"/>); other choices wait for the level to return.</summary>
    public void SetLevel(UsageLevel level)
    {
        if (_level == level) return;
        _level = level;
        ApplyLevel();
        RebuildCategoryFilters();
        ApplyFilter();
        CommandManager.InvalidateRequerySuggested();
    }

    private Catalog? _catalog;
    private string _catalogDir = "";
    private bool _bulk;   // one save for a change to many ticks

    private void ApplyLevel()
    {
        foreach (var g in Groups)
        {
            foreach (var i in g.Items)
            {
                i.Hidden = !UsageLevels.Shows(_level, i.Model);
                ApplyTick(i);
            }
            g.RaiseCount();
        }
        RefreshCounts();
    }

    /// <summary>The remembered choice, else the catalog's default for software that is listed and not installed.</summary>
    private void ApplyTick(AppItemViewModel i)
        => i.SetTick(_settings.SoftwareTicks.TryGetValue(i.Id, out var choice)
            ? (i.Hidden ? choice == TickChoice.OnEvenHidden : choice != TickChoice.Off)
            : i.Model.Default && !i.Hidden && !i.IsInstalled);

    private void Remember(AppItemViewModel i)
    {
        _settings.SoftwareTicks[i.Id] = !i.IsSelected ? TickChoice.Off : i.Hidden ? TickChoice.OnEvenHidden : TickChoice.On;
        if (!_bulk) SaveTicks();
    }

    private void SaveTicks()
    {
        try { _saveSettings(_settings); }
        catch (Exception ex) { AuditLog.App($"保存勾选失败：{ex.Message}"); }
    }

    private void Bulk(Action change)
    {
        _bulk = true;
        try { change(); }
        finally { _bulk = false; SaveTicks(); }
    }

    /// <summary>After an install or uninstall the tick goes away and does not come back by itself.</summary>
    public void Settle(string id)
    {
        _settings.SoftwareTicks[id] = TickChoice.Off;
        SaveTicks();
        Groups.SelectMany(g => g.Items).FirstOrDefault(i => i.Id == id)?.SetTick(false);
    }

    public ObservableCollection<CategoryGroupViewModel> Groups { get; } = new();
    public ObservableCollection<string> Profiles { get; } = new();
    public IEnumerable<string> VisibleProfiles => Profiles.Where(name => _level != UsageLevel.Basic || !IsBuiltInProfile(name));
    internal static bool IsBuiltInProfile(string name) => name is "ai-station" or "dev" or "full";
    public ObservableCollection<CategoryFilterViewModel> CategoryFilters { get; } = new();
    public RelayCommand StartCommand { get; }
    public RelayCommand UpdateSelectedCommand { get; }
    public RelayCommand UpdateAllUpdatableCommand { get; }
    public RelayCommand OpenDetailCommand { get; }
    public RelayCommand LaunchCommand { get; }
    public RelayCommand StopCommand { get; }
    public RelayCommand InstallCardCommand { get; }
    public RelayCommand UninstallCardCommand { get; }
    public RelayCommand RestartCardCommand { get; }
    public RelayCommand UpdateCardCommand { get; }
    public RelayCommand OpenDirCommand { get; }
    public RelayCommand OpenHomepageCommand { get; }
    public RelayCommand SelectAllCommand { get; }
    public RelayCommand SelectNoneCommand { get; }
    public RelayCommand InvertCommand { get; }
    public RelayCommand RestoreCommand { get; }
    public RelayCommand RefreshCommand { get; }
    public RelayCommand ToggleUpdatesCommand { get; }
    public RelayCommand ApplyProfileCommand { get; }
    public RelayCommand ResetFilterCommand { get; }
    public RelayCommand HideAllGroupsCommand { get; }
    public RelayCommand SaveProfileCommand { get; }
    public RelayCommand ClearSearchCommand { get; }
    public RelayCommand PeekSearchMatchesCommand { get; }
    public RelayCommand ClearSearchFiltersCommand { get; }
    private Dictionary<string, bool>? _snapshot;
    private bool _peekHiddenSearch;

    /// <summary>Raised when the user clicks 刷新 (re-detect installed status + update availability).</summary>
    public event Action? RefreshRequested;

    /// <summary>Raised when the user clicks 开始安装.</summary>
    public event Action? StartRequested;

    /// <summary>Raised when the user clicks 更新选中.</summary>
    public event Action? UpdateRequested;

    /// <summary>Raised when the user clicks 更新全部可更新（every installed item with an available update, regardless of selection）.</summary>
    public event Action? UpdateAllRequested;

    /// <summary>Raised when the user clicks a software card.</summary>
    public event Action<AppItemViewModel>? DetailRequested;

    /// <summary>Raised when the user clicks a card's ▶ quick-launch button.</summary>
    public event Action<AppItemViewModel>? LaunchRequested;

    /// <summary>Raised when the user clicks a card's ■ stop button.</summary>
    public event Action<AppItemViewModel>? StopRequested;

    /// <summary>Right-click context-menu actions on a card.</summary>
    public event Action<AppItemViewModel>? InstallCardRequested;
    public event Action<AppItemViewModel>? UninstallCardRequested;
    public event Action<AppItemViewModel>? RestartCardRequested;
    public event Action<AppItemViewModel>? UpdateCardRequested;
    public event Action<AppItemViewModel>? OpenDirRequested;
    public event Action<AppItemViewModel>? OpenHomepageRequested;

    public InstallCenterViewModel() : this(SettingsStore.Load(), x => SettingsStore.Save(x)) { }

    internal InstallCenterViewModel(AppSettings settings, Action<AppSettings> saveSettings)
    {
        _settings = settings;
        _saveSettings = saveSettings;
        _level = UsageLevels.Parse(settings.UsageLevel) ?? UsageLevel.Basic;
        _listView = settings.InstallListView;
        _featured.ExpansionChanged += OnGroupExpansionChanged;
        StartCommand = new RelayCommand(_ => StartRequested?.Invoke(), _ => CanStart);
        UpdateSelectedCommand = new RelayCommand(_ => UpdateRequested?.Invoke(), _ => UpdatableSelectedCount > 0);
        UpdateAllUpdatableCommand = new RelayCommand(_ => UpdateAllRequested?.Invoke(), _ => UpdatableCount > 0);
        OpenDetailCommand = new RelayCommand(p => { if (p is AppItemViewModel vm) DetailRequested?.Invoke(vm); });
        LaunchCommand = new RelayCommand(p => { if (p is AppItemViewModel vm) LaunchRequested?.Invoke(vm); });
        StopCommand = new RelayCommand(p => { if (p is AppItemViewModel vm) StopRequested?.Invoke(vm); });
        InstallCardCommand = new RelayCommand(p => { if (p is AppItemViewModel vm) InstallCardRequested?.Invoke(vm); });
        UninstallCardCommand = new RelayCommand(p => { if (p is AppItemViewModel vm) UninstallCardRequested?.Invoke(vm); });
        RestartCardCommand = new RelayCommand(p => { if (p is AppItemViewModel vm) RestartCardRequested?.Invoke(vm); });
        UpdateCardCommand = new RelayCommand(p => { if (p is AppItemViewModel vm) UpdateCardRequested?.Invoke(vm); });
        OpenDirCommand = new RelayCommand(p => { if (p is AppItemViewModel vm) OpenDirRequested?.Invoke(vm); });
        OpenHomepageCommand = new RelayCommand(p => { if (p is AppItemViewModel vm) OpenHomepageRequested?.Invoke(vm); });
        SelectAllCommand = new RelayCommand(_ => SetAll(true));
        SelectNoneCommand = new RelayCommand(_ => SetAll(false));
        InvertCommand = new RelayCommand(_ => Invert());
        RestoreCommand = new RelayCommand(_ => Restore(), _ => _snapshot != null);
        RefreshCommand = new RelayCommand(_ => RefreshRequested?.Invoke(), _ => !IsLoading);
        ToggleUpdatesCommand = new RelayCommand(_ => ToggleUpdates());
        ApplyProfileCommand = new RelayCommand(p => { if (p is string name) ApplyProfile(name); });
        ResetFilterCommand = new RelayCommand(_ => ResetFilter(), _ => IsFiltering);
        HideAllGroupsCommand = new RelayCommand(_ => SetAllGroups(false));
        SaveProfileCommand = new RelayCommand(_ => SaveCurrentAsProfile(), _ => SelectedCount > 0);
        ClearSearchCommand = new RelayCommand(_ => { _peekHiddenSearch = false; SearchText = ""; });
        PeekSearchMatchesCommand = new RelayCommand(_ => { _peekHiddenSearch = true; ApplyFilter(); }, _ => HasHiddenSearchMatches);
        ClearSearchFiltersCommand = new RelayCommand(_ => { SearchText = ""; ResetFilter(); }, _ => IsFiltering || HasSearchText);
    }

    /// <summary>Save the currently-checked items as a reusable profile under catalog/profiles/.</summary>
    private void SaveCurrentAsProfile()
    {
        if (_catalog == null) return;
        var ids = Groups.SelectMany(g => g.Items).Where(i => i.IsSelected).Select(i => i.Id).ToList();
        if (ids.Count == 0) { PathNote = Localizer.T("install.noneSelected"); return; }

        var dlg = new InputDialog(Localizer.T("install.saveProfile.title"),
            Localizer.T("install.saveProfile.prompt"), Localizer.T("install.saveProfile.placeholder"));
        if (ModalWindow.Show(dlg) != true) return;

        var name = SanitizeProfileName(dlg.Value);
        if (name.Length == 0) { PathNote = Localizer.T("install.saveProfile.badName"); return; }

        if (CatalogLoader.ProfileExists(_catalogDir, name)
            && !Dialogs.ConfirmDanger(Localizer.Format("install.saveProfile.overwrite", name), Localizer.T("install.saveProfile.title"), Localizer.T("common.overwrite")))
            return;

        try
        {
            CatalogLoader.SaveProfile(_catalogDir, new Profile { Name = name, Select = ids });
            if (!Profiles.Contains(name)) Profiles.Add(name);
            PathNote = Localizer.Format("install.saveProfile.done", name, ids.Count);
            AuditLog.Action($"保存方案 {name}（{ids.Count} 项）");
        }
        catch (Exception ex)
        {
            PathNote = Localizer.Format("install.saveProfile.fail", ex.Message);
            AuditLog.App($"保存方案失败 {name}：{ex.Message}");
        }
    }

    /// <summary>Make an externally-saved profile (e.g. from 配置同步 → 同步已安装软件) show up in the dropdown
    /// immediately, without an app restart. No-op if it's already listed.</summary>
    public void AddProfileIfNew(string name)
    {
        if (!string.IsNullOrWhiteSpace(name) && !Profiles.Contains(name)) Profiles.Add(name);
    }

    /// <summary>Keep only filename-safe characters; profiles are addressed by file name.</summary>
    private static string SanitizeProfileName(string raw)
    {
        var invalid = Path.GetInvalidFileNameChars();
        return new string(raw.Where(c => !invalid.Contains(c)).ToArray()).Trim().Trim('.');
    }

    /// <summary>Rebuild the category filter chips for the currently category-visible groups (dev-mode aware).</summary>
    private void RebuildCategoryFilters()
    {
        foreach (var f in CategoryFilters) f.Changed -= OnCategoryFilterChanged;
        CategoryFilters.Clear();
        foreach (var g in Groups.Prepend(_featured))
            if (g == _featured ? g.Items.Any(i => !i.Hidden) : CategoryVisible(g.Key))
            {
                var f = new CategoryFilterViewModel(g.Key);
                f.Changed += OnCategoryFilterChanged;
                CategoryFilters.Add(f);
            }
        RaiseFilterLabel();
    }

    internal CategoryGroupViewModel? RevealCategory(CategoryFilterViewModel category)
    {
        category.IsChecked = true;
        var group = VisibleCategories.FirstOrDefault(g => g.Key == category.Key);
        if (group == null)
        {
            SearchText = "";
            InstallFilter = InstallStateFilter.All;
            if (category.Key == _featured.Key && !_featured.IsVisible)
            {
                var source = Groups.FirstOrDefault(g => g.Items.Any(i => !i.Hidden && i.Model.Featured));
                var sourceFilter = CategoryFilters.FirstOrDefault(f => f.Key == source?.Key);
                if (sourceFilter != null) sourceFilter.IsChecked = true;
            }
            group = VisibleCategories.FirstOrDefault(g => g.Key == category.Key);
        }
        if (group != null) group.IsExpanded = true;
        return group;
    }

    private void OnCategoryFilterChanged() { ApplyFilter(); RaiseFilterLabel(); }

    private bool CategoryFilterOn(string key)
        => CategoryFilters.FirstOrDefault(f => f.Key == key) is not { } f || f.IsChecked;

    private void SetAllGroups(bool show)
    {
        foreach (var f in CategoryFilters) f.SetSilently(show);
        ApplyFilter();
        RaiseFilterLabel();
    }

    private void ResetFilter()
    {
        InstallFilter = InstallStateFilter.All;
        SetAllGroups(true);
    }

    private void RaiseFilterLabel()
    {
        OnPropertyChanged(nameof(IsFiltering));
        OnPropertyChanged(nameof(FilterLabel));
        CommandManager.InvalidateRequerySuggested();
    }

    private int GroupsShown => CategoryFilters.Count(f => f.IsChecked);

    /// <summary>The filter hides something. The button is coloured then, so that a short list is not a surprise.</summary>
    public bool IsFiltering => _installFilter != InstallStateFilter.All || GroupsShown < CategoryFilters.Count;

    /// <summary>Says what is filtered, not only that something is: 「筛选」, or 「已安装 · 3/15 组」.</summary>
    public string FilterLabel
    {
        get
        {
            var parts = new List<string>();
            if (_installFilter != InstallStateFilter.All)
                parts.Add(Localizer.T(_installFilter == InstallStateFilter.Installed ? "install.filterState.installed" : "install.filterState.notInstalled"));
            if (GroupsShown < CategoryFilters.Count) parts.Add(Localizer.Format("install.filterGroupsN", GroupsShown, CategoryFilters.Count));
            return parts.Count == 0 ? Localizer.T("install.filter") : string.Join(" · ", parts);
        }
    }

    private InstallStateFilter _installFilter = InstallStateFilter.All;
    public InstallStateFilter InstallFilter
    {
        get => _installFilter;
        set
        {
            if (_installFilter == value) return;
            _installFilter = value;
            OnPropertyChanged(nameof(InstallFilter));
            OnPropertyChanged(nameof(IsFilterAll));
            OnPropertyChanged(nameof(IsFilterInstalled));
            OnPropertyChanged(nameof(IsFilterNotInstalled));
            RaiseFilterLabel();
            ApplyFilter();
        }
    }

    /// <summary>RadioButton bindings for the 安装状态 part of the filter (mutually exclusive via a shared GroupName).</summary>
    public bool IsFilterAll { get => _installFilter == InstallStateFilter.All; set { if (value) InstallFilter = InstallStateFilter.All; } }
    public bool IsFilterInstalled { get => _installFilter == InstallStateFilter.Installed; set { if (value) InstallFilter = InstallStateFilter.Installed; } }
    public bool IsFilterNotInstalled { get => _installFilter == InstallStateFilter.NotInstalled; set { if (value) InstallFilter = InstallStateFilter.NotInstalled; } }

    private bool _hideUpdates;
    public int UpdatableCount => Groups.Sum(g => g.Items.Count(i => i.HasUpdate));
    public bool HasUpdates => UpdatableCount > 0;
    public string UpdateToggleLabel => Localizer.T(_hideUpdates ? "install.showUpdates" : "install.ignoreUpdates");

    /// <summary>The update menu, with the number of programs that have an update.</summary>
    public string UpdateMenuLabel => Localizer.Format("install.updateMenuN", UpdatableCount);

    /// <summary>Label for 更新全部可更新 — every installed item with a known update, regardless of selection.</summary>
    public string UpdateAllLabel => Localizer.Format("install.updateAllUpgradable", UpdatableCount);

    private void ToggleUpdates()
    {
        _hideUpdates = !_hideUpdates;
        foreach (var g in Groups)
            foreach (var i in g.Items) i.BadgeHidden = _hideUpdates;
        OnPropertyChanged(nameof(UpdateToggleLabel));
    }

    /// <summary>Recompute the updatable count / toggle after the startup update check set HasUpdate.</summary>
    public void RefreshUpdateState()
    {
        foreach (var g in Groups)
            foreach (var i in g.Items) i.BadgeHidden = _hideUpdates;
        OnPropertyChanged(nameof(UpdatableCount));
        OnPropertyChanged(nameof(HasUpdates));
        OnPropertyChanged(nameof(UpdateMenuLabel));
        OnPropertyChanged(nameof(UpdateAllLabel));
        if (!IsLoading && InstallFilter != InstallStateFilter.All) ApplyFilter();
        RefreshCounts();
        CommandManager.InvalidateRequerySuggested();
    }

    /// <summary>Selected items that are installed and support updating — gates 更新选中.</summary>
    public int UpdatableSelectedCount => Groups.Sum(g => g.Items.Count(
        i => i.IsSelected && i.CanUpdate));

    private bool _isLoading = true;
    public bool IsLoading
    {
        get => _isLoading;
        set
        {
            if (!Set(ref _isLoading, value)) return;
            if (!value) ApplyFilter();
            OnPropertyChanged(nameof(IsEmpty));
            RefreshCounts();
        }
    }

    /// <summary>Remembered scroll position, restored when returning from the detail page.</summary>
    public double ScrollOffset { get; set; }

    public void Initialize(Catalog catalog, string catalogDir, bool loadIcons = true)
    {
        _catalog = catalog;
        _catalogDir = catalogDir;
        var repoRoot = Path.GetDirectoryName(catalogDir)!;

        Groups.Clear();
        _featured.Items.Clear();
        foreach (var grp in catalog.Items.GroupBy(i => i.Category))
        {
            var g = new CategoryGroupViewModel(grp.Key);
            g.ExpansionChanged += OnGroupExpansionChanged;
            foreach (var item in grp)
            {
                var vm = new AppItemViewModel(item);
                if (loadIcons) vm.LoadIcon(repoRoot);
                vm.SelectionChanged += () => OnSelectionChanged(g);
                vm.UserToggled += () => Remember(vm);
                vm.InstalledChanged += () => ApplyTick(vm);
                g.Items.Add(vm);
                if (item.Featured) _featured.Items.Add(vm);
            }
            Groups.Add(g);
        }

        Profiles.Clear();
        var pdir = Path.Combine(catalogDir, "profiles");
        if (Directory.Exists(pdir))
            foreach (var f in Directory.GetFiles(pdir, "*.json"))
                Profiles.Add(Path.GetFileNameWithoutExtension(f));

        ApplyLevel();
        RebuildCategoryFilters();
        ApplyFilter();   // 按使用场景隐藏分组（RefreshCounts 在内部已调用）
    }

    public int SelectedCount => Groups.Sum(g => g.Items.Count(i => i.IsSelected));
    public bool HasSelection => SelectedCount > 0;
    internal (List<CatalogItem> Installs, List<CatalogItem> Updates) GetSelectedActions()
    {
        var installs = new List<CatalogItem>();
        var updates = new List<CatalogItem>();
        foreach (var item in Groups.SelectMany(g => g.Items).Where(i => i.IsSelected))
        {
            if (item.NeedsInstall) installs.Add(item.Model);
            else if (item.NeedsUpgrade) updates.Add(item.Model);
        }
        return (installs, updates);
    }

    public int InstallSelectedCount => Groups.Sum(g => g.Items.Count(i => i.IsSelected && i.NeedsInstall));
    public int UpgradeSelectedCount => Groups.Sum(g => g.Items.Count(i => i.IsSelected && i.NeedsUpgrade));
    public bool CanStart => !IsLoading && (InstallSelectedCount + UpgradeSelectedCount > 0);
    public string StartLabel => ActionLabel(InstallSelectedCount, UpgradeSelectedCount);
    public string? StartHint => IsLoading ? Localizer.T("install.detecting")
        : !HasSelection ? Localizer.T("install.noneSelected")
        : CanStart ? null : Localizer.T("install.startUpToDate");

    internal static string ActionLabel(int installs, int updates) => (installs, updates) switch
    {
        (> 0, > 0) => Localizer.Format("install.startMixed", installs, updates),
        (> 0, _) => Localizer.Format("install.startInstalls", installs),
        (_, > 0) => Localizer.Format("install.startUpdates", updates),
        _ => Localizer.T("install.startConfirmTitle"),
    };
    public string UpdateLabel => Localizer.Format("install.updateSelected", UpdatableSelectedCount);

    private string _pathNote = "";
    public string PathNote { get => _pathNote; set => Set(ref _pathNote, value); }

    /// <summary>Set an install root for every selected item: base dir + the app's own folder name, so each
    /// app installs into a distinct directory (D:\Tools\System\GPU-Z, …\CPU-Z) instead of sharing the root.</summary>
    public void SetPathForSelected(string baseDir)
    {
        if (HasSelection && PathCheck.Folder(baseDir) is var problem && problem != PathProblem.None)
        {
            PathNote = Localizer.Format("path.notSet", baseDir, PathCheck.Describe(problem));
            return;
        }
        var n = 0;
        foreach (var g in Groups)
            foreach (var i in g.Items)
                if (i.IsSelected)
                {
                    i.Model.InstallPathOverride = ComposeInstallPath(baseDir, i.Model.Name);
                    n++;
                }
        PathNote = n > 0 ? Localizer.Format("install.pathSet", n, baseDir) : Localizer.T("install.noneSelected");
        if (n > 0) AuditLog.Action($"设置安装路径：{baseDir}（{n} 项，按软件名分目录）");
    }

    /// <summary>base + app folder. If the chosen path's leaf already (fuzzily) matches the app name, it's
    /// used as-is to avoid a duplicated segment (…\GPU-Z\GPU-Z).</summary>
    public static string ComposeInstallPath(string baseDir, string appName)
    {
        var b = baseDir.TrimEnd('\\', '/');
        var leaf = Norm(System.IO.Path.GetFileName(b));
        var nn = Norm(appName);
        var already = nn.Length >= 3 ? leaf.Contains(nn) : leaf == nn;
        return already ? b : System.IO.Path.Combine(b, SanitizeFolder(appName));
    }

    private static string Norm(string s)
    {
        var sb = new System.Text.StringBuilder(s.Length);
        foreach (var c in s) if (char.IsLetterOrDigit(c)) sb.Append(char.ToLowerInvariant(c));
        return sb.ToString();
    }

    private static string SanitizeFolder(string name)
    {
        var invalid = System.IO.Path.GetInvalidFileNameChars();
        var cleaned = new string(name.Select(c => invalid.Contains(c) ? '_' : c).ToArray()).Trim();
        return cleaned.Length == 0 ? "app" : cleaned;
    }

    protected override void OnCultureChanged()
    {
        OnPropertyChanged(nameof(StartLabel));
        OnPropertyChanged(nameof(StartHint));
        OnPropertyChanged(nameof(PeekSearchLabel));
        OnPropertyChanged(nameof(EmptyHint));
        OnPropertyChanged(nameof(UpdateLabel));
        OnPropertyChanged(nameof(UpdateToggleLabel));
        OnPropertyChanged(nameof(FilterLabel));
        OnPropertyChanged(nameof(UpdateMenuLabel));
        OnPropertyChanged(nameof(UpdateAllLabel));
    }

    private string? _loadError;
    public string? LoadError
    {
        get => _loadError;
        set { if (Set(ref _loadError, value)) OnPropertyChanged(nameof(HasError)); }
    }
    public bool HasError => !string.IsNullOrEmpty(_loadError);

    private string? _detectionWarning;
    public string? DetectionWarning
    {
        get => _detectionWarning;
        set { if (Set(ref _detectionWarning, value)) OnPropertyChanged(nameof(HasDetectionWarning)); }
    }
    public bool HasDetectionWarning => !string.IsNullOrEmpty(_detectionWarning);

    public int HiddenSearchMatchCount { get; private set; }
    public bool HasHiddenSearchMatches => HiddenSearchMatchCount > 0 && !_peekHiddenSearch;
    public string PeekSearchLabel => Localizer.Format("install.peekSearchOnce", HiddenSearchMatchCount);
    public string EmptyHint => Localizer.T(HasHiddenSearchMatches ? "install.hiddenSearchHint" : "install.emptyHint");

    private string _searchText = "";
    public string SearchText
    {
        get => _searchText;
        set
        {
            if (Set(ref _searchText, value))
            {
                _peekHiddenSearch = false;
                OnPropertyChanged(nameof(HasSearchText));
                ApplyFilter();
            }
        }
    }
    public bool HasSearchText => !string.IsNullOrEmpty(_searchText);

    private void OnSelectionChanged(CategoryGroupViewModel group)
    {
        group.RaiseCount();
        _featured.RaiseCount();
        RefreshCounts();
    }

    private void RefreshCounts()
    {
        OnPropertyChanged(nameof(SelectedCount));
        OnPropertyChanged(nameof(HasSelection));
        OnPropertyChanged(nameof(StartLabel));
        OnPropertyChanged(nameof(StartHint));
        OnPropertyChanged(nameof(UpdatableSelectedCount));
        OnPropertyChanged(nameof(UpdateLabel));
        CommandManager.InvalidateRequerySuggested();
    }

    private void Snapshot()
        => _snapshot = Groups.SelectMany(g => g.Items).ToDictionary(i => i.Id, i => i.IsSelected);

    /// <summary>Ticks or unticks many at once. What is hidden is never ticked.</summary>
    private void SetTicks(Func<AppItemViewModel, bool> wanted)
    {
        Bulk(() =>
        {
            foreach (var i in Groups.SelectMany(g => g.Items)) i.IsSelected = !i.Hidden && wanted(i);
        });
        CommandManager.InvalidateRequerySuggested();
    }

    private void SetAll(bool value)
    {
        Snapshot();
        SetTicks(_ => value);
    }

    private void Invert()
    {
        Snapshot();
        SetTicks(i => !i.IsSelected);
    }

    private void Restore()
    {
        if (_snapshot == null) return;
        Bulk(() =>
        {
            foreach (var i in Groups.SelectMany(g => g.Items))
                if (_snapshot.TryGetValue(i.Id, out var v)) i.IsSelected = v;
        });
    }

    private void ApplyFilter()
    {
        var q = _searchText.Trim();
        _filterCollapsed.Clear();
        var hiddenMatches = 0;
        foreach (var g in Groups)
        {
            var categoryOn = CategoryFilterOn(g.Key);
            var any = false;
            foreach (var i in g.Items)
            {
                var stateOk = _installFilter switch
                {
                    InstallStateFilter.Installed => i.IsInstalled,
                    InstallStateFilter.NotInstalled => i.NotInstalled,
                    _ => true,
                };
                var textOk = q.Length == 0
                    || i.Name.Contains(q, StringComparison.OrdinalIgnoreCase)
                    || i.Id.Contains(q, StringComparison.OrdinalIgnoreCase)
                    || i.Summary.Contains(q, StringComparison.OrdinalIgnoreCase)
                    || Shell.SearchWords.Purpose(i.Id).Contains(q, StringComparison.OrdinalIgnoreCase);

                if (categoryOn && i.Hidden && q.Length > 0 && stateOk && textOk)
                    hiddenMatches++;

                i.IsVisible = categoryOn && stateOk && textOk && (!i.Hidden || (_peekHiddenSearch && q.Length > 0));
                any |= i.IsVisible;
            }
            g.IsVisible = any;
            g.RaiseCount();
        }
        _featured.IsVisible = CategoryFilterOn(_featured.Key) && _featured.Items.Any(i => i.IsVisible);
        _featured.RaiseCount();
        HiddenSearchMatchCount = hiddenMatches;
        OnPropertyChanged(nameof(HasHiddenSearchMatches));
        OnPropertyChanged(nameof(PeekSearchLabel));
        OnPropertyChanged(nameof(EmptyHint));
        RebuildRows();
        RefreshCounts();
    }

    private void ApplyProfile(string name)
    {
        if (_catalog == null) return;
        try
        {
            Snapshot();
            CommandManager.InvalidateRequerySuggested();
            var profile = CatalogLoader.LoadProfile(_catalogDir, name);
            var ids = Selection.Resolve(_catalog, profile, null, false, null)
                .Select(i => i.Id).ToHashSet(StringComparer.OrdinalIgnoreCase);

            var hiddenInProfile = Groups.SelectMany(g => g.Items).Count(i => i.Hidden && ids.Contains(i.Id));

            var includeHidden = false;
            if (hiddenInProfile > 0)
            {
                includeHidden = Dialogs.Show(
                    Localizer.Format("install.profileHiddenBody", hiddenInProfile),
                    Localizer.T("install.profileHiddenTitle"),
                    System.Windows.MessageBoxButton.YesNo,
                    System.Windows.MessageBoxImage.Question) == System.Windows.MessageBoxResult.Yes;
            }

            Bulk(() =>
            {
                foreach (var i in Groups.SelectMany(g => g.Items))
                    i.IsSelected = (!i.Hidden || includeHidden) && ids.Contains(i.Id);
            });
        }
        catch (Exception ex)
        {
            // Bad / unreadable profile — tell the user instead of silently doing nothing.
            PathNote = Localizer.Format("install.profileLoadFail", name, ex.Message);
            AuditLog.App($"加载方案失败 {name}：{ex.Message}");
        }
    }
}
