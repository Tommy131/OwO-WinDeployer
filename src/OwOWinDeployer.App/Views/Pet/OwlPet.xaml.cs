using System.Windows;
using System.Windows.Controls;
using System.Windows.Media;
using System.Windows.Media.Animation;
using System.Windows.Threading;
using OwOWinDeployer.App.Services.Sys;

namespace OwOWinDeployer.App.Views.Pet;

/// <summary>The owl at its keyboard. A key press moves the wing of that side; when the key is known it lights up and
/// the wing goes to it. Frames are computed only until everything has come to rest. When Windows is set to show no
/// animations, the poses change without movement.</summary>
public partial class OwlPet : UserControl
{
    private const double RestY = 141, LiftHeight = 12;

    private readonly TypingPace _pace = new(DateTime.UtcNow);
    private readonly DispatcherTimer _tick;
    private readonly Random _random = new();
    private readonly Wing _left, _right;
    private DateTime _nextBlink = DateTime.UtcNow.AddSeconds(4);
    private double _slideGoal;
    private TimeSpan _lastFrame;
    private bool _moving;

    /// <summary>One wing. Shoulder and resting place are relative to the owl, the goal is a place on the keyboard.</summary>
    private sealed class Wing(System.Windows.Shapes.Path shape, double outerX, double innerX, double restX)
    {
        public readonly System.Windows.Shapes.Path Shape = shape;
        public readonly double OuterX = outerX, InnerX = innerX, RestX = restX;
        public Point? Goal;
        public Point Tip;
        public double Lift;
    }

    public OwlPet()
    {
        InitializeComponent();
        _left = new Wing(LeftWing, 45, 65, 76);
        _right = new Wing(RightWing, 175, 155, 144);
        Settle();
        _tick = new DispatcherTimer { Interval = TimeSpan.FromMilliseconds(400) };
        _tick.Tick += (_, _) => Update();
        IsVisibleChanged += (_, e) => { if (e.NewValue is true) _tick.Start(); else Halt(); };
        // The window can close without hiding first; a running timer would keep the control alive.
        Unloaded += (_, _) => Halt();
    }

    private static bool Animate => SystemParameters.ClientAreaAnimation;

    public PetMood Mood { get; private set; }
    public KeyboardBoard Keyboard => Board;

    public bool CapsLock { set => Brows.Visibility = Show(value); }

    /// <summary>Without the owl only the keyboard remains, and the space above it goes.</summary>
    public bool ShowOwl
    {
        set
        {
            Owl.Visibility = LeftWing.Visibility = RightWing.Visibility = Show(value);
            Scene.Margin = new Thickness(0, value ? 0 : -Canvas.GetTop(Board), 0, 0);
        }
    }

    public void Tap(KeyHand hand, int? key)
    {
        _pace.Tap(DateTime.UtcNow);
        Update();
        var wing = hand == KeyHand.Left ? _left : _right;
        if (key is { } id)
        {
            Board.Press(id);
            if (Board.TouchPoint(id) is { } at)
            {
                wing.Goal = at + new Vector(0, Canvas.GetTop(Board));
                var column = (at.X - KeyboardBoard.Padding) / KeyboardBoard.Unit;
                var place = column >= KeyMap.NumpadX ? 145 : column >= KeyMap.NavigationX ? 80 : 0;
                // The other wing comes along instead of stretching back to its last key.
                if (place != _slideGoal) (wing == _left ? _right : _left).Goal = null;
                _slideGoal = place;
            }
        }
        // The wing starts raised and strikes at once, so the movement does not lag behind the key.
        wing.Lift = 1;
        if (Animate) Body.BeginAnimation(ScaleTransform.ScaleYProperty, Ease(0.975, 1, 140));
        Move();
    }

    public void Release(int key) { Board.Release(key); Move(); }

