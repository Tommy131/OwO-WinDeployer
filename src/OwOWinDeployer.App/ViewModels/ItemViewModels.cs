using System.IO;
using System.Windows.Media;
using OwOWinDeployer.Core.I18n;
using OwOWinDeployer.Core.Models;

namespace OwOWinDeployer.App.ViewModels;

public sealed class NavItemViewModel : LocalizedObject
{
    private readonly string _labelKey;
    public string Glyph { get; }
    /// <summary>Localized nav label (resolved live from the i18n key passed to the ctor).</summary>
    public string Label => Localizer.T(_labelKey);
    public object Page { get; }
    public Link.MyDevicesViewModel? DeviceConnection => Page as Link.MyDevicesViewModel;

    /// <summary>Stable id for this page, used to remember which page was open across launches.
    /// Null for pages that should not be restored (a per-click detail page, for instance).</summary>
    public string? PageKey { get; }

    /// <summary>The usage level from which the page is shown in the nav.</summary>
    public UsageLevel Level { get; }

    /// <summary>Minimum Windows build required for this page (0 = any). Pages above the running build are
    /// hidden from the nav (e.g. WSL on pre-Windows 10).</summary>
    public int MinBuild { get; }

    public NavItemViewModel(string glyph, string labelKey, object page, UsageLevel level = UsageLevel.Basic, int minBuild = 0, string? pageKey = null)
    {
        Glyph = glyph;
        _labelKey = labelKey;
        Page = page;
        Level = level;
        MinBuild = minBuild;
        PageKey = pageKey;
    }

    protected override void OnCultureChanged()
    {
        OnPropertyChanged(nameof(Label));
        OnPropertyChanged(nameof(Tag));
    }

    private string _tagKey = "";
    /// <summary>Why a page above the current level is listed (in use, or shown this once); empty otherwise.</summary>
    public string Tag => _tagKey.Length == 0 ? FixedTag : Localizer.T(_tagKey);
    /// <summary>Shown beside the label when there is no such reason: the version beside "About".</summary>
    public string FixedTag { get; init; } = "";
    public void SetTag(string key)
    {
        if (_tagKey == key) return;
        _tagKey = key;
        OnPropertyChanged(nameof(Tag));
    }

    private bool _isVisible = true;
    public bool IsVisible { get => _isVisible; set => Set(ref _isVisible, value); }
    /// <summary>At the foot of the rail.</summary>
    public bool IsPinned { get; init; }
    /// <summary>Not in the rail at all, but known to the search and to whatever remembers a page.</summary>
    public bool IsUnlisted { get; init; }

    private bool _isSelected;
    public bool IsSelected { get => _isSelected; set => Set(ref _isSelected, value); }
}

/// <summary>A group of the side bar. It is open when the user opened it, which is remembered, or while the page in view
/// belongs to it.</summary>
public sealed class NavGroupViewModel : LocalizedObject
{
    /// <summary>The i18n key of the title; also what is remembered.</summary>
    public string Key { get; }
    public string Title => Localizer.T(Key);
    public System.Collections.ObjectModel.ObservableCollection<NavItemViewModel> Items { get; } = new();
    public RelayCommand ToggleCommand { get; }
    /// <summary>The user opened or closed the group.</summary>
    public event Action? Toggled;

    public NavGroupViewModel(string key)
    {
        Key = key;
        ToggleCommand = new RelayCommand(_ =>
        {
            var open = !IsOpen;
            _holdsPage = false;
            IsExpanded = open;
            Toggled?.Invoke();
        });
    }

    protected override void OnCultureChanged() => OnPropertyChanged(nameof(Title));

    private bool _isExpanded, _holdsPage, _hasHeader = true;
    public bool IsExpanded { get => _isExpanded; set { _isExpanded = value; RaiseOpen(); } }
    public bool HoldsPage { get => _holdsPage; set { if (Set(ref _holdsPage, value)) RaiseOpen(); } }
    /// <summary>Without a heading there is nothing to open the group with, so it stays open.</summary>
    public bool HasHeader { get => _hasHeader; set { if (Set(ref _hasHeader, value)) RaiseOpen(); } }
    public bool IsOpen => _isExpanded || _holdsPage || !_hasHeader;

