using System.Windows;
using System.Windows.Controls;
using System.Windows.Input;
using System.Windows.Interop;
using System.Windows.Media;
using OwOWinDeployer.App.Services.Infra;
using OwOWinDeployer.App.Services.Pets;
using OwOWinDeployer.App.Services.Sys;

namespace OwOWinDeployer.App.Views.Pet;

/// <summary>Why the pet should come home.</summary>
public enum Recall { Typing, Pointer, Enough }

/// <summary>The pet away from its desk: a small see-through window that leaves, walks along the taskbar or peeks over
/// it. Birds fly there and back, the others jump down and run. The trips are written as plain sequences that wait for the next frame; a recall interrupts them, and every
/// trip ends with the way home.</summary>
public sealed partial class PetTripWindow : Window
{
    /// <summary>The pet has landed. True when the user called it back.</summary>
    public event Action<bool>? Landed;

    private const double MarginX = 60, Headroom = 72, StageWidth = PetFigure.FigureWidth + 2 * MarginX, StageHeight = Headroom + PetFigure.FigureHeight + 27;
    private static readonly TimeSpan NoticeFor = TimeSpan.FromSeconds(6);

    private readonly PetFigure _figure;
    private readonly PetArm _leftWing = new(), _rightWing = new();
    private readonly SpeechBubble _bubble = new();
    private readonly Canvas _stage = new() { Width = StageWidth, Height = StageHeight };
    private readonly FrameLoop _loop;
    private readonly Random _random = new();
    private readonly PetLines _lines;
    private readonly Trip _trip;
    private readonly bool _flies;
    private readonly double _scale, _pixels;   // size of the pet; screen pixels per unit of the drawing
    private readonly Func<Point> _home;
    private readonly Rect _ground;             // the free area of the monitor; its lower edge is the top of the taskbar

    private TaskCompletionSource<double>? _nextFrame;
    private CancellationTokenSource _outing = new();
    private Point _feet;                       // screen pixels
    private double _seconds, _flap;
    private bool _flying, _standing, _returning, _clicked, _called;
    private PetAct? _act;
    private double _actTime;
    private Vector _gaze;
    private bool _closed;
    internal PetCrossing? Crossing { get; init; }
    internal bool WakeForDeparture { get; init; }

    /// <param name="home">Where the feet belong at the desk, in screen pixels; asked again until landing, as the desk may move.</param>
    public PetTripWindow(PetDesign design, Trip trip, double scale, double dpi, Func<Point> home, Rect ground, PetLines lines, bool clickThrough)
    {
        (_trip, _scale, _pixels, _home, _ground, _lines) = (trip, scale, scale * dpi, home, ground, lines);
        _flies = design.Flies;
        _feet = home();
        _figure = new PetFigure(design) { ShowFeet = true, Cursor = Cursors.Hand };
        _loop = new FrameLoop(ms => { var waiting = _nextFrame; _nextFrame = null; waiting?.TrySetResult(Math.Min(ms, 60)); });

        SetResourceReference(TitleProperty, "S.pet.name");
        WindowStyle = WindowStyle.None;
        AllowsTransparency = true;
        Background = Brushes.Transparent;
        ShowInTaskbar = ShowActivated = false;
        ResizeMode = ResizeMode.NoResize;
        Topmost = true;
        (Width, Height) = (StageWidth * scale, StageHeight * scale);
        _stage.LayoutTransform = new ScaleTransform(scale, scale);
        Canvas.SetLeft(_figure, MarginX);
        Canvas.SetTop(_figure, Headroom);
        foreach (var wing in new[] { _leftWing, _rightWing }) { wing.RenderTransform = new TranslateTransform(MarginX, Headroom); wing.Wear(design); }
        foreach (var part in new UIElement[] { _figure, _luggage, _leftWing, _rightWing, _bubble }) _stage.Children.Add(part);
        Content = _stage;

        MouseLeftButtonDown += (_, e) => { e.Handled = true; if (Farewell != null || Crossing != null || CarryScene != null) { Close(); return; } if (_returning) return; _clicked = true; CallHome(Recall.Pointer); };
        SourceInitialized += (_, _) =>
        {
            DesktopWindow.KeepInBackground(this, clickThrough);
            // It takes the scaling of the monitor it walks on and keeps it: above or below the edge, most of the window
            // may be on another one.
            DesktopWindow.Enter(this, ground);
            HwndSource.FromHwnd(new WindowInteropHelper(this).Handle)!.DpiChanged += (_, e) => e.Handled = true;
            if (Crossing is { } crossing) BeginCrossing(crossing);
            MoveWindow();
        };
        Loaded += (_, _) => _ = RunAsync();
        Closed += (_, _) => { _closed = true; _loop.Rate = FrameRate.Off; _nextFrame?.TrySetCanceled(); };
    }

