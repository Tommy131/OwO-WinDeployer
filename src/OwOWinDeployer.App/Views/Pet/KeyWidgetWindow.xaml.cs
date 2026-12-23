using System.Windows;
using System.Windows.Automation;
using System.Windows.Controls;
using System.Windows.Documents;
using System.Windows.Input;
using System.Windows.Threading;
using OwOWinDeployer.App.Services.Audio;
using OwOWinDeployer.App.Services.Infra;
using OwOWinDeployer.App.Services.Pets;
using OwOWinDeployer.App.Services.Sys;
using OwOWinDeployer.Core.I18n;

namespace OwOWinDeployer.App.Views.Pet;

/// <summary>The floating keyboard widget: lock-key indicators and the pet that types along. It listens to the
/// keyboard only while it is visible and not paused, and never takes the focus from the program being typed in.</summary>
public partial class KeyWidgetWindow : Window
{
    /// <summary>The user clicked the close button; the owner turns the setting off.</summary>
    public event Action? CloseRequested;

    /// <summary>The user right-clicked the widget; the owner shows the panel.</summary>
    public event Action? PanelRequested;
    public event Action? TypingTestRequested;

    private readonly TypingMeter _meter = new();
    private readonly DispatcherTimer _showSpeed;
    private readonly KeyboardMonitor _keyboard = new();
    private readonly MusicEar _ear = MusicEar.Shared;
    private readonly DispatcherTimer _hideKeys, _hideTools;
    private bool _paused, _failed;
    private Point? _pressedAt;   // pointer position in the window when the button went down
    private bool _dragging, _onPet;
    private Vector _toMiddle;    // from the pointer to the middle of the window, in screen pixels

    public KeyWidgetWindow()
    {
        InitializeComponent();
        _hideKeys = OneShot(1200, () => KeyChip.Visibility = Visibility.Collapsed);
        // The gap between the pet and the buttons is see-through and does not count as "over the window".
        _hideTools = OneShot(700, () => Tools.Visibility = Visibility.Collapsed);

        _showSpeed = new DispatcherTimer { Interval = TimeSpan.FromMilliseconds(600) };
        _showSpeed.Tick += (_, _) => { ShowSpeed(); Listen(); };
        SpeedChip.MouseLeftButtonDown += (_, e) => { e.Handled = true; TypingTestRequested?.Invoke(); };
        MouseRightButtonUp += (_, e) => { e.Handled = true; PanelRequested?.Invoke(); };
        _keyboard.Tapped += OnTap;
        _keyboard.Released += Buddy.Release;
        _keyboard.LocksChanged += _ => ShowLocks();
        Buddy.MayLeave = () => SettingsStore.Load().KeyWidgetTrips && UserPresence.MayDisturb;
        Buddy.Music = () => _ear.Now;
        Buddy.IsBedtime = () => Bedtime.IsNow;
        Buddy.MayTalk = () => UserPresence.MayDisturb;
        Buddy.Leaving += GoOut;
        Buddy.Recalled += reason => _trip?.CallHome(reason);
        PauseButton.Click += (_, _) => TogglePause();
        PinButton.Click += (_, _) => SetPinned(!Topmost);
        CloseButton.Click += (_, _) => CloseRequested?.Invoke();
        MouseEnter += (_, _) => { _hideTools.Stop(); KeyChip.Visibility = Visibility.Collapsed; Tools.Visibility = Visibility.Visible; };
        MouseLeave += (_, _) => _hideTools.Start();
        MouseLeftButtonDown += (_, e) => { (_pressedAt, _dragging, _onPet) = (e.GetPosition(this), false, Buddy.IsPet(e.OriginalSource)); CaptureMouse(); };
        MouseMove += OnDrag;
        MouseLeftButtonUp += (_, _) => { var click = _pressedAt != null && !_dragging && _onPet; EndDrag(); if (click) Buddy.Click(); };
        LostMouseCapture += (_, _) => EndDrag();

        Topmost = SettingsStore.Load().KeyWidgetPinned;
        ShowPinned();
        SourceInitialized += (_, _) => ApplyWindowStyles();
        Loaded += (_, _) => Place();
        IsVisibleChanged += (_, _) => Watch();
        PetLibrary.Changed += ApplySettings;
        PetLibrary.Watch();
        Localizer.CultureChanged += OnCultureChanged;
        Closed += (_, _) => { Localizer.CultureChanged -= OnCultureChanged; PetLibrary.Changed -= ApplySettings; _keyboard.Dispose(); _ear.IsOn = false; EndTrip(); _hideKeys.Stop(); _hideTools.Stop(); _showSpeed.Stop(); };
        ApplySettings();
    }