    /// <summary>▾ when open, ▸ when closed.</summary>
    public string ChevronGlyph => IsOpen ? "\uE70D" : "\uE76C";
    /// <summary>How many pages a closed group holds.</summary>
    public string CountText => IsOpen ? "" : ScrollingItems.Count(i => i.IsVisible).ToString();

    /// <summary>Whether the group has anything to show; pinned entries stand at the foot of the rail instead.</summary>
    public bool HasVisibleItems => ScrollingItems.Any(i => i.IsVisible);
    public IEnumerable<NavItemViewModel> ScrollingItems => Items.Where(i => !i.IsPinned && !i.IsUnlisted);

    public void RaiseVisibility()
    {
        OnPropertyChanged(nameof(HasVisibleItems));
        OnPropertyChanged(nameof(CountText));
    }

    private void RaiseOpen()
    {
        OnPropertyChanged(nameof(IsExpanded));
        OnPropertyChanged(nameof(IsOpen));
        OnPropertyChanged(nameof(ChevronGlyph));
        OnPropertyChanged(nameof(CountText));
    }
}

/// <summary>One toggle chip in the install-center category filter (全选 + per-group show/hide).</summary>
public sealed class CategoryFilterViewModel : LocalizedObject
{
    public string Key { get; }
    /// <summary>Localized category name (resolved live from the <c>cat.&lt;key&gt;</c> i18n key).</summary>
    public string Title => Localizer.T("cat." + Key);
    public CategoryFilterViewModel(string key) { Key = key; }
    protected override void OnCultureChanged() => OnPropertyChanged(nameof(Title));

    private bool _isChecked = true;
    public bool IsChecked { get => _isChecked; set { if (Set(ref _isChecked, value)) Changed?.Invoke(); } }

    /// <summary>Set without firing Changed (for bulk 全选 / 全不选).</summary>
    public void SetSilently(bool v) { if (_isChecked != v) { _isChecked = v; OnPropertyChanged(nameof(IsChecked)); } }

    public event Action? Changed;
}

/// <summary>One software card on the install center.</summary>
public sealed class AppItemViewModel : LocalizedObject
{
    private static readonly Dictionary<string, (string Bg, string Fg)> Palette = new()
    {
        ["dev"] = ("#FAECE7", "#712B13"),
        ["system"] = ("#F1EFE8", "#444441"),
        ["ide"] = ("#E6F1FB", "#0C447C"),
        ["ai"] = ("#EEEDFE", "#3C3489"),
        ["office"] = ("#EAF3DE", "#27500A"),
        ["media"] = ("#FBEAF0", "#72243E"),
        ["db-api"] = ("#E1F5EE", "#085041"),
        ["vm"] = ("#FAEEDA", "#633806"),
        ["games"] = ("#F1EFE8", "#444441"),
        ["server"] = ("#E1F5EE", "#085041"),
        ["browser"] = ("#E6F1FB", "#0C447C"),
        ["proxy"] = ("#E1F5EE", "#085041"),
        ["dict"] = ("#EEEDFE", "#3C3489"),
        ["hwmon"] = ("#FBEAF0", "#72243E"),
        ["tools"] = ("#F1EFE8", "#444441"),
    };

    public CatalogItem Model { get; }

    public AppItemViewModel(CatalogItem model)
    {
        Model = model;
        _isSelected = model.Default;
        var (bg, fg) = Palette.TryGetValue(model.Category, out var c) ? c : ("#F1EFE8", "#444441");
        ChipBackground = (Brush)new BrushConverter().ConvertFromString(bg)!;
        ChipForeground = (Brush)new BrushConverter().ConvertFromString(fg)!;
    }

    public string Id => Model.Id;
    public string Name => Model.NameFor(Localizer.Current);
    public string Summary => Model.SummaryFor(Localizer.Current) ?? "";
    public bool HasMethodBadge => Model.Install.Method == "manual";

