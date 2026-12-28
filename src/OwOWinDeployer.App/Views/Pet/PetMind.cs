using System.Windows;
using OwOWinDeployer.App.Services.Pets;
using OwOWinDeployer.Core.I18n;

namespace OwOWinDeployer.App.Views.Pet;

public enum TypingMood { None, Typing, Excited }

/// <summary>Tells from the rhythm of the key presses how lively the typing is. Holds times only.</summary>
public sealed class TypingPace
{
    private static readonly TimeSpan Pause = TimeSpan.FromSeconds(1.5), Window = TimeSpan.FromSeconds(3);
    /// <summary>About 70 words per minute.</summary>
    private const int ExcitedTaps = 18;

    private readonly Queue<DateTime> _recent = new();

    public void Tap(DateTime now)
    {
        _recent.Enqueue(now);
        Trim(now);
    }

    public TypingMood At(DateTime now)
    {
        Trim(now);
        if (_recent.Count == 0 || now - _recent.Last() >= Pause) return TypingMood.None;
        return _recent.Count >= ExcitedTaps ? TypingMood.Excited : TypingMood.Typing;
    }

    private void Trim(DateTime now) { while (_recent.Count > 0 && now - _recent.Peek() > Window) _recent.Dequeue(); }
}

/// <summary>What the pet does with itself. <c>Bored</c> means small antics at the keyboard.</summary>
public enum Doing { Awake, Bored, Drowsy, Asleep, Away, Dancing }

/// <summary>When the pet sleeps for the night, whatever the user does. Minutes since midnight, on the clock of the computer.</summary>
public static class Bedtime
{
    /// <summary>By the user's settings.</summary>
    public static bool IsNow => SettingsStore.Load() is { KeyWidgetBedtime: true } s && IsIt(DateTime.Now, s.KeyWidgetBedtimeFrom, s.KeyWidgetBedtimeTo);

    /// <summary>The time from the first to the last minute may go past midnight. The same minute twice means never.</summary>
    public static bool IsIt(DateTime local, int from, int to)
    {
        var minute = local.Hour * 60 + local.Minute;
        return from < to ? minute >= from && minute < to : from > to && (minute >= from || minute < to);
    }
}

public enum Trip { FlyOff, Walk, Peek, Rouse }

/// <summary>Plans how the pet passes the time while the user does nothing: first small antics, then naps and trips in
/// random order, and in the end a long sleep. Any input starts over with a new plan.</summary>
public sealed class IdlePlan(Random random)
{
    public static readonly TimeSpan BoredAfter = TimeSpan.FromSeconds(20), SettleAfter = TimeSpan.FromSeconds(55), GiveUpAfter = TimeSpan.FromMinutes(12);
    /// <summary>From here on not even the breathing is animated: probably nobody is watching.</summary>
    public static readonly TimeSpan StillAfter = TimeSpan.FromMinutes(15);

    private readonly List<(TimeSpan Until, Doing Doing)> _steps = new();
    private Trip? _lastTrip;

    /// <summary>1 is average; more means more and longer naps.</summary>
    public double Sleepy { get; set; } = 1;

    /// <summary>The destination of the current or next trip.</summary>
    public Trip Trip { get; private set; }

    public Doing At(TimeSpan idle, bool mayLeave)
    {
        if (idle < BoredAfter) { _steps.Clear(); return Doing.Awake; }
        if (idle < SettleAfter) return Doing.Bored;
        if (_steps.Count == 0) Draw();
        foreach (var (until, doing) in _steps)
            if (idle < until) return doing == Doing.Away && !mayLeave ? Doing.Asleep : doing;
        return Doing.Asleep;
    }

    private void Draw()
    {
        var at = SettleAfter;
        void Add(Doing doing, double from, double to) => _steps.Add((at += TimeSpan.FromSeconds(from + random.NextDouble() * (to - from)), doing));

        // Not the same trip twice in a row, and one trip per plan so that coming back means something.
        do Trip = (Trip)random.Next(3); while (Trip == _lastTrip);
        _lastTrip = Trip;
        if (random.NextDouble() < Sleepy / 3) { Add(Doing.Drowsy, 12, 12); Add(Doing.Asleep, 60 * Sleepy, 120 * Sleepy); }
        Add(Doing.Away, 70, 110);
        Add(Doing.Drowsy, 12, 12);
        _steps.Add((TimeSpan.MaxValue, Doing.Asleep));
    }
}

/// <summary>How the pet takes something done to it. The names are also the groups of its lines
/// (<c>pet.say.&lt;name&gt;.1…</c>).</summary>
public enum Poke { Hello, Giggle, Annoyed, Dizzy, Wake, Busy, Forgive }

