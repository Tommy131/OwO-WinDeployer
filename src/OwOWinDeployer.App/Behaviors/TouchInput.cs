using System.Windows;
using System.Windows.Automation.Peers;
using System.Windows.Automation.Provider;
using System.Windows.Controls;
using System.Windows.Controls.Primitives;
using System.Windows.Documents;
using System.Windows.Input;
using System.Windows.Interop;
using System.Windows.Media;
using System.Windows.Threading;
using Windows.UI.ViewManagement;

namespace OwOWinDeployer.App.Behaviors;

/// <summary>Touch for all windows, set up once. Nothing here reacts to a mouse, except that using one ends touch mode.</summary>
public static class TouchInput
{
    /// <summary>A long press on an element with its own menu that WPF's context menu does not cover.</summary>
    public static readonly RoutedEvent LongPressEvent = EventManager.RegisterRoutedEvent("LongPress", RoutingStrategy.Bubble, typeof(RoutedEventHandler), typeof(TouchInput));

    /// <summary>The element drags with the finger itself; the page around it does not pan.</summary>
    public static readonly DependencyProperty OwnDragProperty = DependencyProperty.RegisterAttached(
        "OwnDrag", typeof(bool), typeof(TouchInput), new PropertyMetadata(false, OnOwnDrag));
    public static void SetOwnDrag(DependencyObject d, bool value) => d.SetValue(OwnDragProperty, value);
    public static bool GetOwnDrag(DependencyObject d) => (bool)d.GetValue(OwnDragProperty);

    private static void OnOwnDrag(DependencyObject d, DependencyPropertyChangedEventArgs e)
    {
        if (d is not UIElement element || e.NewValue is not true) return;
        element.IsManipulationEnabled = true;
        // Given up at once, the touch arrives as mouse events, which these elements already understand.
        element.ManipulationStarting += (_, args) => { args.Cancel(); args.Handled = true; };
        Stylus.SetIsPressAndHoldEnabled(element, false);
        Stylus.SetIsFlicksEnabled(element, false);
    }

    private static bool _registered;

    public static void Register()
    {
        if (_registered) return;
        _registered = true;
        Watch(UIElement.PreviewTouchDownEvent, new EventHandler<TouchEventArgs>(OnDown));
        Watch(UIElement.PreviewTouchMoveEvent, new EventHandler<TouchEventArgs>(OnMove));
        Watch(UIElement.PreviewTouchUpEvent, new EventHandler<TouchEventArgs>(OnUp));
        Watch(UIElement.PreviewMouseRightButtonUpEvent, new MouseButtonEventHandler((_, e) => _rightClicked |= e.StylusDevice != null));
        Watch(UIElement.PreviewMouseDownEvent, new MouseButtonEventHandler((_, e) => { if (e.StylusDevice == null && !_raising) SetTouch(false); }));
        Watch(UIElement.PreviewMouseWheelEvent, new MouseWheelEventHandler((_, _) => SetTouch(false)));
        Watch(UIElement.PreviewMouseMoveEvent, new MouseEventHandler(OnMouse));
        EventManager.RegisterClassHandler(typeof(ScrollViewer), ScrollViewer.ScrollChangedEvent,
            new ScrollChangedEventHandler((_, e) => { if (e.VerticalChange != 0 || e.HorizontalChange != 0) _scrolledAt = DateTime.UtcNow; }));
        EventManager.RegisterClassHandler(typeof(ScrollViewer), UIElement.ManipulationStartedEvent,
            new EventHandler<ManipulationStartedEventArgs>((_, _) => _taken = default), handledEventsToo: true);
        EventManager.RegisterClassHandler(typeof(ScrollViewer), UIElement.ManipulationBoundaryFeedbackEvent,
            new EventHandler<ManipulationBoundaryFeedbackEventArgs>(OnEnd));
        // A ScrollViewer measures the finger against itself. When the page around takes over, the inner one moves under
        // the finger, and the two would pull each other back and forth; against the window nothing moves.
        Watch(UIElement.ManipulationStartingEvent, new EventHandler<ManipulationStartingEventArgs>((window, e) =>
        {
            if (e.OriginalSource is ScrollViewer && ReferenceEquals(e.ManipulationContainer, e.OriginalSource)) e.ManipulationContainer = (IInputElement)window!;
        }));
        // Unhandled, WPF shakes the whole window at the end of a list.
        EventManager.RegisterClassHandler(typeof(Window), UIElement.ManipulationBoundaryFeedbackEvent,
            new EventHandler<ManipulationBoundaryFeedbackEventArgs>((_, e) => e.Handled = true));

        static void Watch(RoutedEvent routed, Delegate handler) => EventManager.RegisterClassHandler(typeof(Window), routed, handler, handledEventsToo: true);
    }

