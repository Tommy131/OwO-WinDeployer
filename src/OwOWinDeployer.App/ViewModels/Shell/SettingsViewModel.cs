using System.Text.Json;
using System.Windows;
using System.Windows.Input;
using System.Windows.Media;
using OwOWinDeployer.App.Services;
using OwOWinDeployer.Core.I18n;
using OwOWinDeployer.Core.Net;

namespace OwOWinDeployer.App.ViewModels.Shell;

public sealed class SettingsViewModel : LocalizedObject
{
    private static readonly JsonSerializerOptions SettingsJson = new() { WriteIndented = true };
    private readonly AppSettings _s;
    private readonly Func<AppSettings, bool> _persist;
    private readonly Func<string, Task<(bool Ok, string Detail)>> _testProxy;
    private readonly Action<bool, string>? _applyProxy;
    private readonly Action<string>? _audit;

    public SettingsViewModel() : this(SettingsStore.Load(),
        settings => DataFile.Write(SettingsStore.FilePath, settings, SettingsJson),
        url => HttpProxy.TestAsync(url), HttpProxy.Apply, AuditLog.Action)
    {
        PetHabits.Applied += RefreshPetHabits;
        _runAtStartup = Services.Sys.AutoStart.IsEnabled();
    }

    internal SettingsViewModel(AppSettings settings, Func<AppSettings, bool> persist,
        Func<string, Task<(bool Ok, string Detail)>> testProxy, Action<bool, string>? applyProxy = null,
        Action<string>? audit = null)
    {
        _s = settings;
        _persist = persist;
        _testProxy = testProxy;
        _applyProxy = applyProxy;
        _audit = audit;
        _lang = _s.Language ?? Localizer.Current;
        _devRoot = _s.DevRoot ?? "%USERPROFILE%/dev";
        _toolsDir = _s.ToolsDir ?? "%LOCALAPPDATA%/tools";
        _downloadDir = _s.DownloadDir ?? "%USERPROFILE%/Downloads/OwOWinDeployer";
        _repoUrl = _s.RepoUrl ?? "https://github.com/Tommy131/owo-win-deployer.git";
        _mirror = _s.Mirror ?? "";
        _redactKeywords = _s.RedactKeywords ?? "";
        _theme = _s.Theme ?? "system";
        _look = Skin.Parse(_s.UiStyle);
        _closeAction = _s.CloseAction ?? "ask";
        _restorePointBeforeApply = _s.RestorePointBeforeApply;
        _alwaysShowTray = _s.AlwaysShowTray;
        _showLauncherOnStartup = _s.ShowLauncherOnStartup;
        _showDesktopWidget = _s.ShowDesktopWidget;
        _widgetOpacity = _s.WidgetOpacity;
        _widgetNativeGlass = _s.WidgetNativeGlass;
        _showAudioWidget = _s.ShowAudioWidget;
        _audioWidgetOpacity = _s.AudioWidgetOpacity;
        _audioWidgetNativeGlass = _s.AudioWidgetNativeGlass;
        _audioStyleIndex = (int)AudioWaveOptions.ParseStyle(_s.AudioWidgetStyle);
        _audioColorIndex = (int)AudioWaveOptions.ParseColor(_s.AudioWidgetColor);
        _audioSensitivity = _s.AudioWidgetSensitivity;
        _audioBeatReactive = _s.AudioWidgetBeatReactive;
        _audioSilenceFade = _s.AudioWidgetSilenceFade;
        _audioReadout = _s.AudioWidgetReadout;
        _audioGlow = _s.AudioWidgetGlow;
        _audioHueDrift = _s.AudioWidgetHueDrift;
        _audioClickThrough = _s.AudioWidgetClickThrough;
        _tempMonitorEnabled = _s.TempMonitorEnabled;
        _tempTts = _s.TempTtsEnabled;
        _tempCpu = _s.TempCpuEnabled; _tempGpu = _s.TempGpuEnabled; _tempDisk = _s.TempDiskEnabled;
        _cpuTempThreshold = _s.CpuTempThreshold; _gpuTempThreshold = _s.GpuTempThreshold; _diskTempThreshold = _s.DiskTempThreshold;
        _reminderSeconds = _s.TempReminderSeconds;
        _proxyEnabled = _s.ProxyEnabled;
        _proxyUrl = _s.ProxyUrl ?? "";
        ChangeLevelCommand = new RelayCommand(_ => ChangeLevelRequested?.Invoke());
        TourCommand = new RelayCommand(_ => TourRequested?.Invoke());
        OpenCommand = new RelayCommand(p => { if (p is string section) Open(section); });
        HomeCommand = new RelayCommand(_ => Open(""));
        RefreshIconsCommand = new RelayCommand(_ => RefreshIconsRequested?.Invoke());
        TestTtsCommand = new RelayCommand(_ => Tts.Speak(Localizer.T("tempmon.tts.test")));
        RetryProxyCommand = new RelayCommand(_ => TrackEdit(nameof(ProxyUrl), SaveProxyAsync()), _ => CanRetryProxy);
        ResetCommand = new RelayCommand(_ => ResetAll());
    }

    // ── the sections of the page ─────────────────────────────────────────────
    /// <summary>Every card of the page: its title and the section it is in. The search leads to them; a new card belongs here too.</summary>
    public static readonly (string TitleKey, string Section)[] Cards =
    {
        ("usage.settings.title", "general"), ("settings.lang.title", "general"), ("settings.autostart.title", "general"), ("settings.close.title", "general"),
        ("settings.look.title", "look"), ("settings.appearance.title", "look"), ("settings.icons.title", "look"), ("settings.termfx.title", "look"),
        ("settings.widget.title", "widgets"), ("settings.audiowave.title", "widgets"),
        ("settings.paths.title", "install"), ("settings.advanced", "install"), ("settings.repo.url", "install"),
        ("settings.repo.mirror", "install"), ("settings.deploy.title", "install"), ("settings.proxy.title", "install"),
        ("settings.tempmon.title", "monitor"),
        ("settings.redact.title", "privacy"), ("settings.reset.title", "privacy"),
    };

    private string _section = "";
    /// <summary>The open section; empty is the overview.</summary>
    public string Section => _section;
    public bool IsHome => _section.Length == 0;
    public bool IsGeneral => _section == "general";
    public bool IsLook => _section == "look";
    public bool IsWidgets => _section == "widgets";
    public bool IsInstall => _section == "install";
    public bool IsMonitor => _section == "monitor";
    public bool IsPrivacy => _section == "privacy";
    public string SectionTitle => IsHome ? "" : Localizer.T("settings.section." + _section);
    public RelayCommand OpenCommand { get; }
    public RelayCommand HomeCommand { get; }
    internal event Action? FlushEditors;
    internal event Action? CardRequested;
    internal string? RequestedCard { get; private set; }