    public Point Feet => _feet;
    public bool IsReturning => _returning;

    public void CallHome(Recall reason)
    {
        if (_returning) return;
        _called |= reason != Recall.Enough;
        // Someone moved the mouse: a standing pet first looks who it is. Typing brings it back at once.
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
            if (Crossing != null)
            {
                _returning = true;
                await CrossAsync();
                Close();
                return;
            }
            if (CarryScene is { } carry)
            {
                _returning = true;
                await FinishCarryAsync(carry);
                Close();
                return;
            }
            if (CarriedPointer != null)
            {
                _returning = true;
                await DangleAsync();
                Close();
                return;
            }
            if (Farewell is { } how)
            {
                _returning = true;   // nobody calls it back from this one
                Draw(default, 0);
                await LeaveAsync(how);
                Close();
                return;
            }
            try
            {
                Draw(default, 0);
                if (_trip != Trip.Rouse && _random.NextDouble() < 0.5 * _figure.Design.Temper.Chatty) Say("leave");
                await PlayAsync(_trip == Trip.Rouse ? PetActs.WakeUp : PetActs.Hop);
                await (_trip switch { Trip.Walk => WalkAsync(), Trip.Peek => PeekAsync(), Trip.Rouse => RouseAsync(), _ => FlyOffAsync() });
            }
            catch (OperationCanceledException) when (!_closed) { }
            if (_standing) await LookWhoIsThereAsync();
            _returning = true;
            Visibility = Visibility.Visible;
            _loop.Rate = FrameRate.Full;
            if (_flies) await FlyAsync(_home); else await RunHomeAsync();
        }
        catch (OperationCanceledException) when (_closed) { return; }
        catch (OperationCanceledException) when (!SystemParameters.ClientAreaAnimation) { Close(); return; }
        catch (Exception e) { AuditLog.App("桌面宠物外出动画出错：" + e.Message); }
        if (_closed) return;
        if (Farewell != null || Crossing != null || CarriedPointer != null || CarryScene != null) { Close(); return; }
        Landed?.Invoke(_called);
        Close();
    }

    private async Task FlyOffAsync()
    {
        if (_flies)
        {
            var exit = new Point(Across(0.1, 0.9), _ground.Top - StageHeight * _pixels);
            await FlyAsync(() => exit);
        }
        else
        {
            // Off for a run, and then out of sight behind the taskbar.
            await JumpDownAsync();
            await RunToAsync(Nearby(260, 480));
            await JumpAsync(() => new Point(_feet.X, Hidden));
        }
        Visibility = Visibility.Hidden;
        _loop.Rate = FrameRate.Slow;
        while (true) await FrameAsync();
    }

    /// <summary>Woken with a start at bedtime: back and forth across the whole screen, and home again.</summary>
    private async Task RouseAsync()
    {
        if (!_flies) await JumpDownAsync();
        foreach (var (x, y) in new[] { (0.08, 0.45), (0.92, 0.3), (0.2, 0.7), (0.75, 0.5) })
        {
            var to = new Point(_ground.Left + _ground.Width * x, _flies ? _ground.Top + _ground.Height * y : _ground.Bottom);
            if (_flies) await FlyAsync(() => to); else await RunToAsync(to.X);
        }
    }

    private async Task WalkAsync()
    {
        var start = new Point(Across(0.15, 0.85), _ground.Bottom);
        if (_flies) await FlyAsync(() => start); else await JumpDownAsync();
        _standing = true;
        while (true)
        {
            await StrollToAsync(Across(0.06, 0.94));
            if (_random.NextDouble() < 0.35 * _figure.Design.Temper.Chatty) Say("trip");
            await PlayAsync(_random.Next(5) switch { 0 => PetActs.Dance, 1 => PetActs.Yawn, 2 => PetActs.Hop, _ => PetActs.LookAround });
        }
    }

    private async Task PeekAsync()
    {
        var hidden = Hidden;
        var dive = new Point(Across(0.15, 0.85), hidden);
        if (_flies) await FlyAsync(() => dive);
        else { await JumpDownAsync(); await JumpAsync(() => new Point(_feet.X, hidden)); }
        while (true)
        {
            await WaitAsync(1.5 + 3 * _random.NextDouble());
            _feet = new Point(Across(0.08, 0.92), hidden);
            // Up to the beak, or far enough to wave.
            var bold = _random.Next(3) == 0;
            var height = (bold ? 172 : 126) * _pixels;
            await RiseAsync(height, 0.45);
            _standing = true;
            await PlayAsync(bold ? PetActs.WaveHello : PetActs.LookAround);
            await WaitAsync(0.6 + 1.5 * _random.NextDouble());
            _standing = false;
            await RiseAsync(-height, 0.25);
        }
    }

    /// <summary>Caught: a startled jump, then the pet looks at the pointer until the user types, clicks or loses interest.</summary>
    private async Task LookWhoIsThereAsync()
    {
        _outing = new CancellationTokenSource();
        try
        {
            await PlayAsync(PetActs.WakeUp);
            Say(_clicked ? "giggle" : "found");
            var until = DateTime.UtcNow + NoticeFor;
            while (DateTime.UtcNow < until && !_clicked) Draw(default, await FrameAsync());
            if (_clicked) await PlayAsync(PetActs.Giggle);
        }
        catch (OperationCanceledException) when (_standing && _clicked) { await PlayUninterruptedAsync(PetActs.Giggle); }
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
                Draw(new PetPose { Tilt = 13 * lean, Rise = 3 * Math.Sin(2 * Math.PI * _flap), Gaze = new Vector(9 * lean, 3), LeftFoot = -3, RightFoot = -3 }, ms);
            }
        }
        finally { _flying = false; }
    }

    // ── on foot ──
    /// <summary>So far down that nothing sticks out above the taskbar.</summary>
    private double Hidden => _ground.Bottom + (PetFigure.FigureHeight + 10) * _pixels;

    /// <summary>A place on the edge this far away, on the side with more room.</summary>
    private double Nearby(double least, double most)
    {
        var way = (least + (most - least) * _random.NextDouble()) * _pixels;
        var margin = StageWidth / 2 * _pixels;
        return Math.Clamp(_feet.X < _ground.Left + _ground.Width / 2 ? _feet.X + way : _feet.X - way, _ground.Left + margin, Math.Max(_ground.Left + margin, _ground.Right - margin));
    }

    /// <summary>From the desk to the edge of the taskbar.</summary>
    private async Task JumpDownAsync()
    {
        var x = Nearby(70, 130);
        await CrouchAsync(0.18);
        await JumpAsync(() => new Point(x, _ground.Bottom));
        await CrouchAsync(0.16);
    }

    /// <summary>Down to the edge if in the air, up to it if behind the taskbar, along it, and with one leap back to the desk.</summary>
    private async Task RunHomeAsync()
    {
        if (_feet.Y < _ground.Bottom - 2) await JumpAsync(() => new Point(_feet.X, _ground.Bottom), 0);
        else if (_feet.Y > _ground.Bottom + 2)
        {
            if (_feet.Y >= Hidden - 2) _feet.X = Math.Clamp(_feet.X, _home().X - 420 * _pixels, _home().X + 420 * _pixels);   // unseen, it may have come closer
            await RiseAsync(_feet.Y - _ground.Bottom, 0.2);
        }
        _feet.Y = _ground.Bottom;
        // Not from right below, so that the leap is an arc.
        var side = _feet.X < _home().X ? -1 : 1;
        if (Math.Abs(_feet.X - _home().X) > 110 * _pixels) await RunToAsync(_home().X + side * 110 * _pixels);
        await CrouchAsync(0.14);
        await JumpAsync(_home);
    }

    /// <summary>One leap with a constant pull downwards. <paramref name="hop"/> is how far it first goes above the higher end.</summary>
    private async Task JumpAsync(Func<Point> destination, double hop = 46)
    {
        var from = _feet;
        var height = Math.Abs(destination().Y - from.Y) / _pixels;
        // The time to rise and fall that far, sped up for a small animal that is in a hurry.
        var seconds = Math.Clamp(0.34 + Math.Sqrt(height + hop) / 48, 0.36, 0.95);
        for (double t = 0; t < seconds;)
        {
            var ms = await FrameAsync();
            t = Math.Min(seconds, t + ms / 1000);
            var to = destination();
            double p = t / seconds, fall = to.Y - from.Y;
            // The parabola through both ends whose top is that far above the higher one.
            double rise = hop * _pixels + Math.Max(0, -fall), drop = rise + fall, start = 2 * (rise + Math.Sqrt(rise * drop));
            var y = -start * p + (fall + start) * p * p;
            _feet = new Point(from.X + (to.X - from.X) * p, from.Y + y);
            MoveWindow();
            // Paws forward on the way up, spread on the way down.
            var falling = Math.Clamp((2 * (fall + start) * p - start) / Math.Max(1, start + Math.Abs(fall)) + 0.5, 0, 1);
            var lean = Math.Clamp((to.X - from.X) / (160 * _pixels), -1, 1) * (1 - 2 * falling) * 9;
            Draw(new PetPose
            {
                Tilt = lean, Stretch = 0.09 * Math.Sin(Math.PI * p), Gaze = new Vector(0, falling * 12 - 6), LeftFoot = -4, RightFoot = -4, Tail = 1 - 2 * falling, Ears = falling,
                LeftWing = new Point(34 - 14 * falling, 62 + 34 * falling), RightWing = new Point(186 + 14 * falling, 62 + 34 * falling),
            }, ms);
        }
    }

    private async Task CrouchAsync(double seconds)
    {
        for (double t = 0; t < seconds;)
        {
            var ms = await FrameAsync();
            t += ms / 1000;
            var low = Math.Sin(Math.PI * Math.Min(1, t / seconds));
            Draw(new PetPose { Stretch = -0.16 * low, Ears = low }, ms);
        }
    }

    /// <summary>In quick little leaps, leaning forward.</summary>
    private async Task RunToAsync(double x)
    {
        var direction = Math.Sign(x - _feet.X);
        // However far it is, nobody has to wait for long.
        var speed = Math.Max(520 * _pixels, Math.Abs(x - _feet.X) / 0.9);
        for (double steps = 0; direction != 0 && (x - _feet.X) * direction > 0;)
        {
            var ms = await FrameAsync();
            steps += ms / 1000 * 3.6;
            double swing = Math.Sin(2 * Math.PI * steps), leap = Math.Abs(swing);
            _feet.X += direction * speed * ms / 1000;
            if ((x - _feet.X) * direction < 0) _feet.X = x;
            MoveWindow();
            Draw(new PetPose
            {
                Tilt = 11 * direction, Rise = 9 * leap, Stretch = 0.05 * leap - 0.03, Gaze = new Vector(9 * direction, 0), LeftFoot = Math.Max(0, 9 * swing), RightFoot = Math.Max(0, -9 * swing), Tail = swing, Ears = leap,
                LeftWing = _figure.Design.LeftShoulder.Outer + new Vector(6 + 16 * swing, 32), RightWing = _figure.Design.RightShoulder.Outer + new Vector(-6 + 16 * swing, 32),
            }, ms);
        }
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
            Draw(new PetPose
            {
                Tilt = 6 * swing + 2 * direction, Rise = 3 * Math.Abs(swing), Gaze = new Vector(8 * direction, 0), LeftFoot = Math.Max(0, 7 * swing), RightFoot = Math.Max(0, -7 * swing),
                LeftWing = _figure.Design.HandRest + new Vector(-4 - 4 * swing, -2), RightWing = PetDesign.Mirror(_figure.Design.HandRest) + new Vector(4 - 4 * swing, -2),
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

    private async Task PlayAsync(PetAct act)
    {
        (_act, _actTime) = (act, 0);
        try { while (_actTime < act.Seconds) Draw(default, await FrameAsync()); }
        finally { _act = null; }
    }

    private async Task PlayUninterruptedAsync(PetAct act)
    {
        _outing = new CancellationTokenSource();
        try { await PlayAsync(act); }
        catch (OperationCanceledException) { }
    }

    private async Task WaitAsync(double seconds) { while (seconds > 0) { var ms = await FrameAsync(); seconds -= ms / 1000; Draw(default, ms); } }

    /// <summary>Waits for the next frame and returns its length in milliseconds. A recall ends the wait, except on the way home.</summary>
    private async Task<double> FrameAsync()
    {
        if (_closed) throw new OperationCanceledException();
        if (!_returning) _outing.Token.ThrowIfCancellationRequested();
        var next = _nextFrame = new TaskCompletionSource<double>();
        var ms = await next.Task;
        if (!_returning) _outing.Token.ThrowIfCancellationRequested();
        return ms;
    }

    // ── drawing ──────────────────────────────────────────────────────────────
    private void Draw(PetPose pose, double ms)
    {
        _seconds += ms / 1000;
        _actTime += ms / 1000;
        if (_act != null) pose = _act.At(Math.Min(_actTime, _act.Seconds));
        if (_carrying != null) pose = _carrying(pose);
        Pack(pose);
        var look = pose.Gaze ?? (UserPresence.Pointer is { } p ? DeskPet.Towards(p - (_feet - new Vector(0, (PetFigure.FeetY - PetFigure.EyesY) * _pixels))) : default);
        _gaze += (look - _gaze) * DeskPet.Step(ms, 60);
        _figure.Display(PetActs.Fidget(pose, _seconds), _gaze, _act != null ? _actTime : _seconds);

        if (_flying)
        {
            // The shoulder stands upright so that the wing spreads sideways.
            var stroke = Crossing != null && !Flutters ? 16 : 48;
            var beat = (15 - stroke * Math.Sin(2 * Math.PI * _flap)) * Math.PI / 180;
            var reach = new Vector(66 * Math.Cos(beat), 66 * Math.Sin(beat));
            Point left = _figure.Design.Shoulder, right = PetDesign.Mirror(left);
            var half = new Vector(0, _figure.Design.ArmWidth * 0.63);
            Put(_leftWing, left - half, left + half, new Point(left.X - reach.X, left.Y + reach.Y));
            Put(_rightWing, right - half, right + half, new Point(right.X + reach.X, right.Y + reach.Y));
        }
        else
        {
            Put(_leftWing, _figure.Design.LeftShoulder.Outer, _figure.Design.LeftShoulder.Inner, pose.LeftWing ?? _figure.Design.HandRest);
            Put(_rightWing, _figure.Design.RightShoulder.Outer, _figure.Design.RightShoulder.Inner, pose.RightWing ?? PetDesign.Mirror(_figure.Design.HandRest));
        }

        void Put(PetArm wing, Point outer, Point inner, Point tip) => wing.Reach(_figure.OnBody(outer), _figure.OnBody(inner), _figure.OnBody(tip));
    }

    private void Say(string group) => _bubble.Say(_lines.Pick(group), new Point(StageWidth / 2, Headroom + _figure.Design.HeadTop), StageWidth);

    private double Across(double from, double to) => _ground.Left + _ground.Width * (from + (to - from) * _random.NextDouble());

    private void MoveWindow()
    {
        var left = _feet.X - (MarginX + PetFigure.CenterX) * _pixels;
        var top = _feet.Y - (Headroom + PetFigure.FeetY) * _pixels;
        DesktopWindow.MoveTo(this, new Point(left, top));
        PlaceCaption();
        if (Crossing != null)
        {
            var visibleArea = Rect.Intersect(_ground, new(left, top, StageWidth * _pixels, StageHeight * _pixels));
            _stage.Clip = new RectangleGeometry(visibleArea.IsEmpty ? new Rect(0, 0, 0, 0) :
                new Rect((visibleArea.Left - left) / _pixels, (visibleArea.Top - top) / _pixels, visibleArea.Width / _pixels, visibleArea.Height / _pixels));
            return;
        }
        if (CarriedPointer != null) return;
        // Nothing is drawn below the edge: there the pet is behind the taskbar. The feet may overlap by a hair.
        var visible = Math.Clamp((_ground.Bottom - top) / _pixels + 2, 0, StageHeight);
        _stage.Clip = _feet.Y > _ground.Bottom + 1 ? new RectangleGeometry(new Rect(0, 0, StageWidth, visible)) : null;
    }
}
