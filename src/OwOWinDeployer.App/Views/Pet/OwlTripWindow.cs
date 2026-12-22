using System.Runtime.InteropServices;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Input;
using System.Windows.Interop;
using System.Windows.Media;
using System.Windows.Shapes;
using OwOWinDeployer.App.Services.Infra;
using OwOWinDeployer.App.Services.Sys;

namespace OwOWinDeployer.App.Views.Pet;

/// <summary>Why the owl should come home.</summary>
public enum Recall { Typing, Pointer, Enough }

/// <summary>The owl away from its desk: a small see-through window that flies, walks along the taskbar or peeks over
/// it. The trips are written as plain sequences that wait for the next frame; a recall interrupts them, and every
/// trip ends with the flight home.</summary>
public sealed class OwlTripWindow : Window
{
    /// <summary>The owl has landed. True when the user called it back.</summary>
    public event Action<bool>? Landed;

    private const double MarginX = 60, Headroom = 72, StageWidth = OwlFigure.FigureWidth + 2 * MarginX, StageHeight = Headroom + OwlFigure.FigureHeight;
    private static readonly TimeSpan NoticeFor = TimeSpan.FromSeconds(6);

    private readonly OwlFigure _owl = new() { ShowFeet = true, Cursor = Cursors.Hand };
    private readonly Path _leftWing = Wing(), _rightWing = Wing();
    private readonly SpeechBubble _bubble = new();
    private readonly Canvas _stage = new() { Width = StageWidth, Height = StageHeight };
    private readonly FrameLoop _loop;
    private readonly Random _random = new();
    private readonly PetLines _lines;
    private readonly Trip _trip;
    private readonly double _scale, _pixels;   // size of the owl; screen pixels per unit of the drawing
    private readonly Func<Point> _home;
    private readonly Rect _ground;             // the free area of the monitor; its lower edge is the top of the taskbar

    private TaskCompletionSource<double>? _nextFrame;
    private CancellationTokenSource _outing = new();
    private Point _feet;                       // screen pixels
    private double _seconds, _flap;
    private bool _flying, _standing, _returning, _clicked, _called;
    private OwlAct? _act;
    private double _actTime;
    private Vector _gaze;

    /// <param name="home">Where the feet belong at the desk, in screen pixels; asked again until landing, as the desk may move.</param>
    public OwlTripWindow(Trip trip, double scale, double dpi, Func<Point> home, Rect ground, PetLines lines, bool clickThrough)
    {
        (_trip, _scale, _pixels, _home, _ground, _lines) = (trip, scale, scale * dpi, home, ground, lines);
        _feet = home();
        _loop = new FrameLoop(ms => { var waiting = _nextFrame; _nextFrame = null; waiting?.TrySetResult(Math.Min(ms, 60)); });

        SetResourceReference(TitleProperty, "S.pet.owl");
        WindowStyle = WindowStyle.None;
        AllowsTransparency = true;
        Background = Brushes.Transparent;
        ShowInTaskbar = ShowActivated = false;
        ResizeMode = ResizeMode.NoResize;
        Topmost = true;
        (Width, Height) = (StageWidth * scale, StageHeight * scale);
        _stage.LayoutTransform = new ScaleTransform(scale, scale);
        Canvas.SetLeft(_owl, MarginX);
        Canvas.SetTop(_owl, Headroom);
        foreach (var wing in new[] { _leftWing, _rightWing }) wing.RenderTransform = new TranslateTransform(MarginX, Headroom);
        foreach (var part in new UIElement[] { _owl, _leftWing, _rightWing, _bubble }) _stage.Children.Add(part);
        Content = _stage;

        MouseLeftButtonDown += (_, e) => { e.Handled = true; if (_returning) return; _clicked = true; CallHome(Recall.Pointer); };
        SourceInitialized += (_, _) => { DesktopWindow.KeepInBackground(this, clickThrough); MoveWindow(); };
        Loaded += (_, _) => _ = RunAsync();
        Closed += (_, _) => _loop.Rate = FrameRate.Off;
    }

    private static Path Wing() => new() { Fill = new SolidColorBrush(Color.FromRgb(0x0B, 0x3F, 0x97)), Stroke = Brushes.White, StrokeThickness = 2, StrokeLineJoin = PenLineJoin.Round };

