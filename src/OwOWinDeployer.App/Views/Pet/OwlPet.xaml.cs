using System.Runtime.InteropServices;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Media;
using System.Windows.Media.Animation;
using System.Windows.Threading;
using OwOWinDeployer.App.Services.Sys;

namespace OwOWinDeployer.App.Views.Pet;

/// <summary>The owl at its keyboard. Its wings are short, so it shifts its whole body to the keys it types and bends
/// down for the lower rows. Clicking it makes it react and say something. Frames are computed only until everything
/// has come to rest. When Windows is set to show no animations, the poses change without movement.</summary>
public partial class OwlPet : UserControl
{
    /// <summary>What the face shows, on top of the mood that comes from typing.</summary>
    private enum Look { Mood, Happy, Startled, Annoyed, Dizzy }

    private const double CenterX = 110, ShoulderY = 106, MaxReach = 66, LiftHeight = 10;

    private readonly TypingPace _pace = new(DateTime.UtcNow);
    private readonly PokeRhythm _pokes = new();
    private readonly Random _random = new();
    private readonly PetLines _lines;
    private readonly DispatcherTimer _tick, _hush, _eyes;
    private readonly Wing _left, _right;
    private DateTime _nextBlink = DateTime.UtcNow.AddSeconds(4), _lookUntil, _gestureUntil, _waveUntil;
    private Look _look;
    private Vector _bodyGoal;
    private TimeSpan _lastFrame;
    private bool _moving, _capsLock;

    /// <summary>One wing, left and right as the user sees them. Shoulder and resting place are relative to the owl, the goal is a place on the keyboard.</summary>
    private sealed class Wing(System.Windows.Shapes.Path shape, double outerX, double innerX, double restX)
    {
        public readonly System.Windows.Shapes.Path Shape = shape;
        public readonly double OuterX = outerX, InnerX = innerX, RestX = restX;
        public Point? Goal;
        public DateTime UsedAt;
        public Point Tip;
        public double Lift;
        public double ShoulderX => (OuterX + InnerX) / 2;
        public bool IsLeft => OuterX < InnerX;
    }

    public OwlPet()
    {
        InitializeComponent();
        _lines = new PetLines(_random);
        _left = new Wing(LeftWing, 44, 68, 76);
        _right = new Wing(RightWing, 176, 152, 144);
        Settle();
        _tick = new DispatcherTimer { Interval = TimeSpan.FromMilliseconds(400) };
        _tick.Tick += (_, _) => Update();
        _hush = new DispatcherTimer();
        _hush.Tick += (_, _) => Hush();
        _eyes = new DispatcherTimer { Interval = TimeSpan.FromMilliseconds(40) };
        _eyes.Tick += (_, _) => TurnEyes();
        IsVisibleChanged += (_, e) => { if (e.NewValue is true) { _tick.Start(); _eyes.Start(); } else Halt(); };
        // The window can close without hiding first; a running timer would keep the control alive.
        Unloaded += (_, _) => Halt();
    }

    private static bool Animate => SystemParameters.ClientAreaAnimation;

    public PetMood Mood { get; private set; }
    public KeyboardBoard Keyboard => Board;

    public bool CapsLock { set { _capsLock = value; ShowFace(); } }

    /// <summary>While idle the owl watches the mouse pointer.</summary>
    public bool WatchPointer { get; set; } = true;

    /// <summary>Without the owl only the keyboard remains, and the space above it goes.</summary>
    public bool ShowOwl
    {
        set
        {
            Owl.Visibility = LeftWing.Visibility = RightWing.Visibility = Show(value);
            if (!value) Hush();
            Scene.Margin = new Thickness(0, value ? 0 : -Canvas.GetTop(Board), 0, 0);
        }
    }

