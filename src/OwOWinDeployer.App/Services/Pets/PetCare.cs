using System.Text.Json;
using System.Text.Json.Nodes;
using System.Text.Json.Serialization;
using System.IO;

namespace OwOWinDeployer.App.Services.Pets;

/// <summary>What a pet can be given. The names in the files are the same in camel case. Which of them a pet eats is up to
/// its <see cref="PetDesign.Menu"/>.</summary>
public enum Snack
{
    Seeds, Berry, Fish, Greens, Cookie, Water,
    Meat, Cricket, Moth, Mealworm, Millet, Carrot, Apple, Broccoli, Corn, Nut, Chicken, Shrimp, Can, CatGrass,
}

public static class Snacks
{
    public const int FewestOnMenu = 3, MostOnMenu = 6;
    /// <summary>Everything that can be on a menu. Every pet drinks water, and there is always enough.</summary>
    public static readonly Snack[] Food = Enum.GetValues<Snack>().Where(s => s != Snack.Water).ToArray();
    /// <summary>For a pet whose file does not say what it eats.</summary>
    public static readonly Snack[] Common = { Snack.Cookie, Snack.Berry, Snack.Greens, Snack.Corn, Snack.Nut };
}

/// <summary>How well a pet knows the user. A stage once reached stays, whatever happens within it.</summary>
public enum BondStage { New, Known, Close, Trusting, Inseparable }

/// <summary>How a pet takes something that is offered to it.</summary>
public enum Taste { Fine, Loved, Disliked }

/// <summary>What came of offering something. All but the first two leave the snack in the pantry; <c>Pestered</c> means that
/// it had said no often enough.</summary>
public enum Serving { Eaten, Loved, Pushed, Full, Pestered, None }

/// <summary>What is written into the diary. The names are also the topics of <see cref="PetDesign.DiaryTopics"/>.</summary>
public enum DiaryKind { Met, FirstLift, FirstStroke, FirstDrink, Loves, Dislikes, Bond, Days, Hungry, Thirsty, Glum, Annoyed, Stuffed, Dizzy, Ride, Typing }

/// <param name="Detail">The snack, the stage, the number of days or the keys per minute, depending on the kind.</param>
/// <param name="At">Local time.</param>
public sealed record DiaryEntry(DateOnly Day, DiaryKind Kind, string Detail = "", TimeOnly? At = null);

/// <summary>What a pet is missing right now.</summary>
public enum PetNeed { Hungry, Thirsty, Glum }

/// <summary>Why the friendship grew or suffered. The names are also the keys of the text (<c>pets.why.&lt;name&gt;</c>).</summary>
public enum BondCause { Day, Friend, Meal, Treat, Drink, Stroke, Greet, Carry, Ride, Poked, Overpoked, Grabbed, Overstroked, Sick, Pestered }

/// <param name="At">Local time.</param>
/// <param name="Detail">The snack or the friend, depending on the cause.</param>
public sealed record BondChange(DateTime At, BondCause Cause, double By, string Detail = "");

/// <param name="Pause">The same thing counts again only after this.</param>
public sealed record BondRule(double By, TimeSpan Pause = default);

/// <summary>What belongs to one pet: how it feels, and what it has been through with the user. The feelings go from 0 to 100.</summary>
public sealed class PetRecord
{
    public double Fed { get; set; } = 80;
    public double Watered { get; set; } = 80;
    public double Mood { get; set; } = 70;
    public double Bond { get; set; }
    /// <summary>How much of the bond grew on <see cref="BondDay"/>; there is a limit for each day.</summary>
    public double BondToday { get; set; }
    /// <summary>What it lost on that day, as a positive number.</summary>
    public double LostToday { get; set; }
    public DateOnly BondDay { get; set; }
    public DateOnly? MetOn { get; set; }
    /// <summary>In UTC: since when another pet is on the desktop.</summary>
    public DateTime? RestingSince { get; set; }
    /// <summary>In UTC: when something last counted for the friendship.</summary>
    public Dictionary<BondCause, DateTime> FeltAt { get; set; } = new();
    /// <summary>The oldest first.</summary>
    public List<BondChange> Bonds { get; set; } = new();
    /// <summary>What it is missing and has already written down.</summary>
    public List<PetNeed> Needs { get; set; } = new();
    /// <summary>Its own food. What is not in here yet still has the first supply, see <see cref="PetCare.Left"/>.</summary>
    public Dictionary<Snack, int> Pantry { get; set; } = new();
    /// <summary>What the user has found out about its taste.</summary>
    public List<Snack> Tasted { get; set; } = new();
    public List<DiaryEntry> Diary { get; set; } = new();
    /// <summary>What a later version wrote. It goes back into the file as it was.</summary>
    [JsonExtensionData] public Dictionary<string, JsonElement>? More { get; set; }
}