    public void OpenCard(string titleKey, string section)
    {
        Open(section);
        RequestedCard = titleKey;
        CardRequested?.Invoke();
    }

    public void Open(string section)
    {
        if (section == _section) return;
        FlushInput();
        RequestedCard = null;
        _section = section;
        foreach (var name in new[] { nameof(Section), nameof(IsHome), nameof(IsGeneral), nameof(IsLook), nameof(IsWidgets), nameof(IsInstall), nameof(IsMonitor), nameof(IsPrivacy), nameof(SectionTitle) }) OnPropertyChanged(name);
        CommandManager.InvalidateRequerySuggested();
    }

    public RelayCommand RefreshIconsCommand { get; }

    /// <summary>Raised when the user clicks 联网刷新软件图标; handled by MainViewModel (has the catalog).</summary>
    public event Action? RefreshIconsRequested;

    private string _iconNote = "";
    public string IconNote { get => _iconNote; set => Set(ref _iconNote, value); }

    private string _devRoot;
    public string DevRoot { get => _devRoot; set => EditText(ref _devRoot, value); }

    private string _toolsDir;
    public string ToolsDir { get => _toolsDir; set => EditText(ref _toolsDir, value); }

    private string _downloadDir;
    public string DownloadDir { get => _downloadDir; set => EditText(ref _downloadDir, value); }

    private string _repoUrl;
    public string RepoUrl { get => _repoUrl; set => EditText(ref _repoUrl, value); }

    private string _mirror;
    public string Mirror { get => _mirror; set => EditText(ref _mirror, value); }

    private string _redactKeywords;
    public string RedactKeywords { get => _redactKeywords; set => EditText(ref _redactKeywords, value); }

    public RelayCommand RetryProxyCommand { get; }

    private bool _proxyEnabled;
    public bool ProxyEnabled
    {
        get => _proxyEnabled;
        set
        {
            if (Set(ref _proxyEnabled, value)) TrackEdit(nameof(ProxyUrl), SaveProxyAsync());
        }
    }

    private string _proxyUrl;
    public string ProxyUrl { get => _proxyUrl; set => EditText(ref _proxyUrl, value); }

    private bool _proxyFailed;
    public bool CanRetryProxy => _proxyFailed && _proxyEnabled;

    /// <summary>Persist + apply the download proxy. Disabling saves immediately; enabling first validates the
    /// format (strict regex) and verifies live connectivity through the proxy — saving only if reachable.</summary>
    private async Task SaveProxyAsync()
    {
        var version = NextEdit(nameof(ProxyUrl));
        SetProxyFailed(false);
        if (!_proxyEnabled)
        {
            var previous = _s.ProxyEnabled;
            _s.ProxyEnabled = false;
            if (!_persist(_s))
            {
                _s.ProxyEnabled = previous;
                _proxyEnabled = previous;
                OnPropertyChanged(nameof(ProxyEnabled));
                SetEditNote(nameof(ProxyUrl), "settings.writeFailed");
                return;
            }
            _applyProxy?.Invoke(false, _s.ProxyUrl ?? "");
            SetEditNote(nameof(ProxyUrl), "settings.proxy.disabled");
            _audit?.Invoke("下载代理：关闭");
            return;
        }

        var url = _proxyUrl.Trim();
        if (url.Length == 0) { SetEditNote(nameof(ProxyUrl), "settings.proxy.empty"); return; }
        if (!HttpProxy.IsValid(url)) { SetEditNote(nameof(ProxyUrl), "settings.proxy.badFormat"); return; }

        SetEditNote(nameof(ProxyUrl), "settings.proxy.testing");
        var (ok, detail) = await _testProxy(url);
        if (version != _editVersions[nameof(ProxyUrl)]) return;
        if (!ok)
        {
            SetEditNote(nameof(ProxyUrl), "settings.proxy.unreachable", detail);
            SetProxyFailed(true);
            _audit?.Invoke("下载代理：连通性测试失败，未保存");
            return;
        }

        var oldEnabled = _s.ProxyEnabled;
        var oldUrl = _s.ProxyUrl;
        _s.ProxyEnabled = true;
        _s.ProxyUrl = url;
        if (!_persist(_s))
        {
            (_s.ProxyEnabled, _s.ProxyUrl) = (oldEnabled, oldUrl);
            SetEditNote(nameof(ProxyUrl), "settings.writeFailed");
            SetProxyFailed(true);
            return;
        }
        _applyProxy?.Invoke(true, url);
        SetEditNote(nameof(ProxyUrl), "settings.proxy.ok");
        _audit?.Invoke("下载代理：已启用");
    }

    private void SetProxyFailed(bool failed)
    {
        _proxyFailed = failed;
        OnPropertyChanged(nameof(CanRetryProxy));
        CommandManager.InvalidateRequerySuggested();
    }

    // ── 使用场景（由 MainViewModel 处理）────────────────────────────────
    public RelayCommand ChangeLevelCommand { get; }
    public RelayCommand TourCommand { get; }
    public event Action? ChangeLevelRequested;
    public event Action? TourRequested;

    public string LevelName => Localizer.T("usage." + (_s.UsageLevel ?? UsageLevels.Key(UsageLevel.Basic)) + ".name");
    public void RaiseLevel() => OnPropertyChanged(nameof(LevelName));
    // Little here is computed text; a blanket refresh would also reach the desktop widgets bound to this object.
    protected override void OnCultureChanged()
    {
        RaiseLevel();
        OnPropertyChanged(nameof(SectionTitle));
        foreach (var name in _editNotes.Keys) OnPropertyChanged(name + "Note");
    }

    private bool _restorePointBeforeApply;
    /// <summary>批量安装前创建系统还原点（持久化；安装流程读取此设置）。</summary>
    public bool RestorePointBeforeApply
    {
        get => _restorePointBeforeApply;
        set { if (Set(ref _restorePointBeforeApply, value)) { _s.RestorePointBeforeApply = value; SettingsStore.Save(_s); } }
    }