    public Point Feet => _feet;
    public bool IsReturning => _returning;

    public void CallHome(Recall reason)
    {
        if (_returning) return;
        _called |= reason != Recall.Enough;
        // Someone moved the mouse: a standing owl first looks who it is. Typing brings it back at once.
        if (reason != Recall.Pointer || !_standing) _standing = false;
        _outing.Cancel();
        _loop.Rate = FrameRate.Full;
    }

    // ── the trip ─────────────────────────────────────────────────────────────
    private async Task RunAsync()
    {
        _loop.Rate = FrameRate.Full;
        try
        {
            try
            {
                Draw(default, 0);
                if (_random.Next(2) == 0) Say("leave");
                await PlayAsync(OwlActs.Hop);
                await (_trip switch { Trip.Walk => WalkAsync(), Trip.Peek => PeekAsync(), _ => FlyOffAsync() });
            }
            catch (OperationCanceledException) { }
            if (_standing) await LookWhoIsThereAsync();
            _returning = true;
            Visibility = Visibility.Visible;
            _loop.Rate = FrameRate.Full;
            await FlyAsync(_home);
        }
        catch (Exception e) { AuditLog.App("桌面宠物外出动画出错：" + e.Message); }
        Landed?.Invoke(_called);
        Close();
    }

    private async Task FlyOffAsync()
    {
        var exit = new Point(Across(0.1, 0.9), _ground.Top - StageHeight * _pixels);
        await FlyAsync(() => exit);
        Visibility = Visibility.Hidden;
        _loop.Rate = FrameRate.Slow;
        while (true) await FrameAsync();
    }

    private async Task WalkAsync()
    {
        var start = new Point(Across(0.15, 0.85), _ground.Bottom);
        await FlyAsync(() => start);
        _standing = true;
        while (true)
        {
            await StrollToAsync(Across(0.06, 0.94));
            if (_random.Next(3) == 0) Say("trip");
            await PlayAsync(_random.Next(5) switch { 0 => OwlActs.Dance, 1 => OwlActs.Yawn, 2 => OwlActs.Hop, _ => OwlActs.LookAround });
        }
    }

    private async Task PeekAsync()
    {
        var hidden = _ground.Bottom + (OwlFigure.FigureHeight + 10) * _pixels;
        var dive = new Point(Across(0.15, 0.85), hidden);
        await FlyAsync(() => dive);
        while (true)
        {
            await WaitAsync(1.5 + 3 * _random.NextDouble());
            _feet = new Point(Across(0.08, 0.92), hidden);
            // Up to the beak, or far enough to wave.
            var bold = _random.Next(3) == 0;
            var height = (bold ? 172 : 126) * _pixels;
            await RiseAsync(height, 0.45);
            _standing = true;
            await PlayAsync(bold ? OwlActs.WaveHello : OwlActs.LookAround);
            await WaitAsync(0.6 + 1.5 * _random.NextDouble());
            _standing = false;
            await RiseAsync(-height, 0.25);
        }
    }

    /// <summary>Caught: a startled jump, then the owl looks at the pointer until the user types, clicks or loses interest.</summary>
    private async Task LookWhoIsThereAsync()
    {
        _outing = new CancellationTokenSource();
        try
        {
            await PlayAsync(OwlActs.WakeUp);
            Say(_clicked ? "giggle" : "found");
            var until = DateTime.UtcNow + NoticeFor;
            while (DateTime.UtcNow < until && !_clicked) Draw(default, await FrameAsync());
            if (_clicked) await PlayAsync(OwlActs.Giggle);
        }
        catch (OperationCanceledException) when (_standing && _clicked) { await PlayUninterruptedAsync(OwlActs.Giggle); }
        catch (OperationCanceledException) { }
        _standing = false;
    }