/// <summary>What was wrong with the file: a few values were left out, a backup took its place, or nothing could be saved.</summary>
public enum PetTroubleKind { Partly, Backup, Lost }

/// <param name="File">The copy of the damaged file.</param>
/// <param name="Backup">The day of the backup that is used now.</param>
public sealed record PetTrouble(PetTroubleKind Kind, int Items = 0, DateOnly? Backup = null, string? File = null);

/// <summary>A value nobody here understands, and where it belongs.</summary>
public sealed record KeptValue(string Path, JsonElement Value);

/// <summary>Everything that is saved. The days and the typing belong to the user, whichever pet is there; the rest to each pet.</summary>
public sealed class PetHousehold
{
    public int Format { get; set; } = 1;
    public int DaysTogether { get; set; }
    public DateOnly? LastDay { get; set; }
    public int KeysTowardsSnack { get; set; }
    /// <summary>Keys per minute.</summary>
    public double FastestTyping { get; set; }
    public string? Current { get; set; }
    public Dictionary<string, PetRecord> Pets { get; set; } = new();
    /// <summary>For the user to read, until it is dismissed.</summary>
    public PetTrouble? Trouble { get; set; }
    /// <summary>Entries that could not be read, such as a snack of a later version. Each start tries them again.</summary>
    public List<KeptValue>? Kept { get; set; }
    /// <inheritdoc cref="PetRecord.More" />
    [JsonExtensionData] public Dictionary<string, JsonElement>? More { get; set; }
}

/// <summary>How the pets feel and what is in their pantries. Only the pet on the desktop gets hungry, only while the user is
/// at the computer, and never so much that it suffers; the others rest and recover. Nothing here ever punishes an absence:
/// friendship is only lost by annoying a pet, with a limit for each day and never back into an earlier stage.</summary>
public sealed class PetCare
{
    /// <summary>Below this a pet shows that it would like something.</summary>
    public const double Wants = 40;
    /// <summary>Below this it is glum, until the mood is <see cref="Relief"/> above it again; the same goes for the other needs.</summary>
    public const double Glum = 45, Relief = 10;
    /// <summary>Hunger and thirst stop here.</summary>
    public const double Least = 20;
    /// <summary>From here on it is full.</summary>
    public const double Full = 92;
    /// <summary>What a snack and a glass of water are worth.</summary>
    public const double Meal = 18, Glass = 35;
    /// <summary>Where the mood settles by itself: usually, and while something is missing.</summary>
    public const double UsualMood = 65, WorriedMood = 40;
    public const int MostSnacks = 99, KeysForSnack = 1500, DailySnacks = 3, FirstSnacks = 4;
    public const double MostBondADay = 20, MostLossADay = 10;
    private static TimeSpan Minutes(double m) => TimeSpan.FromMinutes(m);
    /// <summary>What the friendship gains and loses.</summary>
    public static readonly IReadOnlyDictionary<BondCause, BondRule> Rules = new Dictionary<BondCause, BondRule>
    {
        [BondCause.Day] = new(1), [BondCause.Meal] = new(2), [BondCause.Treat] = new(4), [BondCause.Drink] = new(1),
        [BondCause.Stroke] = new(1.5, Minutes(5)), [BondCause.Greet] = new(0.5, Minutes(10)), [BondCause.Carry] = new(0.5, Minutes(10)), [BondCause.Ride] = new(1, Minutes(10)),
        [BondCause.Poked] = new(-1.5, Minutes(1)), [BondCause.Overpoked] = new(-2), [BondCause.Grabbed] = new(-1.5, Minutes(1)), [BondCause.Overstroked] = new(-0.5, Minutes(1)),
        [BondCause.Sick] = new(-2, Minutes(0.3)), [BondCause.Pestered] = new(-1, Minutes(0.3)),
    };
    /// <summary>From here on somebody types fast, in keys per minute.</summary>
    public const double FastTyping = 300;
    /// <summary>The points at which the next <see cref="BondStage"/> begins.</summary>
    public static readonly double[] Stages = { 0, 30, 100, 250, 500 };
    private const int MostEntries = 400;
    private static readonly TimeSpan RefusalSeries = TimeSpan.FromMinutes(3), SaveEvery = TimeSpan.FromMinutes(1);
    private static readonly int[] DaysToRemember = { 7, 30, 100, 200, 365, 500, 1000 };

