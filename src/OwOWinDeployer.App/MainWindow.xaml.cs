using OwOWinDeployer.App.Services.Link.Typing;
using System.ComponentModel;
using System.Windows;
using System.Windows.Media;
using System.Windows.Media.Animation;
using System.Windows.Media.Imaging;
using OwOWinDeployer.App.Services;
using OwOWinDeployer.App.ViewModels;
using OwOWinDeployer.App.Views;
using OwOWinDeployer.Core.I18n;

namespace OwOWinDeployer.App;

public partial class MainWindow : Window
{
    private TypingSharing? _typingSharing;
    private TrayIcon? _tray;
    private bool _exiting;    // set when a real shutdown is in progress
    private bool _resident;   // tray icon stays visible at all times (设置 → 始终在系统托盘显示常驻图标)
    private LauncherWidgetWindow? _widget;   // desktop 快速启动 gadget (设置 → 桌面小组件)
    private KeyWidgetWindow? _keyWidget;   // 键盘状态组件 (设置 → 键盘状态组件)
    private AudioWaveWidgetWindow? _audioWidget;   // desktop 音频波形 gadget (设置 → 音频波形组件)

    public MainWindow()
    {
        InitializeComponent();
        var vm = new MainViewModel();
        DataContext = vm;
        // Window / taskbar icon comes from the embedded ApplicationIcon (app.ico) — same as the .exe file icon.
        // Native title bar gets its handle only at SourceInitialized; theme it then.
        SourceInitialized += (_, _) => ThemeManager.ApplyTitleBar(this);
        _ = new WindowFrame(this, Frame, MaximizeButton);
        Behaviors.PageMotion.Watch(Page);
        // Always-resident tray icon: react to the setting live, and apply the persisted choice once shown.
        vm.Settings.AlwaysShowTrayChanged += SetResidentTray;
        Loaded += (_, _) => { if (SettingsStore.Load().AlwaysShowTray) ApplyResidentTray(true, announce: false); };
        // Desktop widget: react to the setting live, and show it on startup if enabled.
        vm.Settings.ShowDesktopWidgetChanged += SetDesktopWidget;
        vm.Settings.WidgetOpacityChanged += _ => _widget?.ApplyTint();
        vm.Settings.WidgetGlassModeChanged += RecreateDesktopWidget;
        Loaded += (_, _) => { if (SettingsStore.Load().ShowDesktopWidget) ShowDesktopWidget(); };
        // Audio waveform widget: same live-toggle / opacity / glass-mode pattern, plus a visual-settings hook.
        vm.Settings.ShowAudioWidgetChanged += SetAudioWidget;
        vm.Settings.AudioWidgetOpacityChanged += _ => _audioWidget?.ApplyTint();
        vm.Settings.AudioWidgetGlassModeChanged += RecreateAudioWidget;
        vm.Settings.AudioWidgetVisualChanged += () => _audioWidget?.ApplyVisualSettings();
        Loaded += (_, _) => { if (SettingsStore.Load().ShowAudioWidget) ShowAudioWidget(); };
        vm.Settings.ShowKeyWidgetChanged += SetKeyWidget;
        vm.Settings.KeyWidgetChanged += () => _keyWidget?.ApplySettings();
        PetCare.Shared.SyncCopyChanged += () => _tray?.RefreshLiveText();
        PetCare.Shared.HomeChanged += () => _tray?.RefreshLiveText();
        Loaded += (_, _) => { if (SettingsStore.Load().ShowKeyWidget) SetKeyWidget(true); };
        Loaded += (_, _) => _typingSharing ??= new(MyDevices.Shared, () => _keyWidget, new AutomationTypingSource());
        vm.TypingTest.Finished += speed => { PetCare.Shared.Earn(PetLibrary.Get(vm.Settings.KeyWidgetPet), DateTime.UtcNow); _keyWidget?.Cheer(Localizer.Format("pet.cheer", speed)); };
        vm.Tasks.Cheered += line => _keyWidget?.Cheer(Localizer.T(line));
        vm.Devices.ConnectionNotice += words =>
        {
            if (_keyWidget?.TryTellConnection(words) != true)
                ToastService.TryShow(Localizer.T("devices.title"), words, clicked: () =>
                    Dispatcher.BeginInvoke(() => RestoreAndNavigate(vm.GoToDevices)));
        };
        vm.Pets.TryReminder = pet => Remind(pet, new PetLines(new Random()) { Design = pet, Names = () => (PetCare.Shared.CallName, PetCare.Shared.DisplayName(pet)) }.Pick("hungry"));
        // The pet keeps an eye on the AI quotas; without a pet on the desktop it is a notification.
        var guard = new QuotaGuard(vm.Quota, SettingsStore.Load) { Speak = alert => _keyWidget?.Tell(alert) ?? (_keyWidget is { CanTake: true } ? null : false), Notify = NotifyQuota };
        vm.Quota.TellNow = guard.TellNowAsync;
        _quotaTimer.Tick += (_, _) => _ = guard.TickAsync(DateTime.Now, Services.Sys.UserPresence.Idle, Services.Sys.UserPresence.MayDisturb);
        Loaded += (_, _) => _quotaTimer.Start();
        Closed += (_, _) => _quotaTimer.Stop();
        _nightTimer.Tick += (_, _) => WatchNight();
        Loaded += (_, _) => _nightTimer.Start();
        Closed += (_, _) => _nightTimer.Stop();
        _starTimer.Tick += (_, _) => _ = AskForStarAsync(vm);
        Loaded += (_, _) => PrepareStarReminder();
        Closed += (_, _) => _starTimer.Stop();
        vm.Pets.Taker = () => _keyWidget is { CanTake: true } widget ? widget : null;
        // After an update (or on first run) welcome the user and re-state the free/community usage terms.
        Loaded += (_, _) => ShowWelcomeIfNeeded();
        // Then, on a first run only, ask how the app will be used.
        Loaded += (_, _) => { if (SettingsStore.Load().UsageLevel == null) vm.ChooseLevel(firstRun: true); };
        // Someone who knows the app from an earlier version is told once that there is a new look.
        var firstRun = SettingsStore.Load().UsageLevel == null;   // set for everyone else by now, see App.OnStartup
        Loaded += (_, _) => InviteToNewLook(vm, firstRun);
        ThemeManager.StyleChanging += FadeFromOldLook;
        // Returning to the app while a device keeps overheating → show the advanced ignore/adjust prompt.
        Activated += (_, _) => (DataContext as MainViewModel)?.ShowOverheatPromptIfPending();
        SizeChanged += (_, e) => vm.Rail.OnWindowWidth(e.NewSize.Width);
        // Keyboard users start on the tour card. Deferred: it becomes visible after this notification.
        vm.Tour.PropertyChanged += (_, _) =>
        {
            vm.Rail.HoldOpen(vm.Tour.IsActive);
            if (!vm.Tour.IsActive) return;
            TourLayer.Seek();
            Dispatcher.BeginInvoke(TourLayer.FocusCard, System.Windows.Threading.DispatcherPriority.Input);
            // Also for a step on the page that is selected already, which raises no change of the selection.
            if (vm.SelectedNav is { } nav) ScrollNavIntoView(nav);
        };
        vm.PropertyChanged += (_, e) =>
        {
            if (e.PropertyName == nameof(MainViewModel.SelectedNav) && vm.SelectedNav is { } nav)
                ScrollNavIntoView(nav);
            else if (e.PropertyName == nameof(MainViewModel.Current) && vm.Current != null && !ReferenceEquals(vm.Current, vm.Terminal))
                Dispatcher.BeginInvoke(new Action(() => Page.MoveFocus(new System.Windows.Input.TraversalRequest(System.Windows.Input.FocusNavigationDirection.First))),
                    System.Windows.Threading.DispatcherPriority.Loaded);
        };
        PreviewKeyDown += OnSearchKey;
        PreviewKeyDown += OnHistoryKey;
        PreviewMouseDown += OnHistoryMouse;
        Closing += OnClosing;
        WindowPlacement.Restore(this);
        Application.Current.SessionEnding += (_, _) => _sessionEnds = true;
        Closed += (_, _) =>
        {
            ThemeManager.StyleChanging -= FadeFromOldLook;
            _widget?.Close();
            _audioWidget?.Close();
            _keyWidget?.Close();
            _tray?.Dispose();
            (DataContext as MainViewModel)?.Terminal.Dispose();
            (DataContext as MainViewModel)?.Ftp.Shutdown();
            (DataContext as MainViewModel)?.ClipSync.Shutdown();
            _typingSharing?.Dispose();
            MyDevices.Shared.Dispose();
            (DataContext as MainViewModel)?.Cloudflare.Shutdown();
            // Not only when the last window is gone: a pet may still be saying goodbye.
            Application.Current.Shutdown();
        };
    }