    /// <summary>Forget every key at once, e.g. when the widget is paused.</summary>
    public void ReleaseAll() { Board.ReleaseAll(); GoToRest(); }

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
        Slide.X += (_slideGoal - Slide.X) * Step(ms, 70);
        var rest = Math.Abs(_slideGoal - Slide.X) < 0.3;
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

    private Point GoalOf(Wing wing) => wing.Goal ?? new Point(Canvas.GetLeft(Owl) + _slideGoal + wing.RestX, RestY);

    private void Settle()
    {
        Slide.X = _slideGoal;
        foreach (var wing in new[] { _left, _right }) { wing.Tip = GoalOf(wing); wing.Lift = 0; Draw(wing); }
    }

    private void GoToRest()
    {
        if (_left.Goal == null && _right.Goal == null && _slideGoal == 0) return;
        _left.Goal = _right.Goal = null;
        _slideGoal = 0;
        Move();
    }

    private void Draw(Wing wing)
    {
        const double shoulderY = 94, tipRadius = 8;
        var x = Canvas.GetLeft(Owl) + Slide.X;
        Point outer = new(x + wing.OuterX, shoulderY), inner = new(x + wing.InnerX, shoulderY);
        var tip = wing.Tip - new Vector(0, wing.Lift * LiftHeight);
        var along = tip - inner;
        // A wing at rest is plump; reaching for a far key makes it slender.
        var bulge = Math.Clamp(30 - along.Length * 0.12, 10, 24);
        along.Normalize();
        // Perpendicular to the wing, pointing away from the body.
        var side = new Vector(along.Y, -along.X) * (wing.OuterX < wing.InnerX ? -1 : 1);

        var shape = new StreamGeometry();
        using (var c = shape.Open())
        {
            c.BeginFigure(outer, isFilled: true, isClosed: true);
            c.QuadraticBezierTo(outer + (tip - outer) * 0.5 + side * bulge, tip + side * tipRadius, true, true);
            c.ArcTo(tip - side * tipRadius, new Size(tipRadius, tipRadius), 0, false, wing.OuterX < wing.InnerX ? SweepDirection.Counterclockwise : SweepDirection.Clockwise, true, true);
            c.QuadraticBezierTo(inner + (tip - inner) * 0.5 - side * 4, inner, true, true);
            c.ArcTo(outer, new Size(11, 11), 0, false, wing.OuterX < wing.InnerX ? SweepDirection.Counterclockwise : SweepDirection.Clockwise, true, true);
        }
        shape.Freeze();
        wing.Shape.Data = shape;
    }

    // ── mood ─────────────────────────────────────────────────────────────────
    private void Update()
    {
        var now = DateTime.UtcNow;
        SetMood(_pace.At(now));
        if ((Mood is PetMood.Idle or PetMood.Asleep) && !Board.HasLitKeys) GoToRest();
        if (Mood == PetMood.Asleep || now < _nextBlink) return;
        _nextBlink = now.AddSeconds(3 + _random.NextDouble() * 5);
        if (Animate) Lids.BeginAnimation(ScaleTransform.ScaleYProperty, Ease(0.08, 1, 180));
    }

    public void SetMood(PetMood mood)
    {
        Mood = mood;
        var asleep = mood == PetMood.Asleep;
        EyesOpen.Visibility = Show(!asleep);
        EyesClosed.Visibility = Snore.Visibility = Show(asleep);
        Cheeks.Visibility = Show(mood == PetMood.Excited);
        Gaze.Y = mood is PetMood.Typing or PetMood.Excited ? 7 : 0;   // looks at the keyboard
    }

    private static Visibility Show(bool on) => on ? Visibility.Visible : Visibility.Collapsed;

    private static DoubleAnimation Ease(double from, double to, int ms)
        => new(from, to, TimeSpan.FromMilliseconds(ms)) { EasingFunction = new QuadraticEase { EasingMode = EasingMode.EaseIn }, FillBehavior = FillBehavior.Stop };
}