    // What an hour at the computer costs: hungry after about four hours, thirsty after two.
    private const double HungerPerHour = 15, ThirstPerHour = 28, MoodPerHour = 12, RestPerHour = 25;

    private static readonly Lazy<PetCare> _shared = new(() => new PetCare(Path.Combine(AppPaths.DataRoot, "pet-care.json")));
    /// <summary>The one of this computer.</summary>
    public static PetCare Shared => _shared.Value;

    private static readonly JsonSerializerOptions Json = new() { WriteIndented = true, Converters = { new JsonStringEnumConverter(null, allowIntegerValues: false) }, DefaultIgnoreCondition = JsonIgnoreCondition.WhenWritingNull };

    private readonly string? _file;
    private readonly Random _random;
    private DateTime _savedAt;
    private PetDesign? _pet;
    private readonly Queue<DateTime> _refusals = new();

    /// <param name="file">Null keeps everything in memory.</param>
    public PetCare(string? file, Random? random = null)
    {
        (_file, _random) = (file, random ?? new Random());
        Household = Open() ?? new();
    }

    /// <summary>Something changed that is worth showing. Raised on the calling thread, which is the one of the UI.</summary>
    public event Action? Changed;

    /// <summary>The friendship of the pet on the desktop changed.</summary>
    public event Action<BondChange>? Bonded;

    public PetHousehold Household { get; private set; }

    /// <summary>The file is there but could not be opened yet. Nothing is saved until it could.</summary>
    public bool IsWaiting { get; private set; }

    public void DismissTrouble() { Household.Trouble = null; Save(); Changed?.Invoke(); }

    // ── the pets ─────────────────────────────────────────────────────────────
    public PetRecord Of(string id) => Household.Pets.TryGetValue(id, out var pet) ? pet : Household.Pets[id] = new PetRecord();

    /// <summary>How much of a snack this pet has.</summary>
    public int Left(string id, Snack snack) => Household.Pets.GetValueOrDefault(id)?.Pantry.TryGetValue(snack, out var left) == true ? left : FirstSnacks;

    /// <summary>What to show for a pet that rests: it recovers although nobody writes that down.</summary>
    public (double Fed, double Watered, double Mood) Feelings(string id, DateTime utc)
    {
        var pet = Household.Pets.GetValueOrDefault(id) ?? new PetRecord();
        return pet.RestingSince is { } since ? Rested(pet, utc - since) : (pet.Fed, pet.Watered, pet.Mood);
    }

    private static (double, double, double) Rested(PetRecord pet, TimeSpan time)
    {
        var gain = Math.Max(0, time.TotalHours) * RestPerHour;
        double Up(double from, double to) => from >= to ? from : Math.Min(to, from + gain);
        return (Up(pet.Fed, 85), Up(pet.Watered, 85), Up(pet.Mood, 75));
    }

    public static BondStage StageOf(double bond) => (BondStage)(Stages.Count(s => bond >= s) - 1);
    public BondStage Stage(string id) => StageOf(Household.Pets.GetValueOrDefault(id)?.Bond ?? 0);

    /// <summary>The way from this stage to the next, 0 … 1.</summary>
    public static double StageShare(double bond)
    {
        var stage = (int)StageOf(bond);
        return stage + 1 >= Stages.Length ? 1 : (bond - Stages[stage]) / (Stages[stage + 1] - Stages[stage]);
    }

    /// <summary>This pet is on the desktop now. Returns the id of a pet that has told it about the user, when they meet for the first time.</summary>
    public string? Welcome(PetDesign pet, DateTime utc, DateOnly today)
    {
        if (_pet?.Id != pet.Id) _refusals.Clear();
        _pet = pet;
        var record = Of(pet.Id);
        if (Household.Current is { } before && before != pet.Id) Of(before).RestingSince ??= utc;
        if (record.RestingSince is { } since) (record.Fed, record.Watered, record.Mood) = Rested(record, utc - since);
        record.RestingSince = null;
        Household.Current = pet.Id;

        string? friend = null;
        if (record.MetOn == null)
        {
            record.MetOn = today;
            var best = Household.Pets.Where(p => p.Key != pet.Id && p.Value.MetOn != null).OrderByDescending(p => p.Value.Bond).FirstOrDefault();
            Write(record, utc, today, DiaryKind.Met);
            if (best.Value != null) { Change(record, BondCause.Friend, Math.Min(MostBondADay, best.Value.Bond * 0.1), utc, today, best.Key); friend = best.Key; }
        }
        Done(utc);
        return friend;
    }

