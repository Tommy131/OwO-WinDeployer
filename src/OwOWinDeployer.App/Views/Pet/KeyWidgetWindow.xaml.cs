using System.Windows;
using System.Windows.Automation;
using System.Windows.Controls;
using System.Windows.Documents;
using System.Windows.Input;
using System.Windows.Threading;
using OwOWinDeployer.App.Services.Infra;
using OwOWinDeployer.App.Services.Sys;
using OwOWinDeployer.Core.I18n;

namespace OwOWinDeployer.App.Views.Pet;

/// <summary>The floating keyboard widget: lock-key indicators and the owl that types along. It listens to the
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
    private readonly DispatcherTimer _hideKeys, _hideTools;
    private bool _paused, _failed;
    private Point? _pressedAt;   // pointer position in the window when the button went down
    private bool _dragging, _onOwl;

    public KeyWidgetWindow()
    {
        InitializeComponent();
        _hideKeys = OneShot(1200, () => KeyChip.Visibility = Visibility.Collapsed);
        // The gap between the owl and the buttons is see-through and does not count as "over the window".
        _hideTools = OneShot(700, () => Tools.Visibility = Visibility.Collapsed);

        _showSpeed = new DispatcherTimer { Interval = TimeSpan.FromMilliseconds(600) };
        _showSpeed.Tick += (_, _) => ShowSpeed();
        SpeedChip.MouseLeftButtonDown += (_, e) => { e.Handled = true; TypingTestRequested?.Invoke(); };
        MouseRightButtonUp += (_, e) => { e.Handled = true; PanelRequested?.Invoke(); };
        _keyboard.Tapped += OnTap;
        _keyboard.Released += Owl.Release;
        _keyboard.LocksChanged += _ => ShowLocks();
        Owl.MayLeave = () => SettingsStore.Load().KeyWidgetTrips && UserPresence.MayDisturb;
        Owl.Leaving += GoOut;
        Owl.Recalled += reason => _trip?.CallHome(reason);
        PauseButton.Click += (_, _) => TogglePause();
        PinButton.Click += (_, _) => SetPinned(!Topmost);
        CloseButton.Click += (_, _) => CloseRequested?.Invoke();
        MouseEnter += (_, _) => { _hideTools.Stop(); KeyChip.Visibility = Visibility.Collapsed; Tools.Visibility = Visibility.Visible; };
        MouseLeave += (_, _) => _hideTools.Start();
        MouseLeftButtonDown += (_, e) => { (_pressedAt, _dragging, _onOwl) = (e.GetPosition(this), false, Owl.IsOwl(e.OriginalSource)); CaptureMouse(); };
        MouseMove += OnDrag;
        MouseLeftButtonUp += (_, _) => { var click = _pressedAt != null && !_dragging && _onOwl; EndDrag(); if (click) Owl.Click(); };
        LostMouseCapture += (_, _) => EndDrag();

        Topmost = SettingsStore.Load().KeyWidgetPinned;
        ShowPinned();
        SourceInitialized += (_, _) => ApplyWindowStyles();
        Loaded += (_, _) => Place();
        IsVisibleChanged += (_, _) => Listen();
        Localizer.CultureChanged += OnCultureChanged;
        Closed += (_, _) => { Localizer.CultureChanged -= OnCultureChanged; _keyboard.Dispose(); EndTrip(); _hideKeys.Stop(); _hideTools.Stop(); _showSpeed.Stop(); };
        ApplySettings();
    }

    /// <summary>Re-read the settings the user can change while the widget is on screen.</summary>
    public void ApplySettings()
    {
        var s = SettingsStore.Load();
        Owl.Visibility = s.KeyWidgetShowPet ? Visibility.Visible : Visibility.Collapsed;
        if (!s.KeyWidgetShowPet || !s.KeyWidgetTrips) EndTrip();
        // Beside the owl there is room for the buttons; without it they take the row above.
        TopRow.Height = s.KeyWidgetShowPet ? 46 : 32;
        Tools.Orientation = s.KeyWidgetShowPet ? Orientation.Vertical : Orientation.Horizontal;
        Tools.HorizontalAlignment = s.KeyWidgetShowPet ? HorizontalAlignment.Right : HorizontalAlignment.Center;
        Tools.Margin = new Thickness(0, s.KeyWidgetShowPet ? 58 : 0, 0, 0);
        SpeedChip.Visibility = s.KeyWidgetShowSpeed ? Visibility.Visible : Visibility.Collapsed;
        Zoom.ScaleX = Zoom.ScaleY = Math.Clamp(s.KeyWidgetScale, 0.5, 2);
        _keyboard.IncludeLabels = s.KeyWidgetShowKeys;
        if (!s.KeyWidgetShowKeys) { KeyText.Text = ""; KeyChip.Visibility = Visibility.Collapsed; }
        ApplyWindowStyles();
    }

    // ── keyboard ─────────────────────────────────────────────────────────────
    private void Listen()
    {
        if (IsVisible && !_paused) _failed = !_keyboard.Start();
        else { _keyboard.Stop(); Owl.ReleaseAll(); EndTrip(); }
        if (IsVisible && !_paused) _showSpeed.Start(); else _showSpeed.Stop();
        ShowSpeed();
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
        Owl.Tap(tap);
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
    public void TogglePause() { _paused = !_paused; Listen(); }
    public void SendOut() => Owl.SendOut();
    public void Cheer(string words) => Owl.Cheer(words);

    private void ShowLocks()
    {
        var live = _keyboard.IsRunning;
        var now = _keyboard.Locks;
        Owl.CapsLock = live && now.Caps;
        Owl.IsLive = live;
        Owl.Opacity = live ? 1 : 0.55;
        Chip(CapsChip, CapsText, "Caps", "pet.caps", now.Caps);
        Chip(NumChip, NumText, "Num", "pet.num", now.Num);
        Chip(ScrollChip, ScrollText, "Scroll", "pet.scroll", now.Scroll);

        void Chip(Border chip, TextBlock text, string name, string key, bool on)
        {
            on &= live;
            text.Text = $"{(live ? on ? "●" : "○" : "–")} {name}";   // not by colour alone
            chip.SetResourceReference(Border.BackgroundProperty, on ? "AccentBg" : "CardBg");
            chip.SetResourceReference(Border.BorderBrushProperty, on ? "Accent" : "BorderStrong");
            chip.SetResourceReference(TextElement.ForegroundProperty, on ? "Accent" : "TextSecondary");
            var state = Localizer.T(_failed ? "pet.unavailable" : !live ? "pet.paused" : on ? "pet.on" : "pet.off");
            chip.ToolTip = $"{Localizer.T(key)}: {state}";
            AutomationProperties.SetName(text, (string)chip.ToolTip);
        }
    }

    private void OnCultureChanged() => Dispatcher.BeginInvoke(Listen);

    // ── trips ────────────────────────────────────────────────────────────────
    private OwlTripWindow? _trip;

    private void GoOut(Trip where)
    {
        var s = SettingsStore.Load();
        var dpi = PresentationSource.FromVisual(this)?.CompositionTarget?.TransformToDevice.M11 ?? 1;
        _trip = new OwlTripWindow(where, Math.Clamp(s.KeyWidgetScale, 0.5, 2), dpi, () => Owl.FeetOnScreen, DesktopWindow.WorkArea(this), Owl.Lines, s.KeyWidgetClickThrough);
        _trip.Landed += called => { _trip = null; Owl.ComeHome(welcome: called); };
        _trip.Show();
    }

    /// <summary>Back at once, without the flight: the widget is closed, paused or no longer shows the owl.</summary>
    private void EndTrip()
    {
        _trip?.Close();
        _trip = null;
        Owl.ComeHome(welcome: false);
    }

    // ── window ───────────────────────────────────────────────────────────────
    private void OnDrag(object sender, MouseEventArgs e)
    {
        if (_pressedAt is not { } from) return;
        var at = e.GetPosition(this);
        // A click with a slightly unsteady hand is still a click.
        _dragging |= Math.Abs(at.X - from.X) >= SystemParameters.MinimumHorizontalDragDistance || Math.Abs(at.Y - from.Y) >= SystemParameters.MinimumVerticalDragDistance;
        if (!_dragging) return;
        Left += at.X - from.X;
        Top += at.Y - from.Y;
    }

    private void EndDrag()
    {
        if (_pressedAt == null) return;
        _pressedAt = null;
        ReleaseMouseCapture();
        if (!_dragging) return;
        var s = SettingsStore.Load();
        (s.KeyWidgetLeft, s.KeyWidgetTop) = (Left, Top);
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
        var area = SystemParameters.WorkArea;
        (Left, Top) = (area.Right - ActualWidth - 24, area.Bottom - ActualHeight - 12);
        if (s.KeyWidgetLeft is not { } left || s.KeyWidgetTop is not { } top) return;
        // The monitor it was on may be gone.
        var screens = new Rect(SystemParameters.VirtualScreenLeft, SystemParameters.VirtualScreenTop, SystemParameters.VirtualScreenWidth, SystemParameters.VirtualScreenHeight);
        if (screens.Contains(new Point(left + ActualWidth / 2, top + ActualHeight / 2))) (Left, Top) = (left, top);
    }

    private static DispatcherTimer OneShot(int ms, Action action)
    {
        var timer = new DispatcherTimer { Interval = TimeSpan.FromMilliseconds(ms) };
        timer.Tick += (_, _) => { timer.Stop(); action(); };
        return timer;
    }

    private void ApplyWindowStyles() => DesktopWindow.KeepInBackground(this, SettingsStore.Load().KeyWidgetClickThrough);
}