    // ── 开机自启动 / 托盘常驻（即时生效并持久化）──────────────────────────
    private bool _runAtStartup;
    /// <summary>开机时自动启动：写入/删除当前用户的 Run 启动项（注册表为权威来源，无需管理员）。</summary>
    public bool RunAtStartup
    {
        get => _runAtStartup;
        set
        {
            if (!Set(ref _runAtStartup, value)) return;
            var (ok, msg) = Services.Sys.AutoStart.Set(value);
            if (!ok)
            {
                _runAtStartup = !value;   // revert UI on failure
                OnPropertyChanged(nameof(RunAtStartup));
                Dialogs.Show(Localizer.Format("settings.autostart.fail", msg), Localizer.T("settings.title"),
                    MessageBoxButton.OK, MessageBoxImage.Warning);
                return;
            }
            AuditLog.Action($"开机自启动：{(value ? "开启" : "关闭")}");
        }
    }

    private bool _alwaysShowTray;
    /// <summary>始终在系统托盘显示常驻图标：无论窗口是否最小化都常驻一个托盘图标。即时生效。</summary>
    public bool AlwaysShowTray
    {
        get => _alwaysShowTray;
        set
        {
            if (!Set(ref _alwaysShowTray, value)) return;
            _s.AlwaysShowTray = value;
            SettingsStore.Save(_s);
            AuditLog.Action($"托盘常驻图标：{(value ? "开启" : "关闭")}");
            AlwaysShowTrayChanged?.Invoke(value);
        }
    }

    /// <summary>切换「托盘常驻图标」时触发，让主窗口立即显示 / 隐藏常驻托盘图标。</summary>
    public event Action<bool>? AlwaysShowTrayChanged;

    private bool _showLauncherOnStartup;
    /// <summary>启动应用时自动打开「快速启动」页。仅影响下次启动的落地页；即时持久化。</summary>
    public bool ShowLauncherOnStartup
    {
        get => _showLauncherOnStartup;
        set
        {
            if (!Set(ref _showLauncherOnStartup, value)) return;
            _s.ShowLauncherOnStartup = value;
            SettingsStore.Save(_s);
            AuditLog.Action($"启动时打开快速启动页：{(value ? "开启" : "关闭")}");
        }
    }

    private bool _showDesktopWidget;
    /// <summary>在桌面显示「快速启动」毛玻璃小组件。即时生效（显示/隐藏窗口）并持久化。</summary>
    public bool ShowDesktopWidget
    {
        get => _showDesktopWidget;
        set
        {
            if (!Set(ref _showDesktopWidget, value)) return;
            _s.ShowDesktopWidget = value;
            SettingsStore.Save(_s);
            AuditLog.Action($"桌面快速启动小组件：{(value ? "开启" : "关闭")}");
            ShowDesktopWidgetChanged?.Invoke(value);
        }
    }

    /// <summary>切换「桌面小组件」时触发，让主窗口立即显示 / 隐藏桌面小组件。</summary>
    public event Action<bool>? ShowDesktopWidgetChanged;

    private double _widgetOpacity;
    /// <summary>小组件背景不透明度（0.1–0.85）。内部量：ApplyTint 用它算填充色 alpha。</summary>
    public double WidgetOpacity
    {
        get => _widgetOpacity;
        set
        {
            var v = Math.Clamp(Math.Round(value, 2), 0.1, 0.85);
            if (!Set(ref _widgetOpacity, v)) return;
            _s.WidgetOpacity = v;
            SettingsStore.Save(_s);
            OnPropertyChanged(nameof(WidgetSeeThrough));
            OnPropertyChanged(nameof(WidgetSeeThroughText));
            WidgetOpacityChanged?.Invoke(v);
        }
    }

    /// <summary>「透视程度」滑块绑定的值（0.15–0.9）：越大越透明。它就是 1 − 不透明度。</summary>
    public double WidgetSeeThrough
    {
        get => Math.Round(1 - _widgetOpacity, 2);
        set => WidgetOpacity = 1 - value;
    }
    public string WidgetSeeThroughText => $"{(1 - _widgetOpacity) * 100:0}%";

    /// <summary>调整小组件透视程度时触发，让桌面小组件实时更新背景。</summary>
    public event Action<double>? WidgetOpacityChanged;

    private bool _widgetNativeGlass;
    /// <summary>小组件毛玻璃：原生 DWM（即时、无圆角）vs WPF 截图模糊（平滑圆角）。即时生效（重建小组件）并持久化。</summary>
    public bool WidgetNativeGlass
    {
        get => _widgetNativeGlass;
        set
        {
            if (!Set(ref _widgetNativeGlass, value)) return;
            _s.WidgetNativeGlass = value;
            SettingsStore.Save(_s);
            AuditLog.Action($"小组件毛玻璃模式：{(value ? "原生 DWM（无圆角）" : "WPF 截图模糊（圆角）")}");
            WidgetGlassModeChanged?.Invoke();
        }
    }

    /// <summary>切换小组件毛玻璃模式时触发，让主窗口按新模式重建桌面小组件。</summary>
    public event Action? WidgetGlassModeChanged;

    // ── 音频波形桌面组件（即时生效并持久化）────────────────────────────────
    private bool _showAudioWidget;
    /// <summary>在桌面显示「音频波形」毛玻璃小组件。即时生效（显示/隐藏窗口）并持久化。</summary>
    public bool ShowAudioWidget
    {
        get => _showAudioWidget;
        set
        {
            if (!Set(ref _showAudioWidget, value)) return;
            _s.ShowAudioWidget = value;
            SettingsStore.Save(_s);
            AuditLog.Action($"桌面音频波形小组件：{(value ? "开启" : "关闭")}");
            ShowAudioWidgetChanged?.Invoke(value);
        }
    }

    /// <summary>切换「音频波形组件」时触发，让主窗口立即显示 / 隐藏。</summary>
    public event Action<bool>? ShowAudioWidgetChanged;

    private double _audioWidgetOpacity;
    /// <summary>音频组件背景不透明度（0.1–0.85）。内部量：ApplyTint 用它算填充色 alpha。</summary>
    public double AudioWidgetOpacity
    {
        get => _audioWidgetOpacity;
        set
        {
            var v = Math.Clamp(Math.Round(value, 2), 0.1, 0.85);
            if (!Set(ref _audioWidgetOpacity, v)) return;
            _s.AudioWidgetOpacity = v;
            SettingsStore.Save(_s);
            OnPropertyChanged(nameof(AudioWidgetSeeThrough));
            OnPropertyChanged(nameof(AudioWidgetSeeThroughText));
            AudioWidgetOpacityChanged?.Invoke(v);
        }
    }