    internal static string MethodText(string method, UsageLevel level)
        => level > UsageLevel.Basic ? method : Localizer.T(method == "manual" ? "install.method.manual" : "install.method.auto");
    public string Badge => Name.Length > 0 ? Name[..1].ToUpperInvariant() : "?";
    public Brush ChipBackground { get; }
    public Brush ChipForeground { get; }

    /// <summary>Brand icon thumbnail (assets/icons/&lt;id&gt;.png); null falls back to the letter badge.</summary>
    public ImageSource? IconImage { get; private set; }
    public bool HasIcon => IconImage != null;
    public bool ShowLetter => IconImage == null;

    public void LoadIcon(string repoRoot)
    {
        try
        {
            // Bundled icon first; else a previously downloaded icon-cache entry.
            var path = Path.Combine(repoRoot, "assets", "icons", Model.Id + ".png");
            if (!File.Exists(path))
            {
                var cache = IconCache.PathFor(Model.Id);
                if (!File.Exists(cache)) return;   // keep the letter fallback
                path = cache;
            }
            if (SmallImage.Load(path) is { } icon) SetIcon(icon);
        }
        catch { /* keep the letter fallback */ }
    }

    /// <summary>After a background icon-cache fetch, adopt the newly cached icon if we still have none.</summary>
    public void ReloadFromCache()
    {
        if (IconImage != null) return;
        if (IconCache.Load(Model.Id) is { } img) SetIcon(img);
    }

    private void SetIcon(ImageSource img)
    {
        IconImage = img;
        OnPropertyChanged(nameof(IconImage));
        OnPropertyChanged(nameof(HasIcon));
        OnPropertyChanged(nameof(ShowLetter));
    }

    /// <summary>Override the icon with the app's real icon extracted from its installed .exe.</summary>
    public void SetIconFromExe(string exePath)
    {
        var img = IconExtractor.FromExe(exePath);
        if (img == null) return;
        IconImage = img;
        OnPropertyChanged(nameof(IconImage));
        OnPropertyChanged(nameof(HasIcon));
        OnPropertyChanged(nameof(ShowLetter));
    }

    private bool _isSelected;
    /// <summary>Setting it is the user's choice and is remembered; the app's own defaults use <see cref="SetTick"/>.</summary>
    public bool IsSelected
    {
        get => _isSelected;
        set
        {
            if (!Set(ref _isSelected, value)) return;
            SelectionChanged?.Invoke();
            UserToggled?.Invoke();
        }
    }

    public void SetTick(bool on)
    {
        if (Set(ref _isSelected, on, nameof(IsSelected))) SelectionChanged?.Invoke();
    }

    /// <summary>Above the usage level: not listed, and ticked only when the user asked for it.</summary>
    public bool Hidden { get; set; }

    public event Action? UserToggled;
    public event Action? InstalledChanged;

    private bool _isVisible = true;
    public bool IsVisible { get => _isVisible; set => Set(ref _isVisible, value); }

    private bool? _installed;
    public bool? Installed
    {
        get => _installed;
        set
        {
            if (Set(ref _installed, value))
            {
                OnPropertyChanged(nameof(StatusText));
                OnPropertyChanged(nameof(IsInstalled));
                OnPropertyChanged(nameof(ShowLaunch));
                OnPropertyChanged(nameof(ShowStop));
                OnPropertyChanged(nameof(NotInstalled));
                OnPropertyChanged(nameof(CanUpdate));
                OnPropertyChanged(nameof(CanUninstall));
                InstalledChanged?.Invoke();
            }
        }
    }

    public bool IsInstalled => _installed == true;
    internal bool NeedsInstall => !IsInstalled;
    internal bool NeedsUpgrade => IsInstalled && HasUpdate;
    public string StatusText => _installed switch
    {
        null => Localizer.T("install.status.checking"),
        true => Localizer.T("install.status.installed"),
        _ => Localizer.T("install.status.notInstalled"),
    };