    // ── typing ───────────────────────────────────────────────────────────────
    public void Tap(KeyHand hand, int? key)
    {
        var now = DateTime.UtcNow;
        _pace.Tap(now);
        Update();
        if (key is { } pressed && KeyMap.Shown(pressed) is var shown && shown != pressed) (key, hand) = (shown, KeyLayout.HandFor(shown, hand));
        // The owl faces the user: its left wing is the one on the right.
        var (wing, other) = hand == KeyHand.Left ? (_right, _left) : (_left, _right);
        if (key is { } id)
        {
            Board.Press(id);
            if (Board.TouchPoint(id) is { } at)
            {
                wing.Goal = at + new Vector(0, Canvas.GetTop(Board));
                wing.UsedAt = now;
                // A wing that has not typed for a moment, or is now out of reach, comes along with the body.
                if (other.Goal is { } o && (now - other.UsedAt > TimeSpan.FromMilliseconds(700) || Math.Abs(o.X - wing.Goal.Value.X) > 160)) other.Goal = null;
                _bodyGoal = BodyFor(wing, other);
            }
        }
        // The wing starts raised and strikes at once, so the movement does not lag behind the key.
        wing.Lift = 1;
        if (Animate) Body.BeginAnimation(ScaleTransform.ScaleYProperty, Ease(0.975, 1, 140));
        Move();
    }

    /// <summary>Where the owl goes to have its shoulders above the keys in use.</summary>
    private Vector BodyFor(Wing wing, Wing other)
    {
        var home = Canvas.GetLeft(Owl);
        var goal = wing.Goal!.Value;
        var x = other.Goal is { } second ? (goal.X + second.X) / 2 - CenterX - home : goal.X - wing.ShoulderX - home;
        // Without the second wing, small movements around the resting place are left to the wing.
        if (other.Goal == null) x -= Math.Clamp(x, -22, 22);
        var lowest = Math.Max(goal.Y, other.Goal?.Y ?? 0) - Canvas.GetTop(Board);
        return new Vector(Math.Clamp(x, 66 - CenterX - home, Scene.Width - 66 - CenterX - home), Math.Clamp(lowest * 0.42, 0, 28));
    }

    public void Release(int key) { Board.Release(KeyMap.Shown(key)); Move(); }

    /// <summary>Forget every key at once, e.g. when the widget is paused.</summary>
    public void ReleaseAll() { Board.ReleaseAll(); GoToRest(); }

    // ── clicks ───────────────────────────────────────────────────────────────
    /// <summary>Whether the element under the pointer belongs to the owl rather than to its keyboard.</summary>
    public bool IsOwl(object? element) => element is Visual v && (ReferenceEquals(v, LeftWing) || ReferenceEquals(v, RightWing) || v.IsDescendantOf(Owl));

    public Poke? Click()
    {
        var now = DateTime.UtcNow;
        var poke = _pokes.At(now, Mood);
        if (poke is not { } reaction) { Swing(3, 1, 300); return null; }
        if (reaction == Poke.Wake) _pace.Tap(now);   // awake again, and not tired right away
        React(reaction, now);
        Say(reaction == Poke.Hello ? _lines.Greeting(DateTime.Now, _capsLock) : _lines.Pick(reaction.ToString().ToLowerInvariant()));
        return reaction;
    }

    private void React(Poke poke, DateTime now)
    {
        switch (poke)
        {
            case Poke.Hello or Poke.Forgive:
                Wear(Look.Happy, now, 1100);
                switch (_random.Next(3))
                {
                    case 0: Jump(14, 360); break;
                    case 1: _waveUntil = now.AddMilliseconds(1100); Swing(3, 1, 500); break;
                    default: Swing(8, 1, 700); break;
                }
                break;
            case Poke.Giggle: Wear(Look.Happy, now, 1200); Swing(5, 3, 600); Jump(6, 200); break;
            case Poke.Annoyed: Wear(Look.Annoyed, now, 1800); Swing(2.5, 5, 450); break;
            case Poke.Dizzy: Wear(Look.Dizzy, now, 4000); Swing(9, 4, 4000); Spin(4000); break;
            case Poke.Wake: Wear(Look.Startled, now, 900); Jump(24, 420); break;
            case Poke.Busy: Wear(Look.Startled, now, 700); Swing(4, 1, 400); break;
        }
        Move();
    }

