using System.IO;
using System.Text.Json;

namespace OwOWinDeployer.App.Services.Infra;

/// <summary>The top left corner of a widget in screen pixels. Unlike WPF units these mean the same place whatever the
/// scaling of the monitors.</summary>
public sealed record ScreenSpot(int X, int Y);

public sealed class AppSettings
{
    public string? DevRoot { get; set; }
    public string? ToolsDir { get; set; }
    public string? DownloadDir { get; set; }
    public string? RepoUrl { get; set; }
    public string? Mirror { get; set; }
    public string? RedactKeywords { get; set; }

    /// <summary>下载应用 / 安装包时通过代理网络。仅在连通性测试通过后才会保存。默认关闭。</summary>
    public bool ProxyEnabled { get; set; }
    /// <summary>代理地址：http(s):// 或 socks5/socks4://[user:pass@]host:port。</summary>
    public string? ProxyUrl { get; set; }
    public string? Theme { get; set; }   // system | light | dark

    /// <summary>界面风格：classic（经典，默认）| clear（清透）。null 视为 classic。</summary>
    public string? UiStyle { get; set; }
    public bool MyDevicesEnabled { get; set; }
    public bool MyDevicesConnectionNotices { get; set; } = true;
    /// <summary>The computer the user agreed to let control this one; another computer is asked about again.</summary>
    public string? InputSharingConsentPeer { get; set; }
    public bool ClipboardDeviceMigrationSeen { get; set; }

    /// <summary>已经邀请过试用“清透”界面（或是新安装，不需要邀请）。只邀请一次。</summary>
    public bool LookInviteSeen { get; set; }
    /// <summary>已经看过「新图标」的介绍。只给从旧版更新的用户看一次。</summary>
    public bool LogoChangeSeen { get; set; }

    /// <summary>请用户给项目点 star：下次询问的时间，见 <see cref="StarReminder"/>。</summary>
    public DateTime? StarAskAt { get; set; }
    /// <summary>已经查到点过 star：不再询问。</summary>
    public bool StarSettled { get; set; }
    /// <summary>用户为检查 star 填写的 GitHub 用户名。</summary>
    public string? StarUser { get; set; }

    /// <summary>软件安装中心以列表详情显示（默认平铺卡片）。</summary>
    public bool InstallListView { get; set; }
    public HashSet<string> InstallCollapsedCategories { get; set; } = new();
    public HashSet<string> QuotaCollapsedGroups { get; set; } = new();

    /// <summary>接收预览版（pre-release）更新提示。默认关闭；若当前运行的就是预览版，则无论此项如何都会检测预览版。</summary>
    public bool PreReleaseUpdates { get; set; }
    /// <summary>用户选择「忽略此版本」的发布 tag（如 v1.3.1）。启动检查遇到同一 tag 时不再打扰；出现更新的版本会重新提示。手动「检查更新」不受影响。</summary>
    public string? IgnoredUpdateVersion { get; set; }

    /// <summary>上次已展示「欢迎/使用须知」弹窗时的应用版本。与当前版本不同（含首次运行为 null）时启动后弹一次，
    /// 再次强调免费社区版使用须知与联系渠道。</summary>
    public string? LastWelcomedVersion { get; set; }

    /// <summary>界面语言：zh | en | de。null 表示首次运行未设定（按系统语言自动选择）。</summary>
    public string? Language { get; set; }

    /// <summary>关闭主窗口时的行为：ask（每次询问，默认）| tray（最小化到后台常驻）| exit（直接退出）。</summary>
    public string? CloseAction { get; set; }

    /// <summary>始终在系统托盘显示常驻图标：开启后无论窗口是否最小化都常驻一个托盘图标。默认关闭。</summary>
    public bool AlwaysShowTray { get; set; }

    /// <summary>侧栏收起为图标栏。只记录窗口足够宽时用户的选择，窄窗口自动收起不改变它。</summary>
    public bool NavCollapsed { get; set; }

    /// <summary>侧栏里用户自己展开的组。null 表示还没动过，只展开“软件”。</summary>
    public List<string>? NavOpenGroups { get; set; }

    /// <summary>启动应用时自动打开「快速启动」页（否则回到上次停留的页面）。默认关闭。</summary>
    public bool ShowLauncherOnStartup { get; set; }