/// <summary>Turns the rhythm of the clicks into a reaction: a single click is a greeting, a series first tickles,
/// then annoys, and in the end makes the pet dizzy. It calms down when left alone.</summary>
public sealed class PokeRhythm
{
    private static readonly TimeSpan SeriesGap = TimeSpan.FromSeconds(1.6);
    public static readonly TimeSpan DizzyFor = TimeSpan.FromSeconds(4);
    public const int GiggleFrom = 3, AnnoyedFrom = 7, DizzyAt = 13;

    private DateTime _last = DateTime.MinValue, _dizzyUntil = DateTime.MinValue;
    private int _series;
    private bool _wasAnnoyed;

    /// <summary>1 is average; more takes more clicks to annoy.</summary>
    public double Patience { get; set; } = 1;
    private int Annoyed => Math.Clamp((int)Math.Round(AnnoyedFrom * Patience), GiggleFrom + 1, DizzyAt - 1);

    public bool IsDizzy(DateTime now) => now < _dizzyUntil;

    public void MakeDizzy(DateTime now) => (_series, _wasAnnoyed, _dizzyUntil) = (0, true, now + DizzyFor);

    /// <summary>Null while the pet is too dizzy to react.</summary>
    public Poke? At(DateTime now, bool asleep, bool typing)
    {
        if (IsDizzy(now)) return null;
        _series = now - _last <= SeriesGap ? _series + 1 : 1;
        _last = now;

        if (_series >= DizzyAt) { MakeDizzy(now); return Poke.Dizzy; }
        if (_series >= Annoyed) { _wasAnnoyed = true; return Poke.Annoyed; }
        if (_series >= GiggleFrom) return Poke.Giggle;
        if (asleep) return Poke.Wake;
        if (_wasAnnoyed && _series == 1) { _wasAnnoyed = false; return Poke.Forgive; }
        return typing ? Poke.Busy : Poke.Hello;
    }
}

/// <summary>Counts how often the pointer has circled the pet without a break or a change of direction.</summary>
public sealed class CircleWatch
{
    private static readonly TimeSpan Break = TimeSpan.FromSeconds(0.7);
    /// <summary>Distance in screen pixels: closer the direction is meaningless, further away it is not about the pet.</summary>
    private const double Nearest = 30, Farthest = 900;

    private double? _angle;
    private double _turned;
    private DateTime _movedAt;

    /// <summary>Full turns so far, for the pointer at <paramref name="offset"/> from the pet.</summary>
    public double Turns(DateTime now, Vector offset)
    {
        if (offset.Length is < Nearest or > Farthest) { Reset(); return 0; }
        var angle = Math.Atan2(offset.Y, offset.X);
        if (_angle is not { } before) { (_angle, _movedAt) = (angle, now); return 0; }

        var step = Math.IEEERemainder(angle - before, 2 * Math.PI);
        if (Math.Abs(step) < 0.02) { if (now - _movedAt > Break) _turned = 0; return Math.Abs(_turned) / (2 * Math.PI); }
        (_angle, _movedAt) = (angle, now);
        // A small wobble is normal when circling by hand; really turning back starts over.
        _turned = _turned * step < 0 && Math.Abs(step) > 0.35 ? step : _turned + step;
        return Math.Abs(_turned) / (2 * Math.PI);
    }

    public void Reset() => (_angle, _turned) = (null, 0);
}

/// <summary>How a pet swings that hangs from the pointer, and how roughly it is carried. Lengths are in units of the drawing.</summary>
public sealed class Dangle
{
    private const double Most = 30, Pull = 110, Drag = 6.5, ShakeSpeed = 450, ShakeGap = 0.7;
    private const int ShakesToDizzy = 7;

    private Vector _velocity;
    private double _turning, _sinceShake;
    private int _side, _shakes;

    /// <summary>Degrees, clockwise.</summary>
    public double Angle { get; private set; }
    /// <summary>Units per second.</summary>
    public double Speed { get; private set; }
    public Vector Velocity => _velocity;
    /// <summary>For how many seconds it has hung quietly.</summary>
    public double Quiet { get; private set; }
    /// <summary>It was shaken back and forth.</summary>
    public bool IsShaken { get; private set; }

    public void Move(Vector by, double ms)
    {
        if (ms <= 0) return;
        _velocity += (by * (1000 / ms) - _velocity) * DeskPet.Step(ms, 45);
        Speed += (_velocity.Length - Speed) * DeskPet.Step(ms, 90);
        // The body lags behind: carried to the right, it swings to the left.
        var seconds = ms / 1000;
        _turning += (Pull * (Math.Clamp(_velocity.X * 0.035, -Most, Most) - Angle) - Drag * _turning) * seconds;
        Angle = Math.Clamp(Angle + _turning * seconds, -1.4 * Most, 1.4 * Most);
        Quiet = Speed < 40 ? Quiet + seconds : 0;

        _sinceShake += seconds;
        if (_sinceShake > ShakeGap) _shakes = 0;
        var side = Math.Sign(_velocity.X);
        if (Math.Abs(_velocity.X) < ShakeSpeed || side == _side) return;
        (_side, _sinceShake) = (side, 0);
        if (++_shakes >= ShakesToDizzy) IsShaken = true;
    }
}