    private void ScrollNavIntoView(NavItemViewModel nav)
    {
        Dispatcher.BeginInvoke(new Action(() =>
        {
            foreach (var btn in FindVisualChildren<System.Windows.Controls.Button>(NavGroupsList))
            {
                if (ReferenceEquals(btn.DataContext, nav))
                {
                    btn.BringIntoView(new Rect(0, -8, btn.ActualWidth, btn.ActualHeight + 48));   // clear of the faded end of the list
                    break;
                }
            }
        }), System.Windows.Threading.DispatcherPriority.Loaded);
    }

    private static IEnumerable<T> FindVisualChildren<T>(DependencyObject root) where T : DependencyObject
    {
        var count = System.Windows.Media.VisualTreeHelper.GetChildrenCount(root);
        for (var i = 0; i < count; i++)
        {
            var child = System.Windows.Media.VisualTreeHelper.GetChild(root, i);
            if (child is T t) yield return t;
            foreach (var sub in FindVisualChildren<T>(child)) yield return sub;
        }
    }

    private void OnSearchKey(object sender, System.Windows.Input.KeyEventArgs e)
    {
        if (e.Key != System.Windows.Input.Key.K || System.Windows.Input.Keyboard.Modifiers != System.Windows.Input.ModifierKeys.Control) return;
        if (DataContext is not MainViewModel vm) return;
        (vm.Search.IsOpen ? vm.Search.CloseCommand : vm.Search.OpenCommand).Execute(null);
        e.Handled = true;
    }

