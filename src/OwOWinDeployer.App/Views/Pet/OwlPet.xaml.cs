using System.Windows;
using System.Windows.Controls;
using System.Windows.Media;
using OwOWinDeployer.App.Services.Sys;

namespace OwOWinDeployer.App.Views.Pet;

/// <summary>The owl at its desk. It types along, watches the mouse pointer, answers clicks, gets dizzy when the
/// pointer keeps circling it, and finds something to do when nobody is there. Going out is only announced
/// (<see cref="Leaving"/>); <see cref="OwlTripWindow"/> shows the trip.</summary>
public partial class OwlPet : UserControl
{
    private static readonly TimeSpan ThinkEvery = TimeSpan.FromSeconds(0.4), HandRests = TimeSpan.FromSeconds(1.2);
    private const double TurnsToWarn = 2, TurnsToDizzy = 4;

    public event Action<Trip>? Leaving;
    /// <summary>The owl is out and should come home.</summary>
    public event Action<Recall>? Recalled;

    private readonly TypingPace _pace = new();
    private readonly PokeRhythm _pokes = new();
    private readonly CircleWatch _circles = new();
    private readonly Random _random = new();
    private readonly IdlePlan _plan;
    private readonly FrameLoop _loop;
    private readonly Wing _left = new(new Point(44, 106), new Point(68, 106), new Point(78, 139)), _right = new(new Point(176, 106), new Point(152, 106), new Point(142, 139));

    private OwlAct? _act;
    private double _actTime, _doingTime, _seconds, _sway, _bob;
    private OwlPose _shown;
    private Vector _gaze;
    private double _blink = 1;   // 0 … 1 through a blink, 1 = none
    private DateTime _now, _nextThought, _nextBlink, _nextAntic, _nextDream;
    private TypingMood _typing;
    private Wing _lastWing;
    private bool _warned, _still;
    private DateTime? _sentOutUntil;

    /// <summary>One wing, left and right as the user sees them, in the coordinates of the scene.</summary>
    private sealed class Wing(Point outer, Point inner, Point rest)
    {
        public readonly Point Outer = outer, Inner = inner, Rest = rest;
        public Point? Goal;
        public DateTime UsedAt;
        public Point Tip = rest;
        public double Lift;
        public (Point, Point, Point) Drawn;
    }

    public OwlPet()
    {
        InitializeComponent();
        _plan = new IdlePlan(_random);
        Lines = new PetLines(_random);
        _lastWing = _left;
        _loop = new FrameLoop(OnFrame);
        IsVisibleChanged += (_, e) => { if (e.NewValue is true) _loop.Rate = FrameRate.Calm; else Halt(); };
        // The window can close without hiding first; a running loop would keep the control alive.
        Unloaded += (_, _) => Halt();
        OnFrame(1);
    }

    public PetLines Lines { get; }
    public Doing Doing { get; private set; }
    public KeyboardBoard Keyboard => Board;
    /// <summary>The owl is out; its keyboard stays.</summary>
    public bool IsAway { get; private set; }

    /// <summary>Off while the widget is paused: the owl then neither reacts to the pointer nor gets bored.</summary>
    public bool IsLive { get; set; } = true;
    public bool CapsLock { get; set; }
    /// <summary>Whether going out is allowed right now.</summary>
    public Func<bool> MayLeave { get; set; } = () => false;
    public Func<TimeSpan> Idle { get; set; } = () => UserPresence.Idle;

    private static bool Animate => SystemParameters.ClientAreaAnimation;

    /// <summary>Where the feet of the owl are when it sits here, in screen pixels.</summary>
    public Point FeetOnScreen => Scene.PointToScreen(new Point(OwlFigure.CenterX, OwlFigure.FeetY));