    private void Wear(Look look, DateTime now, int ms)
    {
        (_look, _lookUntil) = (look, now.AddMilliseconds(ms));
        ShowFace();
    }

    private void Jump(double height, int ms)
    {
        if (!Animate) return;
        Keep(ms);
        Hop.BeginAnimation(TranslateTransform.YProperty, new DoubleAnimation(0, -height, TimeSpan.FromMilliseconds(ms / 2.0))
        { AutoReverse = true, EasingFunction = new QuadraticEase { EasingMode = EasingMode.EaseOut }, FillBehavior = FillBehavior.Stop });
    }

    /// <summary>Rock from side to side, a little less each time.</summary>
    private void Swing(double degrees, int times, int ms)
    {
        if (!Animate) return;
        Keep(ms);
        var frames = new DoubleAnimationUsingKeyFrames { Duration = TimeSpan.FromMilliseconds(ms), FillBehavior = FillBehavior.Stop };
        for (var i = 0; i < times * 2; i++)
            frames.KeyFrames.Add(new EasingDoubleKeyFrame((i % 2 == 0 ? degrees : -degrees) * (1 - i / (times * 2.0)), KeyTime.FromPercent((i + 1) / (times * 2 + 1.0)), new SineEase { EasingMode = EasingMode.EaseInOut }));
        frames.KeyFrames.Add(new EasingDoubleKeyFrame(0, KeyTime.FromPercent(1), new SineEase { EasingMode = EasingMode.EaseInOut }));
        Tilt.BeginAnimation(RotateTransform.AngleProperty, frames);
    }

    private void Spin(int ms)
    {
        if (!Animate) return;
        var turn = new DoubleAnimation(0, 1080, TimeSpan.FromMilliseconds(ms)) { FillBehavior = FillBehavior.Stop };
        SpinLeft.BeginAnimation(RotateTransform.AngleProperty, turn);
        SpinRight.BeginAnimation(RotateTransform.AngleProperty, turn);
    }

    /// <summary>The wings hang on the body, so they are redrawn for as long as it moves.</summary>
    private void Keep(int ms)
    {
        var end = DateTime.UtcNow.AddMilliseconds(ms + 50);
        if (end > _gestureUntil) _gestureUntil = end;
        Move();
    }

    private void Say(string words)
    {
        if (words.Length == 0) return;
        Words.Text = words;
        Bubble.Visibility = Visibility.Visible;
        Bubble.Measure(new Size(double.PositiveInfinity, double.PositiveInfinity));
        var size = Bubble.DesiredSize;
        var head = Canvas.GetLeft(Owl) + Slide.X + CenterX;
        var x = Math.Clamp(head - size.Width / 2, 0, Math.Max(0, Scene.Width - size.Width));
        Canvas.SetLeft(Bubble, x);
        Canvas.SetTop(Bubble, 27 + Slide.Y - size.Height);   // the tail ends between the ears
        Tail.Margin = new Thickness(Math.Clamp(head - x - 7, 12, size.Width - 26), -1, 0, 0);
        if (Animate) Bubble.BeginAnimation(OpacityProperty, Ease(0, 1, 120));
        _hush.Stop();
        _hush.Interval = TimeSpan.FromMilliseconds(1800 + 60 * words.Length);   // time to read it
        _hush.Start();
    }

    private void Hush() { _hush.Stop(); Bubble.Visibility = Visibility.Collapsed; }

    // ── movement ─────────────────────────────────────────────────────────────
    private void Move()
    {
        if (!Animate || !IsVisible) { Settle(); Board.Advance(double.MaxValue); return; }
        if (_moving) return;
        _moving = true;
        _lastFrame = TimeSpan.Zero;
        CompositionTarget.Rendering += OnFrame;
    }

