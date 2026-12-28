using System.Collections.ObjectModel;
using System.Diagnostics;
using System.Windows;
using System.Windows.Input;
using System.Windows.Media;
using System.Windows.Threading;
using OwOWinDeployer.App.Services;
using OwOWinDeployer.Core;
using OwOWinDeployer.Core.Engine;
using OwOWinDeployer.Core.I18n;
using OwOWinDeployer.Core.Models;

namespace OwOWinDeployer.App.ViewModels.Deploy;

/// <summary>Software detail page: catalog / ARP / winget metadata, a selectable install version &amp;
/// path, and the install location. Operations (install / update / uninstall / launch / stop / restart)
/// are raised as events so the host routes them through the 运行进度 page.</summary>
public sealed class DetailViewModel : LocalizedObject
{
    private readonly PathResolver _resolver;

    public AppItemViewModel Item { get; }
    public RelayCommand BackCommand { get; }
    public RelayCommand OpenHomepageCommand { get; }
    public RelayCommand CopyHomepageCommand { get; }
    public RelayCommand OpenLocationCommand { get; }
    public RelayCommand InstallCommand { get; }
    public RelayCommand UpdateCommand { get; }
    public RelayCommand DowngradeCommand { get; }
    public RelayCommand UninstallCommand { get; }
    public RelayCommand LaunchCommand { get; }
    public RelayCommand StopCommand { get; }
    public RelayCommand RestartCommand { get; }
    public RelayCommand EnvVarsCommand { get; }

    /// <summary>Raised when the user clicks 「设置环境变量」 — host navigates to the env-vars page.</summary>
    public event Action? EnvVarsRequested;

    public event Action<CatalogItem>? InstallRequested;
    public event Action<CatalogItem>? UpdateRequested;
    public event Action<CatalogItem>? DowngradeRequested;
    public event Action<CatalogItem, bool>? UninstallRequested;
    public event Action<CatalogItem>? LaunchRequested;
    public event Action<CatalogItem>? StopRequested;
    public event Action<CatalogItem>? RestartRequested;

    public DetailViewModel(AppItemViewModel item, PathResolver resolver, Action back)
    {
        Item = item;
        _resolver = resolver;
        // Weak: the item outlives this page. The update check can finish while the page is open.
        System.ComponentModel.PropertyChangedEventManager.AddHandler(item, OnUpdateFound, nameof(item.ShowUpdateBadge));
        BackCommand = new RelayCommand(_ => back());
        OpenHomepageCommand = new RelayCommand(_ => OpenHomepage());
        CopyHomepageCommand = new RelayCommand(_ => CopyHomepage(), _ => HasHomepage);
        OpenLocationCommand = new RelayCommand(_ => OpenLocation(), _ => HasInstallLocation);
        InstallCommand = new RelayCommand(_ => InstallRequested?.Invoke(Item.Model), _ => ShowInstall);
        UpdateCommand = new RelayCommand(_ => UpdateRequested?.Invoke(Item.Model), _ => ShowUpdate);
        DowngradeCommand = new RelayCommand(_ => DowngradeRequested?.Invoke(Item.Model), _ => ShowDowngrade);
        UninstallCommand = new RelayCommand(_ => RequestUninstall(), _ => CanUninstall);
        LaunchCommand = new RelayCommand(_ => LaunchRequested?.Invoke(Item.Model), _ => CanLaunch);
        StopCommand = new RelayCommand(_ => StopRequested?.Invoke(Item.Model), _ => CanStop);
        RestartCommand = new RelayCommand(_ => RestartRequested?.Invoke(Item.Model), _ => CanRestart);
        EnvVarsCommand = new RelayCommand(_ => EnvVarsRequested?.Invoke());

        var ins = item.Model.Install;
        Source = !ShowPackageId ? AppItemViewModel.MethodText(ins.Method, UsageLevel.Basic) : ins.Method switch
        {
            "winget" => "winget",
            "winget-bundle" => Localizer.T("detail.source.wingetBundle"),
            "portable" => Localizer.T("detail.source.portable"),
            "git" => Localizer.T("detail.source.git"),
            "exe" => Localizer.T("detail.source.exe"),
            "local" => Localizer.T("detail.source.local"),
            "github-release" => Localizer.T("detail.source.githubRelease"),
            "conda" => Localizer.T("detail.source.conda"),
            "vscode-ext" => Localizer.T("detail.source.vscodeExt"),
            "script" => Localizer.T("detail.source.script"),
            "github-setup" => Localizer.T("detail.source.githubSetup"),
            _ => ins.Method,
        };
        PackageId = ins.Id ?? (ins.Ids is { Count: > 0 } ? string.Join(", ", ins.Ids) : "—");

        CanChooseVersion = ins.Method == "winget" && !string.IsNullOrEmpty(ins.Id);
        _selectedVersion = string.IsNullOrEmpty(item.Model.Version) ? Latest : item.Model.Version!;
        Versions.Add(Latest);
        if (_selectedVersion != Latest) Versions.Add(_selectedVersion);

        CanSetPath = ins.Method is "winget" or "portable" or "git" or "github-release";
        _defaultPath = ins.Method switch
        {
            "portable" => ins.ExtractTo != null ? resolver.Resolve(ins.ExtractTo) : "",
            "git" => ins.Dest != null ? resolver.Resolve(ins.Dest) : "",
            "github-release" => resolver.Resolve($"${{ToolsDir}}/{item.Model.Id}"),
            _ => "",
        };
        _installPath = item.Model.InstallPathOverride ?? _defaultPath;

        // Default install location from the spec (works without ARP for portable / git).
        _installLocation = DefaultLocation(ins) ?? "—";

        var cached = DetailService.GetCached(item.Model.Id);
        if (cached != null) Apply(cached);
        _ = LoadAsync();
        if (CanChooseVersion) _ = LoadVersionsAsync();
        if (item.IsInstalled) _ = CheckRunningAsync();
    }