    /// <summary>「透视程度」滑块绑定的值（0.15–0.9）：越大越透明。它就是 1 − 不透明度。</summary>
    public double AudioWidgetSeeThrough
    {
        get => Math.Round(1 - _audioWidgetOpacity, 2);
        set => AudioWidgetOpacity = 1 - value;
    }
    public string AudioWidgetSeeThroughText => $"{(1 - _audioWidgetOpacity) * 100:0}%";

    /// <summary>调整音频组件透视程度时触发，让桌面组件实时更新背景。</summary>
    public event Action<double>? AudioWidgetOpacityChanged;

    private bool _audioWidgetNativeGlass;
    /// <summary>音频组件毛玻璃：原生 DWM（即时、无圆角）vs WPF 截图模糊（平滑圆角）。即时生效（重建组件）并持久化。</summary>
    public bool AudioWidgetNativeGlass
    {
        get => _audioWidgetNativeGlass;
        set
        {
            if (!Set(ref _audioWidgetNativeGlass, value)) return;
            _s.AudioWidgetNativeGlass = value;
            SettingsStore.Save(_s);
            AudioWidgetGlassModeChanged?.Invoke();
        }
    }

    /// <summary>切换音频组件毛玻璃模式时触发，让主窗口按新模式重建。</summary>
    public event Action? AudioWidgetGlassModeChanged;

    private int _audioStyleIndex;
    /// <summary>波形风格下拉框（0=镜像频谱 1=频谱柱 2=示波器 3=环形 4=填充丝带 5=声谱瀑布）。即时生效并持久化。</summary>
    public int AudioStyleIndex
    {
        get => _audioStyleIndex;
        set
        {
            var v = Math.Clamp(value, 0, AudioWaveOptions.StyleCount - 1);
            if (!Set(ref _audioStyleIndex, v)) return;
            _s.AudioWidgetStyle = AudioWaveOptions.ToToken((WaveStyle)v);
            SettingsStore.Save(_s);
            AudioWidgetVisualChanged?.Invoke();
        }
    }

    private bool _audioBeatReactive;
    /// <summary>波形随节拍脉冲。即时生效并持久化。</summary>
    public bool AudioWidgetBeatReactive
    {
        get => _audioBeatReactive;
        set
        {
            if (!Set(ref _audioBeatReactive, value)) return;
            _s.AudioWidgetBeatReactive = value;
            SettingsStore.Save(_s);
            AudioWidgetVisualChanged?.Invoke();
        }
    }

    private bool _audioSilenceFade;
    /// <summary>静音时波形淡出呼吸。即时生效并持久化。</summary>
    public bool AudioWidgetSilenceFade
    {
        get => _audioSilenceFade;
        set
        {
            if (!Set(ref _audioSilenceFade, value)) return;
            _s.AudioWidgetSilenceFade = value;
            SettingsStore.Save(_s);
            AudioWidgetVisualChanged?.Invoke();
        }
    }

    private bool _audioReadout;
    /// <summary>组件角落显示实时读数（音名 · BPM · 电平）。即时生效并持久化。</summary>
    public bool AudioWidgetReadout
    {
        get => _audioReadout;
        set
        {
            if (!Set(ref _audioReadout, value)) return;
            _s.AudioWidgetReadout = value;
            SettingsStore.Save(_s);
            AudioWidgetVisualChanged?.Invoke();
        }
    }

    private double _audioGlow;
    /// <summary>辉光强度（0.2–2.5）。即时生效并持久化。</summary>
    public double AudioWidgetGlow
    {
        get => _audioGlow;
        set
        {
            var v = Math.Clamp(Math.Round(value, 2), 0.2, 2.5);
            if (!Set(ref _audioGlow, v)) return;
            _s.AudioWidgetGlow = v;
            SettingsStore.Save(_s);
            OnPropertyChanged(nameof(AudioWidgetGlowText));
            AudioWidgetVisualChanged?.Invoke();
        }
    }
    public string AudioWidgetGlowText => $"{_audioGlow:0.0}×";

    private bool _audioHueDrift;
    /// <summary>色相随时间流动。即时生效并持久化。</summary>
    public bool AudioWidgetHueDrift
    {
        get => _audioHueDrift;
        set
        {
            if (!Set(ref _audioHueDrift, value)) return;
            _s.AudioWidgetHueDrift = value;
            SettingsStore.Save(_s);
            AudioWidgetVisualChanged?.Invoke();
        }
    }

    private bool _audioClickThrough;
    /// <summary>鼠标穿透。即时生效并持久化。</summary>
    public bool AudioWidgetClickThrough
    {
        get => _audioClickThrough;
        set
        {
            if (!Set(ref _audioClickThrough, value)) return;
            _s.AudioWidgetClickThrough = value;
            SettingsStore.Save(_s);
            AudioWidgetVisualChanged?.Invoke();
        }
    }

    private int _audioColorIndex;
    /// <summary>配色方案下拉框（顺序同 <see cref="WaveColor"/>：强调色 / 彩虹 / 火焰 / 海洋 / 极光 / 日落 / 霓虹 /
    /// 糖果 / 鎏金 / 专辑封面色）。即时生效并持久化（存 token，与索引解耦）。</summary>
    public int AudioColorIndex
    {
        get => _audioColorIndex;
        set
        {
            var v = Math.Clamp(value, 0, AudioWaveOptions.ColorCount - 1);
            if (!Set(ref _audioColorIndex, v)) return;
            _s.AudioWidgetColor = AudioWaveOptions.ToToken((WaveColor)v);
            SettingsStore.Save(_s);
            AudioWidgetVisualChanged?.Invoke();
        }
    }

    private double _audioSensitivity;
    /// <summary>波形灵敏度（0.3–3.0）。即时生效并持久化。</summary>
    public double AudioWidgetSensitivity
    {
        get => _audioSensitivity;
        set
        {
            var v = Math.Clamp(Math.Round(value, 2), 0.3, 3.0);
            if (!Set(ref _audioSensitivity, v)) return;
            _s.AudioWidgetSensitivity = v;
            SettingsStore.Save(_s);
            OnPropertyChanged(nameof(AudioWidgetSensitivityText));
            AudioWidgetVisualChanged?.Invoke();
        }
    }
    public string AudioWidgetSensitivityText => $"{_audioSensitivity:0.0}×";

    /// <summary>调整风格/配色/灵敏度时触发，让桌面组件实时应用新的可视化设置。</summary>
    public event Action? AudioWidgetVisualChanged;