    /// <summary>上次停留的导航页，存的是页面的稳定键（见 <c>MainViewModel</c>）。下次启动、且未要求打开
    /// 「快速启动」页时回到这一页。null 表示还没记过，落在默认首页。</summary>
    public string? LastPage { get; set; }

    /// <summary>FTP 页上次使用的标签：0 服务端 / 1 服务端配置 / 2 客户端。</summary>
    public int FtpTab { get; set; }

    /// <summary>在桌面显示「快速启动」毛玻璃小组件（类 Win7 桌面 gadget）。默认关闭（opt-in）。</summary>
    /// <summary>The main window as it was last closed; the corner is in screen pixels, the size in WPF units.</summary>
    public double? WindowWidth { get; set; }
    public double? WindowHeight { get; set; }
    public ScreenSpot? WindowSpot { get; set; }
    public bool WindowMaximized { get; set; }
    public bool ShowDesktopWidget { get; set; }
    /// <summary>小组件在屏幕上的位置（物理像素）。null 表示用默认位置（工作区右上角）。</summary>
    public ScreenSpot? WidgetSpot { get; set; }
    /// <summary>1.6.2 及更早版本保存的位置（按主屏缩放的 WPF 单位）。只在 <see cref="WidgetSpot"/> 为 null 时读取；另外两个组件同理。</summary>
    public double? WidgetLeft { get; set; }
    public double? WidgetTop { get; set; }
    /// <summary>小组件是否「永远置顶」（图钉）。默认关闭。</summary>
    public bool WidgetPinned { get; set; }
    /// <summary>小组件背景填充不透明度 0.1–0.85（越低越通透）。默认 0.4（透视程度 60%）。</summary>
    public double WidgetOpacity { get; set; } = 0.4;
    /// <summary>小组件使用原生 DWM 毛玻璃（即时、无圆角）而非 WPF 截图模糊（平滑圆角、拖动略延迟）。默认 false。</summary>
    public bool WidgetNativeGlass { get; set; }

    // ── 音频波形桌面组件（实时可视化当前设备的音频输出，WASAPI loopback）───────────────
    /// <summary>在桌面显示「音频波形」毛玻璃小组件。默认关闭（opt-in）。仅在显示时采集音频。</summary>
    public bool ShowAudioWidget { get; set; }
    /// <summary>是否已展示过「音频波形组件会占用一定 CPU/GPU」的一次性提示（首次启用时弹一次）。</summary>
    public bool AudioWidgetNoticeShown { get; set; }
    /// <summary>音频组件在屏幕上的位置（物理像素）。null 表示用默认位置。</summary>
    public ScreenSpot? AudioWidgetSpot { get; set; }
    public double? AudioWidgetLeft { get; set; }
    public double? AudioWidgetTop { get; set; }
    /// <summary>音频组件尺寸（宽/高，DIP）。null 表示用默认尺寸。可拖动边缘缩放。</summary>
    public double? AudioWidgetWidth { get; set; }
    public double? AudioWidgetHeight { get; set; }
    /// <summary>音频组件是否「永远置顶」（图钉）。默认关闭。</summary>
    public bool AudioWidgetPinned { get; set; }
    /// <summary>音频组件背景填充不透明度 0.1–0.85（越低越通透）。默认 0.35。</summary>
    public double AudioWidgetOpacity { get; set; } = 0.35;
    /// <summary>音频组件使用原生 DWM 毛玻璃（即时、无圆角）而非 WPF 截图模糊。默认 false。</summary>
    public bool AudioWidgetNativeGlass { get; set; }
    /// <summary>波形风格：mirror（镜像频谱，默认）| bars（频谱柱）| scope（示波器）| radial（环形频谱）。</summary>
    public string? AudioWidgetStyle { get; set; }
    /// <summary>配色方案：accent（默认）| rainbow | fire | ocean | aurora（极光）| sunset（日落）| neon（霓虹）|
    /// candy（糖果）| gold（鎏金）| album（专辑封面色）。</summary>
    public string? AudioWidgetColor { get; set; }
    /// <summary>灵敏度倍率 0.3–3.0（越大波形越高）。默认 1.0。</summary>
    public double AudioWidgetSensitivity { get; set; } = 1.0;
    /// <summary>波形随节拍脉冲（检测到鼓点时辉光炸开 + 微缩放）。默认开启。</summary>
    public bool AudioWidgetBeatReactive { get; set; } = true;
    /// <summary>静音时波形平滑淡出「呼吸」，来声音再唤醒。默认开启。</summary>
    public bool AudioWidgetSilenceFade { get; set; } = true;
    /// <summary>在组件角落显示实时读数（音名 · BPM · 电平）。默认开启。</summary>
    public bool AudioWidgetReadout { get; set; } = true;
    /// <summary>辉光强度倍率 0.2–2.5。默认 1.0。</summary>
    public double AudioWidgetGlow { get; set; } = 1.0;
    /// <summary>色相随时间缓慢流动（强调色 / 专辑 / 彩虹）。默认关闭。</summary>
    public bool AudioWidgetHueDrift { get; set; }
    /// <summary>鼠标穿透：开启后点击穿过组件落到桌面（组件变为纯装饰、不可交互，需在设置页关闭）。默认关闭。</summary>
    public bool ShowReceivedTyping { get; set; } = true;
    public int ReceivedTypingSize { get; set; } = 1;
    public bool AudioWidgetClickThrough { get; set; }

