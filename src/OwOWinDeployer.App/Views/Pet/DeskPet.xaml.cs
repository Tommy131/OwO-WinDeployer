using System.Windows;
using System.Windows.Controls;
using System.Windows.Media;
using OwOWinDeployer.App.Services.Audio;
using OwOWinDeployer.App.Services.Pets;
using OwOWinDeployer.App.Services.Sys;

namespace OwOWinDeployer.App.Views.Pet;

/// <summary>The pet at its desk. It types along, watches the mouse pointer, answers clicks, gets dizzy when the
/// pointer keeps circling it, and finds something to do when nobody is there. Going out is only announced
/// (<see cref="Leaving"/>); <see cref="PetTripWindow"/> shows the trip.</summary>
public partial class DeskPet : UserControl
{
    private static readonly TimeSpan ThinkEvery = TimeSpan.FromSeconds(0.4), HandRests = TimeSpan.FromSeconds(1.2);
    /// <summary>At night: how often it asks, and until when after the last input somebody counts as still up.</summary>
    private static readonly TimeSpan AskEvery = TimeSpan.FromMinutes(8), StillUp = TimeSpan.FromMinutes(2);
    /// <summary>Not a word about every song.</summary>
    private static readonly TimeSpan SongPause = TimeSpan.FromSeconds(20);
    private const double TurnsToWarn = 2, TurnsToDizzy = 4;

    public event Action<Trip>? Leaving;
    /// <summary>The pet is out and should come home.</summary>
    public event Action<Recall>? Recalled;

    private readonly TypingPace _pace = new();
    private readonly PokeRhythm _pokes = new();
    private readonly CircleWatch _circles = new();
    private readonly Random _random = new();
    private readonly IdlePlan _plan;
    private readonly FrameLoop _loop;
    private readonly Wing _left = new(new Point(78, 139)), _right = new(new Point(142, 139));

    private PetAct? _act;
    private double _actTime, _doingTime, _seconds, _sway, _bob;
    private PetPose _shown;
    private Vector _gaze;
    private double _blink = 1;   // 0 … 1 through a blink, 1 = none
    private DateTime _now, _nextThought, _nextBlink, _nextAntic, _nextDream;
    private TypingMood _typing;
    private Wing _lastWing;
    private bool _warned, _still, _night;
    private DateTime _nextQuestion;
    private Groove? _music;
    private DateTime _musicSaid, _nextMoodLine;
    private MusicMood _saidMood;
    private DateTime? _sentOutUntil;

    /// <summary>One wing, left and right as the user sees them, in the coordinates of the scene.</summary>
    private sealed class Wing(Point rest)
    {
        public readonly Point Rest = rest;
        public Point Outer, Inner;
        public Point? Goal;
        public DateTime UsedAt;
        public Point Tip = rest;
        public double Lift;
        public (Point, Point, Point) Drawn;
    }

    public DeskPet()
    {
        InitializeComponent();
        _plan = new IdlePlan(_random);
        Lines = new PetLines(_random);
        Design = Figure.Design;
        _lastWing = _left;
        _loop = new FrameLoop(OnFrame);
        IsVisibleChanged += (_, e) => { if (e.NewValue is true) _loop.Rate = FrameRate.Calm; else Halt(); };
        // The window can close without hiding first; a running loop would keep the control alive.
        Unloaded += (_, _) => Halt();
        OnFrame(1);
    }

    public PetLines Lines { get; }

    public PetDesign Design
    {
        get => Figure.Design;
        set
        {
            Figure.Design = Lines.Design = value;
            (_plan.Sleepy, _pokes.Patience) = (value.Temper.Sleepy, value.Temper.Patience);
            LeftWing.Wear(value);
            RightWing.Wear(value);
            (_left.Outer, _left.Inner) = value.LeftShoulder;
            (_right.Outer, _right.Inner) = value.RightShoulder;
            _left.Drawn = _right.Drawn = default;
        }
    }
    public Doing Doing { get; private set; }
    public KeyboardBoard Keyboard => Board;
    /// <summary>The pet is out; its keyboard stays.</summary>
    public bool IsAway { get; private set; }

    /// <summary>Off while the widget is paused: the pet then neither reacts to the pointer nor gets bored.</summary>
    public bool IsLive { get; set; } = true;
    public bool CapsLock { get; set; }
    /// <summary>Whether it is time to sleep. The pet then ignores everything; now and then it asks why the user is still up.</summary>
    public Func<bool> IsBedtime { get; set; } = () => false;
    /// <summary>Whether it may talk by itself right now, for example not during a presentation.</summary>
    public Func<bool> MayTalk { get; set; } = () => true;
    /// <summary>The music that plays right now, if the pet may listen.</summary>
    public Func<Groove?> Music { get; set; } = () => null;
    /// <summary>Whether going out is allowed right now.</summary>
    public Func<bool> MayLeave { get; set; } = () => false;
    public Func<TimeSpan> Idle { get; set; } = () => UserPresence.Idle;