    // ── movements ────────────────────────────────────────────────────────────
    /// <summary>In an arc, with beating wings.</summary>
    private async Task FlyAsync(Func<Point> destination)
    {
        var from = _feet;
        var distance = (destination() - from).Length;
        var seconds = Math.Clamp(distance / (850 * _pixels), 0.9, 2.2);
        _flying = true;
        try
        {
            for (double t = 0; t < seconds;)
            {
                var ms = await FrameAsync();
                t = Math.Min(seconds, t + ms / 1000);
                _flap += ms / 1000 * 4.6;
                var p = t / seconds;
                p = p * p * (3 - 2 * p);
                var to = destination();
                var top = new Point((from.X + to.X) / 2, Math.Min(from.Y, to.Y) - Math.Max(90 * _pixels, distance * 0.22));
                _feet = from + (top - from) * (2 * p * (1 - p)) + (to - from) * (p * p);
                var lean = Math.Clamp((to.X - from.X) / (300 * _pixels), -1, 1) * Math.Sin(Math.PI * t / seconds);
                MoveWindow();
                Draw(new OwlPose { Tilt = 13 * lean, Rise = 3 * Math.Sin(2 * Math.PI * _flap), Gaze = new Vector(9 * lean, 3), LeftFoot = -3, RightFoot = -3 }, ms);
            }
        }
        finally { _flying = false; }
    }

    /// <summary>Waddling along the edge.</summary>
    private async Task StrollToAsync(double x)
    {
        var direction = Math.Sign(x - _feet.X);
        for (double steps = 0; direction != 0 && (x - _feet.X) * direction > 0;)
        {
            var ms = await FrameAsync();
            steps += ms / 1000 * 1.7;
            var swing = Math.Sin(2 * Math.PI * steps);
            _feet.X += direction * 52 * _pixels * ms / 1000;
            MoveWindow();
            Draw(new OwlPose
            {
                Tilt = 6 * swing + 2 * direction, Rise = 3 * Math.Abs(swing), Gaze = new Vector(8 * direction, 0), LeftFoot = Math.Max(0, 7 * swing), RightFoot = Math.Max(0, -7 * swing),
                LeftWing = new Point(40 - 4 * swing, 140), RightWing = new Point(180 - 4 * swing, 140),
            }, ms);
        }
    }

    private async Task RiseAsync(double pixels, double seconds)
    {
        var from = _feet;
        for (double t = 0; t < seconds;)
        {
            var ms = await FrameAsync();
            t = Math.Min(seconds, t + ms / 1000);
            _feet = from - new Vector(0, pixels * Math.Sin(Math.PI / 2 * t / seconds));
            MoveWindow();
            Draw(default, ms);
        }
    }

    private async Task PlayAsync(OwlAct act)
    {
        (_act, _actTime) = (act, 0);
        try { while (_actTime < act.Seconds) Draw(default, await FrameAsync()); }
        finally { _act = null; }
    }

    private async Task PlayUninterruptedAsync(OwlAct act)
    {
        _outing = new CancellationTokenSource();
        try { await PlayAsync(act); }
        catch (OperationCanceledException) { }
    }

    private async Task WaitAsync(double seconds) { while (seconds > 0) { var ms = await FrameAsync(); seconds -= ms / 1000; Draw(default, ms); } }

    /// <summary>Waits for the next frame and returns its length in milliseconds. A recall ends the wait, except on the way home.</summary>
    private async Task<double> FrameAsync()
    {
        if (!_returning) _outing.Token.ThrowIfCancellationRequested();
        var next = _nextFrame = new TaskCompletionSource<double>();
        var ms = await next.Task;
        if (!_returning) _outing.Token.ThrowIfCancellationRequested();
        return ms;
    }

    // ── drawing ──────────────────────────────────────────────────────────────
    private void Draw(OwlPose pose, double ms)
    {
        _seconds += ms / 1000;
        _actTime += ms / 1000;
        if (_act != null) pose = _act.At(Math.Min(_actTime, _act.Seconds));
        var look = pose.Gaze ?? (UserPresence.Pointer is { } p ? OwlPet.Towards(p - (_feet - new Vector(0, (OwlFigure.FeetY - OwlFigure.EyesY) * _pixels))) : default);
        _gaze += (look - _gaze) * OwlPet.Step(ms, 60);
        _owl.Display(pose, _gaze, _act != null ? _actTime : _seconds);

        if (_flying)
        {
            // The shoulder stands upright so that the wing spreads sideways.
            var beat = (15 - 48 * Math.Sin(2 * Math.PI * _flap)) * Math.PI / 180;
            var reach = new Vector(66 * Math.Cos(beat), 66 * Math.Sin(beat));
            Put(_leftWing, new Point(54, 92), new Point(54, 116), new Point(54 - reach.X, 104 + reach.Y));
            Put(_rightWing, new Point(166, 92), new Point(166, 116), new Point(166 + reach.X, 104 + reach.Y));
        }
        else
        {
            Put(_leftWing, new Point(44, 106), new Point(68, 106), pose.LeftWing ?? new Point(44, 142));
            Put(_rightWing, new Point(176, 106), new Point(152, 106), pose.RightWing ?? new Point(176, 142));
        }

        void Put(Path wing, Point outer, Point inner, Point tip) => wing.Data = WingShape.Build(_owl.OnBody(outer), _owl.OnBody(inner), _owl.OnBody(tip));
    }