    private void OnHistoryKey(object sender, System.Windows.Input.KeyEventArgs e)
    {
        if (System.Windows.Input.Keyboard.Modifiers != System.Windows.Input.ModifierKeys.Alt) return;
        // Shells use Alt+arrows themselves; the buttons and the mouse keys still work on that page.
        if (DataContext is not MainViewModel vm || ReferenceEquals(vm.Current, vm.Terminal) || vm.Search.IsOpen) return;
        var command = e.SystemKey switch
        {
            System.Windows.Input.Key.Left => vm.BackCommand,
            System.Windows.Input.Key.Right => vm.ForwardCommand,
            _ => null,
        };
        if (command == null) return;
        if (command.CanExecute(null)) command.Execute(null);
        e.Handled = true;
    }

    private void OnHistoryMouse(object sender, System.Windows.Input.MouseButtonEventArgs e)
    {
        if (DataContext is not MainViewModel vm) return;
        var command = e.ChangedButton switch
        {
            System.Windows.Input.MouseButton.XButton1 => vm.BackCommand,
            System.Windows.Input.MouseButton.XButton2 => vm.ForwardCommand,
            _ => null,
        };
        if (command == null) return;
        if (command.CanExecute(null)) command.Execute(null);
        e.Handled = true;
    }

    private void Minimize_Click(object sender, RoutedEventArgs e) => SystemCommands.MinimizeWindow(this);
    private void Maximize_Click(object sender, RoutedEventArgs e) => WindowFrame.ToggleMaximized(this);
    private void Close_Click(object sender, RoutedEventArgs e) => Close();

    private void EnsureTray()
        => _tray ??= new TrayIcon(OwOWinDeployer.App.AppInfo.TitleWithVersion, RestoreFromTray, ExitFromTray, BuildTrayMenu);

    /// <summary>Live toggle from 设置 → 始终在系统托盘显示常驻图标. Announces (one-off notification) so the user
    /// can find the freshly-added icon — Windows 11 tucks it into the "^" overflow.</summary>
    public void SetResidentTray(bool on) => ApplyResidentTray(on, announce: true);

    /// <summary>Apply the always-resident tray state. When on, the icon shows even while the main window is open;
    /// when off, it's hidden again — unless the window is currently minimized to tray (then the icon must stay,
    /// or the user couldn't get back). <paramref name="announce"/> pops a confirming notification (only on the
    /// user's explicit toggle, not on every startup).</summary>
    private void ApplyResidentTray(bool on, bool announce)
    {
        _resident = on;
        if (on)
        {
            EnsureTray();
            _tray!.Show(hint: false);
            if (announce) _tray.Notify(Localizer.T("tray.resident.title"), Localizer.T("tray.resident.body"));
            if (DataContext is MainViewModel vm) _ = vm.RefreshWebServiceStatusAsync(force: true);
        }
        else if (IsVisible)
        {
            _tray?.Hide();
        }
    }

    /// <summary>Live toggle from 设置 → 桌面小组件: show or hide the desktop 快速启动 gadget.</summary>
    private void SetDesktopWidget(bool on)
    {
        if (on) ShowDesktopWidget();
        else _widget?.Hide();
    }

    /// <summary>Create (once) and show the desktop widget, sharing the page's 快速启动 view-model so its list
    /// stays in sync. The widget's ✕ turns the setting off (which routes back here to hide it).</summary>
    private void ShowDesktopWidget()
    {
        if (DataContext is not MainViewModel vm) return;
        if (_widget == null)
        {
            _widget = new LauncherWidgetWindow(vm.QuickLaunch);
            _widget.CloseRequested += () => vm.Settings.ShowDesktopWidget = false;
        }
        _widget.Show();
    }

    /// <summary>The glass mode (native vs WPF) is chosen when the widget window is built, so switching it rebuilds
    /// the widget: close the current one and reopen it under the new mode (only if it should be visible).</summary>
    private void RecreateDesktopWidget()
    {
        _widget?.Close();
        _widget = null;
        if (SettingsStore.Load().ShowDesktopWidget) ShowDesktopWidget();
    }

    /// <summary>Live toggle from 设置 → 音频波形组件: show or hide the desktop audio-waveform gadget. Hiding it
    /// also stops audio capture (the widget only listens while visible).</summary>
    private void SetAudioWidget(bool on)
    {
        if (on)
        {
            // One-time heads-up: a live visualizer continuously captures audio + repaints, so it uses some CPU/GPU.
            var s = SettingsStore.Load();
            if (!s.AudioWidgetNoticeShown)
            {
                Dialogs.Show(Localizer.T("audiowave.perfNotice"), Localizer.T("audiowave.title"),
                    System.Windows.MessageBoxButton.OK, System.Windows.MessageBoxImage.Information);
                s.AudioWidgetNoticeShown = true;
                SettingsStore.Save(s);
            }
            ShowAudioWidget();
        }
        else _audioWidget?.Hide();
    }