    private void Halt()
    {
        _tick.Stop();
        _eyes.Stop();
        Hush();
        CompositionTarget.Rendering -= OnFrame;
        _moving = false;
    }

    private void OnFrame(object? sender, EventArgs e)
    {
        var now = ((RenderingEventArgs)e).RenderingTime;
        var ms = _lastFrame == TimeSpan.Zero ? 16 : Math.Min((now - _lastFrame).TotalMilliseconds, 50);
        if (ms <= 0) return;   // WPF can raise the event twice for one frame
        _lastFrame = now;

        Board.Advance(ms);
        var body = new Vector(Slide.X, Slide.Y);
        body += (_bodyGoal - body) * Step(ms, 60);
        (Slide.X, Slide.Y) = (body.X, body.Y);
        var rest = (_bodyGoal - body).Length < 0.3 && DateTime.UtcNow > _gestureUntil && DateTime.UtcNow > _waveUntil;
        foreach (var wing in new[] { _left, _right })
        {
            var goal = GoalOf(wing);
            wing.Tip += (goal - wing.Tip) * Step(ms, 28);
            wing.Lift *= 1 - Step(ms, 38);
            rest &= (goal - wing.Tip).Length < 0.3 && wing.Lift < 0.03;
            Draw(wing);
        }
        if (!rest || Board.IsFading) return;
        Settle();
        CompositionTarget.Rendering -= OnFrame;
        _moving = false;
    }

    /// <summary>Share of the remaining way covered in <paramref name="ms"/>, independent of the frame rate.</summary>
    private static double Step(double ms, double timeConstant) => 1 - Math.Exp(-ms / timeConstant);

    private Point GoalOf(Wing wing)
    {
        if (Animate && !wing.IsLeft && DateTime.UtcNow < _waveUntil)
            return OnBody(200, 58 + 9 * Math.Sin((_waveUntil - DateTime.UtcNow).TotalMilliseconds / 55));
        return wing.Goal ?? new Point(Canvas.GetLeft(Owl) + Slide.X + wing.RestX, Canvas.GetTop(Board) + 4 + Slide.Y * 0.7);
    }

    /// <summary>A place on the owl, wherever it currently leans or jumps, in scene coordinates.</summary>
    private Point OnBody(double x, double y) => Owl.RenderTransform.Transform(new Point(x, y)) + new Vector(Canvas.GetLeft(Owl), 0);

    private void Settle()
    {
        (Slide.X, Slide.Y) = (_bodyGoal.X, _bodyGoal.Y);
        foreach (var wing in new[] { _left, _right }) { wing.Tip = GoalOf(wing); wing.Lift = 0; Draw(wing); }
    }

    private void GoToRest()
    {
        if (_left.Goal == null && _right.Goal == null && _bodyGoal == default) return;
        _left.Goal = _right.Goal = null;
        _bodyGoal = default;
        Move();
    }

    private void Draw(Wing wing)
    {
        const double tipRadius = 9.5;
        Point outer = OnBody(wing.OuterX, ShoulderY), inner = OnBody(wing.InnerX, ShoulderY);
        var shoulder = outer + (inner - outer) / 2;
        var along = wing.Tip - new Vector(0, wing.Lift * LiftHeight) - shoulder;
        // Short wings: a key further away lights up, but the wing only points at it.
        var length = Math.Clamp(along.Length, 1, MaxReach);
        along.Normalize();
        var tip = shoulder + along * length;

        // Perpendicular to the wing, pointing away from the body; turned over when the wing is raised.
        var turned = along.Y < 0;
        var side = new Vector(along.Y, -along.X) * (wing.IsLeft == turned ? 1 : -1);
        var bulge = Math.Min(Math.Clamp(26 - length * 0.16, 12, 22), length * 0.42);
        var sweep = wing.IsLeft == turned ? SweepDirection.Clockwise : SweepDirection.Counterclockwise;

        var shape = new StreamGeometry();
        using (var c = shape.Open())
        {
            c.BeginFigure(outer, isFilled: true, isClosed: true);
            c.QuadraticBezierTo(outer + (tip - outer) * 0.5 + side * bulge, tip + side * tipRadius, true, true);
            c.ArcTo(tip - side * tipRadius, new Size(tipRadius, tipRadius), 0, false, sweep, true, true);
            c.QuadraticBezierTo(inner + (tip - inner) * 0.5 - side * 4, inner, true, true);
            c.ArcTo(outer, new Size(12, 12), 0, false, sweep, true, true);
        }
        shape.Freeze();
        wing.Shape.Data = shape;
    }

