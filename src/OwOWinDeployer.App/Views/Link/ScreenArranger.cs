using System.Windows;
using System.Windows.Automation.Peers;
using System.Windows.Controls;
using System.Windows.Data;
using System.Windows.Input;
using System.Windows.Media;
using System.Windows.Media.Animation;
using System.Windows.Shapes;
using System.Windows.Threading;
using OwOWinDeployer.App.Behaviors;
using OwOWinDeployer.App.Services.Link.Input;

namespace OwOWinDeployer.App.Views.Link;

public sealed class ScreenArranger : Canvas
{
    public static readonly DependencyProperty EdgeProperty = DependencyProperty.Register(
        nameof(Edge), typeof(InputEdge), typeof(ScreenArranger), new PropertyMetadata(InputEdge.Right, EdgeChanged));
    public static readonly DependencyProperty PeerNameProperty = DependencyProperty.Register(
        nameof(PeerName), typeof(string), typeof(ScreenArranger));
    public static readonly DependencyProperty MoveCommandProperty = DependencyProperty.Register(
        nameof(MoveCommand), typeof(ICommand), typeof(ScreenArranger));

    public InputEdge Edge { get => (InputEdge)GetValue(EdgeProperty); set => SetValue(EdgeProperty, value); }
    public string PeerName { get => (string)GetValue(PeerNameProperty); set => SetValue(PeerNameProperty, value); }
    public ICommand? MoveCommand { get => (ICommand?)GetValue(MoveCommandProperty); set => SetValue(MoveCommandProperty, value); }

    private readonly Border _local, _peer;
    private readonly Rectangle _target = new() { StrokeThickness = 1.5, StrokeDashArray = [3, 2], IsHitTestVisible = false };
    private readonly Line _seam = new() { StrokeThickness = 2, IsHitTestVisible = false };
    private readonly TranslateTransform _slide = new();
    private readonly ScreenArrangement _arrangement = new();
    private readonly DispatcherTimer _hold = new() { Interval = TimeSpan.FromMilliseconds(400) };
    private TouchDevice? _touch;
    private bool _held, _selected;
    private Point _press, _peerAt;
    private Point? _dropFrom;
    private Vector _grab;
    private double _width;
    private const double ScreenHeight = 60;

    public ScreenArranger()
    {
        Height = 200;
        Focusable = true;
        Background = Brushes.Transparent;
        ClipToBounds = true;
        TouchInput.SetOwnDrag(this, true);
        AddHandler(TouchInput.LongPressEvent, new RoutedEventHandler((_, e) => e.Handled = true));

        var localName = new TextBlock();
        localName.SetResourceReference(TextBlock.TextProperty, "S.input.thisComputer");
        var peerName = new TextBlock();
        peerName.SetBinding(TextBlock.TextProperty, new Binding(nameof(PeerName)) { Source = this });
        _local = CreateScreen(localName);
        _peer = CreateScreen(peerName);
        _peer.Cursor = Cursors.SizeAll;
        _peer.RenderTransform = _slide;
        _target.SetResourceReference(Shape.StrokeProperty, "Accent");
        _seam.SetResourceReference(Shape.StrokeProperty, "Accent");
        Children.Add(_local);
        Children.Add(_target);
        Children.Add(_peer);
        Children.Add(_seam);

        _hold.Tick += (_, _) => { _hold.Stop(); Track(_press); };
        SizeChanged += (_, _) => { End(false); LayoutScreens(); };
        IsVisibleChanged += (_, _) => { if (!IsVisible) End(false); };
        Unloaded += (_, _) => End(false);
    }

    private static Border CreateScreen(TextBlock label)
    {
        label.TextTrimming = TextTrimming.CharacterEllipsis;
        label.TextAlignment = TextAlignment.Center;
        label.VerticalAlignment = VerticalAlignment.Center;
        label.Margin = new Thickness(5, 0, 5, 0);
        label.SetResourceReference(TextBlock.ForegroundProperty, "TextPrimary");
        var screen = new Border { Child = label, BorderThickness = new Thickness(1) };
        screen.SetResourceReference(Border.CornerRadiusProperty, "R.8");
        screen.SetResourceReference(Border.BackgroundProperty, "MiniBg");
        screen.SetResourceReference(Border.BorderBrushProperty, "BorderStrong");
        return screen;
    }

    protected override AutomationPeer OnCreateAutomationPeer() => new FrameworkElementAutomationPeer(this);