    private static bool Animate => SystemParameters.ClientAreaAnimation;

    /// <summary>Where the feet of the pet are when it sits here, in screen pixels.</summary>
    public Point FeetOnScreen => Scene.PointToScreen(new Point(PetFigure.CenterX, PetFigure.FeetY));

    // ── typing ───────────────────────────────────────────────────────────────
    public void Tap(KeyTap tap)
    {
        _now = DateTime.UtcNow;
        _pace.Tap(_now);
        _nextThought = default;   // notice at once that the user is back
        var target = Board.Press(tap.Zone, tap.Press, tap.Spot, tap.Place) + new Vector(Canvas.GetLeft(Board), Canvas.GetTop(Board));
        if (_night) return;
        if (IsAway) { if (_sentOutUntil == null) Recalled?.Invoke(Recall.Typing); return; }

        // The pet faces the user, so the keys of the left hand are on the right. Each wing keeps to its side of the
        // middle, so they never cross; the space bar is for both in turn.
        var wing = target.X < PetFigure.CenterX ? _left : _right;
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
    /// <summary>Whether the element under the pointer belongs to the pet rather than to its keyboard.</summary>
    public bool IsPet(object? element) => element is Visual v && (v.IsDescendantOf(LeftWing) || v.IsDescendantOf(RightWing) || v.IsDescendantOf(Figure));

    public Poke? Click()
    {
        if (_night) return null;
        var now = DateTime.UtcNow;
        var poke = _pokes.At(now, Doing is Doing.Drowsy or Doing.Asleep, _typing != TypingMood.None);
        if (poke is not { } reaction) return null;
        Play(reaction switch
        {
            Poke.Hello => _random.Next(4) switch { 0 => PetActs.Hop, 1 => PetActs.WaveHello, 2 => PetActs.Sway, _ => PetActs.Dance },
            Poke.Giggle => PetActs.Giggle,
            Poke.Annoyed => PetActs.Annoyed,
            Poke.Dizzy => PetActs.Dizzy,
            Poke.Wake => PetActs.WakeUp,
            Poke.Forgive => PetActs.Forgive,
            _ => PetActs.Glance,
        });
        Say(reaction == Poke.Hello ? Lines.Greeting(DateTime.Now, CapsLock) : Lines.Pick(reaction.ToString().ToLowerInvariant()));
        return reaction;
    }

    public void Play(PetAct act)
    {
        (_act, _actTime) = (act, 0);
        if (_loop.Rate != FrameRate.Off) _loop.Rate = FrameRate.Full;
    }

    /// <summary>Whether it feels like talking; an average pet does with this probability.</summary>
    private bool Feels(double probability) => _random.NextDouble() < probability * Design.Temper.Chatty;

    private void Say(string words) => Bubble.Say(words.Replace("{time}", DateTime.Now.ToString("HH:mm")), new Point(PetFigure.CenterX, Figure.Design.HeadTop - (_night ? 16 : 0)), Scene.Width);

    // ── leaving and coming back ──────────────────────────────────────────────
    /// <summary>The trip is over and the pet sits at its desk again.</summary>
    public void ComeHome(bool welcome)
    {
        if (!IsAway) return;
        SetAway(false);
        if (!welcome) return;
        Play(PetActs.Land);
        Say(Lines.Pick("back"));
    }

    /// <summary>Sent out by the user: a trip that typing does not interrupt.</summary>
    public void SendOut()
    {
        if (IsAway || _night || !Animate) return;
        _sentOutUntil = DateTime.UtcNow.AddSeconds(50);
        SetAway(true);
        Leaving?.Invoke((Trip)_random.Next(1, 3));   // one that can be watched
    }

    public void Cheer(string words)
    {
        if (IsAway || _night) return;
        Play(PetActs.Dance);
        Say(words);
    }

    private void SetAway(bool away)
    {
        if (!away) _sentOutUntil = null;
        IsAway = away;
        Bubble.Hush();
        _act = null;
        Figure.Visibility = LeftWing.Visibility = RightWing.Visibility = away ? Visibility.Hidden : Visibility.Visible;
        Note.Visibility = away ? Visibility.Visible : Visibility.Collapsed;
    }

    // ── what to do next ──────────────────────────────────────────────────────
    private void Think(TimeSpan idle)
    {
        _typing = _pace.At(_now);
        _still = idle > IdlePlan.StillAfter;
        var night = IsLive && IsBedtime();
        if (night && !_night)
        {
            _sentOutUntil = null;
            _nextQuestion = _now.AddSeconds(4);
            _music = null;
            if (!IsAway && Doing is not (Doing.Asleep or Doing.Drowsy)) Play(PetActs.Yawn);
        }
        _night = night;
        if (_sentOutUntil is { } until)
        {
            if (_now >= until) { _sentOutUntil = null; Recalled?.Invoke(Recall.Enough); }
            return;
        }
        // Dizzy or in the middle of something: finish that first.
        if (_act != null && !IsAway && Doing == Doing.Awake && !_night) return;

        var before = Doing;
        Doing = IsLive ? _plan.At(idle, IsAway || Animate && MayLeave()) : Doing.Awake;
        // Nobody sleeps or leaves during a good song, until probably nobody is listening either.
        if (_music != null && !IsAway && !_still) Doing = Doing.Dancing;
        if (_night) Doing = Doing.Asleep;
        if (Doing != before)
        {
            _doingTime = 0;
            if (IsAway) { if (Doing != Doing.Away) Recalled?.Invoke(Doing == Doing.Awake ? Recall.Pointer : Recall.Enough); }
            else if (Doing == Doing.Away) { SetAway(true); Leaving?.Invoke(_plan.Trip); }
            else if (Doing is Doing.Awake or Doing.Dancing && before is Doing.Drowsy or Doing.Asleep)
            {
                Play(PetActs.WakeUp);
                if (Feels(0.35)) Say(Lines.Pick("wake"));
            }
            if (!IsAway && !_night && (Doing == Doing.Dancing || before == Doing.Dancing && _music == null) && _now - _musicSaid > SongPause)
            {
                _musicSaid = _now;
                Say(Lines.Pick(Doing == Doing.Dancing ? "music" : "musicover"));
            }
            if (Doing == Doing.Dancing) (_saidMood, _nextMoodLine) = (MusicMood.Unknown, _now.AddSeconds(5));
            if (Doing == Doing.Bored) _nextAntic = _now.AddSeconds(2);
            if (Doing == Doing.Asleep) _nextDream = _now.AddSeconds(12);
        }
        if (IsAway) return;

        // Says how the music feels when it notices, and now and then again.
        if (Doing == Doing.Dancing && _music is { Mood: not MusicMood.Unknown } heard && (_now >= _nextMoodLine || heard.IsTaught && heard.Mood != _saidMood) && (_typing == TypingMood.None || heard.Mood != _saidMood))
        {
            var changed = heard.Mood != _saidMood;
            _saidMood = heard.Mood;
            _nextMoodLine = _now.AddSeconds(changed ? 30 : 60 / Design.Temper.Chatty);
            if (changed || Feels(0.7)) Say(Lines.Pick("music" + heard.Mood.ToString().ToLowerInvariant()));
        }
        if (Doing == Doing.Bored && _now >= _nextAntic)
        {
            _nextAntic = _now.AddSeconds((8 + _random.Next(6)) / Design.Temper.Playful);
            Play(PetActs.Antic(Design, _random));
            if (Feels(0.35)) Say(Lines.Pick("bored"));
        }
        if (_night)
        {
            // Only somebody who is still up needs to hear it.
            if (_now < _nextQuestion || idle > StillUp || !MayTalk()) return;
            _nextQuestion = _now + AskEvery + TimeSpan.FromMinutes(_random.Next(5));
            Say(Lines.Pick("bedtime"));
            return;
        }
        if (Doing == Doing.Asleep && !_still && _now >= _nextDream)
        {
            _nextDream = _now.AddSeconds((35 + _random.Next(40)) / Design.Temper.Chatty);
            Say(Lines.Pick("dream"));
        }
    }

    /// <summary>The pointer relative to the eyes, in screen pixels.</summary>
    private Vector? PointerOffset()
        => IsLive && Figure.IsVisible && UserPresence.Pointer is { } pointer ? pointer - Scene.PointToScreen(new Point(PetFigure.CenterX, PetFigure.EyesY)) : null;

    /// <summary>Following the pointer round and round makes dizzy.</summary>
    public void Watch(Vector offset, DateTime now)
    {
        if (_pokes.IsDizzy(now) || Doing is not (Doing.Awake or Doing.Bored or Doing.Dancing)) { _circles.Reset(); return; }
        var turns = _circles.Turns(now, offset);
        if (turns < TurnsToWarn) { _warned = false; return; }
        if (turns >= TurnsToDizzy)
        {
            _circles.Reset();
            _pokes.MakeDizzy(now);
            Play(PetActs.Dizzy);
            Say(Lines.Pick("dizzy"));
        }
        else if (!_warned)
        {
            _warned = true;
            Play(PetActs.Woozy);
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
        _music = IsLive && IsVisible && !_night ? Music() : null;
        if (_now >= _nextThought && IsVisible) { _nextThought = _now + ThinkEvery; Think(Idle()); }
        if (IsAway) { _loop.Rate = Board.IsMoving ? FrameRate.Full : FrameRate.Calm; return; }

        if (!_still) _seconds += ms / 1000;
        _doingTime += ms / 1000;
        _actTime += ms / 1000;
        if (_act != null && _actTime >= _act.Seconds) _act = null;
        var pointer = PointerOffset();
        if (pointer is { } offset && IsVisible) Watch(offset, _now);

        var goal = _act?.At(_actTime) ?? Doing switch
        {
            Doing.Dancing when _music is { } m => _typing != TypingMood.None ? PetActs.Bobbing(m.Beats) : PetActs.Dancing(m.Beats, m.Energy + 0.25 * (Design.Temper.Playful - 1), m.Mood),
            Doing.Drowsy => PetActs.NodOff(_doingTime), Doing.Asleep => PetActs.Sleep(_seconds),
            _ => default,
        };
        if (Animate && !_still) goal = PetActs.Fidget(goal, _seconds);
        var pose = Animate ? Soften(goal, ms) : goal with { Tilt = 0, Rise = 0, Stretch = 0, Slide = 0, Tail = 0, Ears = 0, LeftWing = null, RightWing = null };
        _shown = pose;
        // Cut off the endless tails, so that at rest nothing changes from frame to frame.
        _sway = Math.Abs(_sway) < 0.02 ? 0 : _sway * (1 - Step(ms, 120));
        _bob = _bob < 0.01 ? 0 : _bob * (1 - Step(ms, 50));
        pose.Tilt += _sway;
        pose.Stretch -= 0.03 * _bob;
        pose.Lids = Math.Max(pose.Lids, Blink(ms));

        var look = pose.Gaze ?? (_typing != TypingMood.None ? new Vector(0, 8) : pointer is { } p && Animate ? Towards(p) : default);
        if ((look - _gaze).Length > 0.05) _gaze += (look - _gaze) * (Animate ? Step(ms, 60) : 1);
        Figure.Frowning = CapsLock;
        Figure.Listening = _music != null;
        Figure.WearsNightcap = _night && _act == null;
        Figure.Blushing = _typing == TypingMood.Excited;
        Figure.Display(pose, _gaze, _act != null ? _actTime : _seconds);

        var moving = Move(_left, LeftWing, pose.LeftWing, ms) | Move(_right, RightWing, pose.RightWing, ms);
        if (_loop.Rate == FrameRate.Off) return;
        _loop.Rate = _still && _act == null ? FrameRate.Slow : _act != null || moving || Board.IsMoving || Math.Abs(_sway) > 0.1 ? FrameRate.Full
            : Doing == Doing.Asleep ? FrameRate.Gentle : FrameRate.Calm;
    }

    /// <summary>One act follows another without a jump.</summary>
    private PetPose Soften(PetPose goal, double ms)
    {
        var share = Step(ms, 35);
        double Near(double from, double to, double close) => Math.Abs(to - from) < close ? to : from + (to - from) * share;
        return goal with
        {
            Tilt = Near(_shown.Tilt, goal.Tilt, 0.02),
            Rise = Near(_shown.Rise, goal.Rise, 0.02),
            Slide = Near(_shown.Slide, goal.Slide, 0.02),
            Tail = Near(_shown.Tail, goal.Tail, 0.005),
            Ears = Near(_shown.Ears, goal.Ears, 0.005),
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

    private bool Move(Wing wing, PetArm shape, Point? posed, double ms)
    {
        if (wing.Goal != null && _now - wing.UsedAt > HandRests) wing.Goal = null;
        // A posed wing belongs to the body; a typing one to the keyboard, which does not move.
        var goal = posed is { } place ? Figure.OnBody(place) : wing.Goal ?? wing.Rest + new Vector(0, Math.Max(0, -_shown.Rise * 0.4));
        wing.Tip += (goal - wing.Tip) * (Animate ? Step(ms, 26) : 1);
        wing.Lift *= Animate ? 1 - Step(ms, 38) : 0;
        // Redrawing the window is what costs; most of the time the wings lie still.
        var now = (Figure.OnBody(wing.Outer), Figure.OnBody(wing.Inner), wing.Tip - new Vector(0, 11 * wing.Lift));
        if (Differs(now.Item1, wing.Drawn.Item1) || Differs(now.Item2, wing.Drawn.Item2) || Differs(now.Item3, wing.Drawn.Item3))
        {
            wing.Drawn = now;
            shape.Reach(now.Item1, now.Item2, now.Item3);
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