    /// <summary>Time that the user spent at the computer with the pet on the desktop.</summary>
    public void Spend(TimeSpan time, DateTime utc, DateOnly today)
    {
        if (_pet is not { } design || time <= TimeSpan.Zero) return;
        var pet = Of(design.Id);
        var hours = time.TotalHours;
        pet.Fed = Fall(pet.Fed, hours * HungerPerHour * design.Temper.Appetite);
        pet.Watered = Fall(pet.Watered, hours * ThirstPerHour);
        // The mood settles down, lower when something is missing.
        var settled = pet.Fed < Wants || pet.Watered < Wants ? WorriedMood : UsualMood;
        var step = hours * MoodPerHour;
        pet.Mood = pet.Mood > settled ? Math.Max(settled, pet.Mood - step) : Math.Min(settled, pet.Mood + step);
        if (StartDay(utc, today) | Notice(pet, utc, today) || utc - _savedAt >= SaveEvery) Done(utc);
    }

    /// <summary>Writes down what it is missing, once until that is better again.</summary>
    private static bool Notice(PetRecord pet, DateTime utc, DateOnly today)
    {
        var noticed = false;
        foreach (var (need, value, limit) in new[] { (PetNeed.Hungry, pet.Fed, Wants), (PetNeed.Thirsty, pet.Watered, Wants), (PetNeed.Glum, pet.Mood, Glum) })
        {
            if (value >= limit + Relief) { pet.Needs.Remove(need); continue; }
            if (value >= limit || pet.Needs.Contains(need)) continue;
            pet.Needs.Add(need);
            noticed |= OnceToday(pet, utc, today, Enum.Parse<DiaryKind>(need.ToString()));
        }
        return noticed;
    }

    /// <summary>What the pet on the desktop is missing most.</summary>
    public PetNeed? Need
    {
        get
        {
            if (_pet is not { } design || Of(design.Id) is not { } pet) return null;
            if (pet.Fed < Wants && pet.Fed <= pet.Watered) return PetNeed.Hungry;
            return pet.Watered < Wants ? PetNeed.Thirsty : pet.Mood < Glum ? PetNeed.Glum : null;
        }
    }

    private static double Fall(double from, double by) => from <= Least ? from : Math.Max(Least, from - by);

    /// <summary>The first time on a day: one more day together, and something for the pantry.</summary>
    private bool StartDay(DateTime utc, DateOnly today)
    {
        // Also after the clock was set back: a day counts once.
        if (Household.LastDay is { } last && today <= last) return false;
        Household.LastDay = today;
        Household.DaysTogether++;
        for (var i = 0; i < DailySnacks && _pet != null; i++) Stock(_pet);
        if (_pet is not { } pet) return true;
        Affect(Of(pet.Id), BondCause.Day, utc, today);
        if (DaysToRemember.Contains(Household.DaysTogether)) Write(Of(pet.Id), utc, today, DiaryKind.Days, Household.DaysTogether.ToString());
        return true;
    }

    // ── what the user does ───────────────────────────────────────────────────
    /// <summary>Offer something to the pet on the desktop.</summary>
    public Serving Feed(Snack snack, DateTime utc, DateOnly today)
    {
        if (snack == Snack.Water) return Drink(utc, today);
        if (_pet is not { } design || !design.Menu.Contains(snack) || Left(design.Id, snack) <= 0) return Serving.None;
        var pet = Of(design.Id);
        var taste = design.TasteOf(snack);
        if (taste == Taste.Disliked)
        {
            // Not eaten, so nothing is lost by finding out.
            var news = !pet.Tasted.Contains(snack);
            Learn(pet, snack, utc, today, DiaryKind.Dislikes);
            Done(utc);
            return news ? Serving.Pushed : Refuse(design, pet, Serving.Pushed, snack, utc, today);
        }
        if (pet.Fed >= Full) return Refuse(design, pet, Serving.Full, snack, utc, today);
        pet.Pantry[snack] = Left(design.Id, snack) - 1;
        pet.Fed = Math.Min(100, pet.Fed + Meal);
        Cheer(design, pet, taste == Taste.Loved ? 14 : 6);
        Affect(pet, taste == Taste.Loved ? BondCause.Treat : BondCause.Meal, utc, today, snack.ToString());
        if (taste == Taste.Loved) Learn(pet, snack, utc, today, DiaryKind.Loves); else if (!pet.Tasted.Contains(snack)) pet.Tasted.Add(snack);
        Done(utc);
        return taste == Taste.Loved ? Serving.Loved : Serving.Eaten;
    }