    private static void EdgeChanged(DependencyObject sender, DependencyPropertyChangedEventArgs e)
    {
        var control = (ScreenArranger)sender;
        if (!control._held)
        {
            if (control._dropFrom is { } from) control.SlideToEdge(from);
            else control.LayoutScreens();
        }
        // The localized name binding is refreshed by the same view model notification.
        control.Dispatcher.InvokeAsync(() =>
        {
            if (control.IsVisible && AutomationPeer.ListenerExists(AutomationEvents.LiveRegionChanged))
                UIElementAutomationPeer.CreatePeerForElement(control)?.RaiseAutomationEvent(AutomationEvents.LiveRegionChanged);
        }, DispatcherPriority.Loaded);
    }

    private Point CenterScreen => new((ActualWidth - _width) / 2, (ActualHeight - ScreenHeight) / 2);

    private Point Slot(InputEdge edge) => CenterScreen + (edge switch
    {
        InputEdge.Left => new Vector(-_width, 0),
        InputEdge.Top => new Vector(0, -ScreenHeight),
        InputEdge.Bottom => new Vector(0, ScreenHeight),
        _ => new Vector(_width, 0),
    });

    private void LayoutScreens()
    {
        _width = Math.Clamp((ActualWidth - 12) / 3, 0, 140);
        _slide.BeginAnimation(TranslateTransform.XProperty, null);
        _slide.BeginAnimation(TranslateTransform.YProperty, null);
        foreach (var screen in new FrameworkElement[] { _local, _peer, _target })
        {
            screen.Width = _width;
            screen.Height = ScreenHeight;
        }
        Place(_local, CenterScreen);
        _peerAt = Slot(Edge);
        Place(_peer, _peerAt);
        _target.Visibility = Visibility.Collapsed;
        DrawSeam(Edge);
    }

    private static void Place(UIElement screen, Point at)
    {
        SetLeft(screen, at.X);
        SetTop(screen, at.Y);
    }

    private void DrawSeam(InputEdge edge)
    {
        var at = CenterScreen;
        var vertical = InputDesktop.Vertical(edge);
        _seam.X1 = at.X + (edge == InputEdge.Right ? _width : 0);
        _seam.Y1 = at.Y + (edge == InputEdge.Bottom ? ScreenHeight : 0);
        _seam.X2 = _seam.X1 + (vertical ? 0 : _width);
        _seam.Y2 = _seam.Y1 + (vertical ? ScreenHeight : 0);
    }

    private bool OverPeer(Point point) => new Rect(_peer.RenderSize).Contains(point);

    private void Select()
    {
        _selected = true;
        _peer.BorderThickness = new Thickness(2);
        _peer.SetResourceReference(Border.BorderBrushProperty, "Accent");
    }

    private void Begin(Point at)
    {
        _held = true;
        _dropFrom = null;
        _press = at;
        // A new grab can start while the previous release is still sliding.
        _peerAt += new Vector(_slide.X, _slide.Y);
        _slide.BeginAnimation(TranslateTransform.XProperty, null);
        _slide.BeginAnimation(TranslateTransform.YProperty, null);
        Place(_peer, _peerAt);
        _grab = at - _peerAt;
        Select();
        Focus();
    }

    private void Track(Point at)
    {
        if (_width <= 0) return;
        _peerAt = at - _grab;
        Place(_peer, _peerAt);
        var delta = _peerAt - CenterScreen;
        var edge = _arrangement.Preview(delta.X, delta.Y, _width, ScreenHeight);
        Place(_target, Slot(edge));
        _target.Visibility = Visibility.Visible;
        DrawSeam(edge);
    }

    private void End(bool drop)
    {
        if (!_held) return;
        _held = false;
        _hold.Stop();
        var from = _peerAt;
        var edge = _arrangement.Finish(drop);
        var touch = _touch;
        _touch = null;
        if (touch?.Captured == this) touch.Capture(null);
        if (IsMouseCaptured) ReleaseMouseCapture();
        if (edge is { } destination && destination != Edge && MoveCommand is { } command && command.CanExecute(destination))
        {
            // The input controller applies the new edge on its own thread.
            _dropFrom = from;
            _target.Visibility = Visibility.Collapsed;
            command.Execute(destination);
        }
        else if (edge.HasValue) SlideToEdge(from);
        else LayoutScreens();
    }