    /// <summary>Create (once) and show the audio-waveform widget. Its ✕ turns the setting off (which routes back
    /// here to hide it).</summary>
    private void ShowAudioWidget()
    {
        if (DataContext is not MainViewModel vm) return;
        if (_audioWidget == null)
        {
            _audioWidget = new AudioWaveWidgetWindow(vm.Settings);
            _audioWidget.CloseRequested += () => vm.Settings.ShowAudioWidget = false;
        }
        _audioWidget.Show();
    }

    /// <summary>Right click on the pet.</summary>
    private void ShowPetPanel()
    {
        if (DataContext is not MainViewModel vm || _keyWidget is not { } widget || Services.Sys.UserPresence.Pointer is not { } pointer) return;
        var actions = new List<PanelTile>
        {
            new(widget.IsPaused ? "\uE768" : "\uE769", Localizer.T(widget.IsPaused ? "pet.resume" : "pet.pause"), widget.TogglePause),
            new("\uE8BB", Localizer.T("widget.close"), () => vm.Settings.ShowKeyWidget = false),
        };
        if (!widget.IsPaused && SettingsStore.Load().KeyWidgetShowPet)
        {
            var music = vm.Settings.KeyWidgetMusic;
            if (!Bedtime.IsNow) actions.Insert(0, new("\uE805", Localizer.T("panel.sendOut"), widget.SendOut));
            actions.Insert(actions.Count - 2, new("\uE8D6", Localizer.T(music ? "panel.musicOff" : "panel.musicOn"), () => vm.Settings.KeyWidgetMusic = !music));
            if (music && MusicEar.Shared.Now != null)
            {
                var (pet, liked) = (PetLibrary.Get(vm.Settings.KeyWidgetPet).Id, false);
                liked = PetCare.Shared.LikesSong(pet, MusicEar.Shared.Song);
                // Opening the panel asks for the name; it is there by the time of the click, or there is none.
                actions.Insert(actions.Count - 2, new(liked ? "\uEA92" : "\uEB51", Localizer.T(liked ? "panel.songForget" : "panel.songLove"), () =>
                {
                    if (MusicEar.Shared.Now == null) return;
                    if (MusicEar.Shared.Song is { } song) PetCare.Shared.LoveSong(pet, song, !liked, DateTime.UtcNow);
                    else RestoreAndNavigate(vm.GoToPets);
                }));
            }
            actions.Insert(actions.Count - 2, new("\uEB52", Localizer.T("panel.changePet"), () => RestoreAndNavigate(vm.GoToPets)));
        }
        if (!widget.IsPaused && widget.CanMuteTonight) actions.Insert(0, new("\uE708", Localizer.T("panel.muteTonight"), widget.MuteTonight));
        _ = vm.Quota.RefreshAsync(force: false);
        new PetPanelWindow(vm.CreatePetPanel(RestoreFromTray, actions, widget.CanTake ? widget : null), pointer, DesktopWindow.WorkArea(widget), DesktopWindow.ScaleOf(widget)).Show();
    }

    /// <summary>A pet would like something and says so in a notification; a click leads to its pantry.</summary>
    private void Remind(PetDesign pet, string words)
    {
        if (DataContext is not MainViewModel vm) return;
        ToastService.TryShow(PetCare.Shared.DisplayName(pet), words, PetPortrait.File(pet), () => Dispatcher.BeginInvoke(() => RestoreAndNavigate(vm.GoToPantry)));
    }

    private readonly System.Windows.Threading.DispatcherTimer _starTimer = new();

    /// <summary>Counts the late nights, whether or not a pet is on the desktop.</summary>
    private readonly System.Windows.Threading.DispatcherTimer _nightTimer = new() { Interval = TimeSpan.FromSeconds(20) };

    private static void WatchNight()
    {
        var s = SettingsStore.Load();
        if (s.KeyWidgetBedtime) PetCare.Shared.WatchNight(DateTimeOffset.Now, Services.Sys.UserPresence.Idle, s.KeyWidgetBedtimeFrom, s.KeyWidgetBedtimeTo);
    }

    private readonly System.Windows.Threading.DispatcherTimer _quotaTimer = new() { Interval = TimeSpan.FromSeconds(15) };

    /// <summary>Every limit of the account, from the pet; a click leads to the page.</summary>
    private void NotifyQuota(QuotaAlert alert)
    {
        if (DataContext is not MainViewModel vm) return;
        ToastService.TryShow(alert.Title, alert.Written(DateTime.Now), PetPortrait.File(PetLibrary.Get(vm.Settings.KeyWidgetPet)), () => Dispatcher.BeginInvoke(() => RestoreAndNavigate(vm.GoToQuotas)));
    }