/// <summary>Notices a hand that strokes: the pointer going back and forth over the pet without a button.</summary>
public sealed class StrokeWatch
{
    private static readonly TimeSpan Break = TimeSpan.FromSeconds(0.6);
    private const double Length = 130, Turn = 6;
    private const int Turns = 2;

    private Point _at;
    private DateTime _movedAt;
    private double _length, _since;
    private int _direction, _turns;

    /// <summary>In units of the drawing. True as soon as it is stroking, and for as long as it goes on.</summary>
    public bool Move(Point at, DateTime now)
    {
        var (step, late) = (at - _at, now - _movedAt > Break);
        (_at, _movedAt) = (at, now);
        if (late) { (_length, _since, _direction, _turns) = (0, 0, 0, 0); return false; }
        _length += step.Length;
        _since = Math.Sign(step.X) == Math.Sign(_since) ? _since + step.X : step.X;
        // A tremble is not a change of direction.
        if (Math.Abs(_since) >= Turn && Math.Sign(_since) is var direction && direction != _direction) { if (_direction != 0) _turns++; _direction = direction; }
        return _length >= Length && _turns >= Turns;
    }
}

/// <summary>Picks what the pet says: the common lines and those of its own kind. Adding a common line means adding the
/// next number to the language files.</summary>
public sealed class PetLines(Random random)
{
    private string _last = "";
    private readonly Dictionary<string, int> _travelVariants = new();

    public PetDesign? Design { get; set; }

    /// <summary>What it calls the user, and the name the user gave it.</summary>
    public Func<(string? User, string Me)>? Names { get; set; }

    internal (string Text, PetSouvenir Item) Travel(string group, bool caption = false)
    {
        var own = caption ? null : Design?.Lines(group);
        var common = new List<string>();
        var prefix = caption ? "pets.cross.narration." : "pet.say.";
        for (var i = 1; Localizer.Has($"{prefix}{group}.{i}"); i++) common.Add(Localizer.T($"{prefix}{group}.{i}"));
        // A single custom line can alternate with the common lines.
        var lines = own is { Count: > 1 } ? own : (own ?? []).Concat(common).ToArray();
        if (lines.Count == 0) return ("", PetSouvenir.None);
        var index = TravelVariant(prefix + group, lines.Count);
        var (user, me) = Names?.Invoke() ?? (null, Design?.Name ?? "");
        var ownCount = own?.Count ?? 0;
        return (PetWords.Fill(lines[index], user, me), group == "callHome"
            ? PetCrossingWords.Souvenir(Design, index < ownCount, index < ownCount ? index : index - ownCount) : PetSouvenir.None);
    }

    internal int TravelVariant(string key, int count) =>
        _travelVariants[key] = PetCrossingWords.Pick(count, _travelVariants.GetValueOrDefault(key, -1), random);

    /// <summary>When it may start with the name of the user: something nice, or something it wants.</summary>
    private static readonly HashSet<string> Personal = new() { "hello", "back", "stroked", "treat", "meal", "drink", "landed", "hungry", "thirsty", "glum", "fast", "forgive", "gotobed", "bedtime", "night", "bye" };

    /// <summary>A line of the group in the current language, never the same twice in a row.</summary>
    public string Pick(string group)
    {
        // Somebody who was given a name likes to say it, whatever its own greetings are.
        if (group is "hello" or "back" && Names?.Invoke() is var (friend, me0) && (!string.IsNullOrWhiteSpace(friend) || me0 != Design?.Name) && random.Next(3) == 0) group = "named";
        var lines = new List<string>();
        for (var i = 1; Localizer.Has($"pet.say.{group}.{i}"); i++) lines.Add(Localizer.T($"pet.say.{group}.{i}"));
        // Its own lines make the character, so it keeps to them. With only one for this occasion it adds the common ones.
        if (Design?.Lines(group) is { Count: > 0 } own && (lines.Count == 0 || own.Count > 1 || random.Next(5) < 2 && own[0] != _last)) lines = own.ToList();
        lines.Remove(lines.Count > 1 ? _last : "");
        if (lines.Count == 0) return "";
        _last = lines[random.Next(lines.Count)];
        var (user, me) = Names?.Invoke() ?? (null, Design?.Name ?? "");
        var words = PetWords.Fill(_last, user, me);
        // Not every time: nobody says a name in every sentence.
        return !string.IsNullOrWhiteSpace(user) && Personal.Contains(group) && random.Next(3) == 0 ? PetWords.Address(words, user) : words;
    }

    /// <summary>A greeting sometimes refers to the situation.</summary>
    public string Greeting(DateTime local, bool capsLock)
    {
        if (capsLock && random.Next(2) == 0) return Pick("caps");
        if ((local.Hour is >= 23 or < 5) && random.Next(2) == 0) return Pick("night");
        return Pick("hello");
    }
}
