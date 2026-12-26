using System.Windows;
using System.Windows.Controls;
using System.Windows.Controls.Primitives;
using System.Windows.Documents;
using System.Windows.Input;
using System.Windows.Media;
using System.Windows.Media.Animation;
using System.Windows.Media.Effects;
using System.Windows.Threading;
using OwOWinDeployer.App.Services;
using OwOWinDeployer.App.ViewModels;
using OwOWinDeployer.Core.I18n;

namespace OwOWinDeployer.App.Views.Terminal;

public partial class TerminalView : UserControl
{
    private TerminalViewModel? _vm;
    private bool _wired;
    private Storyboard? _flicker;
    private bool _composing;   // the input method holds unfinished text in the hidden box

    public TerminalView()
    {
        InitializeComponent();
        Surface.CursorCellChanged += PlaceIme;
        // A Border does not cut its content to its rounded corners.
        Screen.SizeChanged += (_, e) =>
        {
            var radius = Host.CornerRadius.TopLeft - 1;
            Screen.Clip = new RectangleGeometry(new Rect(e.NewSize), radius, radius);
        };
        Loaded += OnLoaded;
        Unloaded += OnUnloaded;
    }

    private void OnLoaded(object? sender, RoutedEventArgs e)
    {
        if (DataContext is not TerminalViewModel vm) return;
        _vm = vm;
        if (!_wired)
        {
            _wired = true;
            // The surface is part of this view instance (wire once): route input/resize to whichever session
            // is currently active — sessions persist in the background regardless of which tab is shown.
            Surface.Send += s => _vm?.ActiveSession?.Send(s);
            Surface.ViewportChanged += (c, r) => _vm?.ActiveSession?.SetViewport(c, r);

            // Keyboard + IME text is captured by the hidden Ime TextBox (a bare FrameworkElement can't host an
            // IME composition, so CJK never commits to the surface). Committed text (regular typing or an IME
            // commit) flows through TextChanged; special keys are translated to VT sequences by the surface.
            Surface.FocusRequested += () => Ime.Focus();
            Surface.LeaveFocusRequested += () => SessionPicker.Focus();
            BuildSurfaceMenu();
            Ime.GotKeyboardFocus += (_, _) => Surface.InputFocused = true;
            Ime.LostKeyboardFocus += (_, _) => Surface.InputFocused = false;
            Ime.PreviewKeyDown += (_, e) => Surface.HandleKey(e);
            // While an input method composes, the text changes with every key; TextInput says that it is final
            // (or, with nothing left, that it was cancelled).
            TextCompositionManager.AddPreviewTextInputStartHandler(Ime,
                (_, e) => SetComposing(e.TextComposition is FrameworkTextComposition));
            Ime.AddHandler(TextCompositionManager.TextInputEvent,
                new TextCompositionEventHandler((_, _) => { SetComposing(false); FlushIme(); }), handledEventsToo: true);
            Ime.TextChanged += (_, _) => FlushIme();
            Ime.SizeChanged += (_, _) => PlaceIme();
        }
        // The VM outlives the view, so (un)subscribe its events per load to avoid leaks / duplicates.
        vm.ActiveChanged -= OnActiveChanged;
        vm.ActiveChanged += OnActiveChanged;
        TerminalFx.Changed -= OnFxChanged;
        TerminalFx.Changed += OnFxChanged;

        vm.EnsureInitialSession();               // first visit: open the default shell
        BindActiveSurface();
        ApplyFx();
        // Start/resize the active PTY once layout has given the surface its real size, so the shell initializes
        // at the right width (a start-at-80-then-resize desyncs PSReadLine's line wrapping).
        Dispatcher.BeginInvoke(DispatcherPriority.Background, new Action(() =>
        {
            if (_vm?.ActiveSession != null) { Surface.ReportSize(); Ime.Focus(); }
        }));
    }