    private void SetKeyWidget(bool on)
    {
        if (!on) { _keyWidget?.Hide(); return; }   // hiding it also stops listening to the keyboard
        if (DataContext is not MainViewModel vm) return;
        if (_keyWidget == null)
        {
            _keyWidget = new KeyWidgetWindow();
            _keyWidget.CloseRequested += () => vm.Settings.ShowKeyWidget = false;
            _keyWidget.PanelRequested += ShowPetPanel;
            _keyWidget.Reminding += Remind;
            _keyWidget.TypingTestRequested += () => RestoreAndNavigate(vm.GoToTypingTest);
        }
        _keyWidget.ApplySettings();
        _keyWidget.Show();
    }

    /// <summary>The glass mode is chosen when the widget window is built, so switching it rebuilds the widget.</summary>
    private void RecreateAudioWidget()
    {
        _audioWidget?.Close();
        _audioWidget = null;
        if (SettingsStore.Load().ShowAudioWidget) ShowAudioWidget();
    }

    /// <summary>Show the welcome / usage-notice dialog once per version: on first run (no recorded version) and
    /// after every update (the recorded version differs from the running one). Records the version afterward so
    /// it doesn't repeat until the next update.</summary>
    private void ShowWelcomeIfNeeded()
    {
        try
        {
            var s = SettingsStore.Load();
            // One window for both: the news of an update, and that the icon has changed.
            var newLogo = LogoChangeView.ShouldShow(s, firstRun: s.UsageLevel == null);
            if (!s.LogoChangeSeen) { s.LogoChangeSeen = true; SettingsStore.Save(s); }
            if (!newLogo && string.Equals(s.LastWelcomedVersion, AppInfo.Version, StringComparison.Ordinal)) return;
            bool firstRun = string.IsNullOrEmpty(s.LastWelcomedVersion);
            ModalWindow.Show(new Views.Common.WelcomeDialog(firstRun, newLogo));
            var s2 = SettingsStore.Load();
            s2.LastWelcomedVersion = AppInfo.Version;
            SettingsStore.Save(s2);
        }
        catch { /* welcome is non-critical — never block startup */ }
    }

    private void PrepareStarReminder()
    {
        var settings = SettingsStore.Load();
        if (StarReminder.Prepare(settings, DateTime.Now, Random.Shared)) SettingsStore.Save(settings);
        if (settings.StarSettled) return;
        _starTimer.Interval = TimeSpan.FromMinutes(Random.Shared.Next(5, 16));   // not while the app is just opening
        _starTimer.Start();
    }

    /// <summary>Asks for a star when the day has come, and only while nothing else has the user's attention.</summary>
    private async Task AskForStarAsync(MainViewModel vm)
    {
        bool Quiet() => IsActive && WindowState != WindowState.Minimized && OwnedWindows.Count == 0 && !vm.Progress.IsRunning && !vm.Tour.IsActive
            && !vm.LookTrial.IsActive && Services.Sys.UserPresence.MayDisturb;

        var settings = SettingsStore.Load();
        if (settings.StarSettled) { _starTimer.Stop(); return; }
        if (!StarReminder.IsDue(settings, DateTime.Now)) return;
        _starTimer.Interval = TimeSpan.FromMinutes(1);   // the day has come: the next quiet moment will do
        if (!Quiet()) return;

        _starTimer.Stop();
        try
        {
            // Someone who gave the name before is not asked again when the star is there by now.
            var found = settings.StarUser is { } user && await StarCheck.AskAsync(user) == StarAnswer.Starred;
            if (!found && !Quiet()) return;   // the check took a moment
            settings = SettingsStore.Load();
            settings.StarSettled |= found;
            if (!found) StarReminder.Asked(settings, DateTime.Now, Random.Shared);
            SettingsStore.Save(settings);
            if (!found) ModalWindow.Show(new StarDialog());
        }
        catch (Exception ex) { AuditLog.App("star 提醒失败：" + ex.Message); }
        finally { if (!SettingsStore.Load().StarSettled) _starTimer.Start(); }
    }

    private void InviteToNewLook(MainViewModel vm, bool firstRun)
    {
        var settings = SettingsStore.Load();
        var invite = LookTrialViewModel.ShouldInvite(settings, firstRun);
        if (!settings.LookInviteSeen) { settings.LookInviteSeen = true; SettingsStore.Save(settings); }
        if (!invite) return;
        if (ModalWindow.Show(new LookInviteDialog()) == true) vm.LookTrial.Start();
        AuditLog.App($"新界面邀请：{(vm.LookTrial.IsActive ? "开始试用" : "暂不使用")}");
    }

    /// <summary>Keeps a picture of the old look over the window and fades it out, so the change is a change and not a jump.</summary>
    private void FadeFromOldLook()
    {
        if (!IsVisible || Frame.ActualWidth < 1 || !SystemParameters.ClientAreaAnimation) return;
        var dpi = VisualTreeHelper.GetDpi(this);
        var picture = new RenderTargetBitmap((int)(Frame.ActualWidth * dpi.DpiScaleX), (int)(Frame.ActualHeight * dpi.DpiScaleY), dpi.PixelsPerInchX, dpi.PixelsPerInchY, PixelFormats.Pbgra32);
        var ground = new DrawingVisual();
        using (var dc = ground.RenderOpen()) dc.DrawRectangle(Background, null, new Rect(Frame.RenderSize));
        picture.Render(ground);
        picture.Render(Frame);
        OldLook.Source = picture;
        OldLook.Visibility = Visibility.Visible;
        var fade = new DoubleAnimation(1, 0, TimeSpan.FromMilliseconds(450)) { EasingFunction = new CubicEase { EasingMode = EasingMode.EaseInOut } };
        fade.Completed += (_, _) => { OldLook.Visibility = Visibility.Collapsed; OldLook.Source = null; };
        OldLook.BeginAnimation(OpacityProperty, fade);
    }

