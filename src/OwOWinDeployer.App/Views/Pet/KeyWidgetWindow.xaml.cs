using System.Runtime.InteropServices;
using System.Windows;
using System.Windows.Automation;
using System.Windows.Controls;
using System.Windows.Documents;
using System.Windows.Input;
using System.Windows.Interop;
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

        _keyboard.Tapped += OnTap;
        _keyboard.Released += Owl.Release;
        _keyboard.LocksChanged += _ => ShowLocks();
        _keyboard.LayoutChanged += ShowLayout;
        PauseButton.Click += (_, _) => { _paused = !_paused; Listen(); };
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
        Closed += (_, _) => { Localizer.CultureChanged -= OnCultureChanged; _keyboard.Dispose(); _hideKeys.Stop(); _hideTools.Stop(); };
        ApplySettings();
    }

    /// <summary>Re-read the settings the user can change while the widget is on screen.</summary>
    public void ApplySettings()
    {
        var s = SettingsStore.Load();
        // Without the owl the keyboard is worth its space only if it shows the keys.
        Owl.Visibility = s.KeyWidgetShowPet || s.KeyWidgetMapKeys ? Visibility.Visible : Visibility.Collapsed;
        Owl.ShowOwl = s.KeyWidgetShowPet;
        // Beside the owl there is room for the buttons; without it they take the row above.
        TopRow.Height = s.KeyWidgetShowPet ? 46 : 32;
        Tools.Orientation = s.KeyWidgetShowPet ? Orientation.Vertical : Orientation.Horizontal;
        Tools.HorizontalAlignment = s.KeyWidgetShowPet ? HorizontalAlignment.Right : HorizontalAlignment.Center;
        Tools.Margin = new Thickness(0, s.KeyWidgetShowPet ? 58 : 0, 0, 0);
        _keyboard.IncludeKeys = s.KeyWidgetMapKeys;
        if (!s.KeyWidgetMapKeys) Owl.ReleaseAll();
        Zoom.ScaleX = Zoom.ScaleY = Math.Clamp(s.KeyWidgetScale, 0.5, 2);
        _keyboard.IncludeLabels = s.KeyWidgetShowKeys;
        if (!s.KeyWidgetShowKeys) { KeyText.Text = ""; KeyChip.Visibility = Visibility.Collapsed; }
        ApplyWindowStyles();
    }

    // ── keyboard ─────────────────────────────────────────────────────────────
    private void Listen()
    {
        if (IsVisible && !_paused) _failed = !_keyboard.Start();
        else { _keyboard.Stop(); Owl.ReleaseAll(); }
        KeyText.Text = "";
        KeyChip.Visibility = Visibility.Collapsed;
        PauseGlyph.Text = _paused ? "\uE768" : "\uE769";
        var action = Localizer.T(_paused ? "pet.resume" : "pet.pause");
        PauseButton.ToolTip = action;
        AutomationProperties.SetName(PauseButton, action);
        ShowLocks();
        ShowLayout();
    }

    private void ShowLayout()
        => Owl.Keyboard.SetLayout(_keyboard.Layout, SettingsStore.Load().KeyWidgetIsoKeyboard || KeyMap.IsUsuallyIso(_keyboard.Layout));

    private void OnTap(KeyTap tap)
    {
        if (tap.Key == KeyMap.IsoOnlyKey && !SettingsStore.Load().KeyWidgetIsoKeyboard)
        {
            // Proof that this keyboard has the European form, whatever the language of the layout suggests.
            var s = SettingsStore.Load();
            s.KeyWidgetIsoKeyboard = true;
            SettingsStore.Save(s);
            ShowLayout();
        }
        Owl.Tap(tap.Hand, tap.Key);
        if (tap.Label == null || Tools.IsVisible) return;
        KeyText.Text = tap.Label;
        KeyChip.Visibility = Visibility.Visible;
        _hideKeys.Stop();
        _hideKeys.Start();
    }

    private void ShowLocks()
    {
        var live = _keyboard.IsRunning;
        var now = _keyboard.Locks;
        Owl.CapsLock = live && now.Caps;
        Owl.Keyboard.SetCapsLock(live && now.Caps);
        Owl.WatchPointer = live;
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

    private const int GwlExStyle = -20, WsExTransparent = 0x20, WsExToolWindow = 0x80, WsExNoActivate = 0x08000000;

    private void ApplyWindowStyles()
    {
        var hwnd = new WindowInteropHelper(this).Handle;
        if (hwnd == IntPtr.Zero) return;   // called again once the window exists
        var style = GetWindowLong(hwnd, GwlExStyle) | WsExToolWindow | WsExNoActivate;
        style = SettingsStore.Load().KeyWidgetClickThrough ? style | WsExTransparent : style & ~WsExTransparent;
        SetWindowLong(hwnd, GwlExStyle, style);
    }

    [DllImport("user32.dll", SetLastError = true)] private static extern int GetWindowLong(IntPtr hwnd, int index);
    [DllImport("user32.dll", SetLastError = true)] private static extern int SetWindowLong(IntPtr hwnd, int index, int value);
}