    protected override void OnCultureChanged()
    {
        OnPropertyChanged(nameof(StatusText));
        OnPropertyChanged(nameof(Name));
        OnPropertyChanged(nameof(Summary));
        OnPropertyChanged(nameof(UpdateHint));
    }

    // Right-click context-menu gating.
    public bool NotInstalled => _installed == false;
    public bool CanUpdate => IsInstalled && (OwOWinDeployer.Core.Engine.Updater.CanUpdate(Model) || _releaseTag != null);
    public bool CanUninstall => IsInstalled && Model.Install.Method is "winget" or "winget-bundle" or "portable" or "git" or "github-setup";
    public bool HasHomepage => !string.IsNullOrWhiteSpace(Model.Homepage);

    private bool _hasRunningProc;
    /// <summary>The software currently has running processes (live-updated while the list is visible).</summary>
    public bool HasRunningProc
    {
        get => _hasRunningProc;
        set
        {
            if (!Set(ref _hasRunningProc, value)) return;
            OnPropertyChanged(nameof(ShowLaunch));
            OnPropertyChanged(nameof(ShowStop));
        }
    }
    public bool CanLaunch => IsInstalled && !Model.NoLaunch;
    public bool ShowLaunch => CanLaunch && !_hasRunningProc;   // ▶ 启动
    public bool ShowStop => IsInstalled && _hasRunningProc;      // ■ 停止

    private bool _hasUpdate;
    /// <summary>An upgrade is available (set during the startup update check).</summary>
    public bool HasUpdate
    {
        get => _hasUpdate;
        set { if (Set(ref _hasUpdate, value)) OnPropertyChanged(nameof(ShowUpdateBadge)); }
    }

    private string? _releaseTag;
    /// <summary>A newer GitHub release of an item winget does not know; updating opens the release picker.</summary>
    public string? ReleaseTag { get => _releaseTag; private set => Set(ref _releaseTag, value); }

    /// <summary>Take over what the update check found.</summary>
    public void ShowUpdate(IReadOnlyList<OwOWinDeployer.Core.Engine.WingetUpgrade> upgrades, string? releaseTag)
    {
        Model.PendingUpgrades = upgrades;
        ReleaseTag = releaseTag;
        HasUpdate = IsInstalled && (upgrades.Count > 0 || releaseTag != null);
        OnPropertyChanged(nameof(CanUpdate));
        OnPropertyChanged(nameof(UpdateHint));
    }

    /// <summary>Which version is waiting, for the badge tooltip.</summary>
    public string UpdateHint => Model.PendingUpgrades.Count > 0
        ? string.Join(Environment.NewLine, Model.PendingUpgrades.Select(u => $"{u.Id}  {u.Version} → {u.Available}"))
        : _releaseTag != null ? Localizer.Format("install.releaseAvailTip", _releaseTag) : Localizer.T("install.updateAvailTip");

    private bool _badgeHidden;
    /// <summary>User toggled "忽略可更新" — hides the badge without clearing HasUpdate.</summary>
    public bool BadgeHidden
    {
        get => _badgeHidden;
        set { if (Set(ref _badgeHidden, value)) OnPropertyChanged(nameof(ShowUpdateBadge)); }
    }

    public bool ShowUpdateBadge => _hasUpdate && !_badgeHidden;

    public event Action? SelectionChanged;
}

public sealed class CategoryGroupViewModel : LocalizedObject
{
    public string Key { get; }
    /// <summary>Localized category name (resolved live from the <c>cat.&lt;key&gt;</c> i18n key).</summary>
    public string Title => Localizer.T("cat." + Key);
    public System.Collections.ObjectModel.ObservableCollection<AppItemViewModel> Items { get; } = new();

    public CategoryGroupViewModel(string key)
    {
        Key = key;
    }

    public int SelectedCount => Items.Count(i => i.IsSelected);
    public string CountText => Localizer.Format("install.countSelected", Items.Count(i => !i.Hidden || i.IsVisible || i.IsSelected), SelectedCount);
    public string HeaderText => Localizer.Format("install.categoryHeader", Title, CountText);

