using System.Windows;
using System.Windows.Controls;
using System.Windows.Media;
using System.Windows.Media.Animation;
using System.Windows.Shapes;
using OwOWinDeployer.App.Services.Audio;
using OwOWinDeployer.App.Services.Pets;
using OwOWinDeployer.App.Services.Sys;

namespace OwOWinDeployer.App.Views.Pet;

/// <summary>The pet at its desk. It types along, watches the mouse pointer, answers clicks, gets dizzy when the
/// pointer keeps circling it, hugs the pointer that picks it up, eats what it is given, and finds something to do when nobody is there. Going out is only announced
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
    private bool _remoteMusic;
    /// <summary>The song of the other computer that the pet named last.</summary>
    private MusicTitle? _namedSong;
    private double _unnamedFor;
    private readonly MusicFlow _flow = new();
    private MusicScene _scene;
    private DateTime _musicSaid, _nextMoodLine;
    private MusicMood _saidMood;
    private DateTime? _sentOutUntil;

    // ── carried, stroked and fed ──
    /// <summary>Now and then it says that it would like something; not more often than this.</summary>
    private static readonly TimeSpan WishPause = TimeSpan.FromMinutes(25), LiftSeries = TimeSpan.FromSeconds(45);
    private readonly TranslateTransform _boardLag = new(), _foodAt = new();
    private readonly ScaleTransform _foodSize = new() { CenterX = 22, CenterY = 22 };
    private readonly RotateTransform _foodTilt = new() { CenterX = 22, CenterY = 22 };
    private readonly Queue<DateTime> _lifts = new();
    private StrokeWatch _strokes = new();
    private Dangle? _dangle;                       // while it hangs from the pointer
    private double _liftedFor, _dust = 1;
    private Point _carriedTo;
    private double _strokedFor;
    private DateTime _strokedAt, _nextWish;
    private Snack? _offered;
    private readonly Queue<(string Words, double At)> _later = new();     // said at these seconds of the act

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
        Bubble.Finished += () => { if (IsReporting) ReportNext(); };
        _plan = new IdlePlan(_random);
        Lines = new PetLines(_random);
        Design = Figure.Design;
        _lastWing = _left;
        Board.RenderTransform = _boardLag;
        Food.RenderTransform = new TransformGroup { Children = { _foodSize, _foodTilt, _foodAt } };
        for (var i = 0; i < 6; i++) Dust.Children.Add(new Ellipse { Width = 14, Height = 14, Fill = new SolidColorBrush(Color.FromRgb(0xE4, 0xDF, 0xD6)), Stroke = Brushes.White, StrokeThickness = 1.5 });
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
    /// <summary>Asked while it sleeps for the night: the bubble of a dream that comes now.</summary>
    public Func<string?> Dream { get; set; } = () => null;
    /// <summary>Whether it may talk by itself right now, for example not during a presentation.</summary>
    public Func<bool> MayTalk { get; set; } = () => true;
    /// <summary>The music that plays right now, if the pet may listen.</summary>
    internal Func<double, MusicPlayback> Music { get; set; } = _ => default;
    /// <summary>Whether it is listening at all; silence means nothing while it is not.</summary>
    public Func<bool> Hears { get; set; } = () => true;
    /// <summary>Another song has begun.</summary>
    public Action NewSong { get; set; } = () => { };
    /// <summary>Whether going out is allowed right now.</summary>
    public Func<bool> MayLeave { get; set; } = () => false;
    /// <summary>How it feels: 0 … 100 each.</summary>
    public Func<(double Fed, double Watered, double Mood)> Feelings { get; set; } = () => (80, 80, 65);
    /// <summary>What it is missing most.</summary>
    public Func<PetNeed?> Need { get; set; } = () => null;
    public Func<BondStage> Bond { get; set; } = () => BondStage.New;
    /// <summary>Asks the window to move by so many screen pixels, so that the pointer stays in the pet's arms.</summary>
    public event Action<Vector>? Carry;
    /// <summary>It does something it is known for, see <see cref="PetHomes"/>.</summary>
    public event Action<string>? Practised;
    private DateTime _nextPractice;
    /// <summary>The user did something to it that matters for their friendship.</summary>
    public event Action<BondCause>? Felt;
    /// <summary>It was whirled around until dizzy; tells whether that was fun.</summary>
    public Func<bool> Whirled { get; set; } = () => false;
    public Func<TimeSpan> Idle { get; set; } = () => UserPresence.Idle;

    private static bool Animate => SystemParameters.ClientAreaAnimation;

    /// <summary>Where the feet of the pet are when it sits here, in screen pixels.</summary>
    public Point FeetOnScreen => Scene.PointToScreen(new Point(PetFigure.CenterX, PetFigure.FeetY));

    // ── typing ───────────────────────────────────────────────────────────────
    public void Tap(KeyTap tap, bool remote = false)
    {
        _now = DateTime.UtcNow;
        if (!remote) _pace.Tap(_now);
        if (!remote) _nextThought = default;   // notice at once that the user is back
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
        if (reaction is Poke.Hello or Poke.Giggle or Poke.Forgive or Poke.Annoyed or Poke.Dizzy)
            Felt?.Invoke(reaction switch { Poke.Annoyed => BondCause.Poked, Poke.Dizzy => BondCause.Overpoked, _ => BondCause.Greet });
        Say(reaction == Poke.Hello ? Lines.Greeting(DateTime.Now, CapsLock) : Lines.Pick(reaction.ToString().ToLowerInvariant()));
        return reaction;
    }

    // ── picked up ────────────────────────────────────────────────────────────
    public bool IsLifted => _dangle != null;
    internal Func<bool> MayCarryAcross { get; set; } = () => false;

    /// <summary>The user picks it up by the body. False when it cannot be carried like that, and the window just moves.</summary>
    public bool Lift()
    {
        if (IsAway || !IsLive || !IsVisible || !Animate && !MayCarryAcross() || UserPresence.Pointer is not { } pointer) return false;
        var now = DateTime.UtcNow;
        (_dangle, _liftedFor, _carriedTo, _act, _offered) = (new Dangle(), 0, pointer, null, null);
        _later.Clear();
        _loop.Rate = FrameRate.Full;
        if (_night) return true;
        _lifts.Enqueue(now);
        while (now - _lifts.Peek() > LiftSeries) _lifts.Dequeue();
        // Not a word when it is only moved a little, see Dangling.
        _later.Enqueue((IsFedUp ? Lines.Pick("annoyed") : MayCarryAcross() ? Lines.Travel("carryLift").Text : Lines.Pick("lifted"), 0.35));
        return true;
    }

    private bool IsFedUp => _lifts.Count > Math.Round(4 * Design.Temper.Patience);
    /// <summary>1 is afraid. Friends are calmer, and everybody calms down while hanging quietly.</summary>
    private double Nerves => _dangle is not { } d ? 0 : Math.Clamp(1 - 0.26 * (int)Bond() - 0.12 * Math.Max(0, d.Quiet - 1.5), 0, 1);

    public void PutDown()
    {
        if (_dangle is not { } carried) return;
        var (time, calm) = (_liftedFor, Nerves < 0.3);
        _dangle = null;
        _later.Clear();
        EndReport();
        _dust = 0;
        Bubble.Hush();
        if (_night)
        {
            // Carried gently it sleeps on.
            if (!carried.IsShaken) return;
            _nextQuestion = DateTime.UtcNow + AskEvery;
            Play(PetActs.Woken, Lines.Pick("woken"), 0.7);
            Felt?.Invoke(BondCause.Woken);
            return;
        }
        if (carried.IsShaken)
        {
            _pokes.MakeDizzy(DateTime.UtcNow);
            Reel(PetActs.Drop);
        }
        else if (IsFedUp) { Play(PetActs.Drop.Then(PetActs.Annoyed)); Felt?.Invoke(BondCause.Grabbed); }
        else if (time < 0.8) Play(PetActs.Drop);
        else
        {
            if (calm) Play(PetActs.Drop.Then(PetActs.Hop), Feels(0.5) ? Lines.Pick("landed") : "", 0.6);
            else Play(PetActs.Relief, Lines.Pick("landed"), 2.0);
            Felt?.Invoke(BondCause.Carry);
        }
    }

    internal void PutDownFromPeer(Point at, Dangle? swing)
    {
        (_dangle, _carriedTo, _liftedFor) = (swing ?? new Dangle(), at, 0);
        PutDown();
    }

    internal void DizzyFromCrossing()
    {
        var now = DateTime.UtcNow;
        if (_pokes.IsDizzy(now)) return;
        _pokes.MakeDizzy(now);
        Reel(PetActs.Drop);
    }

    /// <summary>Everything turns. Some want to go again, others are cross.</summary>
    private void Reel(PetAct? first)
    {
        var fun = Whirled();
        PetAct dizzy = fun ? PetActs.Tipsy : PetActs.Dizzy, act = first?.Then(dizzy) ?? dizzy;
        var over = act.Seconds;
        Play(act.Then(fun ? PetActs.Savour : PetActs.Annoyed), Lines.Pick("dizzy"), first?.Seconds + 0.1 ?? 0);
        _later.Enqueue((Lines.Pick(fun ? "whee" : "annoyed"), over + 0.1));
    }

    private BondChange? _held;

    /// <summary>Shows for a moment how much closer or further apart they are now.</summary>
    public void Show(BondChange change)
    {
        // Asleep it shows nothing, unless that is what woke it.
        if (!IsVisible || IsAway || _night && change.Cause != BondCause.Woken) return;
        // First it keels over; how much it liked that shows when it is up again.
        if (change.Cause == BondCause.Fainted && _held != change) { _held = change; return; }
        ChangeText.Text = PetStatus.Signed(change.By) + (change.By > 0 ? " ♥" : " ♡");
        ChangeText.SetResourceReference(TextBlock.ForegroundProperty, change.By > 0 ? "Rose" : "TextSecondary");
        Change.Visibility = Visibility.Visible;
        Change.Measure(new Size(double.PositiveInfinity, double.PositiveInfinity));
        Canvas.SetLeft(Change, Scene.Width - Change.DesiredSize.Width);
        var rise = new TranslateTransform();
        Change.RenderTransform = rise;
        if (Animate) rise.BeginAnimation(TranslateTransform.YProperty, new DoubleAnimation(10, -14, TimeSpan.FromSeconds(1.8)) { EasingFunction = new CubicEase { EasingMode = EasingMode.EaseOut } });
        var fade = new DoubleAnimationUsingKeyFrames { KeyFrames = { new DiscreteDoubleKeyFrame(1, KeyTime.FromTimeSpan(TimeSpan.Zero)), new DiscreteDoubleKeyFrame(1, KeyTime.FromTimeSpan(TimeSpan.FromSeconds(1.4))), new LinearDoubleKeyFrame(0, KeyTime.FromTimeSpan(TimeSpan.FromSeconds(1.9))) } };
        fade.Completed += (_, _) => { if (Change.Opacity < 0.01) Change.Visibility = Visibility.Collapsed; };
        Change.BeginAnimation(OpacityProperty, fade);
    }

    /// <summary>A level up that has not been celebrated yet, and until when that still makes sense.</summary>
    private int _level;
    private DateTime _levelUntil;

    /// <summary>A small celebration, as soon as it is free and may show itself; after a while it is let go.</summary>
    public void LevelUp(int level) => (_level, _levelUntil, _nextThought) = (level, DateTime.UtcNow.AddMinutes(2), default);

    private void Celebrate()
    {
        if (_level == 0) return;
        if (_now > _levelUntil || _night) { _level = 0; return; }
        if (_act != null || !CanEat || _offered != null || !MayTalk()) return;
        var change = new BondChange(DateTime.Now, BondCause.Day, 1);
        Play(PetActs.Proud);
        Show(change);
        ChangeText.Text = $"Lv.{_level} ♥";
        _level = 0;
    }

    /// <summary>The user types so fast that it looks up.</summary>
    public bool Admire(string speed)
    {
        if (!CanWatch) return false;
        Play(PetActs.Amazed, Lines.Pick("fast").Replace("{speed}", OneLine(speed)), 0.25);
        return true;
    }

    /// <summary>Free to watch the typing, and allowed to talk about it.</summary>
    public bool CanWatch => CanEat && _act == null && _offered == null && MayTalk();

    private DateTime _faintUntil;
    internal PetTravelState TravelState => IsAway ? PetTravelState.Out : _faintUntil > DateTime.UtcNow || _pokes.IsDizzy(DateTime.UtcNow)
        ? PetTravelState.Dizzy : Doing switch
        {
            Doing.Asleep => PetTravelState.Asleep,
            Doing.Drowsy => PetTravelState.Dozing,
            _ => PetTravelState.Awake,
        };

    internal void Rekindle(PetDesign design)
    {
        SetAway(false);
        (_held, _level, _levelUntil, _nextThought, LovesSong) = (null, 0, default, default, false);
        Design = design;
    }

    /// <summary>The typing was too much for it. What it says afterwards tells what it brought along.</summary>
    public void Faint(string speed, FaintGift gift, Snack? snack)
    {
        _faintUntil = DateTime.UtcNow.AddSeconds(PetActs.Faint.Seconds);
        Play(PetActs.Faint.Then(gift == FaintGift.None ? PetActs.Glance : PetActs.Proud), Lines.Pick("faint").Replace("{speed}", OneLine(speed)), 1.5);
        if (gift != FaintGift.None) _later.Enqueue((Lines.Pick("faint" + gift.ToString().ToLowerInvariant()).Replace("{snack}", snack is { } s ? SnackNames.Of(s) : ""), PetActs.Faint.Seconds + 0.1));
    }

    /// <summary>One of its favourite songs plays; it dances with hearts, except to sad music.</summary>
    public bool LovesSong { get; set; }

    /// <summary>It has recognised its song. Null for the mood that is not clear yet.</summary>
    /// <returns>Whether it could show that now.</returns>
    public bool Enjoy(MusicMood mood)
    {
        if (!CanWatch) return false;
        var soft = mood is MusicMood.Sad or MusicMood.Tender;
        // The hands stay free for typing.
        Play(_typing != TypingMood.None ? PetActs.Proud : soft ? PetActs.Touched : PetActs.Favourite, Lines.Pick(soft ? "songsoft" : "song"), 0.3);
        // That was the word about this song; the next one comes later.
        (_musicSaid, _saidMood, _nextMoodLine) = (_now, mood, _now.AddSeconds(40));
        return true;
    }

    /// <summary>The number and its unit stay on one line.</summary>
    private static string OneLine(string speed) => speed.Replace(" ", "\u00A0").Replace("/", "/\u2060");

    private PetPose Hang(double ms)
    {
        var dangle = _dangle!;
        _liftedFor += ms / 1000;
        if (UserPresence.Pointer is { } pointer)
        {
            var origin = Scene.PointToScreen(default);
            var unit = Math.Max(0.1, (Scene.PointToScreen(new Point(100, 0)) - origin).Length / 100);
            dangle.Move((pointer - _carriedTo) / unit, ms);
            _carriedTo = pointer;
            // Its arms close around the pointer, wherever it was picked up.
            var gap = pointer - Scene.PointToScreen(new Point(PetFigure.CenterX, PetFigure.GripY - PetActs.LiftHeight));
            Carry?.Invoke(_liftedFor > 0.3 ? gap : gap * Step(ms, 45));
        }
        if (_later.TryPeek(out var line) && _liftedFor >= line.At) { _later.Dequeue(); Say(line.Words); }
        var asleep = _night && !dangle.IsShaken;
        var pose = asleep ? PetActs.DanglingAsleep(_seconds) : PetActs.Dangling(_liftedFor, IsFedUp ? 1 : Nerves, dangle.Speed, Design.Flies);
        if ((_night ? !asleep : IsFedUp) && pose.Face == PetFace.Scared && _liftedFor > 0.6) pose.Face = PetFace.Annoyed;
        return pose with { Swing = dangle.Angle };
    }

    // ── stroked ──────────────────────────────────────────────────────────────
    /// <summary>The pointer moves over it without a button, at this place of the scene.</summary>
    public void Touch(Point at)
    {
        if (_night || IsAway || !IsLive || IsLifted || _offered != null || at.Y > 128) return;
        var now = DateTime.UtcNow;
        if (_pokes.IsDizzy(now)) return;
        var before = _strokedAt;
        if (!_strokes.Move(at, now)) return;
        if (now - before > TimeSpan.FromSeconds(3)) _strokedFor = 0;
        _strokedFor += Math.Min(0.2, (now - before).TotalSeconds);
        _strokedAt = now;
        // Something else is going on; that comes first.
        if (_act != null && _act != PetActs.Stroked) return;
        if (_act == PetActs.Stroked && _actTime < 1.2) return;
        // Even that can be too much for the proud.
        if (_strokedFor > 14 * Design.Temper.Patience)
        {
            _strokedFor = 0;
            _strokes = new StrokeWatch();
            Play(PetActs.Annoyed);
            Say(Lines.Pick("annoyed"));
            Felt?.Invoke(BondCause.Overstroked);
            return;
        }
        var first = _act == null;
        Play(PetActs.Stroked);
        if (first && now - before > TimeSpan.FromSeconds(6)) Say(Lines.Pick("stroked"));
        Felt?.Invoke(BondCause.Stroke);
    }

    // ── fed ──────────────────────────────────────────────────────────────────
    public bool CanEat => IsVisible && IsLive && !IsAway && !_night && !IsLifted;

    /// <summary>The user holds something in front of it; null when no longer.</summary>
    public void Offer(Snack? snack)
    {
        _offered = CanEat ? snack : null;
        if (_offered == null) return;
        _act = null;
        _later.Clear();
        _loop.Rate = FrameRate.Full;
    }

    /// <summary>Whether something let go of here, in screen pixels, ends up with the pet.</summary>
    public bool Reaches(Point pointer) => IsVisible && (Scene.PointFromScreen(pointer) - Design.MouthAt).Length < 95;

    /// <summary>It got something, and this is what comes of it.</summary>
    public void Take(Snack snack, Serving serving)
    {
        _offered = null;
        if (!CanEat || serving == Serving.None) return;
        Food.Kind = snack;
        switch (serving)
        {
            case Serving.Full: Play(PetActs.NoMore, Lines.Pick("full"), 0.2); break;
            case Serving.Pestered: Play(PetActs.Annoyed, Lines.Pick("annoyed"), 0.1); break;
            case Serving.Pushed: Play(PetActs.PushAway(Design), Lines.Pick("yuck"), 0.7); break;
            case Serving.Loved: var eat = PetActs.Eat(Design); Play(eat.Then(PetActs.Savour), Lines.Pick("treat"), eat.Seconds - 0.4); break;
            default: Play(snack == Snack.Water ? PetActs.Sip(Design) : PetActs.Eat(Design), Lines.Pick(snack == Snack.Water ? "drink" : "meal"), 2.6); break;
        }
    }

    /// <summary>Looks at what is held out to it, opens its mouth, and reaches for it.</summary>
    private PetPose Beg()
    {
        if (UserPresence.Pointer is not { } pointer) return default;
        var food = Scene.PointFromScreen(pointer);
        var way = food - Design.MouthAt;
        var near = Math.Clamp((230 - way.Length) / 150, 0, 1);
        var pose = new PetPose { Mouth = 0.75 * near, Tilt = Math.Clamp(way.X * 0.05, -9, 9) * near, Rise = 3 * near, Tail = near * Math.Sin(_seconds * 9), Gaze = Towards(way * 3) };
        if (near > 0.25) (pose.LeftWing, pose.RightWing) = (food + new Vector(-19, 10), food + new Vector(19, 10));
        return pose;
    }

    /// <summary>Something it says by itself, on its own terms.</summary>
    public void Tell(string words) { if (CanEat && MayTalk()) Say(words); }
    internal void TellOnCrossing(string words) { if (IsVisible && MayTalk()) Say(words); }

    private readonly Queue<string> _report = new();   // the rest of a message in several bubbles
    /// <summary>In the middle of a message.</summary>
    public bool IsReporting { get; private set; }

    /// <summary>Tells something that matters, one bubble after the other. False when it cannot speak now.</summary>
    public bool Report(PetAct act, IEnumerable<string> words)
    {
        if (!CanEat || _offered != null || !MayTalk()) return false;
        Play(act);
        _report.Clear();
        foreach (var line in words.Where(w => w.Length > 0)) _report.Enqueue(line);
        IsReporting = _report.Count > 0;
        ReportNext();
        return true;
    }

    private void ReportNext()
    {
        // Numbers take longer to read than chatter.
        if (IsReporting = _report.TryDequeue(out var line)) Say(line!, linger: 1.4);
    }

    private void EndReport() { _report.Clear(); IsReporting = false; }

    private void Play(PetAct act, string words, double at)
    {
        Play(act);
        if (words.Length > 0) _later.Enqueue((words, at));
    }

    public void Play(PetAct act)
    {
        _later.Clear();
        (_act, _actTime) = (act, 0);
        if (_loop.Rate != FrameRate.Off) _loop.Rate = FrameRate.Full;
    }

    /// <summary>Whether it feels like talking; an average pet does with this probability.</summary>
    private bool Feels(double probability) => _random.NextDouble() < probability * Design.Temper.Chatty;

    private void Say(string words, double linger = 0) => Bubble.Say(words.Replace("{time}", DateTime.Now.ToString("HH:mm")), new Point(PetFigure.CenterX, Figure.Design.HeadTop - (_night ? 16 : 0) - (IsLifted ? PetActs.LiftHeight : 0)), Scene.Width, -44, linger);

    // ── leaving and coming back ──────────────────────────────────────────────
    /// <summary>The trip is over and the pet sits at its desk again.</summary>
    public void ComeHome(bool welcome, string? news = null)
    {
        if (!IsAway) return;
        SetAway(false);
        if (welcome) Play(PetActs.Land);
        if (news != null && !_night && MayTalk()) Say(news);
        else if (welcome) Say(Lines.Pick("back"));
    }

    /// <summary>Sent out by the user: a trip that typing does not interrupt.</summary>
    public void SendOut()
    {
        if (IsAway || _night || !Animate) return;
        _sentOutUntil = DateTime.UtcNow.AddSeconds(50);
        SetAway(true);
        Leaving?.Invoke((Trip)_random.Next(1, 3));   // one that can be watched
    }

    /// <summary>It wakes with a start and flies about to send the user to bed; where it may not move, it only says so.
    /// False while it cannot.</summary>
    public bool Rouse(bool mayFly)
    {
        if (!IsVisible || !IsLive || IsAway || IsLifted || !_night) return false;
        _nextQuestion = DateTime.UtcNow + AskEvery;
        Bubble.Hush();
        if (!mayFly || !Animate)
        {
            if (Animate) Play(PetActs.WakeUp);
            Say(Lines.Pick("gotobed"));
            return true;
        }
        _sentOutUntil = DateTime.UtcNow.AddSeconds(30);
        SetAway(true);
        Leaving?.Invoke(Trip.Rouse);
        return true;
    }

    /// <summary>Back from that: it says what it came to say, and sleeps on.</summary>
    public void BackToBed()
    {
        if (!IsAway) return;
        SetAway(false);
        Play(PetActs.Land);
        Say(Lines.Pick("gotobed"));
    }

    public void Cheer(string words)
    {
        if (IsAway || _night) return;
        Play(PetActs.Dance);
        Say(words);
    }

    /// <summary>Off for good, without a note on the keyboard.</summary>
    public void LeaveForGood()
    {
        SetAway(true);
        Note.Visibility = Visibility.Collapsed;
        Halt();
    }

    private void SetAway(bool away)
    {
        if (!away) _sentOutUntil = null;
        IsAway = away;
        (_dangle, _offered) = (null, null);
        _later.Clear();
        EndReport();
        Food.Visibility = Visibility.Collapsed;
        Bubble.Hush();
        _act = null;
        Figure.Visibility = LeftWing.Visibility = RightWing.Visibility = away ? Visibility.Hidden : Visibility.Visible;
        Note.Visibility = away ? Visibility.Visible : Visibility.Collapsed;
    }

    // ── what to do next ──────────────────────────────────────────────────────
    private void Think(TimeSpan idle)
    {
        if (IsLifted || _offered != null) return;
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
        Celebrate();
        // Dizzy or in the middle of something: finish that first.
        if (_act != null && !IsAway && Doing == Doing.Awake && !_night) return;

        var before = Doing;
        Doing = IsLive ? _plan.At(idle, IsAway || Animate && MayLeave()) : Doing.Awake;
        // Nobody sleeps or leaves during a good song, until probably nobody is listening either.
        if (_scene.IsOn && !IsAway && !_still) Doing = Doing.Dancing;
        if (_night) Doing = Doing.Asleep;
        if (Doing != before)
        {
            _doingTime = 0;
            if (Doing == Doing.Asleep && !_night && !IsAway) Practised?.Invoke("nap");
            if (IsAway) { if (Doing != Doing.Away) Recalled?.Invoke(Doing == Doing.Awake ? Recall.Pointer : Recall.Enough); }
            else if (Doing == Doing.Away) { SetAway(true); Leaving?.Invoke(_plan.Trip); }
            else if (Doing is Doing.Awake or Doing.Dancing && before is Doing.Drowsy or Doing.Asleep)
            {
                Play(PetActs.WakeUp);
                if (Feels(0.35)) Say(Lines.Pick("wake"));
            }
            if (!IsAway && !_night && Doing == Doing.Dancing && _now - _musicSaid > SongPause)
            {
                _musicSaid = _now;
                Say(Lines.Pick("music"));
            }
            if (Doing == Doing.Dancing) (_saidMood, _nextMoodLine) = (MusicMood.Unknown, _now.AddSeconds(5));
            if (Doing == Doing.Bored) _nextAntic = _now.AddSeconds(2);
            if (Doing == Doing.Asleep) _nextDream = _now.AddSeconds(12);
        }
        if (IsAway) return;

        if (Doing == Doing.Dancing && _scene.Phase == MusicPhase.Dancing && _now >= _nextPractice)
        {
            _nextPractice = _now.AddSeconds(20);
            Practised?.Invoke(_scene.Dance.Mood == MusicMood.Sad ? "sad" : "dance");
        }
        // Says how the music feels once it dances that way, and now and then again.
        if (Doing == Doing.Dancing && _scene.Phase == MusicPhase.Dancing && _music is { Mood: not MusicMood.Unknown } heard && (heard.IsTaught || _scene.Dance.Mood == heard.Mood) && (_now >= _nextMoodLine || heard.IsTaught && heard.Mood != _saidMood) && (_typing == TypingMood.None || heard.Mood != _saidMood))
        {
            var changed = heard.Mood != _saidMood;
            _saidMood = heard.Mood;
            _nextMoodLine = _now.AddSeconds(changed ? 30 : 60 / Design.Temper.Chatty);
            if (changed || Feels(0.7)) Say(Lines.Pick("music" + heard.Mood.ToString().ToLowerInvariant()));
        }
        if (Doing == Doing.Bored && _scene.Phase != MusicPhase.Calming && _now >= _nextAntic)
        {
            // A happy pet has more ideas.
            _nextAntic = _now.AddSeconds((8 + _random.Next(6)) / Design.Temper.Playful / (0.7 + Feelings().Mood / 215));
            var antic = PetActs.Antic(Design, _random);
            Play(antic);
            if (antic == PetActs.Hum) Practised?.Invoke("hum"); else if (antic == PetActs.StretchOut) Practised?.Invoke("stretch");
            if (Feels(0.35)) Say(Lines.Pick("bored"));
        }
        if (Doing == Doing.Awake && _typing == TypingMood.None && !_night) Wish();
        if (_night)
        {
            if (MayTalk() && Dream() is { } dream)
            {
                _nextQuestion = _now + AskEvery;
                Say(dream);
                return;
            }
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

    /// <summary>What happens to the music, told once: a gesture, and now and then a word.</summary>
    private void React(MusicScene scene)
    {
        if (IsAway || _night || IsLifted || _offered != null || _pokes.IsDizzy(_now)) return;
        var (act, line) = scene.Cue switch
        {
            MusicCue.Changed => (PetActs.Perk, "musicnext"),
            MusicCue.Flicking => (PetActs.Puzzled, "musicflick"),
            MusicCue.Finished => (PetActs.Closing(scene.Mood), ""),
            MusicCue.Over => (null, "musicover"),
            _ => (null, ""),
        };
        // The end of the music does not interrupt whatever it is doing instead.
        if (act != null && _act == null) Play(act);
        if (line.Length == 0 || !MayTalk() || scene.Cue == MusicCue.Changed && _now - _musicSaid <= SongPause) return;
        _musicSaid = _now;
        Say(Lines.Pick(line));
    }

    /// <summary>Hungry, thirsty or glum, it shows that now and then; it never nags.</summary>
    private void Wish()
    {
        if (_nextWish == default) _nextWish = _now.AddMinutes(2);
        if (_now < _nextWish || !MayTalk()) return;
        if (Need() is not { } need) return;
        _nextWish = _now + WishPause + TimeSpan.FromMinutes(_random.Next(15));
        Play(need switch { PetNeed.Hungry => PetActs.Hungry, PetNeed.Thirsty => PetActs.Thirsty, _ => PetActs.Mope }, Lines.Pick(need.ToString().ToLowerInvariant()), 0.4);
    }

    /// <summary>The pointer relative to the eyes, in screen pixels.</summary>
    private Vector? PointerOffset()
        => IsLive && Figure.IsVisible && UserPresence.Pointer is { } pointer ? pointer - Scene.PointToScreen(new Point(PetFigure.CenterX, PetFigure.EyesY)) : null;

    /// <summary>Following the pointer round and round makes dizzy.</summary>
    public void Watch(Vector offset, DateTime now)
    {
        if (IsLifted || _offered != null || _pokes.IsDizzy(now) || Doing is not (Doing.Awake or Doing.Bored or Doing.Dancing)) { _circles.Reset(); return; }
        var turns = _circles.Turns(now, offset);
        if (turns < TurnsToWarn) { _warned = false; return; }
        if (turns >= TurnsToDizzy)
        {
            _circles.Reset();
            _pokes.MakeDizzy(now);
            Reel(null);
        }
        else if (!_warned)
        {
            _warned = true;
            Play(PetActs.Woozy);
            Say(Lines.Pick("spin"));
        }
    }

    // ── drawing ──────────────────────────────────────────────────────────────
    private void Halt() { _loop.Rate = FrameRate.Off; (_dangle, _offered) = (null, null); _later.Clear(); EndReport(); Bubble.Hush(); }

    /// <summary>Says once per song what the other computer plays. The name follows a moment after the beat.</summary>
    private void NameRemoteSong(MusicPlayback music, double ms)
    {
        if (!music.Remote) { if (_now - _musicSaid > SongPause) _unnamedFor = 0; return; }
        if (Doing != Doing.Dancing || IsAway || _typing != TypingMood.None) return;
        if (music.Title == null)
        {
            var before = _unnamedFor;
            _unnamedFor += ms;
            // Some players give no name.
            if (_namedSong != null || before >= 6000 || _unnamedFor < 6000) return;
        }
        else if (music.Title == _namedSong) return;
        _namedSong = music.Title;
        Say(music.Spoken!, linger: 2);
        (_musicSaid, _nextMoodLine) = (_now, _now.AddSeconds(12));
    }

    private void OnFrame(double elapsed)
    {
        _now = DateTime.UtcNow;
        var ms = Math.Min(elapsed, 60);   // after a pause continue instead of jumping
        Board.Advance(ms);
        var hears = IsLive && IsVisible && !_night && Hears();
        var now = MusicSense.Clock;
        var music = hears ? Music(now) : default;
        _music = music.Groove;
        _flow.Playful = Design.Temper.Playful;
        if (hears)
        {
            // A local player's silence or pause must not keep a finished remote dance going.
            if (_music != null) _remoteMusic = music.Remote;
            if (_remoteMusic) LovesSong = false;
            _scene = _flow.Step(now, _music, _remoteMusic ? null : music.Player,
                _remoteMusic ? _music != null : music.Sounds, music.FollowBeat);
        }
        else { _flow.Reset(); _scene = default; _remoteMusic = false; }
        NameRemoteSong(music, ms);
        if (_scene.NewSong) { if (!_remoteMusic) NewSong(); _saidMood = MusicMood.Unknown; }
        if (_scene.Cue != MusicCue.None) React(_scene);
        if (_now >= _nextThought && IsVisible) { _nextThought = _now + ThinkEvery; Think(Idle()); }
        if (IsAway) { _loop.Rate = Board.IsMoving ? FrameRate.Full : FrameRate.Calm; return; }

        if (!_still) _seconds += ms / 1000;
        _doingTime += ms / 1000;
        _actTime += ms / 1000;
        if (_act != null && _later.TryPeek(out var line) && _actTime >= line.At)
        {
            _later.Dequeue();
            Say(line.Words);
            if (_held is { } held && _later.Count == 0)
            {
                if (DateTime.Now - held.At < TimeSpan.FromSeconds(15)) Show(held);
                _held = null;
            }
        }
        if (_act != null && _actTime >= _act.Seconds) _act = null;
        var pointer = PointerOffset();
        if (pointer is { } offset && IsVisible) Watch(offset, _now);

        var goal = IsLifted ? Hang(ms) : _offered != null && Animate ? Beg() : _act?.At(_actTime) ?? Doing switch
        {
            Doing.Dancing when _scene.Phase != MusicPhase.Off => PetActs.Listening(_scene, _typing != TypingMood.None),
            Doing.Awake or Doing.Bored when _scene.Phase == MusicPhase.Calming => PetActs.Listening(_scene),
            Doing.Drowsy => PetActs.NodOff(_doingTime), Doing.Asleep => PetActs.Sleep(_seconds),
            _ => default,
        };
        // Now and then the notes become hearts.
        if (LovesSong && _act == null && Doing == Doing.Dancing && goal.Floating == Floating.Notes && _seconds % 10 < 4) goal = goal with { Floating = Floating.Hearts };
        if (Animate && !_still && !IsLifted) goal = PetActs.Fidget(goal, _seconds);
        var pose = Animate ? Soften(goal, ms) : goal with { Tilt = 0, Rise = 0, Stretch = 0, Slide = 0, Swing = 0, Tail = 0, Ears = 0, LeftWing = null, RightWing = null, Held = null };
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
        Figure.Listening = _scene.Headphones;
        Figure.Ruffled = _night && (_act == PetActs.Woken || _dangle is { IsShaken: true });
        Figure.WearsNightcap = _night && _act == null || Figure.Ruffled;
        Figure.ShowFeet = _shown.Rise > 18;
        Figure.Blushing = _typing == TypingMood.Excited;
        Figure.Display(pose, _gaze, IsLifted ? _liftedFor : _act != null ? _actTime : _seconds);
        Show(pose);
        var dusty = Settle(ms);

        var moving = Move(_left, LeftWing, pose.LeftWing, ms) | Move(_right, RightWing, pose.RightWing, ms);
        if (_loop.Rate == FrameRate.Off) return;
        _loop.Rate = _still && _act == null ? FrameRate.Slow : _act != null || IsLifted || _offered != null || dusty || moving || Board.IsMoving || Math.Abs(_sway) > 0.1 ? FrameRate.Full
            : Doing == Doing.Asleep ? FrameRate.Gentle : FrameRate.Calm;
    }

    /// <summary>What it holds.</summary>
    private void Show(in PetPose pose)
    {
        Food.Visibility = pose.Held != null && pose.HeldSize > 0 ? Visibility.Visible : Visibility.Collapsed;
        if (pose.Held is not { } held) return;
        var at = Figure.OnBody(held);
        (_foodAt.X, _foodAt.Y, _foodTilt.Angle) = (at.X - 22, at.Y - 22, pose.HeldTilt);
        _foodSize.ScaleX = _foodSize.ScaleY = Math.Sqrt(Math.Max(0, pose.HeldSize));
    }

    /// <summary>The keyboard trails behind a pet that is carried, and dust flies where it lands.</summary>
    private bool Settle(double ms)
    {
        var lag = _dangle is { } d ? new Vector(Math.Clamp(-d.Velocity.X * 0.013, -13, 13), Math.Clamp(-d.Velocity.Y * 0.013, -6, 13)) : default;
        var share = Step(ms, 70);
        (_boardLag.X, _boardLag.Y) = (Ease(_boardLag.X, lag.X), Ease(_boardLag.Y, lag.Y));
        double Ease(double from, double to) => Math.Abs(to - from) < 0.05 ? to : from + (to - from) * share;

        var showing = _dust < 1;
        Dust.Visibility = showing ? Visibility.Visible : Visibility.Collapsed;
        if (!showing) return _boardLag.X != 0 || _boardLag.Y != 0;
        _dust += ms / 850;
        // It touches the ground a moment after it was let go.
        var p = Math.Clamp((_dust - 0.24) / 0.76, 0, 1);
        for (var i = 0; i < Dust.Children.Count; i++)
        {
            var (puff, side, n) = (Dust.Children[i], i % 2 == 0 ? -1 : 1, i / 2);
            var size = p <= 0 ? 0 : 0.5 + 0.8 * p;
            puff.Opacity = p <= 0 ? 0 : 0.85 * (1 - p);
            puff.RenderTransform = new MatrixTransform(size, 0, 0, size, PetFigure.CenterX + side * (48 + n * 7 + (34 + 12 * n) * Math.Sqrt(p)) - 7 * size, 131 - n * 5 - 13 * p - 7 * size);
        }
        return true;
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
            Swing = Near(_shown.Swing, goal.Swing, 0.02),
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