    private Serving Drink(DateTime utc, DateOnly today)
    {
        if (_pet is not { } design) return Serving.None;
        var pet = Of(design.Id);
        if (pet.Watered >= Full) return Refuse(design, pet, Serving.Full, Snack.Water, utc, today);
        pet.Watered = Math.Min(100, pet.Watered + Glass);
        Cheer(design, pet, 3);
        Affect(pet, BondCause.Drink, utc, today);
        Once(pet, utc, today, DiaryKind.FirstDrink);
        Done(utc);
        return Serving.Eaten;
    }

    /// <summary>It does not want this. Once or twice is fine; whoever goes on gets on its nerves, sooner with an impatient one.</summary>
    private Serving Refuse(PetDesign design, PetRecord pet, Serving polite, Snack snack, DateTime utc, DateOnly today)
    {
        while (_refusals.Count > 0 && utc - _refusals.Peek() > RefusalSeries) _refusals.Dequeue();
        _refusals.Enqueue(utc);
        if (_refusals.Count <= Math.Max(1, Math.Round(2 * design.Temper.Patience))) return polite;
        if (polite == Serving.Full) OnceToday(pet, utc, today, DiaryKind.Stuffed);
        Upset(design, pet, BondCause.Pestered, 5, utc, today, snack.ToString());
        return Serving.Pestered;
    }

    public void Stroke(DateTime utc, DateOnly today)
    {
        // Always nice, but it only counts now and then.
        if (Please(BondCause.Stroke, 6, utc, today) is not { } pet) return;
        Once(pet, utc, today, DiaryKind.FirstStroke);
        Done(utc);
    }

    /// <summary>A friendly click.</summary>
    public void Greet(DateTime utc, DateOnly today) { if (Please(BondCause.Greet, 2, utc, today) != null) Done(utc); }

    /// <summary>It was carried somewhere and set down gently.</summary>
    public void Carry(DateTime utc, DateOnly today) { if (Please(BondCause.Carry, 2, utc, today) != null) Done(utc); }

    public void Lift(DateTime utc, DateOnly today)
    {
        if (_pet is not { } design || !Once(Of(design.Id), utc, today, DiaryKind.FirstLift)) return;
        Done(utc);
    }

    /// <summary>It was annoyed: poked, grabbed or stroked too much.</summary>
    public void Annoy(BondCause cause, DateTime utc, DateOnly today)
    {
        if (_pet is not { } design) return;
        var pet = Of(design.Id);
        OnceToday(pet, utc, today, DiaryKind.Annoyed);
        Upset(design, pet, cause, 7, utc, today);
    }

    /// <summary>It was whirled around until it was dizzy. A daredevil and a good friend take the first time as a ride;
    /// everybody else, and everybody who has just had one, is sick.</summary>
    /// <returns>Whether it was fun.</returns>
    public bool Whirl(DateTime utc, DateOnly today)
    {
        if (_pet is not { } design) return false;
        var pet = Of(design.Id);
        var justNow = new[] { BondCause.Ride, BondCause.Sick }.Any(c => Since(pet, c, utc) < Rules[BondCause.Ride].Pause);
        if (!justNow && (design.Temper.Playful >= 1.5 || StageOf(pet.Bond) >= BondStage.Trusting))
        {
            OnceToday(pet, utc, today, DiaryKind.Ride);
            Please(BondCause.Ride, 8, utc, today);
            Done(utc);
            return true;
        }
        OnceToday(pet, utc, today, DiaryKind.Dizzy);
        Upset(design, pet, BondCause.Sick, 8, utc, today);
        return false;
    }