    /// <summary>Close-button behavior: ask (default) → prompt; tray → minimize to tray; exit → really quit.</summary>
    private void OnClosing(object? sender, CancelEventArgs e)
    {
        WindowPlacement.Save(this);
        if (_exiting) return;   // exit already chosen — let it close
        if (_finishingSettings) { e.Cancel = true; return; }

        var action = SettingsStore.Load().CloseAction ?? "ask";

        if (action == "exit") { if (e.Cancel = !MayExit() || SayGoodbye()) return; _exiting = true; return; }
        if (action == "tray") { e.Cancel = true; HideToTray(); return; }

        // ask
        var dlg = new CloseChoiceDialog();
        var ok = ModalWindow.Show(dlg);
        if (ok != true || dlg.Choice == CloseChoice.Cancel) { e.Cancel = true; return; }

        if (dlg.Remember) SettingsStore.SetCloseAction(dlg.Choice == CloseChoice.Tray ? "tray" : "exit");

        if (dlg.Choice == CloseChoice.Tray) { e.Cancel = true; HideToTray(); }
        else if (!(e.Cancel = !MayExit() || SayGoodbye())) _exiting = true;   // CloseChoice.Exit → allow close
    }

    /// <summary>False when something active or unsaved would be interrupted and the user chooses to stay.</summary>
    private bool MayExit()
    {
        if (_saidGoodbye || _sessionEnds || DataContext is not MainViewModel vm) return true;

        FinishSettings(vm.Settings.FlushPendingEditsAsync());
        var items = new List<string>();
        var installing = vm.Progress.IsRunning || vm.Progress.RunningCount > 0 || vm.Progress.QueuedCount > 0;
        if (installing)
        {
            var n = vm.Progress.RunningCount + vm.Progress.QueuedCount;
            items.Add(Localizer.Format("shell.exit.install", Math.Max(n, 1)));
        }
        if (vm.Ftp.Client.HasActiveTransfers) items.Add(Localizer.T("shell.exit.ftpTransfer"));
        if (vm.Ftp.Server.Running) items.Add(Localizer.T("shell.exit.ftpServer"));
        if (vm.ClipSync.IsRunning) items.Add(Localizer.T("shell.exit.clipSync"));
        var terms = vm.Terminal.Sessions.Count(s => s.IsRunning);
        if (terms > 0) items.Add(Localizer.Format("shell.exit.terminal", terms));
        if (vm.Hosts.IsDirty) items.Add(Localizer.T("shell.exit.hostsDirty"));
        if (vm.EnvVars.IsDirty) items.Add(Localizer.T("shell.exit.envDirty"));
        if (vm.GnomeRemoteDesktop.IsDirty) items.Add(Localizer.T("shell.exit.remoteDirty"));

        if (items.Count == 0) return true;
        if (!IsVisible) RestoreFromTray();

        var body = Localizer.T("shell.exit.body") + "\n\n" + string.Join("\n", items.Select(i => "• " + i));
        if (!Dialogs.ConfirmDanger(body, Localizer.T("shell.exit.title"), Localizer.T("shell.exit.confirm")))
            return false;

        if (installing) vm.Progress.MarkInterruptedOnExit();
        return true;
    }

    private bool _finishingSettings;

    /// <summary>What was typed last may still be checked (a folder, the proxy) when the program closes. Waits for it, but
    /// not long: a proxy that does not answer is not saved anyway.</summary>
    private void FinishSettings(Task saving)
    {
        if (saving.IsCompleted) return;
        _finishingSettings = true;
        try
        {
            var frame = new System.Windows.Threading.DispatcherFrame();
            _ = Task.WhenAny(saving, Task.Delay(TimeSpan.FromSeconds(4))).ContinueWith(_ => frame.Continue = false, TaskScheduler.Default);
            System.Windows.Threading.Dispatcher.PushFrame(frame);
        }
        finally { _finishingSettings = false; }
    }

    // ── goodbye ──
    /// <summary>However it goes, the program is closed by then.</summary>
    private static readonly TimeSpan LongestGoodbye = TimeSpan.FromSeconds(6);
    private bool _saidGoodbye, _sessionEnds;

    /// <summary>Lets the pet leave first. False when the program can close right away: there is no pet to see, Windows is
    /// shutting down, or the user asks for the second time.</summary>
    private bool SayGoodbye()
    {
        if (_saidGoodbye || _sessionEnds) return false;
        _saidGoodbye = true;
        if (_keyWidget?.Farewell() is not { } leaving) return false;
        Hide();
        _ = CloseAfterAsync(leaving);
        return true;
    }