    // ── 键盘状态组件（即时生效并持久化）────────────────────────────────
    public event Action<bool>? ShowKeyWidgetChanged;
    public event Action? KeyWidgetChanged;

    public bool ShowKeyWidget
    {
        get => _s.ShowKeyWidget;
        set
        {
            if (_s.ShowKeyWidget == value) return;
            if (value && !_s.KeyWidgetNoticeAccepted)
            {
                var picked = Dialogs.Choose(Localizer.T("pet.notice"), Localizer.T("pets.title"), MessageBoxImage.Information,
                    new DialogChoice(Localizer.T("pet.notice.allow"), IsDefault: true),
                    new DialogChoice(Localizer.T("pet.notice.petOnly")),
                    new DialogChoice(Localizer.T("common.cancel"), IsCancel: true));
                if (picked is not (0 or 1)) { OnPropertyChanged(); return; }
                _s.KeyWidgetListenKeys = picked == 0;
                _s.KeyWidgetNoticeAccepted = true;
            }
            _s.ShowKeyWidget = value;
            SettingsStore.Save(_s);
            OnPropertyChanged();
            OnPropertyChanged(nameof(KeyWidgetListenKeys));
            AuditLog.Action($"桌宠：{(value ? "开启" : "关闭")}");
            ShowKeyWidgetChanged?.Invoke(value);
            OnPropertyChanged(nameof(IsPetHidden));
        }
    }

    public bool KeyWidgetListenKeys { get => _s.KeyWidgetListenKeys; set => SetKeyWidget(() => _s.KeyWidgetListenKeys = value); }

    public bool KeyWidgetShowPet { get => _s.KeyWidgetShowPet; set { SetKeyWidget(() => _s.KeyWidgetShowPet = value); OnPropertyChanged(nameof(IsPetHidden)); } }
    public string KeyWidgetPet { get => _s.KeyWidgetPet; set => SetKeyWidget(() => _s.KeyWidgetPet = value); }
    public bool KeyWidgetMusic { get => _s.KeyWidgetMusic; set => SetKeyWidget(() => _s.KeyWidgetMusic = value); }
    public bool KeyWidgetFarewell { get => _s.KeyWidgetFarewell; set => SetKeyWidget(() => _s.KeyWidgetFarewell = value); }
    public bool KeyWidgetReminders { get => _s.KeyWidgetReminders; set => SetKeyWidget(() => _s.KeyWidgetReminders = value); }
    /// <summary>In the order of the list on the page.</summary>
    public static readonly int[] ReminderMinutes = PetHabits.Intervals;
    public int ReminderEveryIndex { get => Array.IndexOf(ReminderMinutes, _s.KeyWidgetReminderMinutes) is >= 0 and var i ? i : 2; set { if (value >= 0 && value < ReminderMinutes.Length) SetKeyWidget(() => _s.KeyWidgetReminderMinutes = ReminderMinutes[value]); } }
    // ── AI quotas ──
    public bool QuotaWatch { get => _s.QuotaWatch; set { SetKeyWidget(() => _s.QuotaWatch = value); AuditLog.Action($"AI 额度提醒：{(value ? "开启" : "关闭")}"); } }
    public bool QuotaWatchNotify { get => _s.QuotaWatchNotify; set => SetKeyWidget(() => _s.QuotaWatchNotify = value); }
    public IReadOnlyList<string> QuotaLines { get; } = Tools.QuotaWatch.Lines.Select(l => l + "%").ToList();
    public int QuotaLineIndex { get => Array.IndexOf(Tools.QuotaWatch.Lines, _s.QuotaWatchLine) is >= 0 and var i ? i : Array.IndexOf(Tools.QuotaWatch.Lines, 20); set { if (value >= 0) SetKeyWidget(() => _s.QuotaWatchLine = Tools.QuotaWatch.Lines[value]); } }
    /// <summary>Whether there is a pet on the desktop that could tell something.</summary>
    public bool IsPetHidden => !(_s.ShowKeyWidget && _s.KeyWidgetShowPet);
    /// <summary>Opens the page with the quotas; set by the shell.</summary>
    public RelayCommand? QuotasCommand { get; set; }
    public bool KeyWidgetBedtime { get => _s.KeyWidgetBedtime; set => SetKeyWidget(() => _s.KeyWidgetBedtime = value); }
    public bool KeyWidgetBedtimeWake { get => _s.KeyWidgetBedtimeWake; set => SetKeyWidget(() => _s.KeyWidgetBedtimeWake = value); }
    /// <summary>Every half hour of the day.</summary>
    public IReadOnlyList<string> HalfHours { get; } = Enumerable.Range(0, 48).Select(i => $"{i / 2:00}:{i % 2 * 30:00}").ToList();
    public int BedtimeFromIndex { get => Math.Clamp(_s.KeyWidgetBedtimeFrom / 30, 0, 47); set { if (value is >= 0 and < 48) SetKeyWidget(() => _s.KeyWidgetBedtimeFrom = value * 30); } }
    public int BedtimeToIndex { get => Math.Clamp(_s.KeyWidgetBedtimeTo / 30, 0, 47); set { if (value is >= 0 and < 48) SetKeyWidget(() => _s.KeyWidgetBedtimeTo = value * 30); } }
    /// <summary>Opens the page where the pet is chosen; set by the shell.</summary>
    public RelayCommand? ChoosePetCommand { get; set; }
    public bool KeyWidgetShowSpeed { get => _s.KeyWidgetShowSpeed; set => SetKeyWidget(() => _s.KeyWidgetShowSpeed = value); }
    public bool KeyWidgetTrips { get => _s.KeyWidgetTrips; set => SetKeyWidget(() => _s.KeyWidgetTrips = value); }
    public bool KeyWidgetTripNarration { get => _s.KeyWidgetTripNarration; set => SetKeyWidget(() => _s.KeyWidgetTripNarration = value); }
    public bool KeyWidgetClickThrough { get => _s.KeyWidgetClickThrough; set => SetKeyWidget(() => _s.KeyWidgetClickThrough = value); }

    public bool KeyWidgetShowKeys
    {
        get => _s.KeyWidgetShowKeys;
        set
        {
            if (value && !_s.KeyWidgetShowKeys && !Confirm("pet.keysNotice", MessageBoxImage.Warning)) { OnPropertyChanged(); return; }
            SetKeyWidget(() => _s.KeyWidgetShowKeys = value);
        }
    }