    // ── typing ───────────────────────────────────────────────────────────────
    public void Tap(KeyTap tap)
    {
        _now = DateTime.UtcNow;
        _pace.Tap(_now);
        _nextThought = default;   // notice at once that the user is back
        var target = Board.Press(tap.Zone, tap.Press) + new Vector(Canvas.GetLeft(Board), Canvas.GetTop(Board));
        if (IsAway) { if (_sentOutUntil == null) Recalled?.Invoke(Recall.Typing); return; }

        // The owl faces the user, so the keys of the left hand are on the right. Each wing keeps to its side of the
        // middle, so they never cross; the space bar is for both in turn.
        var wing = target.X < OwlFigure.CenterX ? _left : _right;
        if (tap.Zone == KeyZone.Space)
        {
            wing = _lastWing == _left ? _right : _left;
            target.X += wing == _left ? -26 : 26;
        }
        _lastWing = wing;
        (wing.Goal, wing.UsedAt) = (target, _now);
        // The wing starts raised and strikes at once, so the movement does not lag behind the key.
        wing.Lift = 1;
        _bob = 1;
        _sway = wing == _left ? -2.2 : 2.2;
        if (!Animate) Board.Advance(1000);
        if (_loop.Rate != FrameRate.Off) _loop.Rate = FrameRate.Full;
    }

    public void Release(int press) => Board.Release(press);
    public void ReleaseAll() { Board.ReleaseAll(); _left.Goal = _right.Goal = null; }

    // ── clicks ───────────────────────────────────────────────────────────────
    /// <summary>Whether the element under the pointer belongs to the owl rather than to its keyboard.</summary>
    public bool IsOwl(object? element) => element is Visual v && (ReferenceEquals(v, LeftWing) || ReferenceEquals(v, RightWing) || v.IsDescendantOf(Owl));

    public Poke? Click()
    {
        var now = DateTime.UtcNow;
        var poke = _pokes.At(now, Doing is Doing.Drowsy or Doing.Asleep, _typing != TypingMood.None);
        if (poke is not { } reaction) return null;
        Play(reaction switch
        {
            Poke.Hello => _random.Next(4) switch { 0 => OwlActs.Hop, 1 => OwlActs.WaveHello, 2 => OwlActs.Sway, _ => OwlActs.Dance },
            Poke.Giggle => OwlActs.Giggle,
            Poke.Annoyed => OwlActs.Annoyed,
            Poke.Dizzy => OwlActs.Dizzy,
            Poke.Wake => OwlActs.WakeUp,
            Poke.Forgive => OwlActs.Forgive,
            _ => OwlActs.Glance,
        });
        Say(reaction == Poke.Hello ? Lines.Greeting(DateTime.Now, CapsLock) : Lines.Pick(reaction.ToString().ToLowerInvariant()));
        return reaction;
    }

    public void Play(OwlAct act)
    {
        (_act, _actTime) = (act, 0);
        if (_loop.Rate != FrameRate.Off) _loop.Rate = FrameRate.Full;
    }

    private void Say(string words) => Bubble.Say(words, new Point(OwlFigure.CenterX, 27), Scene.Width);

    // ── leaving and coming back ──────────────────────────────────────────────
    /// <summary>The trip is over and the owl sits at its desk again.</summary>
    public void ComeHome(bool welcome)
    {
        if (!IsAway) return;
        SetAway(false);
        if (!welcome) return;
        Play(OwlActs.Land);
        Say(Lines.Pick("back"));
    }

    /// <summary>Sent out by the user: a trip that typing does not interrupt.</summary>
    public void SendOut()
    {
        if (IsAway || !Animate) return;
        _sentOutUntil = DateTime.UtcNow.AddSeconds(50);
        SetAway(true);
        Leaving?.Invoke((Trip)_random.Next(1, 3));   // one that can be watched
    }

    public void Cheer(string words)
    {
        if (IsAway) return;
        Play(OwlActs.Dance);
        Say(words);
    }

    private void SetAway(bool away)
    {
        if (!away) _sentOutUntil = null;
        IsAway = away;
        Bubble.Hush();
        _act = null;
        Owl.Visibility = LeftWing.Visibility = RightWing.Visibility = away ? Visibility.Hidden : Visibility.Visible;
        Note.Visibility = away ? Visibility.Visible : Visibility.Collapsed;
    }