    /// <summary>The user types fast, and it looks up. A new record is worth a line in the diary.</summary>
    public void Admire(double keysPerMinute, DateTime utc, DateOnly today)
    {
        if (_pet is not { } design || keysPerMinute < FastTyping) return;
        var pet = Of(design.Id);
        Cheer(design, pet, 3);
        if (keysPerMinute > Household.FastestTyping * 1.02)
        {
            Household.FastestTyping = Math.Round(keysPerMinute);
            OnceToday(pet, utc, today, DiaryKind.Typing, Household.FastestTyping.ToString(System.Globalization.CultureInfo.InvariantCulture));
        }
        Done(utc);
    }

    /// <summary>One more character typed. Which one is neither known nor asked here.</summary>
    /// <returns>Whether that earned a snack.</returns>
    public Snack? Type(DateTime utc)
    {
        if (_pet is not { } pet || ++Household.KeysTowardsSnack < KeysForSnack) return null;
        Household.KeysTowardsSnack = 0;
        return Earn(pet, utc);
    }

    /// <summary>A snack for this pet, whatever for. Every way to get one ends here, so another one is easy to add.</summary>
    public Snack? Earn(PetDesign pet, DateTime utc)
    {
        var snack = Stock(pet);
        Done(utc);
        return snack;
    }

    private Snack? Stock(PetDesign pet)
    {
        // What is short comes first, so that nothing runs out for good.
        var room = pet.Menu.Select(s => (Snack: s, Left: Left(pet.Id, s))).Where(s => s.Left < MostSnacks).ToList();
        if (room.Count == 0) return null;
        var at = _random.NextDouble() * room.Sum(s => 1.0 / (1 + s.Left));
        var chosen = room[^1];
        foreach (var shelf in room)
            if ((at -= 1.0 / (1 + shelf.Left)) <= 0) { chosen = shelf; break; }
        Of(pet.Id).Pantry[chosen.Snack] = chosen.Left + 1;
        return chosen.Snack;
    }

    // ── what follows from it ─────────────────────────────────────────────────
    /// <summary>An impatient pet has bigger ups and downs.</summary>
    private static void Cheer(PetDesign design, PetRecord pet, double by) => pet.Mood = Math.Min(100, pet.Mood + by / Math.Sqrt(design.Temper.Patience));

    private static TimeSpan Since(PetRecord pet, BondCause cause, DateTime utc)
        // A clock that was set back does not lock anything.
        => pet.FeltAt.TryGetValue(cause, out var at) && utc >= at ? utc - at : TimeSpan.MaxValue;

    /// <summary>Something nice, which lifts the mood as well. Null when it is too soon to count again.</summary>
    private PetRecord? Please(BondCause cause, double mood, DateTime utc, DateOnly today)
    {
        if (_pet is not { } design) return null;
        var pet = Of(design.Id);
        if (Since(pet, cause, utc) < Rules[cause].Pause) return null;
        Cheer(design, pet, mood);
        Affect(pet, cause, utc, today);
        return pet;
    }

    /// <summary>Something annoying, which spoils the mood as well.</summary>
    private void Upset(PetDesign design, PetRecord pet, BondCause cause, double mood, DateTime utc, DateOnly today, string detail = "")
    {
        if (Since(pet, cause, utc) >= Rules[cause].Pause)
        {
            pet.Mood = Math.Max(Least, pet.Mood - mood / Math.Sqrt(design.Temper.Patience));
            Affect(pet, cause, utc, today, detail);
            Notice(pet, utc, today);
        }
        Done(utc);
    }

    private void Affect(PetRecord pet, BondCause cause, DateTime utc, DateOnly today, string detail = "")
    {
        pet.FeltAt[cause] = utc;
        Change(pet, cause, Rules[cause].By, utc, today, detail);
    }

    /// <summary>Within the limits of the day. Every change is written down with its cause.</summary>
    private void Change(PetRecord pet, BondCause cause, double by, DateTime utc, DateOnly today, string detail)
    {
        if (pet.BondDay != today) (pet.BondDay, pet.BondToday, pet.LostToday) = (today, 0, 0);
        var before = StageOf(pet.Bond);
        var counts = cause != BondCause.Friend;   // a recommendation leaves the whole first day to the user
        if (by > 0) by = counts ? Math.Min(by, MostBondADay - pet.BondToday) : by;
        else by = -Math.Min(-by, Math.Min(MostLossADay - pet.LostToday, pet.Bond - Stages[(int)before]));
        by = Math.Round(by, 2);
        if (Math.Abs(by) < 0.05) return;
        pet.Bond += by;
        if (by < 0) pet.LostToday -= by; else if (counts) pet.BondToday += by;
        var change = new BondChange(utc.ToLocalTime(), cause, by, detail);
        pet.Bonds.Add(change);
        if (pet.Bonds.Count > MostEntries) pet.Bonds.RemoveAt(0);
        if (StageOf(pet.Bond) is var now && now > before) Write(pet, utc, today, DiaryKind.Bond, now.ToString());
        Bonded?.Invoke(change);
    }