    public double KeyWidgetScale
    {
        get => _s.KeyWidgetScale;
        set { SetKeyWidget(() => _s.KeyWidgetScale = Math.Round(Math.Clamp(value, 0.5, 2), 2)); OnPropertyChanged(nameof(KeyWidgetScaleText)); }
    }
    public string KeyWidgetScaleText => $"{_s.KeyWidgetScale * 100:0}%";

    private void SetKeyWidget(Action change, [System.Runtime.CompilerServices.CallerMemberName] string? name = null)
    {
        var before = PetHabits.Read(_s);
        change();
        var habitChanged = before != PetHabits.Read(_s);
        if (habitChanged && _s.PetHabitRevision is { } stamp) _s.PetHabitRevision = stamp.Edit();
        SettingsStore.Save(_s);
        OnPropertyChanged(name);
        KeyWidgetChanged?.Invoke();
        if (habitChanged) PetCare.Shared.Following?.HabitsChanged();
    }

    private void RefreshPetHabits()
    {
        foreach (var name in new[] { nameof(KeyWidgetBedtime), nameof(BedtimeFromIndex), nameof(BedtimeToIndex),
            nameof(KeyWidgetBedtimeWake), nameof(KeyWidgetFarewell), nameof(KeyWidgetReminders), nameof(ReminderEveryIndex),
            nameof(KeyWidgetTrips), nameof(KeyWidgetTripNarration) }) OnPropertyChanged(name);
        KeyWidgetChanged?.Invoke();
    }

    private static bool Confirm(string key, MessageBoxImage icon)
        => Dialogs.Show(Localizer.T(key), Localizer.T("pet.title"), MessageBoxButton.YesNo, icon) == MessageBoxResult.Yes;

    // ── 硬件温度监控（即时生效并持久化）────────────────────────────────────
    public RelayCommand TestTtsCommand { get; }

    private bool _tempMonitorEnabled;
    public bool TempMonitorEnabled
    {
        get => _tempMonitorEnabled;
        set { if (Set(ref _tempMonitorEnabled, value)) { ApplyTempMonitor(); AuditLog.Action($"硬件温度监控：{(value ? "开启" : "关闭")}"); } }
    }

    private bool _tempTts;
    public bool TempTts { get => _tempTts; set { if (Set(ref _tempTts, value)) ApplyTempMonitor(); } }

    private bool _tempCpu;
    public bool TempCpu { get => _tempCpu; set { if (Set(ref _tempCpu, value)) ApplyTempMonitor(); } }
    private bool _tempGpu;
    public bool TempGpu { get => _tempGpu; set { if (Set(ref _tempGpu, value)) ApplyTempMonitor(); } }
    private bool _tempDisk;
    public bool TempDisk { get => _tempDisk; set { if (Set(ref _tempDisk, value)) ApplyTempMonitor(); } }

    private int _cpuTempThreshold;
    public int CpuTempThreshold { get => _cpuTempThreshold; set { if (Set(ref _cpuTempThreshold, ClampTemp(value))) ApplyTempMonitor(); } }
    private int _gpuTempThreshold;
    public int GpuTempThreshold { get => _gpuTempThreshold; set { if (Set(ref _gpuTempThreshold, ClampTemp(value))) ApplyTempMonitor(); } }
    private int _diskTempThreshold;
    public int DiskTempThreshold { get => _diskTempThreshold; set { if (Set(ref _diskTempThreshold, ClampTemp(value))) ApplyTempMonitor(); } }

    /// <summary>Reasonable warn-threshold bounds; keeps a typo from disabling (0) or never firing (999) alerts.</summary>
    private static int ClampTemp(int v) => Math.Clamp(v, 40, 110);

    /// <summary>Central reminder-frequency choices (seconds) — repeat-alert interval while a device stays hot.
    /// The order here matches the ComboBox items in SettingsView.</summary>
    private static readonly int[] ReminderSecondsOptions = { 30, 60, 120, 300, 600 };

    private int _reminderSeconds;
    /// <summary>Selected reminder-frequency index, bound to the settings ComboBox (centralized, not per-device).</summary>
    public int ReminderIndex
    {
        get { var i = Array.IndexOf(ReminderSecondsOptions, _reminderSeconds); return i >= 0 ? i : 1; }
        set
        {
            var sec = ReminderSecondsOptions[Math.Clamp(value, 0, ReminderSecondsOptions.Length - 1)];
            if (_reminderSeconds == sec) return;
            _reminderSeconds = sec;
            OnPropertyChanged();
            ApplyTempMonitor();
        }
    }

    /// <summary>Persist all temperature-monitor settings and reconfigure the background watchdog live.</summary>
    private void ApplyTempMonitor()
    {
        _s.TempMonitorEnabled = _tempMonitorEnabled;
        _s.TempTtsEnabled = _tempTts;
        _s.TempCpuEnabled = _tempCpu;
        _s.TempGpuEnabled = _tempGpu;
        _s.TempDiskEnabled = _tempDisk;
        _s.CpuTempThreshold = _cpuTempThreshold;
        _s.GpuTempThreshold = _gpuTempThreshold;
        _s.DiskTempThreshold = _diskTempThreshold;
        _s.TempReminderSeconds = _reminderSeconds;
        SettingsStore.Save(_s);
        TempMonitor.Configure(TempMonitorConfig.From(_s));
    }

    // ── 关闭主窗口行为（即时持久化）────────────────────────────────────
    private string _closeAction;
    public bool IsCloseAsk { get => _closeAction == "ask"; set { if (value) SetCloseAction("ask"); } }
    public bool IsCloseTray { get => _closeAction == "tray"; set { if (value) SetCloseAction("tray"); } }
    public bool IsCloseExit { get => _closeAction == "exit"; set { if (value) SetCloseAction("exit"); } }

    private void SetCloseAction(string a)
    {
        _closeAction = a;
        OnPropertyChanged(nameof(IsCloseAsk));
        OnPropertyChanged(nameof(IsCloseTray));
        OnPropertyChanged(nameof(IsCloseExit));
        _s.CloseAction = a;
        SettingsStore.Save(_s);
        AuditLog.Action($"关闭行为：{(a switch { "tray" => "最小化到后台常驻", "exit" => "直接退出", _ => "每次询问" })}");
    }