    private void OnUpdateFound(object? sender, System.ComponentModel.PropertyChangedEventArgs e)
    {
        OnPropertyChanged(nameof(ShowUpdateBadge));
        OnPropertyChanged(nameof(UpdateHint));
    }

    private static string Latest => Localizer.T("detail.version.latest");
    private readonly string _defaultPath;

    public ImageSource? IconImage => Item.IconImage;
    public bool HasIcon => Item.HasIcon;
    public bool ShowLetter => Item.ShowLetter;
    public string Badge => Item.Badge;
    public Brush ChipBackground => Item.ChipBackground;
    public Brush ChipForeground => Item.ChipForeground;
    public string Name => Item.Name;
    public string Summary => Item.Summary;
    public bool IsInstalled => Item.IsInstalled;
    public string Method => AppItemViewModel.MethodText(Item.Model.Install.Method, UsageLevels.Parse(SettingsStore.Load().UsageLevel) ?? UsageLevel.Basic);
    public bool ShowUpdateBadge => Item.ShowUpdateBadge;
    public string UpdateHint => Item.UpdateHint;
    public string StatusText => Item.IsInstalled
        ? Localizer.T("detail.status.installed")
        : Localizer.T("detail.status.notInstalled");

    /// <summary>Dev toolchains (go / node / jdk / mingw / ffmpeg…) often need PATH/JAVA_HOME etc.</summary>
    public bool ShowEnvButton => Item.Model.Category is "dev" or "ide";

    public bool IsManual => Item.Model.Install.Method == "manual";
    /// <summary>Manual-download software, not installed → show 「前往官网下载」 instead of 安装.</summary>
    public bool ShowManualDownload => IsManual && !Item.IsInstalled;

    // Version-selector ↔ button linkage:
    //   未安装 → 安装；已安装且选「最新」或 ≥ 当前版本 → 检查/更新；已安装且选低于当前版本 → 降级。
    public bool ShowInstall => !Item.IsInstalled && !IsManual;
    public bool ShowDowngrade => Item.IsInstalled && CanChooseVersion && _selectedVersion != Latest
                                 && _version != "—" && CompareVersions(_selectedVersion, _version) < 0;
    public bool ShowUpdate => Item.CanUpdate && !ShowDowngrade;
    public bool CanUninstall => Item.IsInstalled && Item.Model.Install.Method is "winget" or "winget-bundle" or "portable" or "git" or "github-setup";
    public bool HasMoreActions => ShowDowngrade || CanUninstall;
    public bool CanLaunch => Item.CanLaunch;
    public bool CanStop => Item.IsInstalled && _isRunningProc;   // hide 结束进程 when not running
    public bool CanRestart => Item.CanLaunch;