    /// <summary>Re-read the settings the user can change while the widget is on screen.</summary>
    public void ApplySettings()
    {
        var s = SettingsStore.Load();
        var design = PetLibrary.Get(s.KeyWidgetPet);
        if (!ReferenceEquals(design, Buddy.Design)) { EndTrip(); Buddy.Design = design; }
        Buddy.Visibility = s.KeyWidgetShowPet ? Visibility.Visible : Visibility.Collapsed;
        if (!s.KeyWidgetShowPet || !s.KeyWidgetTrips) EndTrip();
        // Beside the pet there is room for the buttons; without it they take the row above.
        TopRow.Height = s.KeyWidgetShowPet ? 46 : 32;
        Tools.Orientation = s.KeyWidgetShowPet ? Orientation.Vertical : Orientation.Horizontal;
        Tools.HorizontalAlignment = s.KeyWidgetShowPet ? HorizontalAlignment.Right : HorizontalAlignment.Center;
        Tools.Margin = new Thickness(0, s.KeyWidgetShowPet ? 58 : 0, 0, 0);
        SpeedChip.Visibility = s.KeyWidgetShowSpeed ? Visibility.Visible : Visibility.Collapsed;
        Zoom.ScaleX = Zoom.ScaleY = Math.Clamp(s.KeyWidgetScale, 0.5, 2);
        _keyboard.IncludeLabels = s.KeyWidgetShowKeys;
        if (!s.KeyWidgetShowKeys) { KeyText.Text = ""; KeyChip.Visibility = Visibility.Collapsed; }
        Listen();
        ApplyWindowStyles();
    }

    // ── keyboard ─────────────────────────────────────────────────────────────
    /// <summary>The sound is of interest only to a pet that is there, during something that is not a full-screen game,
    /// and as long as somebody may be watching.</summary>
    private void Listen()
    {
        var s = SettingsStore.Load();
        _ear.IsOn = IsVisible && !_paused && s.KeyWidgetMusic && s.KeyWidgetShowPet && !Bedtime.IsNow && UserPresence.MayDisturb && UserPresence.Idle < IdlePlan.StillAfter;
    }

    private void Watch()
    {
        if (IsVisible && !_paused) _failed = !_keyboard.Start();
        else { _keyboard.Stop(); Buddy.ReleaseAll(); EndTrip(); }
        if (IsVisible && !_paused) _showSpeed.Start(); else _showSpeed.Stop();
        ShowSpeed();
        Listen();
        KeyText.Text = "";
        KeyChip.Visibility = Visibility.Collapsed;
        PauseGlyph.Text = _paused ? "\uE768" : "\uE769";
        var action = Localizer.T(_paused ? "pet.resume" : "pet.pause");
        PauseButton.ToolTip = action;
        AutomationProperties.SetName(PauseButton, action);
        ShowLocks();
    }

    private void OnTap(KeyTap tap)
    {
        Buddy.Tap(tap);
        if (tap.IsText) _meter.Tap(DateTime.UtcNow);
        if (tap.Label == null || Tools.IsVisible) return;
        KeyText.Text = tap.Label;
        KeyChip.Visibility = Visibility.Visible;
        _hideKeys.Stop();
        _hideKeys.Start();
    }

    /// <summary>Key presses say nothing about how many Chinese characters come out of an input method, so for Chinese the
    /// widget shows keys per minute; the typing test counts real characters.</summary>
    private void ShowSpeed()
    {
        var speed = _keyboard.IsRunning ? _meter.PerMinute(DateTime.UtcNow) : null;
        var keys = TypingUnits.CountsCharacters(Localizer.Current);
        var unit = Localizer.T(keys ? "typing.unit.keys" : "typing.unit.words");
        SpeedText.Text = speed is { } s ? $"{(keys ? s : s / 5):0} {unit}" : $"– {unit}";
        SpeedChip.ToolTip = Localizer.T("pet.speedTip");
        AutomationProperties.SetName(SpeedText, $"{Localizer.T("pet.showSpeed")}: {SpeedText.Text}");
    }

    public bool IsPaused => _paused;
    public void TogglePause() { _paused = !_paused; Watch(); }
    public void SendOut() => Buddy.SendOut();
    public void Cheer(string words) => Buddy.Cheer(words);