    private void OnUnloaded(object? sender, RoutedEventArgs e)
    {
        TerminalFx.Changed -= OnFxChanged;
        if (_boundSession != null) { _boundSession.FocusRequested -= OnSessionFocusRequested; _boundSession = null; }
        if (_vm != null) _vm.ActiveChanged -= OnActiveChanged;
    }

    /// <summary>Active session swapped (or its PTY restarted): re-bind the surface to its screen and resize
    /// that PTY to the current surface size.</summary>
    private void OnActiveChanged()
        => Dispatcher.BeginInvoke(new Action(() =>
        {
            BindActiveSurface();
            if (_vm?.ActiveSession != null) { Surface.ReportSize(); Ime.Focus(); }
        }));

    /// <summary>The input method opens its window at the hidden box, so the box goes to the terminal cursor.
    /// A composition near the right edge moves to the left, to stay inside the terminal.</summary>
    private void PlaceIme()
    {
        var cell = Surface.CursorCell;
        var right = Surface.ActualWidth - TerminalSurface.Inset;
        Ime.MaxWidth = Math.Max(1, right - TerminalSurface.Inset);
        Canvas.SetLeft(Ime, Math.Max(TerminalSurface.Inset, Math.Min(cell.X, right - Ime.ActualWidth)));
        Canvas.SetTop(Ime, cell.Y);
        if (cell.Height > 0) Ime.Height = cell.Height;
    }

    /// <summary>Show the hidden box in the terminal's colours while the input method composes in it.</summary>
    private void SetComposing(bool composing)
    {
        _composing = composing;
        if (composing)
        {
            Ime.Foreground = Ime.CaretBrush = new SolidColorBrush(Surface.DefaultFg);
            Ime.Background = new SolidColorBrush(Surface.DefaultBg);
        }
        Ime.Width = composing ? double.NaN : 1;
        Ime.Opacity = composing ? 1 : 0;
        PlaceIme();
    }

    /// <summary>Forward the box's finished text — regular typing or a composed CJK string — to the shell, then
    /// clear the box (which re-enters here with empty text; guarded).</summary>
    private void FlushIme()
    {
        if (_composing || Ime.Text.Length == 0) return;
        Surface.SendText(Ime.Text);
        Ime.Clear();
    }

    private TerminalSessionViewModel? _boundSession;

    private void BindActiveSurface()
    {
        if (_boundSession != null) _boundSession.FocusRequested -= OnSessionFocusRequested;
        var active = _vm?.ActiveSession;
        _boundSession = active;
        if (active != null)
        {
            active.FocusRequested += OnSessionFocusRequested;
            Surface.SetScreen(active.Screen);
        }
        EmptyHint.Visibility = active == null ? Visibility.Visible : Visibility.Collapsed;
        Surface.Visibility = active == null ? Visibility.Hidden : Visibility.Visible;
    }

    private void OnSessionFocusRequested()
        => Dispatcher.BeginInvoke(new Action(() => Ime.Focus()));

    private void BuildSurfaceMenu()
    {
        var menu = new ContextMenu { Style = TryFindResource("ThemedContextMenu") as Style };
        var copy = new MenuItem { Header = Localizer.T("term.menu.copy"), Style = TryFindResource("ThemedMenuItem") as Style };
        copy.Click += (_, _) => Surface.CopySelection();
        var paste = new MenuItem { Header = Localizer.T("term.menu.paste"), Style = TryFindResource("ThemedMenuItem") as Style };
        paste.Click += (_, _) => Surface.PasteFromClipboard();
        var all = new MenuItem { Header = Localizer.T("term.menu.selectAll"), Style = TryFindResource("ThemedMenuItem") as Style };
        all.Click += (_, _) => Surface.SelectAll();
        menu.Opened += (_, _) => copy.IsEnabled = Surface.HasSelection;
        menu.Items.Add(copy);
        menu.Items.Add(paste);
        menu.Items.Add(all);
        Surface.ContextMenu = menu;
    }