    private async Task CloseAfterAsync(Task leaving)
    {
        await Task.WhenAny(leaving, Task.Delay(LongestGoodbye));
        if (_exiting) return;   // asked again meanwhile
        ExitFromTray();
    }

    private void HideToTray()
    {
        EnsureTray();
        _tray!.Show();
        Hide();
        // Prime the web-server status cache so the first tray right-click already shows live状态.
        if (DataContext is MainViewModel vm) _ = vm.RefreshWebServiceStatusAsync(force: true);
        AuditLog.App("已最小化到后台常驻（系统托盘）");
    }

    // ── tray context menu ────────────────────────────────────────────────────────
    /// <summary>Build the tray menu's dynamic section, rebuilt each time it opens so live state (terminal
    /// sessions, installed Web servers, FTP status) is always current.</summary>
    private IReadOnlyList<TrayMenuItem> BuildTrayMenu()
    {
        var items = new List<TrayMenuItem>();
        if (DataContext is not MainViewModel vm) return items;
        if (PetCare.Shared.Following is { MovePeerName: not null } follow)
        {
            string PetStatus() => follow.IsAway ? PetFollowText.Status(follow) : follow.SelectedPetName;
            items.Add(new() { Text = PetStatus(), CurrentText = PetStatus, Enabled = false });
            items.Add(new() { Text = PetFollowText.Move(follow), Enabled = follow.MoveProblem == null,
                ToolTip = PetFollowText.MoveTip(follow), OnClick = () => follow.RequestMove(PetMoveReason.Asked) });
            if (follow.CanRecover) items.Add(TrayMenuItem.Item(Localizer.T("pets.follow.recover"), () => PetFollowText.Recover(follow)));
        }

        // The tray follows the usage level, like the nav: 终端 / 管理服务 / FTP / Cloudflare DDNS at 开发与运维,
        // 环境变量设置 from 系统维护. Read live on every open.
        if (vm.Level == UsageLevel.Full)
        {
            items.Add(BuildTerminalMenu(vm));
            items.Add(BuildWebServicesMenu(vm));
            items.Add(BuildFtpMenu(vm));
            items.Add(BuildCloudflareMenu(vm));
            items.Add(TrayMenuItem.Sep);
        }

        items.Add(TrayMenuItem.Item(Localizer.T("shell.tray.logs"), () => RestoreAndNavigate(vm.GoToLogs)));
        items.Add(TrayMenuItem.Item(Localizer.T("shell.tray.settings"), () => RestoreAndNavigate(vm.GoToSettings)));
        if (vm.Level >= UsageLevel.Standard)
            items.Add(TrayMenuItem.Item(Localizer.T("shell.tray.envVars"), OpenSystemEnvVars));
        items.Add(TrayMenuItem.Item(Localizer.T("shell.tray.overview"), () => RestoreAndNavigate(vm.GoToSystemOverview)));
        return items;
    }

    /// <summary>Cloudflare DDNS：open the management page, see the resident monitor's status / current IP, and
    /// start / stop / trigger it without leaving the tray. 开发与运维 only.</summary>
    private TrayMenuItem BuildCloudflareMenu(MainViewModel vm)
    {
        var cf = vm.Cloudflare;
        var running = cf.MonitorRunning;
        var children = new List<TrayMenuItem>
        {
            TrayMenuItem.Item(Localizer.T("shell.tray.ddnsOpen"), () => RestoreAndNavigate(vm.GoToCloudflare)),
            TrayMenuItem.Sep,
            TrayMenuItem.Disabled(Localizer.Format("shell.tray.statusPrefix", cf.TrayStatusLine)),
            TrayMenuItem.Item(Localizer.T("shell.tray.ddnsStart"), cf.StartMonitor, enabled: !running),
            TrayMenuItem.Item(Localizer.T("shell.tray.ddnsStop"), cf.StopMonitor, enabled: running),
            TrayMenuItem.Item(Localizer.T("shell.tray.ddnsCheckNow"), cf.RunOnceFromTray),
        };
        return TrayMenuItem.Sub("Cloudflare DDNS" + (running ? Localizer.T("shell.tray.suffixMonitoring") : ""), children);
    }

    /// <summary>终端：quick-open the page, start a new session (per shell), or jump back to a live session.</summary>
    private TrayMenuItem BuildTerminalMenu(MainViewModel vm)
    {
        var children = new List<TrayMenuItem>
        {
            TrayMenuItem.Item(Localizer.T("shell.tray.termOpen"), () => RestoreAndNavigate(vm.GoToTerminal)),
        };

        var shells = vm.Terminal.AvailableShells;
        if (shells.Count > 0)
        {
            var shellItems = shells.Select(s => TrayMenuItem.Item(s.Name, () =>
            {
                vm.Terminal.NewSessionCommand.Execute(s);
                RestoreAndNavigate(vm.GoToTerminal);
            })).ToList();
            children.Add(TrayMenuItem.Sub(Localizer.T("shell.tray.termNew"), shellItems));
        }

        var sessions = vm.Terminal.Sessions;
        if (sessions.Count > 0)
        {
            children.Add(TrayMenuItem.Sep);
            foreach (var session in sessions)
            {
                var captured = session;
                var label = (session.IsActive ? "● " : "") + session.Title;
                children.Add(TrayMenuItem.Item(label, () =>
                {
                    vm.Terminal.ActivateCommand.Execute(captured);
                    RestoreAndNavigate(vm.GoToTerminal);
                }));
            }
        }

        return TrayMenuItem.Sub(Localizer.T("shell.tray.terminal"), children);
    }