    private bool _isExpanded = true;
    public bool IsExpanded
    {
        get => _isExpanded;
        set { if (Set(ref _isExpanded, value)) ExpansionChanged?.Invoke(this); }
    }
    public event Action<CategoryGroupViewModel>? ExpansionChanged;
    internal void SetExpansion(bool expanded) => Set(ref _isExpanded, expanded, nameof(IsExpanded));

    private bool _isVisible = true;
    public bool IsVisible { get => _isVisible; set => Set(ref _isVisible, value); }

    public void RaiseCount()
    {
        OnPropertyChanged(nameof(SelectedCount));
        OnPropertyChanged(nameof(CountText));
        OnPropertyChanged(nameof(HeaderText));
    }

    protected override void OnCultureChanged()
    {
        OnPropertyChanged(nameof(Title));
        OnPropertyChanged(nameof(CountText));
        OnPropertyChanged(nameof(HeaderText));
    }
}

/// <summary>One row in the running-progress list: status pill + start/end/duration + expandable steps.</summary>
public sealed class ProgressItemViewModel : LocalizedObject
{
    public string Id { get; set; } = "";
    public string Name { get; }
    public string Method { get; }
    /// <summary>The operation code (<see cref="RunOps"/>), empty for rows of an earlier version's history.</summary>
    public string Op { get; }
    private readonly string _legacyVerb;
    /// <summary>The word for the operation, in the current language where the code is known.</summary>
    public string Verb => RunOps.IsKnown(Op) ? RunOps.Label(Op) : _legacyVerb;
    public string? Version { get; set; }
    public System.Collections.ObjectModel.ObservableCollection<string> Details { get; } = new();
    public RelayCommand ToggleDetailsCommand { get; }
    public RelayCommand RetryCommand { get; }
    public event Action<ProgressItemViewModel>? RetryRequested;

    public ProgressItemViewModel(string name, string method, string op = "", string legacyVerb = "")
    {
        Name = name;
        Method = method;
        Op = op;
        _legacyVerb = legacyVerb;
        ToggleDetailsCommand = new RelayCommand(_ => IsDetailsOpen = !IsDetailsOpen);
        RetryCommand = new RelayCommand(_ => RetryRequested?.Invoke(this), _ => CanRetry);
    }

    public string? ReasonKey { get; private set; }
    public string[]? ReasonArgs { get; private set; }
    public string? ReasonRaw { get; private set; }

    public void SetReason(string? key, string[]? args, string? raw)
    {
        (ReasonKey, ReasonArgs, ReasonRaw) = (key, args, raw);
        OnPropertyChanged(nameof(Reason));
        OnPropertyChanged(nameof(HasReason));
    }

    public string Reason => ReasonKey != null ? Localizer.Format(ReasonKey, ReasonArgs ?? Array.Empty<string>())
        : OwOWinDeployer.Core.Engine.WingetErrors.Explain(ReasonRaw);
    public bool HasReason => Reason.Length > 0 && _kind is "failed" or "interrupted";

    /// <summary>Only what is known can be repeated: an unknown operation must not turn into an install, and a
    /// downgrade needs its version.</summary>
    public bool CanRetry => _kind is "failed" or "interrupted" && !string.IsNullOrEmpty(Id) && RunOps.IsKnown(Op)
                            && (Op != RunOps.Downgrade || !string.IsNullOrEmpty(Version));
    public bool HasStatusGlyph => StatusGlyph.Length > 0;

    /// <summary>queued | running | ok | failed | skip | canceled | interrupted — drives the row pill colour
    /// via DataTrigger AND the localized <see cref="Status"/> pill text.</summary>
    private string _kind = "queued";
    public string Kind
    {
        get => _kind;
        set
        {
            if (Set(ref _kind, value))
            {
                OnPropertyChanged(nameof(Status));
                OnPropertyChanged(nameof(HasReason));
                OnPropertyChanged(nameof(CanRetry));
                OnPropertyChanged(nameof(StatusGlyph));
                OnPropertyChanged(nameof(HasStatusGlyph));
            }
        }
    }