    // ── what to do next ──────────────────────────────────────────────────────
    private void Think(TimeSpan idle)
    {
        _typing = _pace.At(_now);
        _still = idle > IdlePlan.StillAfter;
        if (_sentOutUntil is { } until)
        {
            if (_now >= until) { _sentOutUntil = null; Recalled?.Invoke(Recall.Enough); }
            return;
        }
        // Dizzy or in the middle of something: finish that first.
        if (_act != null && !IsAway && Doing == Doing.Awake) return;

        var before = Doing;
        Doing = IsLive ? _plan.At(idle, IsAway || Animate && MayLeave()) : Doing.Awake;
        if (Doing != before)
        {
            _doingTime = 0;
            if (IsAway) { if (Doing != Doing.Away) Recalled?.Invoke(Doing == Doing.Awake ? Recall.Pointer : Recall.Enough); }
            else if (Doing == Doing.Away) { SetAway(true); Leaving?.Invoke(_plan.Trip); }
            else if (Doing == Doing.Awake && before is Doing.Drowsy or Doing.Asleep)
            {
                Play(OwlActs.WakeUp);
                if (_random.Next(3) == 0) Say(Lines.Pick("wake"));
            }
            if (Doing == Doing.Bored) _nextAntic = _now.AddSeconds(2);
            if (Doing == Doing.Asleep) _nextDream = _now.AddSeconds(12);
        }
        if (IsAway) return;

        if (Doing == Doing.Bored && _now >= _nextAntic)
        {
            _nextAntic = _now.AddSeconds(8 + _random.Next(6));
            Play(OwlActs.Antics[_random.Next(OwlActs.Antics.Length)]);
            if (_random.Next(3) == 0) Say(Lines.Pick("bored"));
        }
        if (Doing == Doing.Asleep && !_still && _now >= _nextDream)
        {
            _nextDream = _now.AddSeconds(35 + _random.Next(40));
            Say(Lines.Pick("dream"));
        }
    }

    /// <summary>The pointer relative to the eyes, in screen pixels.</summary>
    private Vector? PointerOffset()
        => IsLive && Owl.IsVisible && UserPresence.Pointer is { } pointer ? pointer - Scene.PointToScreen(new Point(OwlFigure.CenterX, OwlFigure.EyesY)) : null;

    /// <summary>Following the pointer round and round makes dizzy.</summary>
    public void Watch(Vector offset, DateTime now)
    {
        if (_pokes.IsDizzy(now) || Doing is not (Doing.Awake or Doing.Bored)) { _circles.Reset(); return; }
        var turns = _circles.Turns(now, offset);
        if (turns < TurnsToWarn) { _warned = false; return; }
        if (turns >= TurnsToDizzy)
        {
            _circles.Reset();
            _pokes.MakeDizzy(now);
            Play(OwlActs.Dizzy);
            Say(Lines.Pick("dizzy"));
        }
        else if (!_warned)
        {
            _warned = true;
            Play(OwlActs.Woozy);
            Say(Lines.Pick("spin"));
        }
    }

    // ── drawing ──────────────────────────────────────────────────────────────
    private void Halt() { _loop.Rate = FrameRate.Off; Bubble.Hush(); }

    private void OnFrame(double elapsed)
    {
        _now = DateTime.UtcNow;
        var ms = Math.Min(elapsed, 60);   // after a pause continue instead of jumping
        Board.Advance(ms);
        if (_now >= _nextThought && IsVisible) { _nextThought = _now + ThinkEvery; Think(Idle()); }
        if (IsAway) { _loop.Rate = Board.IsMoving ? FrameRate.Full : FrameRate.Calm; return; }

        if (!_still) _seconds += ms / 1000;
        _doingTime += ms / 1000;
        _actTime += ms / 1000;
        if (_act != null && _actTime >= _act.Seconds) _act = null;
        var pointer = PointerOffset();
        if (pointer is { } offset && IsVisible) Watch(offset, _now);

        var goal = _act?.At(_actTime) ?? Doing switch { Doing.Drowsy => OwlActs.NodOff(_doingTime), Doing.Asleep => OwlActs.Sleep(_seconds), _ => default };
        var pose = Animate ? Soften(goal, ms) : goal with { Tilt = 0, Rise = 0, Stretch = 0, LeftWing = null, RightWing = null };
        _shown = pose;
        // Cut off the endless tails, so that at rest nothing changes from frame to frame.
        _sway = Math.Abs(_sway) < 0.02 ? 0 : _sway * (1 - Step(ms, 120));
        _bob = _bob < 0.01 ? 0 : _bob * (1 - Step(ms, 50));
        pose.Tilt += _sway;
        pose.Stretch -= 0.03 * _bob;
        pose.Lids = Math.Max(pose.Lids, Blink(ms));

        var look = pose.Gaze ?? (_typing != TypingMood.None ? new Vector(0, 8) : pointer is { } p && Animate ? Towards(p) : default);
        if ((look - _gaze).Length > 0.05) _gaze += (look - _gaze) * (Animate ? Step(ms, 60) : 1);
        Owl.Frowning = CapsLock;
        Owl.Blushing = _typing == TypingMood.Excited;
        Owl.Display(pose, _gaze, _act != null ? _actTime : _seconds);

        var moving = Move(_left, LeftWing, pose.LeftWing, ms) | Move(_right, RightWing, pose.RightWing, ms);
        if (_loop.Rate == FrameRate.Off) return;
        _loop.Rate = _still && _act == null ? FrameRate.Slow : _act != null || moving || Board.IsMoving || Math.Abs(_sway) > 0.1 ? FrameRate.Full
            : Doing == Doing.Asleep ? FrameRate.Gentle : FrameRate.Calm;
    }