    // ── nested scrolling ─────────────────────────────────────────────────────
    private static Vector _taken;   // of the overshoot of the inner area, already given to an outer one

    private static void OnEnd(object? sender, ManipulationBoundaryFeedbackEventArgs e)
    {
        // Item-wise scrolling counts in items, not in pixels.
        if (sender is not ScrollViewer outer || ReferenceEquals(sender, e.OriginalSource) || outer.CanContentScroll) return;
        var over = e.BoundaryFeedback.Translation;
        var x = TouchGestures.HandOver(over.X, _taken.X, outer.HorizontalOffset, outer.ScrollableWidth);
        var y = TouchGestures.HandOver(over.Y, _taken.Y, outer.VerticalOffset, outer.ScrollableHeight);
        if (x == 0 && y == 0) return;
        _taken = over;
        if (x != 0) outer.ScrollToHorizontalOffset(outer.HorizontalOffset - x);
        if (y != 0) outer.ScrollToVerticalOffset(outer.VerticalOffset - y);
        e.Handled = true;
    }

    // ── touch mode ───────────────────────────────────────────────────────────
    private static bool _touch;
    private static Point? _cursor;   // where the finger left the pointer of Windows

    /// <summary>After touch input rows are tall enough for a finger; the next use of a mouse takes that back.</summary>
    private static void SetTouch(bool on)
    {
        if (_touch == on || Application.Current is not { } app) return;
        _touch = on;
        if (on) app.Resources["Touch.Row"] = TouchGestures.Finger;
        else app.Resources.Remove("Touch.Row");
    }

    private static void OnMouse(object sender, MouseEventArgs e)
    {
        // WPF also raises a move when only the page changed under a resting pointer.
        if (_touch && e.StylusDevice == null && _cursor is { } rest && Services.Sys.UserPresence.Pointer is { } now && (now - rest).Length > TouchGestures.Slop) SetTouch(false);
    }

    // ── press ────────────────────────────────────────────────────────────────
    private static Point _from;
    private static DateTime _since, _scrolledAt;
    private static double _farthest;
    private static int _finger = -1;
    private static bool _stopsScrolling, _rightClicked, _raising;
    private static ToolTip? _tip;

    private static void OnDown(object? sender, TouchEventArgs e)
    {
        if (sender is not Window window) return;
        SetTouch(true);
        Keyboard(window);
        CloseTip();
        _cursor = Services.Sys.UserPresence.Pointer;
        if (_finger >= 0) return;
        (_finger, _from, _since, _farthest, _rightClicked) = (e.TouchDevice.Id, e.GetTouchPoint(window).Position, DateTime.UtcNow, 0, false);
        _stopsScrolling = _since - _scrolledAt < TimeSpan.FromMilliseconds(250);
    }

    private static void OnMove(object? sender, TouchEventArgs e)
    {
        if (sender is Window window && e.TouchDevice.Id == _finger) _farthest = Math.Max(_farthest, (e.GetTouchPoint(window).Position - _from).Length);
    }