    // ── 键盘状态桌面组件（锁定键指示 + 打字宠物）───────────────
    /// <summary>在桌面显示「桌宠」及其状态。默认关闭；仅在启用按键监听且组件可见、未暂停时读取键盘，按键不保存、不记日志、不联网。</summary>
    public bool ShowKeyWidget { get; set; }
    /// <summary>用户已确认过「会监听键盘」的说明。</summary>
    public bool KeyWidgetNoticeAccepted { get; set; }
    /// <summary>是否开启全局按键感应（让桌宠跟着打字并显示锁定键）；关闭时桌宠仍可正常使用。</summary>
    public bool KeyWidgetListenKeys { get; set; } = true;
    public bool KeyWidgetShowPet { get; set; } = true;
    /// <summary>桌宠的 id：内置的 owl / budgie / budgie-blue / hamster / cat，或宠物文件夹里的。找不到时用猫头鹰。</summary>
    public string KeyWidgetPet { get; set; } = "owl";
    /// <summary>就寝时间：到点后桌宠睡觉、不回应，只提醒用户休息。按电脑本地时间，从零点起的分钟数，可跨零点。</summary>
    public PetHabitRevision? PetHabitRevision { get; set; }
    public bool KeyWidgetBedtime { get; set; } = true;
    public int KeyWidgetBedtimeFrom { get; set; } = 23 * 60 + 30;
    public int KeyWidgetBedtimeTo { get; set; } = 6 * 60;
    /// <summary>After half an hour at the computer within bedtime, the pet wakes up and sends the user to bed.</summary>
    public bool KeyWidgetBedtimeWake { get; set; }
    /// <summary>桌宠面板中间的快捷方式（页面 nav.*，软件 app:&lt;id&gt;），最多 6 个；null 为默认。</summary>
    public List<string>? PanelShortcuts { get; set; }
    /// <summary>桌宠跟着电脑正在播放的音乐动。默认关闭：需要读取系统的声音输出（只在本机计算节拍，不保存）。</summary>
    public bool KeyWidgetMusic { get; set; }
    /// <summary>退出程序时桌宠播放告别动画。</summary>
    public bool KeyWidgetFarewell { get; set; } = true;
    /// <summary>桌宠饿了、渴了或心情不好时发系统通知。默认关闭。</summary>
    public bool KeyWidgetReminders { get; set; }
    /// <summary>两次提醒至少间隔的分钟数。</summary>
    public int KeyWidgetReminderMinutes { get; set; } = 120;
    /// <summary>桌宠盯着 AI 额度：在后台定时查询，低于 <see cref="QuotaWatchLine"/> 时提醒。默认关闭。</summary>
    public bool QuotaWatch { get; set; }
    /// <summary>剩余百分比降到这里时提醒。</summary>
    public int QuotaWatchLine { get; set; } = 20;
    /// <summary>桌宠说的同时也发系统通知；桌宠不在时总是发。</summary>
    public bool QuotaWatchNotify { get; set; } = true;
    /// <summary>在组件上显示实时打字速度。</summary>
    public bool KeyWidgetShowSpeed { get; set; } = true;
    /// <summary>打字测速的最好成绩（"语言:时长秒" 或旧版 "语言" → 字/分 或 WPM）。</summary>
    public Dictionary<string, double> TypingBest { get; set; } = new();
    /// <summary>上次选择的打字测速语言（zh | en | de）。</summary>
    public string? TypingLanguage { get; set; }
    /// <summary>上次选择的打字测速时长索引（0=30s, 1=60s, 2=120s）。</summary>
    public int? TypingDuration { get; set; }
    /// <summary>空闲时桌宠会离开键盘出去玩（飞走、在任务栏上散步、探头）。全屏时不会。</summary>
    public bool KeyWidgetTrips { get; set; } = true;
    /// <summary>在组件上显示按下的键。默认关闭：密码也会显示出来。</summary>
    public bool KeyWidgetShowKeys { get; set; }
    /// <summary>鼠标穿透：组件不可点击，需在设置页关闭。</summary>
    public bool KeyWidgetClickThrough { get; set; }
    public bool KeyWidgetPinned { get; set; } = true;
    /// <summary>大小倍率 0.5–2。</summary>
    public double KeyWidgetScale { get; set; } = 0.8;
    public ScreenSpot? KeyWidgetSpot { get; set; }
    public ScreenSpot? KeyWidgetPendingDrop { get; set; }
    public bool KeyWidgetTripNarration { get; set; }
    /// <summary>The decorations of the pets that somebody has looked at on this computer, as "pet/decoration".</summary>
    public HashSet<string> PetHomeSeen { get; set; } = new();
    public double? KeyWidgetLeft { get; set; }
    public double? KeyWidgetTop { get; set; }