    /// <summary>One act follows another without a jump.</summary>
    private OwlPose Soften(OwlPose goal, double ms)
    {
        var share = Step(ms, 35);
        double Near(double from, double to, double close) => Math.Abs(to - from) < close ? to : from + (to - from) * share;
        return goal with
        {
            Tilt = Near(_shown.Tilt, goal.Tilt, 0.02),
            Rise = Near(_shown.Rise, goal.Rise, 0.02),
            Stretch = Near(_shown.Stretch, goal.Stretch, 0.0005),
            Lids = Near(_shown.Lids, goal.Lids, 0.005),
            Mouth = Near(_shown.Mouth, goal.Mouth, 0.005),
            Bubble = Near(_shown.Bubble, goal.Bubble, 0.005),
        };
    }

    private double Blink(double ms)
    {
        if (_blink >= 1 && _now >= _nextBlink && Animate)
        {
            _nextBlink = _now.AddSeconds(2.5 + _random.NextDouble() * 4);
            _blink = 0;
        }
        if (_blink >= 1) return 0;
        _blink += ms / 190;
        return Math.Sin(Math.PI * Math.Clamp(_blink, 0, 1));
    }

    private bool Move(Wing wing, System.Windows.Shapes.Path shape, Point? posed, double ms)
    {
        if (wing.Goal != null && _now - wing.UsedAt > HandRests) wing.Goal = null;
        // A posed wing belongs to the body; a typing one to the keyboard, which does not move.
        var goal = posed is { } place ? Owl.OnBody(place) : wing.Goal ?? wing.Rest + new Vector(0, Math.Max(0, -_shown.Rise * 0.4));
        wing.Tip += (goal - wing.Tip) * (Animate ? Step(ms, 26) : 1);
        wing.Lift *= Animate ? 1 - Step(ms, 38) : 0;
        // Redrawing the window is what costs; most of the time the wings lie still.
        var now = (Owl.OnBody(wing.Outer), Owl.OnBody(wing.Inner), wing.Tip - new Vector(0, 11 * wing.Lift));
        if (Differs(now.Item1, wing.Drawn.Item1) || Differs(now.Item2, wing.Drawn.Item2) || Differs(now.Item3, wing.Drawn.Item3))
        {
            wing.Drawn = now;
            shape.Data = WingShape.Build(now.Item1, now.Item2, now.Item3);
        }
        return (goal - wing.Tip).Length > 0.4 || wing.Lift > 0.03;
    }

    private static bool Differs(Point a, Point b) => (a - b).LengthSquared > 0.01;

    /// <summary>Share of the remaining way covered in <paramref name="ms"/>, independent of the frame rate.</summary>
    public static double Step(double ms, double timeConstant) => 1 - Math.Exp(-ms / timeConstant);

    /// <summary>How far the pupils move for a pointer at this distance, in screen pixels: a little when it is close,
    /// to the rim of the eye when it is far away.</summary>
    public static Vector Towards(Vector distance)
    {
        const double rim = 9, farAway = 260;
        return distance.Length < 1 ? default : distance / distance.Length * rim * Math.Min(1, distance.Length / farAway);
    }
}