    private static void OnUp(object? sender, TouchEventArgs e)
    {
        if (sender is not Window window || e.TouchDevice.Id != _finger) return;
        _finger = -1;
        _cursor = Services.Sys.UserPresence.Pointer;
        var at = _from;
        switch (TouchGestures.Judge(_farthest, DateTime.UtcNow - _since))
        {
            // Later: what Windows itself does with the press comes first.
            case TouchGestures.Press.LongPress: window.Dispatcher.BeginInvoke(DispatcherPriority.Background, () => LongPress(window, at)); break;
            case TouchGestures.Press.Tap when !_stopsScrolling: window.Dispatcher.BeginInvoke(DispatcherPriority.Background, () => TapBeside(window, at)); break;
        }
    }

    private static void LongPress(Window window, Point at)
    {
        if (_rightClicked || window.InputHitTest(at) is not { } hit) return;
        var own = new RoutedEventArgs(LongPressEvent);
        hit.RaiseEvent(own);
        if (own.Handled) return;
        if (RightClick(hit)) return;
        foreach (var element in Upwards(hit as DependencyObject))
        {
            if (element is not FrameworkElement { ContextMenu: { } menu } owner || !ContextMenuService.GetIsEnabled(owner)) continue;
            menu.PlacementTarget = owner;
            menu.Placement = PlacementMode.MousePoint;
            menu.IsOpen = true;
            return;
        }
        // What only a hovering mouse would show.
        foreach (var element in Upwards(VisualTreeHelper.HitTest(window, at)?.VisualHit))
        {
            if (ToolTipService.GetToolTip(element) is not { } content || element is not UIElement target) continue;
            _tip = content as ToolTip ?? new ToolTip { Content = content, DataContext = (element as FrameworkElement)?.DataContext };
            _tip.PlacementTarget = target;
            _tip.Placement = PlacementMode.Top;
            _tip.IsOpen = true;
            var shown = _tip;
            var timer = new DispatcherTimer { Interval = TimeSpan.FromSeconds(5) };
            timer.Tick += (_, _) => { timer.Stop(); shown.IsOpen = false; };
            timer.Start();
            return;
        }
    }

    /// <summary>The events of a right click, for code that listens to them. True when something took it.</summary>
    private static bool RightClick(IInputElement hit)
    {
        _raising = true;   // made here: no sign that a mouse is in use
        try
        {
            foreach (var routed in new[] { UIElement.PreviewMouseDownEvent, UIElement.MouseDownEvent, UIElement.PreviewMouseUpEvent, UIElement.MouseUpEvent })
            {
                var right = new MouseButtonEventArgs(Mouse.PrimaryDevice, Environment.TickCount, MouseButton.Right) { RoutedEvent = routed };
                hit.RaiseEvent(right);
                if (right.Handled && routed == UIElement.MouseUpEvent) return true;
            }
            return false;
        }
        finally { _raising = false; }
    }

    private static void CloseTip()
    {
        if (_tip != null) _tip.IsOpen = false;
        _tip = null;
    }

    // ── a finger beside a small button ───────────────────────────────────────
    private static bool TakesInput(DependencyObject e) => e is ButtonBase or ListBoxItem or DataGridCell or TextBoxBase or PasswordBox or ComboBox
        or Slider or ScrollBar or Thumb or Hyperlink or MenuItem || e is FrameworkElement f && f.Cursor == Cursors.Hand
        || e is Views.Terminal.TerminalSurface or Views.Pet.DeskPet or Views.Pet.PetCarousel;

    private static void TapBeside(Window window, Point at)
    {
        if (window.InputHitTest(at) is not DependencyObject hit || Upwards(hit).Any(TakesInput)) return;
        var near = new List<FrameworkElement>();
        for (var x = -2; x <= 2; x++)
            for (var y = -2; y <= 2; y++)
                if (window.InputHitTest(at + new Vector(x, y) * (TouchGestures.Finger / 4)) is DependencyObject there
                    && Upwards(there).FirstOrDefault(e => e is ButtonBase or ComboBox or TextBoxBase or PasswordBox) is FrameworkElement { IsEnabled: true } control
                    && !near.Contains(control))
                    near.Add(control);
        var picked = TouchGestures.Pick(at, near.Select(c => c.TransformToAncestor(window).TransformBounds(new Rect(c.RenderSize))).ToList());
        if (picked >= 0) Activate(near[picked]);
    }