    // ── 硬件温度监控（后台定时检测 CPU / GPU / NVMe 硬盘，超阈值时通知 + 可选 TTS 语音）──────────
    /// <summary>启用硬件温度监控。默认关闭（opt-in）。</summary>
    public bool TempMonitorEnabled { get; set; }
    /// <summary>超温时用系统 TTS 语音播报（按界面语言）。默认开启。</summary>
    public bool TempTtsEnabled { get; set; } = true;
    public bool TempCpuEnabled { get; set; } = true;
    public bool TempGpuEnabled { get; set; } = true;
    public bool TempDiskEnabled { get; set; } = true;
    /// <summary>各硬件告警阈值（摄氏度）。</summary>
    public int CpuTempThreshold { get; set; } = 90;
    public int GpuTempThreshold { get; set; } = 85;
    public int DiskTempThreshold { get; set; } = 65;
    /// <summary>温度持续过高时的重复提醒间隔（秒）。默认 60s。用户可在超温弹窗中调整。</summary>
    public int TempReminderSeconds { get; set; } = 60;

    /// <summary>使用场景：basic | standard | full（见 <see cref="UsageLevels"/>）。null 表示还没选过。</summary>
    public string? UsageLevel { get; set; }
    /// <summary>旧版的开发人员模式。只在升级时读一次，用来确定使用场景。</summary>
    public bool DeveloperMode { get; set; }

    /// <summary>批量安装前先创建系统还原点（Checkpoint-Computer，需管理员且已启用系统还原）。默认关闭。</summary>
    public bool RestorePointBeforeApply { get; set; }

    /// <summary>终端「黑客风格」配色（绿色磷光 + 辉光 + 近黑底）。null 视为默认开启。</summary>
    public bool? TerminalHackerFx { get; set; }

    /// <summary>终端 CRT 特效（扫描线 + 轻微闪烁）。null 视为默认开启。</summary>
    public bool? TerminalCrtFx { get; set; }

    /// <summary>终端背景代码滚动特效。null 视为默认开启。</summary>
    public bool? TerminalCodeRain { get; set; }

    /// <summary>背景代码不透明度 0.05–1.0（越低前景越清晰）。null 视为默认 0.4。</summary>
    public double? TerminalCodeOpacity { get; set; }

    /// <summary>背景代码滚动速度倍率 0.2–4.0。null 视为默认 1.0。</summary>
    public double? TerminalCodeSpeed { get; set; }