    private void Say(string group) => _bubble.Say(_lines.Pick(group), new Point(StageWidth / 2, Headroom + 25), StageWidth);

    private double Across(double from, double to) => _ground.Left + _ground.Width * (from + (to - from) * _random.NextDouble());

    private void MoveWindow()
    {
        var left = _feet.X - (MarginX + OwlFigure.CenterX) * _pixels;
        var top = _feet.Y - (Headroom + OwlFigure.FeetY) * _pixels;
        DesktopWindow.MoveTo(this, left, top);
        // Nothing is drawn below the edge: there the owl is behind the taskbar. The feet may overlap by a hair.
        var visible = Math.Clamp((_ground.Bottom - top) / _pixels + 2, 0, StageHeight);
        _stage.Clip = _feet.Y > _ground.Bottom + 1 ? new RectangleGeometry(new Rect(0, 0, StageWidth, visible)) : null;
    }
}

/// <summary>Win32 details shared by the windows of the pet.</summary>
public static class DesktopWindow
{
    /// <summary>Not in Alt+Tab, never takes the focus, and optionally lets clicks through.</summary>
    public static void KeepInBackground(Window window, bool clickThrough)
    {
        const int exStyle = -20, transparent = 0x20, toolWindow = 0x80, noActivate = 0x08000000;
        var hwnd = new WindowInteropHelper(window).Handle;
        if (hwnd == IntPtr.Zero) return;
        var style = GetWindowLong(hwnd, exStyle) | toolWindow | noActivate;
        SetWindowLong(hwnd, exStyle, clickThrough ? style | transparent : style & ~transparent);
    }

    /// <summary>Move by screen pixels, both directions at once.</summary>
    public static void MoveTo(Window window, double left, double top)
    {
        const uint noSize = 1, noZOrder = 4, noActivate = 0x10;
        SetWindowPos(new WindowInteropHelper(window).Handle, IntPtr.Zero, (int)Math.Round(left), (int)Math.Round(top), 0, 0, noSize | noZOrder | noActivate);
    }

    /// <summary>The part of the window's monitor that is not covered by the taskbar, in screen pixels.</summary>
    public static Rect WorkArea(Window window)
    {
        var info = new MonitorInfo { Size = Marshal.SizeOf<MonitorInfo>() };
        if (!GetMonitorInfo(MonitorFromWindow(new WindowInteropHelper(window).Handle, 2), ref info)) return SystemParameters.WorkArea;
        var w = info.Work;
        return new Rect(w.Left, w.Top, w.Right - w.Left, w.Bottom - w.Top);
    }

    [StructLayout(LayoutKind.Sequential)] private struct Edges { public int Left, Top, Right, Bottom; }
    [StructLayout(LayoutKind.Sequential)] private struct MonitorInfo { public int Size; public Edges Monitor, Work; public uint Flags; }

    [DllImport("user32.dll", SetLastError = true)] private static extern int GetWindowLong(IntPtr hwnd, int index);
    [DllImport("user32.dll", SetLastError = true)] private static extern int SetWindowLong(IntPtr hwnd, int index, int value);
    [DllImport("user32.dll")] private static extern bool SetWindowPos(IntPtr hwnd, IntPtr after, int x, int y, int width, int height, uint flags);
    [DllImport("user32.dll")] private static extern IntPtr MonitorFromWindow(IntPtr hwnd, uint fallback);
    [DllImport("user32.dll")] private static extern bool GetMonitorInfo(IntPtr monitor, ref MonitorInfo info);
}