    // ── face ─────────────────────────────────────────────────────────────────
    private void Update()
    {
        var now = DateTime.UtcNow;
        if (_look != Look.Mood && now >= _lookUntil) _look = Look.Mood;
        SetMood(_pace.At(now));
        if ((Mood is PetMood.Idle or PetMood.Asleep) && !Board.HasLitKeys) GoToRest();
        if (Mood == PetMood.Asleep || _look != Look.Mood || now < _nextBlink) return;
        _nextBlink = now.AddSeconds(3 + _random.NextDouble() * 5);
        if (Animate) Lids.BeginAnimation(ScaleTransform.ScaleYProperty, Ease(0.08, 1, 180));
    }

    public void SetMood(PetMood mood) { Mood = mood; ShowFace(); }

    private void ShowFace()
    {
        var asleep = _look == Look.Mood && Mood == PetMood.Asleep;
        EyesOpen.Visibility = Show(!asleep && (_look is Look.Mood or Look.Startled or Look.Annoyed));
        EyesClosed.Visibility = Snore.Visibility = Show(asleep);
        EyesHappy.Visibility = Show(_look == Look.Happy);
        EyesDizzy.Visibility = Show(_look == Look.Dizzy);
        Brows.Visibility = Show(_look == Look.Annoyed || _look == Look.Mood && _capsLock);
        Cheeks.Visibility = Show(_look is Look.Happy or Look.Annoyed || _look == Look.Mood && Mood == PetMood.Excited);
    }

    // ── eyes ─────────────────────────────────────────────────────────────────
    private void TurnEyes()
    {
        var goal = LookingAt();
        var gaze = new Vector(Gaze.X, Gaze.Y);
        if ((goal - gaze).Length < 0.1) return;
        gaze += (goal - gaze) * (Animate ? 0.4 : 1);
        (Gaze.X, Gaze.Y) = (gaze.X, gaze.Y);
    }

    /// <summary>At the keyboard while typing, at the pointer when idle, and straight ahead with any other face.</summary>
    private Vector LookingAt()
    {
        if (_look != Look.Mood) return default;
        if (Mood is PetMood.Typing or PetMood.Excited) return new Vector(0, 7);
        if (Mood != PetMood.Idle || !WatchPointer || !Animate || !Owl.IsVisible || !GetCursorPos(out var pointer)) return default;
        return Towards(new Point(pointer.X, pointer.Y) - Owl.PointToScreen(new Point(CenterX, 68)));
    }

    /// <summary>How far the pupils move for a pointer at this distance, in screen pixels: a little when it is close,
    /// to the rim of the eye when it is far away.</summary>
    public static Vector Towards(Vector distance)
    {
        const double rim = 9, farAway = 260;
        return distance.Length < 1 ? default : distance / distance.Length * rim * Math.Min(1, distance.Length / farAway);
    }

    private struct ScreenPoint { public int X, Y; }

    [DllImport("user32.dll")] private static extern bool GetCursorPos(out ScreenPoint point);

    private static Visibility Show(bool on) => on ? Visibility.Visible : Visibility.Collapsed;

    private static DoubleAnimation Ease(double from, double to, int ms)
        => new(from, to, TimeSpan.FromMilliseconds(ms)) { EasingFunction = new QuadraticEase { EasingMode = EasingMode.EaseIn }, FillBehavior = FillBehavior.Stop };
}