    /// <summary>Custom install locations chosen per item (id → path), so a portable/git/winget app
    /// installed outside its default location is still found after a restart.</summary>
    public Dictionary<string, string> InstallPaths { get; set; } = new();

    /// <summary>What the user ticked or unticked in the install center (id → choice). Software without an entry
    /// follows the catalog's default.</summary>
    public Dictionary<string, TickChoice> SoftwareTicks { get; set; } = new();
}

/// <summary><see cref="OnEvenHidden"/> was ticked while its category was above the usage level, so it counts there
/// too; a plain <see cref="On"/> only counts while the software is listed.</summary>
public enum TickChoice { Off, On, OnEvenHidden }

/// <summary>Persists GUI settings to %LOCALAPPDATA%/OwOWinDeployer/settings.json.</summary>
public static class SettingsStore
{
    private static readonly string DirPath = AppPaths.DataRoot;
    private static readonly string FilePathValue = Path.Combine(DirPath, "settings.json");
    private static readonly JsonSerializerOptions Opt = new() { WriteIndented = true };

    public static string FilePath => FilePathValue;
    public static string Folder => DirPath;

    private static readonly object Gate = new();
    private static AppSettings? _current;

    /// <summary>The process-wide settings. Everyone gets the same instance: with separate copies, a page that
    /// kept its own (the settings page) wrote back stale values for everything changed elsewhere since.</summary>
    public static AppSettings Load()
    {
        lock (Gate) return _current ??= Read();
    }

    private static AppSettings Read()
    {
        if (DataFile.Read<AppSettings>(FilePathValue) is { } read) return read;

        // Create the file on first run so the path shown in the UI always exists.
        var def = new AppSettings();
        Save(def);
        return def;
    }

    /// <returns>False when the file could not be written.</returns>
    public static bool Save(AppSettings s)
    {
        lock (Gate)
        {
            return DataFile.Write(FilePathValue, s, Opt);
        }
    }

    /// <summary>Persist the close-button behavior (ask | tray | exit). Load-modify-save.</summary>
    public static void SetCloseAction(string action)
    {
        try { var s = Load(); s.CloseAction = action; Save(s); } catch { /* best effort */ }
    }

    public static void SetFtpTab(int tab)
    {
        try { var s = Load(); s.FtpTab = tab; Save(s); } catch { /* best effort */ }
    }

    public static void SetQuotaGroupCollapsed(string group, bool collapsed)
    {
        try { var s = Load(); if (collapsed ? s.QuotaCollapsedGroups.Add(group) : s.QuotaCollapsedGroups.Remove(group)) Save(s); } catch { /* best effort */ }
    }

    public static void SetNavCollapsed(bool collapsed)
    {
        try { var s = Load(); s.NavCollapsed = collapsed; Save(s); } catch { /* best effort */ }
    }

    public static void SetNavOpenGroups(List<string> groups)
    {
        try { var s = Load(); s.NavOpenGroups = groups; Save(s); } catch { /* best effort */ }
    }

    /// <summary>Persist the navigation page the user was last on, so the next launch can return to it.</summary>
    public static void SetLastPage(string? page)
    {
        try { var s = Load(); if (s.LastPage == page) return; s.LastPage = page; Save(s); }
        catch { /* best effort */ }
    }

    /// <summary>Persist the UI language (zh | en | de). Load-modify-save.</summary>
    public static void SetLanguage(string code)
    {
        try { var s = Load(); s.Language = code; Save(s); } catch { /* best effort */ }
    }

    /// <summary>Persist the terminal hacker-FX toggle. Load-modify-save.</summary>
    public static void SetTerminalHackerFx(bool on)
    {
        try { var s = Load(); s.TerminalHackerFx = on; Save(s); } catch { /* best effort */ }
    }

    /// <summary>Remember (or forget, when <paramref name="path"/> is null/empty) a per-item custom install
    /// path. Load-modify-save so it never clobbers other settings.</summary>
    public static void SetInstallPath(string id, string? path)
    {
        try
        {
            lock (Gate)
            {
                var s = Load();
                s.InstallPaths ??= new();
                if (string.IsNullOrWhiteSpace(path)) s.InstallPaths.Remove(id);
                else s.InstallPaths[id] = path.Trim();
                Save(s);
            }
        }
        catch { /* best effort */ }
    }
}