    private static void Activate(FrameworkElement control)
    {
        control.Focus();
        if (control is ComboBox box) { box.IsDropDownOpen = true; return; }
        if (control is not ButtonBase) return;
        var peer = UIElementAutomationPeer.CreatePeerForElement(control);
        if (peer?.GetPattern(PatternInterface.Invoke) is IInvokeProvider invoke) invoke.Invoke();
        else if (peer?.GetPattern(PatternInterface.Toggle) is IToggleProvider toggle) toggle.Toggle();
        else if (peer?.GetPattern(PatternInterface.SelectionItem) is ISelectionItemProvider choose) choose.Select();
    }

    private static IEnumerable<DependencyObject> Upwards(DependencyObject? at)
    {
        for (; at != null; at = at is Visual ? VisualTreeHelper.GetParent(at) ?? LogicalTreeHelper.GetParent(at) : LogicalTreeHelper.GetParent(at))
            yield return at;
    }

    // ── on-screen keyboard ───────────────────────────────────────────────────
    // WPF shows the keyboard by itself when a text field is touched, but leaves the page where it is.
    private static readonly System.Runtime.CompilerServices.ConditionalWeakTable<Window, InputPane> Panes = new();

    private static void Keyboard(Window window)
    {
        if (Panes.TryGetValue(window, out _)) return;
        try
        {
            var pane = InputPaneInterop.GetForWindow(new WindowInteropHelper(window).Handle);
            Panes.Add(window, pane);
            var height = 0.0;
            Transform? moved = null;
            void Restore()
            {
                if (moved == null || window.Content is not UIElement content) return;
                content.RenderTransform = moved;
                moved = null;
            }
            void Reveal()
            {
                Restore();
                if (height <= 0 || System.Windows.Input.Keyboard.FocusedElement is not FrameworkElement field || field is not (TextBoxBase or PasswordBox)
                    || Window.GetWindow(field) != window || window.Content is not UIElement content) return;
                var scale = VisualTreeHelper.GetDpi(window).DpiScaleY;
                var screen = System.Windows.Forms.Screen.FromHandle(new WindowInteropHelper(window).Handle).Bounds.Bottom;
                double Covered() => TouchGestures.Covered(field.PointToScreen(new Point(0, field.ActualHeight)).Y / scale, screen / scale, height);
                foreach (var scroller in Upwards(field).OfType<ScrollViewer>().Where(s => s.ScrollableHeight > s.VerticalOffset && !s.CanContentScroll))
                {
                    if (Covered() <= 0) return;
                    scroller.ScrollToVerticalOffset(scroller.VerticalOffset + Covered());
                    scroller.UpdateLayout();
                }
                if (Covered() is var rest && rest <= 0) return;
                moved = content.RenderTransform;
                content.RenderTransform = new TranslateTransform(0, -rest);
            }
            pane.Showing += (_, args) => { args.EnsuredFocusedElementInView = true; var h = args.OccludedRect.Height; window.Dispatcher.BeginInvoke(() => { height = h; Reveal(); }); };
            pane.Hiding += (_, _) => window.Dispatcher.BeginInvoke(() => { height = 0; Restore(); });
            window.AddHandler(System.Windows.Input.Keyboard.GotKeyboardFocusEvent, new KeyboardFocusChangedEventHandler((_, _) => { if (height > 0) window.Dispatcher.BeginInvoke(DispatcherPriority.Loaded, Reveal); }));
        }
        catch (Exception ex) when (ex is System.Runtime.InteropServices.COMException or InvalidCastException or ArgumentException)
        {
            // No on-screen keyboard to make way for.
        }
    }
}