    private void SlideToEdge(Point from)
    {
        _dropFrom = null;
        LayoutScreens();
        if (!SystemParameters.ClientAreaAnimation) return;
        var offset = from - _peerAt;
        var time = TimeSpan.FromMilliseconds(150);
        _slide.BeginAnimation(TranslateTransform.XProperty, new DoubleAnimation(offset.X, 0, time));
        _slide.BeginAnimation(TranslateTransform.YProperty, new DoubleAnimation(offset.Y, 0, time));
    }

    private void Move(InputEdge edge)
    {
        if (edge != Edge && MoveCommand is { } command && command.CanExecute(edge)) command.Execute(edge);
    }

    protected override void OnPreviewMouseLeftButtonDown(MouseButtonEventArgs e)
    {
        if (_held || !OverPeer(e.GetPosition(_peer)) || !CaptureMouse()) return;
        Begin(e.GetPosition(this));
        e.Handled = true;
    }

    protected override void OnPreviewMouseMove(MouseEventArgs e)
    {
        if (!_held || _touch != null) return;
        var at = e.GetPosition(this);
        if (_arrangement.Candidate.HasValue || at != _press) Track(at);
        e.Handled = true;
    }

    protected override void OnPreviewMouseLeftButtonUp(MouseButtonEventArgs e)
    {
        if (!_held || _touch != null) return;
        var at = e.GetPosition(this);
        if (_arrangement.Candidate.HasValue || at != _press) Track(at);
        End(true);
        e.Handled = true;
    }

    protected override void OnLostMouseCapture(MouseEventArgs e)
    {
        if (_touch == null) End(false);
        base.OnLostMouseCapture(e);
    }

    protected override void OnPreviewTouchDown(TouchEventArgs e)
    {
        if (_held || !OverPeer(e.GetTouchPoint(_peer).Position) || !e.TouchDevice.Capture(this)) return;
        _touch = e.TouchDevice;
        Begin(e.GetTouchPoint(this).Position);
        _hold.Start();
        e.Handled = true;
    }

    protected override void OnPreviewTouchMove(TouchEventArgs e)
    {
        if (e.TouchDevice != _touch) return;
        var at = e.GetTouchPoint(this).Position;
        if (_arrangement.Candidate.HasValue) Track(at);
        else if ((at - _press).Length > 10) _hold.Stop();
        e.Handled = true;
    }

    protected override void OnPreviewTouchUp(TouchEventArgs e)
    {
        if (e.TouchDevice != _touch) return;
        if (_arrangement.Candidate.HasValue) Track(e.GetTouchPoint(this).Position);
        End(true);
        e.Handled = true;
    }

    protected override void OnLostTouchCapture(TouchEventArgs e)
    {
        if (e.TouchDevice == _touch) End(false);
        base.OnLostTouchCapture(e);
    }

    protected override void OnPreviewKeyDown(KeyEventArgs e)
    {
        if (e.Key == Key.Escape && _held)
        {
            End(false);
            e.Handled = true;
        }
        else if ((_selected || IsKeyboardFocused) && ScreenArrangement.Arrow(e.Key) is { } edge)
        {
            End(false);
            Select();
            Move(edge);
            e.Handled = true;
        }
    }
}

internal sealed class ScreenArrangement
{
    internal InputEdge? Candidate { get; private set; }

    internal InputEdge Preview(double x, double y, double width, double height)
    {
        // Compare squared distances to the two candidate screen centers, cancelling the common terms.
        var horizontal = width * (Math.Abs(x) - width / 2);
        var vertical = height * (Math.Abs(y) - height / 2);
        var edge = horizontal == vertical ? Direction(x, y)
            : horizontal > vertical ? Direction(x, 0)
            : y < 0 ? InputEdge.Top : InputEdge.Bottom;
        Candidate = edge;
        return edge;
    }

    internal InputEdge? Finish(bool drop)
    {
        var edge = drop ? Candidate : null;
        Candidate = null;
        return edge;
    }

    internal static InputEdge Direction(double x, double y) => Math.Abs(x) >= Math.Abs(y)
        ? x < 0 ? InputEdge.Left : InputEdge.Right
        : y < 0 ? InputEdge.Top : InputEdge.Bottom;

    internal static InputEdge? Arrow(Key key) => key switch
    {
        Key.Left => InputEdge.Left,
        Key.Right => InputEdge.Right,
        Key.Up => InputEdge.Top,
        Key.Down => InputEdge.Bottom,
        _ => null,
    };
}