    private static void Learn(PetRecord pet, Snack snack, DateTime utc, DateOnly today, DiaryKind kind)
    {
        if (pet.Tasted.Contains(snack)) return;
        pet.Tasted.Add(snack);
        Write(pet, utc, today, kind, snack.ToString());
    }

    private static bool Once(PetRecord pet, DateTime utc, DateOnly today, DiaryKind kind)
    {
        if (pet.Diary.Any(d => d.Kind == kind)) return false;
        Write(pet, utc, today, kind);
        return true;
    }

    /// <summary>A diary that says the same thing ten times a day is no fun to read.</summary>
    private static bool OnceToday(PetRecord pet, DateTime utc, DateOnly today, DiaryKind kind, string detail = "")
    {
        if (pet.Diary.Any(d => d.Kind == kind && d.Day == today)) return false;
        Write(pet, utc, today, kind, detail);
        return true;
    }

    private static void Write(PetRecord pet, DateTime utc, DateOnly today, DiaryKind kind, string detail = "")
    {
        pet.Diary.Add(new DiaryEntry(today, kind, detail, TimeOnly.FromDateTime(utc.ToLocalTime())));
        if (pet.Diary.Count > MostEntries) pet.Diary.RemoveAt(1);   // the first meeting stays
    }

    // ── the file ─────────────────────────────────────────────────────────────
    private void Done(DateTime utc)
    {
        _savedAt = utc;
        Save();
        Changed?.Invoke();
    }

    private const int MostBackups = 7;
    private bool _damaged;
    private string BackupFolder => Path.Combine(Path.GetDirectoryName(Path.GetFullPath(_file!))!, "pet-backups");

    public void Save()
    {
        if (_file == null) return;
        if (IsWaiting)
        {
            // What happened since the start is little; what is in the file is everything.
            if (Open(tries: 1) is not { } read) return;
            Household = read;
        }
        KeepBackup();
        DataFile.Write(_file, Household, Json);
    }

    /// <summary>Once a day, what was saved last.</summary>
    private void KeepBackup()
    {
        // A damaged file is replaced now and is no backup.
        if (_damaged) { _damaged = false; return; }
        try
        {
            var today = Path.Combine(BackupFolder, $"pet-care-{DateTime.Now:yyyy-MM-dd}.json");
            if (!File.Exists(_file) || File.Exists(today)) return;
            Directory.CreateDirectory(BackupFolder);
            File.Copy(_file!, today);
            foreach (var old in Backups().Skip(MostBackups)) File.Delete(old);
        }
        catch (Exception e) when (e is IOException or UnauthorizedAccessException) { AuditLog.Warn("没能备份桌宠存档：" + e.Message); }
    }

    /// <summary>The newest first.</summary>
    private IEnumerable<string> Backups() => Directory.Exists(BackupFolder)
        ? Directory.GetFiles(BackupFolder, "pet-care-*.json").OrderByDescending(f => f, StringComparer.Ordinal) : Array.Empty<string>();

    /// <summary>Null when there is no file, or while it cannot be opened.</summary>
    private PetHousehold? Open(int tries = 5)
    {
        if (_file == null) return null;
        var text = DataFile.ReadText(_file, tries);
        IsWaiting = !DataFile.CanWrite(_file);
        if (text == null) return null;
        try
        {
            var read = Parse(text, out var lost);
            if (lost == 0) return read;
            _damaged = true;
            read.Trouble = new(PetTroubleKind.Partly, lost, File: DataFile.SetAside(_file));
            AuditLog.Warn($"桌宠存档有 {lost} 处无法读取，已跳过，原文件已另存。");
            return read;
        }
        catch (JsonException e) { AuditLog.Warn("桌宠存档无法读取，原文件已另存：" + e.Message); }

        _damaged = true;
        var copy = DataFile.SetAside(_file);
        foreach (var backup in Backups())
            try
            {
                if (DataFile.ReadText(backup, 1) is not { } saved) continue;
                var read = Parse(saved, out _);
                read.Trouble = new(PetTroubleKind.Backup, Backup: DateOnly.TryParseExact(Path.GetFileNameWithoutExtension(backup)[^10..], "yyyy-MM-dd", out var day) ? day : null, File: copy);
                return read;
            }
            catch (JsonException) { }
        return new() { Trouble = new(PetTroubleKind.Lost, File: copy) };
    }