    private bool _isRunningProc;
    public bool IsRunningProc
    {
        get => _isRunningProc;
        private set { if (Set(ref _isRunningProc, value)) { OnPropertyChanged(nameof(CanStop)); CommandManager.InvalidateRequerySuggested(); } }
    }

    private async Task CheckRunningAsync()
    {
        try { var n = await Task.Run(() => ProcessControl.Find(Item.Model, _resolver).Count); IsRunningProc = n > 0; }
        catch { IsRunningProc = false; }
    }

    private DispatcherTimer? _runWatch;

    /// <summary>Begin polling running-state every 2 s so 「结束进程」 appears/disappears live.</summary>
    public void StartRunningWatch()
    {
        if (!Item.IsInstalled) return;
        _runWatch ??= new DispatcherTimer { Interval = TimeSpan.FromSeconds(2) };
        _runWatch.Tick -= OnRunWatch;
        _runWatch.Tick += OnRunWatch;
        _ = CheckRunningAsync();
        _runWatch.Start();
    }

    public void StopRunningWatch() => _runWatch?.Stop();

    private void OnRunWatch(object? sender, EventArgs e) => _ = CheckRunningAsync();

    public string Source { get; }
    /// <summary>The package id means nothing in everyday use.</summary>
    public bool ShowPackageId => UsageLevels.Parse(SettingsStore.Load().UsageLevel) is > UsageLevel.Basic;
    public string PackageId { get; }

    public bool CanChooseVersion { get; }
    public bool CannotChooseVersion => !CanChooseVersion;
    public ObservableCollection<string> Versions { get; } = new();

    private string _selectedVersion;
    public string SelectedVersion
    {
        get => _selectedVersion;
        set
        {
            if (!Set(ref _selectedVersion, value)) return;
            Item.Model.Version = value == Latest ? null : value;
            RaiseButtons();
        }
    }

    private void RaiseButtons()
    {
        OnPropertyChanged(nameof(ShowInstall));
        OnPropertyChanged(nameof(ShowUpdate));
        OnPropertyChanged(nameof(ShowDowngrade));
        OnPropertyChanged(nameof(HasMoreActions));
        CommandManager.InvalidateRequerySuggested();
    }

    private static int CompareVersions(string a, string b)
    {
        var pa = a.Split('.');
        var pb = b.Split('.');
        for (var i = 0; i < Math.Max(pa.Length, pb.Length); i++)
        {
            var va = i < pa.Length ? NumPart(pa[i]) : 0;
            var vb = i < pb.Length ? NumPart(pb[i]) : 0;
            if (va != vb) return va.CompareTo(vb);
        }
        return 0;

        static int NumPart(string s)
        {
            var digits = new string(s.TakeWhile(char.IsDigit).ToArray());
            return int.TryParse(digits, out var n) ? n : 0;
        }
    }

    public bool CanSetPath { get; }
    public string PathHint => Item.Model.Install.Method == "winget"
        ? Localizer.T("detail.pathHint.winget")
        : Localizer.T("detail.pathHint.portable");

    private string _installPath;
    public string InstallPath
    {
        get => _installPath;
        set
        {
            if (!Set(ref _installPath, value)) return;
            var path = PathCheck.Clean(value);
            Item.Model.InstallPathOverride = path.Length == 0 || path == _defaultPath ? null : path;
            _ = CheckInstallPathAsync();
        }
    }

    private string _installPathProblem = "";
    /// <summary>Why the chosen folder cannot be installed into; empty when nothing speaks against it.</summary>
    public string InstallPathProblem { get => _installPathProblem; private set => Set(ref _installPathProblem, value); }