    /// <summary>Localized status pill text, derived from <see cref="Kind"/>.</summary>
    public string Status => _kind switch
    {
        "queued" => Localizer.T("progress.kind.queued"),
        "running" => Localizer.T("progress.kind.running"),
        "ok" => Localizer.T("progress.kind.ok"),
        "failed" => Localizer.T("progress.kind.failed"),
        "skip" => Localizer.T("progress.kind.skip"),
        "canceled" => Localizer.T("progress.kind.canceled"),
        "interrupted" => Localizer.T("progress.kind.interrupted"),
        _ => _kind,
    };

    /// <summary>Small glyph shown inside warning/error pills so color-blind users can tell them apart.</summary>
    public string StatusGlyph => _kind switch
    {
        "failed" => "\uEA39",
        "interrupted" => "\uE7BA",
        _ => "",
    };

    public DateTime? StartTime { get; private set; }
    public DateTime? EndTime { get; private set; }

    public void MarkStarted() { StartTime = DateTime.Now; Raise(); }
    public void MarkEnded() { EndTime = DateTime.Now; Raise(); }

    private string? _timeOverride;
    private bool _historical;
    private TimeSpan? _historicalDuration;

    public string TimeText
    {
        get
        {
            if (_timeOverride != null) return _timeOverride;
            if (StartTime == null) return "";
            var s = StartTime.Value.ToString("HH:mm:ss");
            return EndTime == null ? Localizer.Format("progress.time.start", s) : $"{s} → {EndTime.Value:HH:mm:ss}";
        }
    }

    public string DurationText
    {
        get
        {
            if (_historical) return _historicalDuration is { } d ? FormatDuration(d) : "";
            if (StartTime == null || EndTime == null) return "";
            return FormatDuration(EndTime.Value - StartTime.Value);
        }
    }

    public static string FormatDuration(TimeSpan d)
        => d.TotalSeconds >= 60
            ? Localizer.Format("progress.dur.minSec", (int)d.TotalMinutes, d.Seconds)
            : Localizer.Format("progress.dur.sec", d.TotalSeconds);

    /// <summary>Populate a row from a persisted history record (no live timing).</summary>
    public void LoadHistorical(string timeText, TimeSpan? duration, IEnumerable<string> steps)
    {
        _timeOverride = timeText;
        _historical = true;
        _historicalDuration = duration;
        foreach (var s in steps) Details.Add(s);
        OnPropertyChanged(nameof(TimeText));
        OnPropertyChanged(nameof(DurationText));
        OnPropertyChanged(nameof(HasDetails));
        OnPropertyChanged(nameof(ExpandGlyph));
    }

    public void AddDetail(string line)
    {
        Details.Add(line);
        OnPropertyChanged(nameof(HasDetails));
        OnPropertyChanged(nameof(ExpandGlyph));
    }
    public bool HasDetails => Details.Count > 0;

    private bool _isDetailsOpen;
    public bool IsDetailsOpen
    {
        get => _isDetailsOpen;
        set { if (Set(ref _isDetailsOpen, value)) OnPropertyChanged(nameof(ExpandGlyph)); }
    }

    /// <summary>Left-side expand indicator: ▶ collapsed, ▼ open, blank when there are no details.</summary>
    public string ExpandGlyph => !HasDetails ? "" : _isDetailsOpen ? "▼" : "▶";

    private void Raise()
    {
        OnPropertyChanged(nameof(TimeText));
        OnPropertyChanged(nameof(DurationText));
    }

    protected override void OnCultureChanged()
    {
        OnPropertyChanged(nameof(Status));
        OnPropertyChanged(nameof(Verb));
        OnPropertyChanged(nameof(Reason));
        OnPropertyChanged(nameof(HasReason));
        OnPropertyChanged(nameof(TimeText));
        OnPropertyChanged(nameof(DurationText));
    }
}