    /// <summary>管理 Web 服务：one submenu per installed server (nginx / Apache / Tomcat / PHP) with its own
    /// start / restart / stop, gated by what each server supports.</summary>
    private TrayMenuItem BuildWebServicesMenu(MainViewModel vm)
    {
        var services = vm.InstalledWebServices();
        if (services.Count == 0)
            return TrayMenuItem.Sub(Localizer.T("shell.tray.webServices"), new[] { TrayMenuItem.Disabled(Localizer.T("shell.tray.noServerDetected")) });

        var subs = new List<TrayMenuItem>();
        foreach (var s in services)
        {
            var captured = s;
            var st = vm.WebServiceStatus(s.Id);
            var known = st != null;
            var running = st?.Running ?? false;

            // Status first (like the FTP menu), then the gated actions.
            var actions = new List<TrayMenuItem>
            {
                TrayMenuItem.Disabled(Localizer.Format("shell.tray.statusPrefix", known ? st!.Value.Detail : Localizer.T("shell.tray.checking"))),
                TrayMenuItem.Sep,
            };
            if (s.CanStart) actions.Add(TrayMenuItem.Item(Localizer.T("shell.tray.start"), () => vm.RunWebServiceAction(captured, SvcAction.Start), enabled: !known || !running));
            if (s.CanRestart) actions.Add(TrayMenuItem.Item(Localizer.T("shell.tray.restart"), () => vm.RunWebServiceAction(captured, SvcAction.Restart), enabled: !known || running));
            if (s.CanStop) actions.Add(TrayMenuItem.Item(Localizer.T("shell.tray.stop"), () => vm.RunWebServiceAction(captured, SvcAction.Stop), enabled: !known || running));

            var suffix = known ? Localizer.T(running ? "shell.tray.suffixRunning" : "shell.tray.suffixStopped") : Localizer.T("shell.tray.suffixChecking");
            subs.Add(TrayMenuItem.Sub(s.Name + suffix, actions));
        }
        // Refresh the cache so the next open reflects current state (throttled inside).
        _ = vm.RefreshWebServiceStatusAsync();
        return TrayMenuItem.Sub(Localizer.T("shell.tray.webServices"), subs);
    }

    /// <summary>管理 FTP 服务：start / restart / stop the self-hosted FTP/FTPS server, gated by run state.</summary>
    private static TrayMenuItem BuildFtpMenu(MainViewModel vm)
    {
        var srv = vm.Ftp.Server;
        var running = srv.Running;
        var children = new List<TrayMenuItem>
        {
            TrayMenuItem.Disabled(Localizer.Format("shell.tray.statusPrefix", Localizer.T(running ? "shell.tray.running" : "shell.tray.stopped"))),
            TrayMenuItem.Sep,
            TrayMenuItem.Item(Localizer.T("shell.tray.start"), srv.StartServer, enabled: !running),
            TrayMenuItem.Item(Localizer.T("shell.tray.restart"), srv.RestartServer, enabled: running),
            TrayMenuItem.Item(Localizer.T("shell.tray.stop"), srv.StopServer, enabled: running),
        };
        return TrayMenuItem.Sub(Localizer.T("shell.tray.ftpService") + Localizer.T(running ? "shell.tray.suffixRunning" : "shell.tray.suffixStopped"), children);
    }

    /// <summary>Open the Windows system-level Environment Variables editor directly.</summary>
    private static void OpenSystemEnvVars()
    {
        try
        {
            System.Diagnostics.Process.Start(new System.Diagnostics.ProcessStartInfo(
                "rundll32.exe", "sysdm.cpl,EditEnvironmentVariables") { UseShellExecute = true });
        }
        catch (Exception ex) { AuditLog.App("打开环境变量设置失败：" + ex.Message); }
    }

    private void RestoreAndNavigate(Action navigate)
    {
        RestoreFromTray();
        navigate();
    }

    private void RestoreFromTray()
    {
        Show();
        WindowState = WindowState.Normal;
        Activate();
        Topmost = true; Topmost = false;   // nudge to foreground
        if (!_resident) _tray?.Hide();     // keep the icon when it's set to always-resident
    }

    /// <summary>Called when a second instance is launched: bring this existing window to the foreground.</summary>
    public void SurfaceFromOtherInstance() => RestoreFromTray();

    private void ExitFromTray()
    {
        if (!MayExit() || SayGoodbye()) return;
        _exiting = true;
        _tray?.Dispose();
        Application.Current.Shutdown();
    }
}