    internal async Task CheckInstallPathAsync()
    {
        var chosen = Item.Model.InstallPathOverride;
        var problem = chosen == null ? PathProblem.None : await PathCheck.FolderAsync(_resolver.Resolve(chosen));
        if (chosen != Item.Model.InstallPathOverride) return;   // typed on in the meantime
        InstallPathProblem = problem == PathProblem.None ? "" : PathCheck.Describe(problem);
    }

    public RelayCommand BrowseInstallPathCommand => new(_ =>
    {
        var dialog = new Microsoft.Win32.OpenFolderDialog { Title = Localizer.T("detail.installPath") };
        if (dialog.ShowDialog() == true) InstallPath = dialog.FolderName;
    });

    private string _installLocation;
    public string InstallLocation
    {
        get => _installLocation;
        private set { if (Set(ref _installLocation, value)) { OnPropertyChanged(nameof(HasInstallLocation)); CommandManager.InvalidateRequerySuggested(); } }
    }
    public bool HasInstallLocation => !string.IsNullOrWhiteSpace(_installLocation) && _installLocation != "—";

    private string _version = "—";
    public string Version
    {
        get => _version;
        private set { if (Set(ref _version, value)) { OnPropertyChanged(nameof(InstalledNote)); RaiseButtons(); } }
    }
    public string InstalledNote => IsInstalled && _version != "—" ? Localizer.Format("detail.installedNote", _version) : "";

    private string _size = "—";
    public string Size { get => _size; private set => Set(ref _size, value); }

    private string _installDate = "—";
    public string InstallDate { get => _installDate; private set => Set(ref _installDate, value); }

    private string _publisher = "—";
    public string Publisher { get => _publisher; private set => Set(ref _publisher, value); }

    private string _homepage = "—";
    public string Homepage
    {
        get => _homepage;
        private set { if (Set(ref _homepage, value)) OnPropertyChanged(nameof(HasHomepage)); }
    }
    public bool HasHomepage => _homepage.StartsWith("http", StringComparison.OrdinalIgnoreCase);

    private async Task LoadAsync() => Apply(await DetailService.FetchAsync(Item.Model));

    private async Task LoadVersionsAsync()
    {
        var versions = await DetailService.GetVersionsAsync(Item.Model.Install.Id!);
        foreach (var v in versions)
            if (!Versions.Contains(v)) Versions.Add(v);
    }

    private void Apply(DetailInfo i)
    {
        Version = i.Version;
        Size = i.Size;
        InstallDate = i.InstallDate;
        Publisher = i.Publisher;
        Homepage = i.Homepage;
        if (!string.IsNullOrWhiteSpace(i.InstallLoc)) InstallLocation = i.InstallLoc!;
    }

    private string? DefaultLocation(InstallSpec ins) => ins.Method switch
    {
        "portable" => ins.ExtractTo != null ? _resolver.Resolve(Item.Model.InstallPathOverride ?? ins.ExtractTo) : null,
        "git" => ins.Dest != null ? _resolver.Resolve(Item.Model.InstallPathOverride ?? ins.Dest) : null,
        "github-setup" => Item.Model.Detect?.Path is { } exe ? System.IO.Path.GetDirectoryName(_resolver.Resolve(exe)) : null,
        _ => null,
    };

    private void RequestUninstall()
    {
        if (UninstallPrompt.Ask(Item.Model, _resolver) is { } purge) UninstallRequested?.Invoke(Item.Model, purge);
    }

    private void OpenLocation()
    {
        if (!HasInstallLocation) return;
        try { Process.Start(new ProcessStartInfo(_installLocation) { UseShellExecute = true }); }
        catch { /* ignore */ }
    }

    private void OpenHomepage()
    {
        if (!HasHomepage) return;
        try { Process.Start(new ProcessStartInfo(_homepage) { UseShellExecute = true }); }
        catch { /* ignore */ }
    }

    /// <summary>Copy the homepage URL to the clipboard (right-click 「复制链接」 on the 官网 link).</summary>
    private void CopyHomepage()
    {
        if (!HasHomepage) return;
        try { Clipboard.SetText(_homepage); }
        catch { /* clipboard may be locked by another process — ignore */ }
    }
}