    private void ShowLocks()
    {
        var live = _keyboard.IsRunning;
        var now = _keyboard.Locks;
        Buddy.CapsLock = live && now.Caps;
        Buddy.IsLive = live;
        Buddy.Opacity = live ? 1 : 0.55;
        Chip(CapsChip, CapsDot, CapsText, "pet.caps", now.Caps);
        Chip(NumChip, NumDot, NumText, "pet.num", now.Num);
        Chip(ScrollChip, ScrollDot, ScrollText, "pet.scroll", now.Scroll);

        void Chip(Border chip, TextBlock dot, TextBlock text, string key, bool on)
        {
            on &= live;
            dot.Text = live ? on ? "●" : "○" : "–";   // not by colour alone
            chip.SetResourceReference(Border.BackgroundProperty, on ? "AccentBg" : "CardBg");
            chip.SetResourceReference(Border.BorderBrushProperty, on ? "Accent" : "BorderStrong");
            chip.SetResourceReference(TextElement.ForegroundProperty, on ? "Accent" : "TextSecondary");
            var state = Localizer.T(_failed ? "pet.unavailable" : !live ? "pet.paused" : on ? "pet.on" : "pet.off");
            chip.ToolTip = $"{Localizer.T(key)}: {state}";
            AutomationProperties.SetName(text, (string)chip.ToolTip);
        }
    }

    private void OnCultureChanged() => Dispatcher.BeginInvoke(Watch);

    // ── trips ────────────────────────────────────────────────────────────────
    private PetTripWindow? _trip;

    private void GoOut(Trip where)
    {
        var s = SettingsStore.Load();
        _trip = new PetTripWindow(Buddy.Design, where, Math.Clamp(s.KeyWidgetScale, 0.5, 2), DesktopWindow.ScaleOf(this), () => Buddy.FeetOnScreen, DesktopWindow.WorkArea(this), Buddy.Lines, s.KeyWidgetClickThrough);
        _trip.Landed += called => { _trip = null; Buddy.ComeHome(welcome: called); };
        _trip.Show();
    }

    /// <summary>Back at once, without the flight: the widget is closed, paused or no longer shows the pet.</summary>
    private void EndTrip()
    {
        _trip?.Close();
        _trip = null;
        Buddy.ComeHome(welcome: false);
    }

    // ── window ───────────────────────────────────────────────────────────────
    private void OnDrag(object sender, MouseEventArgs e)
    {
        if (_pressedAt is not { } from) return;
        var at = e.GetPosition(this);
        var (window, scale) = (DesktopWindow.Bounds(this), DesktopWindow.ScaleOf(this));
        if (!_dragging)
        {
            // A click with a slightly unsteady hand is still a click.
            if (Math.Abs(at.X - from.X) < SystemParameters.MinimumHorizontalDragDistance && Math.Abs(at.Y - from.Y) < SystemParameters.MinimumVerticalDragDistance) return;
            _dragging = true;
            _toMiddle = new Vector(window.Width / 2 - from.X * scale, window.Height / 2 - from.Y * scale);
        }
        DesktopWindow.MoveMiddleTo(this, window.TopLeft + (Vector)at * scale + _toMiddle);
    }

    private void EndDrag()
    {
        if (_pressedAt == null) return;
        _pressedAt = null;
        ReleaseMouseCapture();
        if (!_dragging) return;
        var s = SettingsStore.Load();
        s.KeyWidgetSpot = DesktopWindow.Spot(this);
        SettingsStore.Save(s);
    }

    private void SetPinned(bool pinned)
    {
        Topmost = pinned;
        ShowPinned();
        var s = SettingsStore.Load();
        s.KeyWidgetPinned = pinned;
        SettingsStore.Save(s);
    }

    private void ShowPinned()
    {
        PinGlyph.Text = Topmost ? "\uE840" : "\uE718";
        PinGlyph.SetResourceReference(TextBlock.ForegroundProperty, Topmost ? "Accent" : "TextSecondary");
    }

    private void Place()
    {
        var s = SettingsStore.Load();
        var (middleX, middleY) = (ActualWidth / 2, ActualHeight / 2);
        DesktopWindow.Restore(this, s.KeyWidgetSpot, s.KeyWidgetLeft, s.KeyWidgetTop, mayStickOut: new Thickness(middleX, middleY, -middleX, -middleY),
            main => new Point(main.Work.Right - (ActualWidth + 24) * main.Scale, main.Work.Bottom - (ActualHeight + 12) * main.Scale));
    }

    private static DispatcherTimer OneShot(int ms, Action action)
    {
        var timer = new DispatcherTimer { Interval = TimeSpan.FromMilliseconds(ms) };
        timer.Tick += (_, _) => { timer.Stop(); action(); };
        return timer;
    }

    private void ApplyWindowStyles() => DesktopWindow.KeepInBackground(this, SettingsStore.Load().KeyWidgetClickThrough);
}