    /// <param name="lost">How many values could not be read that were not known to be unreadable before.</param>
    private static PetHousehold Parse(string text, out int lost)
    {
        if (DataFile.Tree(text) is not JsonObject root) throw new JsonException("not an object");
        var unread = new List<UnreadItem>();
        List<string> known;
        try
        {
            known = PutBack(root);
            // Without this a bad name would be taken for a bad entry beside it.
            if (root["Pets"] is JsonObject pets)
                foreach (var (id, pet) in pets.ToList())
                {
                    if (pet == null) { pets.Remove(id); continue; }
                    DropNames<Snack>(pet, id, nameof(PetRecord.Pantry), unread);
                    DropNames<BondCause>(pet, id, nameof(PetRecord.FeltAt), unread);
                }
        }
        catch (ArgumentException e) { throw new JsonException(e.Message, e); }
        var read = DataFile.Parse<PetHousehold>(root, Json, unread) ?? throw new JsonException("empty");
        foreach (var pet in read.Pets.Values)
        {
            foreach (var snack in pet.Pantry.Keys.ToList()) pet.Pantry[snack] = Math.Clamp(pet.Pantry[snack], 0, MostSnacks);
            (pet.Fed, pet.Watered, pet.Mood, pet.Bond) = (Sound(pet.Fed), Sound(pet.Watered), Sound(pet.Mood), Math.Max(0, pet.Bond));
            if (known.Count > 0) pet.Diary = pet.Diary.OrderBy(d => d.Day).ThenBy(d => d.At).ToList();
        }
        read.Kept = unread.Count == 0 ? null : unread.Select(u => new KeptValue(u.Path, JsonSerializer.SerializeToElement(u.Value))).ToList();
        lost = unread.Count(u => !known.Contains(Mark(u.Path, u.Value)));
        return read;
        static double Sound(double value) => Math.Clamp(value, 0, 100);
    }

    private static void DropNames<T>(JsonNode pet, string id, string list, List<UnreadItem> unread) where T : struct, Enum
    {
        if ((pet as JsonObject)?[list] is not JsonObject items) return;
        foreach (var (name, value) in items.ToList())
        {
            if (Enum.GetNames<T>().Contains(name)) continue;
            items.Remove(name);
            if (value != null) unread.Add(new($"$.Pets['{id}'].{list}['{name}']", value));
        }
    }

    /// <summary>Puts the values from <see cref="PetHousehold.Kept"/> where they belong, unless something is there by now.
    /// Returns them as <see cref="Mark"/>s.</summary>
    private static List<string> PutBack(JsonObject root)
    {
        var marks = new List<string>();
        if (!root.Remove(nameof(PetHousehold.Kept), out var kept) || kept is not JsonArray values) return marks;
        foreach (var item in values)
        {
            if (item is not JsonObject || item["Path"] is not JsonValue p || !p.TryGetValue<string>(out var path) || item["Value"] is not { } value
                || DataFile.Steps(path) is not { Count: > 0 } steps) continue;
            // The rest of the path leads into an entry of a list, which was kept as a whole.
            var inList = steps.FindLastIndex(s => s is int);
            if (inList >= 0) steps.RemoveRange(inList + 1, steps.Count - inList - 1);
            JsonNode? parent = root;
            foreach (var step in steps.SkipLast(1))
                parent = step is int i ? (parent as JsonArray)?.ElementAtOrDefault(i) : (parent as JsonObject)?[(string)step];
            if (steps[^1] is int && parent is JsonArray list) list.Add(value.DeepClone());
            else if (steps[^1] is string name && parent is JsonObject into && !into.ContainsKey(name)) into[name] = value.DeepClone();
            else continue;
            marks.Add(Mark(path, value));
        }
        return marks;
    }

    // An entry of a list moves when others are added.
    private static string Mark(string path, JsonNode value) => System.Text.RegularExpressions.Regex.Replace(path, @"\[\d+\]", "[]") + "=" + value.ToJsonString();
}