    // ── 终端特效（即时持久化并广播给终端页）──────────────────────────────
    public bool TermHacker
    {
        get => TerminalFx.Hacker;
        set { if (value != TerminalFx.Hacker) { TerminalFx.SetHacker(value); OnPropertyChanged(); } }
    }
    public bool TermCrt
    {
        get => TerminalFx.Crt;
        set { if (value != TerminalFx.Crt) { TerminalFx.SetCrt(value); OnPropertyChanged(); } }
    }
    public bool TermCodeRain
    {
        get => TerminalFx.CodeRain;
        set { if (value != TerminalFx.CodeRain) { TerminalFx.SetCodeRain(value); OnPropertyChanged(); OnPropertyChanged(nameof(CodeRainEnabled)); } }
    }
    public bool CodeRainEnabled => TerminalFx.CodeRain;

    public double TermCodeOpacity
    {
        get => TerminalFx.CodeOpacity;
        set { if (Math.Abs(value - TerminalFx.CodeOpacity) > 0.001) { TerminalFx.SetCodeOpacity(value); OnPropertyChanged(); OnPropertyChanged(nameof(TermCodeOpacityText)); } }
    }
    public string TermCodeOpacityText => $"{TerminalFx.CodeOpacity * 100:0}%";

    public double TermCodeSpeed
    {
        get => TerminalFx.Speed;
        set { if (Math.Abs(value - TerminalFx.Speed) > 0.001) { TerminalFx.SetSpeed(value); OnPropertyChanged(); OnPropertyChanged(nameof(TermCodeSpeedText)); } }
    }
    public string TermCodeSpeedText => $"{TerminalFx.Speed:0.0}×";

    // ── 界面语言（即时切换并持久化）────────────────────────────────────
    private string _lang;
    public bool IsLangZh { get => _lang == Lang.Zh; set { if (value) SetLang(Lang.Zh); } }
    public bool IsLangEn { get => _lang == Lang.En; set { if (value) SetLang(Lang.En); } }
    public bool IsLangDe { get => _lang == Lang.De; set { if (value) SetLang(Lang.De); } }

    private void SetLang(string code)
    {
        if (_lang == code) return;
        _lang = code;
        OnPropertyChanged(nameof(IsLangZh));
        OnPropertyChanged(nameof(IsLangEn));
        OnPropertyChanged(nameof(IsLangDe));
        LocalizationManager.SetLanguage(code);   // live: swaps S.* resources + raises CultureChanged
        SettingsStore.SetLanguage(code);
        AuditLog.Action($"切换语言：{code}");
    }

    private string _theme;
    public bool IsThemeSystem { get => _theme == "system"; set { if (value) SetTheme("system"); } }
    public bool IsThemeLight { get => _theme == "light"; set { if (value) SetTheme("light"); } }
    public bool IsThemeDark { get => _theme == "dark"; set { if (value) SetTheme("dark"); } }

    private void SetTheme(string t)
    {
        _theme = t;
        OnPropertyChanged(nameof(IsThemeSystem));
        OnPropertyChanged(nameof(IsThemeLight));
        OnPropertyChanged(nameof(IsThemeDark));
        ThemeManager.Apply(ThemeManager.Parse(t), ThemeManager.Style);
        _s.Theme = t;
        SettingsStore.Save(_s);
        AuditLog.Action($"切换主题：{t}");
    }

    // ── look (经典 / 清透) ──
    private UiStyle _look;
    public bool IsLookClassic { get => _look == UiStyle.Classic; set { if (value) SetLook(UiStyle.Classic); } }
    public bool IsLookClear { get => _look == UiStyle.Clear; set { if (value) SetLook(UiStyle.Clear); } }

    private void SetLook(UiStyle look)
    {
        if (_look == look) return;
        _look = look;
        OnPropertyChanged(nameof(IsLookClassic));
        OnPropertyChanged(nameof(IsLookClear));
        ThemeManager.Apply(ThemeManager.Parse(_theme), look);
        _s.UiStyle = Skin.Key(look);
        SettingsStore.Save(_s);
        AuditLog.Action($"切换界面风格：{Skin.Key(look)}");
    }

    private readonly Dictionary<string, Func<string>> _editNotes = new();
    private readonly Dictionary<string, int> _editVersions = new();
    private readonly Dictionary<string, string> _drafts = new();
    private readonly Dictionary<string, Task> _pendingEdits = new();

    public string DevRootNote => EditNote(nameof(DevRoot));
    public string ToolsDirNote => EditNote(nameof(ToolsDir));
    public string DownloadDirNote => EditNote(nameof(DownloadDir));
    public string RepoUrlNote => EditNote(nameof(RepoUrl));
    public string MirrorNote => EditNote(nameof(Mirror));
    public string RedactKeywordsNote => EditNote(nameof(RedactKeywords));
    public string ProxyUrlNote => EditNote(nameof(ProxyUrl));

    private string EditNote(string field) => _editNotes.TryGetValue(field, out var note) ? note() : "";

    private void SetEditNote(string field, string? key, string? detail = null)
    {
        if (key == null) _editNotes.Remove(field);
        else _editNotes[field] = () => detail == null ? Localizer.T(key) : Localizer.Format(key, detail);
        OnPropertyChanged(field + "Note");
    }

    private int NextEdit(string field) => _editVersions[field] = _editVersions.GetValueOrDefault(field) + 1;
    private void TrackEdit(string field, Task task) => _pendingEdits[field] = task;

    internal void MarkEditorChanged(string field, string value)
    {
        if (!_drafts.ContainsKey(field) && Equals(typeof(SettingsViewModel).GetProperty(field)?.GetValue(this), value)) return;
        // A result for the previous value must not land while the next value is being typed.
        _drafts[field] = value;
        NextEdit(field);
        SetEditNote(field, null);
        if (field == nameof(ProxyUrl)) SetProxyFailed(false);
    }

    private void EditText(ref string current, string value,
        [System.Runtime.CompilerServices.CallerMemberName] string field = "")
    {
        var wasEditing = _drafts.Remove(field);
        if (!Set(ref current, value, field) && !wasEditing) return;
        if (field != nameof(ProxyUrl)) TrackEdit(field, SaveTextAsync(field, value));
        else if (ProxyEnabled) TrackEdit(field, SaveProxyAsync());
    }

    internal void FlushInput()
    {
        FlushEditors?.Invoke();
        // The binding can already be detached if the shell just replaced the view.
        foreach (var (field, value) in _drafts.ToArray())
            switch (field)
            {
                case nameof(DevRoot): DevRoot = value; break;
                case nameof(ToolsDir): ToolsDir = value; break;
                case nameof(DownloadDir): DownloadDir = value; break;
                case nameof(RepoUrl): RepoUrl = value; break;
                case nameof(Mirror): Mirror = value; break;
                case nameof(RedactKeywords): RedactKeywords = value; break;
                case nameof(ProxyUrl): ProxyUrl = value; break;
            }
    }