    /// <summary>The 新建 button: a themed dropdown of the shells detected on this machine.</summary>
    private void OnNewSessionClick(object sender, RoutedEventArgs e)
    {
        if (_vm == null || sender is not Button btn) return;
        var menu = new ContextMenu
        {
            Style = TryFindResource("ThemedContextMenu") as Style,
            PlacementTarget = btn,
            Placement = PlacementMode.Bottom,
        };
        foreach (var shell in _vm.AvailableShells)
        {
            var item = new MenuItem { Header = shell.Name, Style = TryFindResource("ThemedMenuItem") as Style };
            if (ShellCatalog.IconFor(shell) is { } icon)
                item.Icon = new Image { Source = icon, Width = 16, Height = 16 };
            var captured = shell;
            item.Click += (_, _) => _vm?.NewSessionCommand.Execute(captured);
            menu.Items.Add(item);
        }
        if (menu.Items.Count == 0)
            menu.Items.Add(new MenuItem { Header = Localizer.T("term.menu.none"), IsEnabled = false, Style = TryFindResource("ThemedMenuItem") as Style });
        menu.IsOpen = true;
    }

    private void OnFxChanged() => Dispatcher.BeginInvoke(new Action(ApplyFx));

    private void ApplyFx()
    {
        var hacker = TerminalFx.Hacker;
        var crt = TerminalFx.Crt;
        var rain = TerminalFx.CodeRain;

        // ── hacker palette: green phosphor text + black panel + green glow ──
        Surface.Hacker = hacker;
        // The glow ends at the edge of the box, so with the large corners of the Clear look it would show as green squares.
        Host.Effect = hacker && ThemeManager.Style == UiStyle.Classic
            ? new DropShadowEffect { Color = Color.FromRgb(0x2E, 0xFF, 0x6A), BlurRadius = 24, ShadowDepth = 0, Opacity = 0.6 }
            : null;
        Host.Background = hacker
            ? new SolidColorBrush(Color.FromRgb(0x05, 0x09, 0x05))
            : TryFindResource("CardBg") as Brush ?? new SolidColorBrush(Color.FromRgb(0x1E, 0x1E, 0x1E));

        // ── background code-rain (transparent surface so it shows through empty cells) ──
        Surface.TransparentBg = rain;
        Rain.Visibility = rain ? Visibility.Visible : Visibility.Collapsed;
        Rain.Opacity = TerminalFx.CodeOpacity;
        Rain.Speed = TerminalFx.Speed;
        if (rain) Rain.Start(); else Rain.Stop();

        // ── CRT: scanlines + panel flicker ──
        Scanlines.Visibility = crt ? Visibility.Visible : Visibility.Collapsed;
        if (crt) StartFlicker(); else StopFlicker();
    }

    private void StartFlicker()
    {
        if (_flicker == null)
        {
            var anim = new DoubleAnimationUsingKeyFrames { RepeatBehavior = RepeatBehavior.Forever };
            anim.KeyFrames.Add(new LinearDoubleKeyFrame(1.00, KeyTime.FromTimeSpan(TimeSpan.Zero)));
            anim.KeyFrames.Add(new LinearDoubleKeyFrame(0.90, KeyTime.FromTimeSpan(TimeSpan.FromMilliseconds(120))));
            anim.KeyFrames.Add(new LinearDoubleKeyFrame(1.00, KeyTime.FromTimeSpan(TimeSpan.FromMilliseconds(240))));
            anim.KeyFrames.Add(new LinearDoubleKeyFrame(0.97, KeyTime.FromTimeSpan(TimeSpan.FromMilliseconds(900))));
            anim.KeyFrames.Add(new LinearDoubleKeyFrame(1.00, KeyTime.FromTimeSpan(TimeSpan.FromMilliseconds(2600))));
            Storyboard.SetTarget(anim, Host);
            Storyboard.SetTargetProperty(anim, new PropertyPath(OpacityProperty));
            _flicker = new Storyboard();
            _flicker.Children.Add(anim);
        }
        _flicker.Begin();
    }

    private void StopFlicker()
    {
        _flicker?.Stop();
        Host.Opacity = 1.0;
    }
}