    public async Task FlushPendingEditsAsync()
    {
        FlushInput();
        while (_pendingEdits.Values.Where(task => !task.IsCompleted).ToArray() is { Length: > 0 } pending)
            await Task.WhenAny(pending);
        await Task.WhenAll(_pendingEdits.Values);
    }

    /// <summary>Folder dialog for one of the path boxes; the parameter is the name of its property.</summary>
    public RelayCommand BrowseFolderCommand => new(p =>
    {
        var dialog = new Microsoft.Win32.OpenFolderDialog { Title = Localizer.T("path.browse.title") };
        if (dialog.ShowDialog() != true) return;
        switch (p as string)
        {
            case nameof(DevRoot): DevRoot = dialog.FolderName; break;
            case nameof(ToolsDir): ToolsDir = dialog.FolderName; break;
            case nameof(DownloadDir): DownloadDir = dialog.FolderName; break;
        }
    });

    /// <summary>A line per folder that cannot be used. Empty boxes mean "the default".</summary>
    internal static async Task<Dictionary<string, string>> CheckFoldersAsync(params (string Name, string Label, string Path)[] folders)
    {
        var problems = new Dictionary<string, string>();
        foreach (var (name, label, path) in folders)
        {
            var problem = await CheckFolderAsync(PathCheck.Clean(path));
            if (problem != PathProblem.None)
                problems[name] = Localizer.Format("path.notSaved", Localizer.T(label), PathCheck.Describe(problem));
        }
        return problems;
    }

    private static Task<PathProblem> CheckFolderAsync(string path) => path.Length == 0
        ? Task.FromResult(PathProblem.None)
        : PathCheck.FolderAsync(Environment.ExpandEnvironmentVariables(path));

    public RelayCommand ResetCommand { get; }
    public ViewModels.Link.MyDevicesViewModel? Devices { get; internal set; }

    public event Action? Saved;

    private async Task SaveTextAsync(string field, string value)
    {
        var version = NextEdit(field);
        SetEditNote(field, null);
        var folderLabel = field switch
        {
            nameof(DevRoot) => "settings.paths.devRoot",
            nameof(ToolsDir) => "settings.paths.toolsDir",
            nameof(DownloadDir) => "settings.paths.downloadDir",
            _ => null,
        };
        var savedValue = folderLabel != null ? PathCheck.Clean(value) : value.Trim();
        if (folderLabel != null)
        {
            var problem = await CheckFolderAsync(savedValue);
            if (version != _editVersions[field]) return;
            if (problem != PathProblem.None)
            {
                _editNotes[field] = () => Localizer.Format("path.notSaved", Localizer.T(folderLabel), PathCheck.Describe(problem));
                OnPropertyChanged(field + "Note");
                return;
            }
        }

        var property = typeof(AppSettings).GetProperty(field)!;
        var previous = property.GetValue(_s);
        property.SetValue(_s, savedValue);
        if (!_persist(_s))
        {
            property.SetValue(_s, previous);
            SetEditNote(field, "settings.writeFailed");
            return;
        }
        SetEditNote(field, folderLabel == null ? "settings.saved" : "settings.savedRestart");
        _audit?.Invoke(field == nameof(RedactKeywords)
            ? $"更新设置 · 脱敏关键词 {ParseKeywords(_s.RedactKeywords).Length} 项"
            : $"更新设置 · {field}");
        if (field == nameof(RedactKeywords)) Saved?.Invoke();
    }

    public static string[] ParseKeywords(string? raw)
        => string.IsNullOrWhiteSpace(raw)
            ? Array.Empty<string>()
            : raw.Split(new[] { ',', ' ', '\n', '\r', '\t', ';', '，', '；' },
                StringSplitOptions.RemoveEmptyEntries | StringSplitOptions.TrimEntries);

    // ── 重置所有设置与应用数据（三重确认）──────────────────────────────────
    /// <summary>Wipe every setting and all app data back to a clean first-run state — behind three confirmations:
    /// two warning prompts, then a type-the-phrase gate. On success the data folder is deleted and the app restarts.</summary>
    private void ResetAll()
    {
        switch (Dialogs.Choose(Localizer.Format("settings.reset.warn1.body", SettingsStore.Folder), Localizer.T("settings.reset.warn1.title"), MessageBoxImage.Warning,
            new DialogChoice(Localizer.T("common.continue"), IsDanger: true), new DialogChoice(Localizer.T("settings.reset.openData")), new DialogChoice(Localizer.T("common.cancel"), IsDefault: true, IsCancel: true)))
        {
            case 0: break;
            case 1: System.Diagnostics.Process.Start(new System.Diagnostics.ProcessStartInfo(SettingsStore.Folder) { UseShellExecute = true }); return;
            default: return;
        }

        if (!Dialogs.ConfirmDanger(Localizer.T("settings.reset.warn2.body"), Localizer.T("settings.reset.warn2.title"), Localizer.T("common.continue"))) return;

        var dlg = new ConfirmPhraseDialog(
            Localizer.T("settings.reset.confirm.title"),
            Localizer.T("settings.reset.confirm.body"),
            Localizer.T("settings.reset.confirm.phrase"));
        if (ModalWindow.Show(dlg) != true) return;

        PerformResetAndRestart();
    }

    /// <summary>Clear app-controlled state (autostart), then delete the entire data folder and relaunch via a
    /// detached shell that waits for this process to exit first (so even locked files like the log are removed).</summary>
    private static void PerformResetAndRestart()
    {
        AuditLog.Action("重置：清除全部设置与应用数据并重启");
        try { Services.Sys.AutoStart.Set(false); } catch { /* best effort */ }
        try
        {
            var exe = Environment.ProcessPath;
            var folder = SettingsStore.Folder;
            // ping = ~2s grace for our process to fully exit; then remove the data folder and relaunch.
            var args = $"/c ping 127.0.0.1 -n 3 >nul & rmdir /s /q \"{folder}\""
                       + (string.IsNullOrEmpty(exe) ? "" : $" & start \"\" \"{exe}\"");
            System.Diagnostics.Process.Start(new System.Diagnostics.ProcessStartInfo("cmd.exe", args)
            { CreateNoWindow = true, UseShellExecute = false });
        }
        catch { /* if the shell can't be spawned, still shut down so a manual cleanup is possible */ }
        Application.Current.Shutdown();
    }
}
