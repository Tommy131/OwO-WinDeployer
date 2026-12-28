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

public readonly record struct SnackValue(int Calories, int Fullness);

public static class Snacks
{
    public const int FewestOnMenu = 3, MostOnMenu = 6;
    /// <summary>Everything that can be on a menu. Every pet drinks water, and there is always enough.</summary>
    public static readonly Snack[] Food = Enum.GetValues<Snack>().Where(s => s != Snack.Water).ToArray();
    /// <summary>For a pet whose file does not say what it eats.</summary>
    public static readonly Snack[] Common = { Snack.Cookie, Snack.Berry, Snack.Greens, Snack.Corn, Snack.Nut };

    /// <summary>Per-snack calories (kcal) and fullness percentage (6–30%).</summary>
    public static SnackValue Nutrition(Snack snack)
    {
        var fullness = snack switch
        {
            Snack.CatGrass or Snack.Greens => 6,
            Snack.Broccoli => 8,
            Snack.Carrot or Snack.Apple or Snack.Berry => 10,
            Snack.Seeds or Snack.Millet or Snack.Cookie => 12,
            Snack.Corn or Snack.Cricket or Snack.Moth => 14,
            Snack.Mealworm => 16,
            Snack.Shrimp => 18,
            Snack.Fish => 22,
            Snack.Can => 24,
            Snack.Chicken => 26,
            Snack.Nut => 28,
            Snack.Meat => 30,
            _ => 0,
        };
        return new SnackValue(fullness * 10, fullness);
    }
}

public sealed record ExchangeResult(bool Ok, int Received, int WastedValue, string? Reason);

/// <summary>How well a pet knows the user. A stage once reached stays, whatever happens within it.</summary>
public enum BondStage { New, Known, Close, Trusting, Inseparable }

/// <summary>How a pet takes something that is offered to it.</summary>
public enum Taste { Fine, Loved, Disliked }

/// <summary>What came of offering something. All but the first two leave the snack in the pantry; <c>Pestered</c> means that
/// it had said no often enough.</summary>
public enum Serving { Eaten, Loved, Pushed, Full, Pestered, None }

/// <summary>What is written into the diary. The names are also the topics of <see cref="PetDesign.DiaryTopics"/>.</summary>
public enum DiaryKind { Met, FirstLift, FirstStroke, FirstDrink, Loves, Dislikes, FirstTry, MealGood, BoredOfFood, MissedFav, Bond, Days, Hungry, Thirsty, Glum, Annoyed, Stuffed, Dizzy, Ride, Typing, LevelUp, Dream, Outing, Woken, Petted, Greeted, Carried, Drank, Fainted, Musing, Incident, Song, CrossCarried, CrossSent, CrossCalled, CrossFirst, CrossMany, HomePiece }

/// <param name="Detail">The snack, the stage, the level, the number of days the keys per minute or the song, depending on the kind.</param>
/// <param name="At">Local time.</param>
public sealed record DiaryEntry(DateOnly Day, DiaryKind Kind, string Detail = "", TimeOnly? At = null, int Variant = 0);

/// <summary>What a pet is missing right now.</summary>
public enum PetNeed { Hungry, Thirsty, Glum }

/// <summary>Why the friendship grew or suffered. The names are also the keys of the text (<c>pets.why.&lt;name&gt;</c>).</summary>
public enum BondCause { Day, Friend, Meal, Treat, Drink, Stroke, Greet, Carry, Ride, Poked, Overpoked, Grabbed, Overstroked, Sick, Pestered, Woken, Fainted, Song }

/// <summary>What a pet does when it comes round after watching the typing for too long.</summary>
public enum FaintGift { None, Bond, Snack, Mood }

/// <param name="At">Local time.</param>
/// <param name="Detail">The snack or the friend, depending on the cause.</param>
public sealed record BondChange([property: JsonConverter(typeof(PetBondTimeConverter))] DateTime At, BondCause Cause, double By, string Detail = "");

/// <param name="Pause">The same thing counts again only after this.</param>
public sealed record BondRule(double By, TimeSpan Pause = default);

/// <summary>What belongs to one pet: how it feels, and what it has been through with the user. The feelings go from 0 to 100.</summary>
public sealed class PetRecord
{
    public double Fed { get; set; } = 80;
    public double Watered { get; set; } = 80;
    public double Mood { get; set; } = 70;
    public double Bond { get; set; }
    /// <summary>How much of the bond grew on <see cref="BondDay"/>.</summary>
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
    /// <summary>Daily net bond sums rolled up when <see cref="Bonds"/> exceeds capacity (yyyy-MM-dd -> net delta).</summary>
    public Dictionary<string, double> BondDaySums { get; set; } = new();
    /// <summary>Last eaten snack & consecutive days, for food diary thoughts.</summary>
    public Snack? LastSnack { get; set; }
    public DateOnly? LastSnackDay { get; set; }
    public int SameSnackDays { get; set; }
    public DateOnly? LastFavDay { get; set; }
    /// <summary>What it is missing and has already written down.</summary>
    public List<PetNeed> Needs { get; set; } = new();
    /// <summary>Its own food. What is not in here yet still has the first supply, see <see cref="PetCare.Left"/>.</summary>
    public Dictionary<Snack, int> Pantry { get; set; } = new();
    /// <summary>What the user has found out about its taste.</summary>
    public List<Snack> Tasted { get; set; } = new();
    public List<DiaryEntry> Diary { get; set; } = new();
    /// <summary>How often it gave something after a faint on <see cref="FaintDay"/>.</summary>
    public int FaintGifts { get; set; }
    public DateOnly FaintDay { get; set; }
    /// <summary>Its favourite songs by name, because the user put them here and wants to find them again. The newest last.</summary>
    public List<string> Songs { get; set; } = new();
    /// <summary>What has happened for the first time. Kept apart from the diary, whose old months move to the archive.</summary>
    public List<DiaryKind> Firsts { get; set; } = new();
    public DateOnly CrossingDay { get; set; }
    public int CrossingsToday { get; set; }
    public long LastCrossingUtc { get; set; }
    public long[] RecentCarries { get; set; } = [];
    /// <summary>The last night it slept on the desktop.</summary>
    public PetDreamNight? Dreams { get; set; }
    /// <summary>Null until it has been counted for the first time, see <see cref="PetHomes"/>.</summary>
    public PetHomeState? Home { get; set; }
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
    public const int CurrentFormat = 1;
    public int Format { get; set; } = CurrentFormat;
    public int DaysTogether { get; set; }
    public DateOnly? LastDay { get; set; }
    public DateTime? LastSupplyUtc { get; set; }
    /// <summary>The later time <see cref="LastSupplyUtc"/> had before the clock went back. Food was given up to here.</summary>
    public DateTime? SupplyAheadUtc { get; set; }
    public int KeysTowardsSnack { get; set; }
    /// <summary>Keys per minute.</summary>
    public double FastestTyping { get; set; }
    private NightLog _nights = new();
    public NightLog Nights { get => _nights; set => _nights = value ?? new(); }
    public string? Current { get; set; }
    public Dictionary<string, string> Names { get; set; } = new();
    /// <summary>What the pets call the user. Nothing means they just say "you".</summary>
    public string? UserName { get; set; }
    public Dictionary<string, PetRecord> Pets { get; set; } = new();
    /// <summary>For the user to read, until it is dismissed.</summary>
    public PetTrouble? Trouble { get; set; }
    public DailyTaskState? Tasks { get; set; }
    public PetMergeFacts? MergeFacts { get; set; }
    /// <summary>Entries that could not be read, such as a snack of a later version. Each start tries them again.</summary>
    public List<KeptValue>? Kept { get; set; }
    /// <inheritdoc cref="PetRecord.More" />
    [JsonExtensionData] public Dictionary<string, JsonElement>? More { get; set; }
}

/// <summary>How the pets feel and what is in their pantries. Only the pet on the desktop gets hungry, only while the user is
/// at the computer, and never so much that it suffers; the others rest and recover. Nothing here ever punishes an absence:
/// friendship is only lost by annoying a pet, with a limit for each day and never back into an earlier stage.</summary>
public sealed partial class PetCare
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
    public const int MostSnacks = 20, KeysForSnack = 1500, DailySnacks = 3, FirstSnacks = 4, MaxSupplyDrops = 2;
    public static readonly TimeSpan SupplyInterval = TimeSpan.FromHours(3);
    /// <summary>The most that a pet knows of the user on the first day, from what another one told it.</summary>
    public const double MostFriendBonus = 20;
    public const double MostLossADay = 10;
    /// <summary>A clock that is this little behind is only being adjusted.</summary>
    private static readonly TimeSpan ClockSlack = TimeSpan.FromMinutes(5);
    private static TimeSpan Minutes(double m) => TimeSpan.FromMinutes(m);
    /// <summary>What the friendship gains and loses.</summary>
    public static readonly IReadOnlyDictionary<BondCause, BondRule> Rules = new Dictionary<BondCause, BondRule>
    {
        [BondCause.Day] = new(1), [BondCause.Meal] = new(2), [BondCause.Treat] = new(4), [BondCause.Drink] = new(1),
        [BondCause.Stroke] = new(1.5, Minutes(30)), [BondCause.Greet] = new(0.5, Minutes(30)), [BondCause.Carry] = new(0.5, Minutes(30)), [BondCause.Ride] = new(1, Minutes(30)),
        [BondCause.Poked] = new(-1.5, Minutes(1)), [BondCause.Overpoked] = new(-2), [BondCause.Grabbed] = new(-1.5, Minutes(1)), [BondCause.Overstroked] = new(-0.5, Minutes(1)),
        [BondCause.Sick] = new(-2, Minutes(0.3)), [BondCause.Pestered] = new(-1, Minutes(0.3)),
        [BondCause.Woken] = new(-2, Minutes(1)),
        [BondCause.Fainted] = new(2), [BondCause.Song] = new(2),
    };
    /// <summary>From here on somebody types fast, in keys per minute.</summary>
    public const double FastTyping = 300;
    /// <summary>From here on it cannot follow for long.</summary>
    public const double DizzyingTyping = 420;
    public const int MostFaintGifts = 2;
    public const int MostSongs = 100, MostSongLetters = 160;
    /// <summary>Something comes to its mind now and then, but it does not write a novel.</summary>
    public const int MostIdeas = 4;
    /// <summary>The points at which the next <see cref="BondStage"/> begins.</summary>
    public static readonly double[] Stages = { 0, 30, 100, 250, 500 };
    /// <summary>The 20 bond level thresholds (5 stages × 4 levels each).</summary>
    public static readonly double[] Levels = { 0, 6, 13, 21, 30, 45, 62, 80, 100, 130, 165, 205, 250, 300, 360, 425, 500, 600, 720, 860 };
    private const int MostEntries = 400;
    private static readonly TimeSpan RefusalSeries = TimeSpan.FromMinutes(3), SaveEvery = TimeSpan.FromMinutes(1);
    private static readonly int[] DaysToRemember = { 7, 30, 100, 200, 365, 500, 1000 };

    // What an hour at the computer costs: hungry after about four hours, thirsty after two.
    private const double HungerPerHour = 15, ThirstPerHour = 28, MoodPerHour = 12, RestPerHour = 25;

    private static readonly Lazy<PetCare> _shared = new(() =>
    {
        var care = new PetCare(Path.Combine(AppPaths.DataRoot, PetBundle.Care)) { _usesAppServices = true };
        // A previously paired save must wait for the hub to identify this device.
        care.CanCare = !PetBundleStorage.HasFollowState(AppPaths.DataRoot);
        care.StartRecoveryTimer();
        return care;
    });
    /// <summary>The one of this computer.</summary>
    public static PetCare Shared => _shared.Value;

    private static readonly JsonSerializerOptions Json = new() { WriteIndented = true, Converters = { new JsonStringEnumConverter(null, allowIntegerValues: false) }, DefaultIgnoreCondition = JsonIgnoreCondition.WhenWritingNull };

    private readonly string? _file;
    private readonly Random _random;
    private readonly Dictionary<string, IReadOnlyList<DiaryEntry>> _archiveCache = new();
    private DateTime _savedAt;
    private PetDesign? _pet;
    private readonly Queue<DateTime> _refusals = new();

    /// <param name="file">Null keeps everything in memory.</param>
    public PetCare(string? file, Random? random = null)
    {
        (_file, _random) = (file == null ? null : Path.GetFullPath(file), random ?? new Random());
        Household = new();
        if (UsesBundleFile && !PetBundleStorage.TryRecover(_file!)) WaitForBundle(holdingLiveSave: false);
        else
            try { Household = Open() ?? Household; }
            catch (Exception e) when (e is IOException or UnauthorizedAccessException) { IsWaiting = true; }
        ShowJournalTrouble();
    }

    /// <summary>Something changed that is worth showing. Raised on the calling thread, which is the one of the UI.</summary>
    public event Action? Changed;

    /// <summary>The friendship of the pet on the desktop changed.</summary>
    public event Action<BondChange>? Bonded;

    /// <summary>The pet on the desktop reached this level. After a big jump only the last one is told.</summary>
    public event Action<int>? LeveledUp;

    public PetHousehold Household { get; private set; }

    /// <summary>The file is there but could not be opened yet. Nothing is saved until it could.</summary>
    public bool IsWaiting { get; private set; }

    public void DismissTrouble()
    {
        if (!CanCare) return;
        if (UsesBundleFile) PetBundleStorage.AcknowledgeJournalTrouble(_file!);
        Household.Trouble = null;
        Save();
        Changed?.Invoke();
    }

    /// <summary>The pet's custom display name if renamed, otherwise its design name.</summary>
    public string DisplayName(PetDesign design)
        => Household.Names != null && Household.Names.TryGetValue(design.Id, out var custom) && !string.IsNullOrWhiteSpace(custom)
            ? custom.Trim()
            : design.Name;

    /// <summary>Set or clear (when null/whitespace) a custom name for a pet, capped at 24 characters.</summary>
    public void Rename(string id, string? name, DateTime utc)
    {
        if (!CanCare) return;
        Household.Names ??= new();
        var trimmed = name?.Trim() ?? "";
        if (trimmed.Length == 0) Household.Names.Remove(id);
        else Household.Names[id] = trimmed.Length > 24 ? trimmed[..24] : trimmed;
        RememberEdit("name:" + id, utc);
        Done(utc);
    }

    /// <summary>What the pets call the user: the name given here, otherwise the nickname from the side bar.</summary>
    public string? CallName => Household.UserName ?? (UserProfile.Nickname is { Length: > PetWords.MostLetters } name ? name[..PetWords.MostLetters] : UserProfile.Nickname);

    /// <summary>What the pets call the user; nothing to go back to "you".</summary>
    public void CallUser(string? name, DateTime utc)
    {
        if (!CanCare) return;
        var trimmed = name?.Trim() ?? "";
        Household.UserName = trimmed.Length == 0 ? null : trimmed.Length > PetWords.MostLetters ? trimmed[..PetWords.MostLetters] : trimmed;
        RememberEdit("user", utc);
        Done(utc);
    }

    // ── the pets ─────────────────────────────────────────────────────────────
    public PetRecord Of(string id) => Household.Pets.TryGetValue(id, out var pet) ? pet : CanCare ? Household.Pets[id] = new PetRecord() : new();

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

    public static int LevelOf(double bond) => Math.Clamp(Levels.Count(t => bond >= t), 1, Levels.Length);
    public int Level(string id) => LevelOf(Household.Pets.GetValueOrDefault(id)?.Bond ?? 0);

    public static double ToNextLevel(double bond)
    {
        var lv = LevelOf(bond);
        return lv >= Levels.Length ? 0 : Math.Max(0, Math.Round(Levels[lv] - bond, 2));
    }

    /// <summary>The way from this stage to the next, 0 … 1.</summary>
    public static double StageShare(double bond)
    {
        var stage = (int)StageOf(bond);
        return stage + 1 >= Stages.Length ? 1 : (bond - Stages[stage]) / (Stages[stage + 1] - Stages[stage]);
    }

    /// <summary>This pet is on the desktop now. Returns the id of a pet that has told it about the user, when they meet for the first time.</summary>
    public string? Welcome(PetDesign pet, DateTime utc, DateOnly today)
    {
        if (!CanCare) return null;
        if (_pet?.Id != pet.Id) _refusals.Clear();
        _pet = pet;
        var record = Of(pet.Id);
        var previous = Household.Current;
        if (previous != null && previous != pet.Id) Of(previous).RestingSince ??= utc;
        if (record.RestingSince is { } since) (record.Fed, record.Watered, record.Mood) = Rested(record, utc - since);
        record.RestingSince = null;
        Household.Current = pet.Id;

        string? friend = null;
        if (record.MetOn == null)
        {
            record.MetOn = today;
            var best = Household.Pets.Where(p => p.Key != pet.Id && p.Value.MetOn != null).OrderByDescending(p => p.Value.Bond).FirstOrDefault();
            Write(record, utc, today, DiaryKind.Met);
            if (best.Value != null) { Change(record, BondCause.Friend, Math.Min(MostFriendBonus, best.Value.Bond * 0.1), utc, today, best.Key); friend = best.Key; }
        }
        if (previous != null && previous != pet.Id) Meet(pet.Id, previous, today);
        CheckSupply(utc);
        Done(utc);
        return friend;
    }

    /// <summary>Time that the user spent at the computer with the pet on the desktop.</summary>
    public void Spend(TimeSpan time, DateTime utc, DateOnly today)
    {
        if (!CanCare) return;
        if (_pet is not { } design || time <= TimeSpan.Zero) return;
        var pet = Of(design.Id);
        var hours = time.TotalHours;
        pet.Fed = Fall(pet.Fed, hours * HungerPerHour * design.Temper.Appetite);
        pet.Watered = Fall(pet.Watered, hours * ThirstPerHour);
        // The mood settles down, lower when something is missing.
        var settled = pet.Fed < Wants || pet.Watered < Wants ? WorriedMood : UsualMood;
        var step = hours * MoodPerHour;
        pet.Mood = pet.Mood > settled ? Math.Max(settled, pet.Mood - step) : Math.Min(settled, pet.Mood + step);
        var supplied = Household.LastSupplyUtc;
        if (Wonder(pet, time, utc, today) | StartDay(utc, today) | SpendAtHome(design, pet, utc, today) | (CheckSupply(utc) > 0) | Notice(pet, utc, today) || Household.LastSupplyUtc < supplied || utc - _savedAt >= SaveEvery || utc < _savedAt) Done(utc);
    }

    /// <summary>Time together until the next idea.</summary>
    private TimeSpan? _untilIdea;

    /// <summary>A thought or a small event of the day, at no particular moment.</summary>
    private bool Wonder(PetRecord pet, TimeSpan time, DateTime utc, DateOnly today)
    {
        _untilIdea ??= Minutes(8 + _random.NextDouble() * 30);
        if ((_untilIdea -= time) > TimeSpan.Zero) return false;
        _untilIdea = Minutes(50 + _random.NextDouble() * 80);
        if (pet.MetOn == null || pet.Diary.Count(d => d.Day == today && d.Kind is DiaryKind.Musing or DiaryKind.Incident) >= MostIdeas) return false;
        Write(pet, utc, today, _random.Next(2) == 0 ? DiaryKind.Musing : DiaryKind.Incident);
        return true;
    }

    /// <summary>Writes down what it is missing, once until that is better again.</summary>
    private bool Notice(PetRecord pet, DateTime utc, DateOnly today)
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
        if (Facts.Days.Count >= PetMergeFacts.MostFacts) Facts.Days.Remove(Facts.Days.Min());
        Facts.Days.Add(today);
        for (var i = 0; i < DailySnacks && _pet is { } active; i++)
            RememberStock($"day:{today.DayNumber:D7}", active, Stock(active));
        if (_pet is not { } pet) return true;
        Affect(Of(pet.Id), BondCause.Day, utc, today);
        if (DaysToRemember.Contains(Household.DaysTogether)) Write(Of(pet.Id), utc, today, DiaryKind.Days, Household.DaysTogether.ToString());
        return true;
    }

    // ── what the user does ───────────────────────────────────────────────────
    /// <summary>Offer something to the pet on the desktop.</summary>
    public Serving Feed(Snack snack, DateTime utc, DateOnly today)
    {
        if (!CanCare) return Serving.None;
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
        pet.Fed = Math.Min(100, pet.Fed + Snacks.Nutrition(snack).Fullness);
        Cheer(design, pet, taste == Taste.Loved ? 14 : 6);
        Affect(pet, taste == Taste.Loved ? BondCause.Treat : BondCause.Meal, utc, today, snack.ToString());

        if (pet.LastSnack == snack)
        {
            if (pet.LastSnackDay != today)
            {
                pet.SameSnackDays = pet.LastSnackDay == today.AddDays(-1) ? pet.SameSnackDays + 1 : 1;
                pet.LastSnackDay = today;
            }
        }
        else
        {
            pet.LastSnack = snack;
            pet.LastSnackDay = today;
            pet.SameSnackDays = 1;
        }

        var newlyLearned = !pet.Tasted.Contains(snack);
        if (taste == Taste.Loved)
        {
            pet.LastFavDay = today;
            Practised(design.Id, pet, PetHomes.Loved, today);
            Learn(pet, snack, utc, today, DiaryKind.Loves);
        }
        else if (newlyLearned)
        {
            pet.Tasted.Add(snack);
            OnceToday(pet, utc, today, DiaryKind.FirstTry, snack.ToString());
        }

        if (!newlyLearned)
            OnceToday(pet, utc, today, DiaryKind.MealGood, snack.ToString());

        if (pet.SameSnackDays >= 3)
            OnceToday(pet, utc, today, DiaryKind.BoredOfFood, snack.ToString());

        if (taste != Taste.Loved && pet.LastFavDay is { } lastFav && today.DayNumber - lastFav.DayNumber >= 5)
        {
            var fav = design.Menu.FirstOrDefault(s => design.TasteOf(s) == Taste.Loved);
            OnceToday(pet, utc, today, DiaryKind.MissedFav, fav.ToString());
        }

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
        if (!Once(pet, utc, today, DiaryKind.FirstDrink)) Daily(pet, utc, today, DiaryKind.FirstDrink, DiaryKind.Drank);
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
        if (!CanCare) return;
        // Always nice, but it only counts now and then.
        if (Please(BondCause.Stroke, 6, utc, today) is not { } pet) return;
        if (!Once(pet, utc, today, DiaryKind.FirstStroke)) Daily(pet, utc, today, DiaryKind.FirstStroke, DiaryKind.Petted);
        Done(utc);
    }

    /// <summary>A friendly click.</summary>
    public void Greet(DateTime utc, DateOnly today)
    {
        if (!CanCare) return;
        if (Please(BondCause.Greet, 2, utc, today) is not { } pet) return;
        OnceToday(pet, utc, today, DiaryKind.Greeted);
        if (_pet is { } design) Practised(design.Id, pet, PetHomes.Greet, today);
        Done(utc);
    }

    /// <summary>It was carried somewhere and set down gently.</summary>
    public void Carry(DateTime utc, DateOnly today)
    {
        if (!CanCare) return;
        if (Please(BondCause.Carry, 2, utc, today) is not { } pet) return;
        Daily(pet, utc, today, DiaryKind.FirstLift, DiaryKind.Carried);
        Done(utc);
    }

    public void Lift(DateTime utc, DateOnly today)
    {
        if (!CanCare) return;
        if (_pet is not { } design || !Once(Of(design.Id), utc, today, DiaryKind.FirstLift)) return;
        Done(utc);
    }

    /// <summary>It was annoyed: poked, grabbed or stroked too much. During the first 3 days together, poking does not reduce bond.</summary>
    public void Annoy(BondCause cause, DateTime utc, DateOnly today)
    {
        if (!CanCare) return;
        if (_pet is not { } design) return;
        var pet = Of(design.Id);
        OnceToday(pet, utc, today, DiaryKind.Annoyed);
        Practised(design.Id, pet, PetHomes.Annoyed, today);
        var pokeGrace = cause is BondCause.Poked or BondCause.Overpoked && pet.MetOn is { } met && (today.DayNumber - met.DayNumber) < 3;
        Upset(design, pet, cause, 7, utc, today, skipBond: pokeGrace);
    }

    /// <summary>It was shaken out of its sleep at bedtime. A pet that has just met the user does not hold it against them.</summary>
    public void Rouse(DateTime utc, DateOnly today)
    {
        if (!CanCare) return;
        if (_pet is not { } design) return;
        var pet = Of(design.Id);
        OnceToday(pet, utc, today, DiaryKind.Woken);
        var grace = pet.MetOn is { } met && today.DayNumber - met.DayNumber < 3;
        Upset(design, pet, BondCause.Woken, 7, utc, today, skipBond: grace);
    }

    // ── late nights ──────────────────────────────────────────────────────────
    private NightWatch _watch = new();

    /// <summary>Called again and again while bedtime is switched on, with or without a pet.</summary>
    public void WatchNight(DateTimeOffset now, TimeSpan idle, int from, int to)
    {
        if (!CanCare) return;
        var changed = _watch.Step(Household.Nights, now, idle, from, to) | SleptInTime(now, from, to);
        if (changed || Household.Nights.Open != null && now.UtcDateTime - _savedAt >= SaveEvery) Done(now.UtcDateTime);
    }

    public void Nagged(DateTime utc) { if (!CanCare) return; NightWatch.Nagged(Household.Nights); Done(utc); }
    public void MuteNight(DateTime utc) { if (!CanCare) return; NightWatch.Mute(Household.Nights); Done(utc); }
    public void ResetNights(DateTime utc) { if (!CanCare) return; Household.Nights = new(); Done(utc); }

    /// <summary>It was whirled around until it was dizzy. A daredevil and a good friend take the first time as a ride;
    /// everybody else, and everybody who has just had one, is sick.</summary>
    /// <returns>Whether it was fun.</returns>
    public bool Whirl(DateTime utc, DateOnly today)
    {
        if (!CanCare) return false;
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
        if (!CanCare) return;
        if (_pet is not { } design || keysPerMinute < FastTyping) return;
        var pet = Of(design.Id);
        Cheer(design, pet, 3);
        Clock(pet, keysPerMinute, utc, today);
        Done(utc);
    }

    private void Clock(PetRecord pet, double keysPerMinute, DateTime utc, DateOnly today)
    {
        if (keysPerMinute <= Household.FastestTyping * 1.02) return;
        Household.FastestTyping = Math.Round(keysPerMinute);
        OnceToday(pet, utc, today, DiaryKind.Typing, Household.FastestTyping.ToString(System.Globalization.CultureInfo.InvariantCulture));
    }

    /// <summary>It tried to follow the fingers and keeled over. When it comes round it has something for the user: a patient pet
    /// likes them more, a hungry one had a snack hidden, a playful one is simply in high spirits. Only the first faints of a
    /// day bring anything, so that nobody hammers on the keys for it.</summary>
    public (FaintGift Gift, Snack? Snack) Faint(double keysPerMinute, DateTime utc, DateOnly today)
    {
        if (!CanCare) return (FaintGift.None, null);
        if (_pet is not { } design || keysPerMinute < FastTyping) return default;
        var pet = Of(design.Id);
        Clock(pet, keysPerMinute, utc, today);
        OnceToday(pet, utc, today, DiaryKind.Fainted, Math.Round(keysPerMinute).ToString(System.Globalization.CultureInfo.InvariantCulture));
        if (pet.FaintDay != today) (pet.FaintDay, pet.FaintGifts) = (today, 0);
        (FaintGift Gift, Snack? Snack) given = default;
        if (pet.FaintGifts < MostFaintGifts)
        {
            pet.FaintGifts++;
            var temper = design.Temper;
            var at = _random.NextDouble() * (temper.Patience + temper.Appetite + temper.Playful);
            given.Gift = at < temper.Patience ? FaintGift.Bond : at < temper.Patience + temper.Appetite ? FaintGift.Snack : FaintGift.Mood;
            if (given.Gift == FaintGift.Snack && (given.Snack = Stock(design)) == null) given.Gift = FaintGift.Mood;   // no room left
            if (given.Gift == FaintGift.Bond) Affect(pet, BondCause.Fainted, utc, today);
            Cheer(design, pet, given.Gift == FaintGift.Mood ? 15 : 3);
        }
        Done(utc);
        return given;
    }

    // ── favourite songs ──────────────────────────────────────────────────────
    /// <summary>Small differences in spacing and capitals do not matter.</summary>
    public bool LikesSong(string id, string? song)
        => song != null && Household.Pets.GetValueOrDefault(id)?.Songs is { Count: > 0 } songs && Fingerprint(song) is var known && songs.Any(s => Fingerprint(s) == known);

    private static string Fingerprint(string song) => Audio.SongMoods.Fingerprint(Shortened(song));
    private static string Shortened(string song) => song.Trim() is var name && name.Length > MostSongLetters ? name[..MostSongLetters] : song.Trim();

    /// <summary>Adds a song to the favourites of a pet or takes it off again.</summary>
    /// <returns>Whether anything changed; the list has room for <see cref="MostSongs"/>.</returns>
    public bool LoveSong(string id, string song, bool love, DateTime utc)
    {
        if (!CanCare) return false;
        song = Shortened(song);
        if (song.Length == 0 || LikesSong(id, song) == love) return false;
        var songs = Of(id).Songs;
        if (!love) songs.RemoveAll(s => Fingerprint(s) == Fingerprint(song));
        else if (songs.Count >= MostSongs) return false;
        else songs.Add(song);
        Done(utc);
        return true;
    }

    /// <summary>One of its favourites plays. That always lifts its mood, but counts for the friendship and the diary only once
    /// a day, so that a song on repeat brings nothing.</summary>
    public void HearFavourite(string song, DateTime utc, DateOnly today)
    {
        if (!CanCare) return;
        if (_pet is not { } design || !LikesSong(design.Id, song)) return;
        var pet = Of(design.Id);
        var first = OnceToday(pet, utc, today, DiaryKind.Song, Shortened(song));
        Cheer(design, pet, first ? 10 : 2);
        if (first) Affect(pet, BondCause.Song, utc, today);
        Done(utc);
    }

    /// <summary>One more character typed. Which one is neither known nor asked here.</summary>
    /// <returns>Whether that earned a snack.</returns>
    public Snack? Type(DateTime utc)
    {
        if (!CanCare) return null;
        if (_pet is not { } pet || ++Household.KeysTowardsSnack < KeysForSnack) return null;
        Household.KeysTowardsSnack -= KeysForSnack;
        return Earn(pet, utc);
    }

    /// <summary>Saves what somebody else put into <see cref="Household"/>.</summary>
    public void Keep(DateTime utc) { if (CanCare) Done(utc); }

    /// <summary>A snack for this pet, whatever for. Every way to get one ends here, so another one is easy to add.</summary>
    public Snack? Earn(PetDesign pet, DateTime utc)
    {
        if (!CanCare) return null;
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

    /// <summary>Deliver 1–3 snacks every 3 hours (up to 2 missed drops accumulated). A clock that was set back starts the
    /// wait again, and the time that had food already is not paid for a second time once the clock is right.</summary>
    public int CheckSupply(DateTime utc)
    {
        if (!CanCare) return 0;
        if (_pet is not { } pet) return 0;
        if (Household.LastSupplyUtc is not { } last)
        {
            Household.LastSupplyUtc = utc;
            return 0;
        }
        if (utc < last - ClockSlack)
        {
            Household.SupplyAheadUtc = Household.SupplyAheadUtc is { } ahead && ahead > last ? ahead : last;
            Household.LastSupplyUtc = utc;
            return 0;
        }
        var from = SuppliedUpTo(last, utc);
        if (utc <= from) return 0;
        var drops = Math.Min(MaxSupplyDrops, (int)((utc - from).TotalSeconds / SupplyInterval.TotalSeconds));
        if (drops <= 0) return 0;

        var added = 0;
        for (var i = 0; i < drops; i++)
        {
            var count = _random.Next(1, 4);
            var period = utc.Ticks / SupplyInterval.Ticks - i;
            var key = $"supply:{period:D8}";
            if (Facts.Rewards.ContainsKey(key)) continue;
            for (var j = 0; j < count; j++)
            {
                var snack = Stock(pet);
                RememberStock(key, pet, snack);
                if (snack != null) added++;
            }
        }
        Household.LastSupplyUtc = utc;
        Household.SupplyAheadUtc = null;
        return added;
    }

    private DateTime SuppliedUpTo(DateTime last, DateTime utc) => Household.SupplyAheadUtc is { } ahead && utc >= ahead && ahead > last ? ahead : last;

    public TimeSpan NextSupplyIn(DateTime utc)
    {
        if (Household.LastSupplyUtc is not { } last || utc < last - ClockSlack) return SupplyInterval;
        var left = SupplyInterval - (utc - SuppliedUpTo(last, utc));
        return left < TimeSpan.Zero ? TimeSpan.Zero : left > SupplyInterval ? SupplyInterval : left;
    }

    public ExchangeResult PreviewExchange(string fromPetId, Snack fromSnack, int giveCount, string toPetId, Snack toSnack)
    {
        if (fromSnack == Snack.Water || toSnack == Snack.Water) return new(false, 0, 0, "water");
        if (fromPetId == toPetId && fromSnack == toSnack) return new(false, 0, 0, "same");
        // A pet that was never on the desktop keeps its first supply, or every new one would be free food for the others.
        if (fromPetId != toPetId && Household.Pets.GetValueOrDefault(fromPetId)?.MetOn == null) return new(false, 0, 0, "unmet");
        if (giveCount <= 0 || Left(fromPetId, fromSnack) < giveCount) return new(false, 0, 0, "notEnough");
        var giveVal = giveCount * Snacks.Nutrition(fromSnack).Fullness;
        var recvUnit = Snacks.Nutrition(toSnack).Fullness;
        var received = giveVal / recvUnit;
        var wasted = giveVal % recvUnit;
        if (received <= 0) return new(false, 0, giveVal, "insufficient");
        if (Left(toPetId, toSnack) + received > MostSnacks) return new(false, received, wasted, "full");
        return new(true, received, wasted, null);
    }

    public ExchangeResult Exchange(string fromPetId, Snack fromSnack, int giveCount, string toPetId, Snack toSnack, DateTime utc)
    {
        if (!CanCare) return new(false, 0, 0, "notEnough");
        var preview = PreviewExchange(fromPetId, fromSnack, giveCount, toPetId, toSnack);
        if (!preview.Ok) return preview;
        Of(fromPetId).Pantry[fromSnack] = Left(fromPetId, fromSnack) - giveCount;
        Of(toPetId).Pantry[toSnack] = Left(toPetId, toSnack) + preview.Received;
        Done(utc);
        return preview;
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
    private void Upset(PetDesign design, PetRecord pet, BondCause cause, double mood, DateTime utc, DateOnly today, string detail = "", bool skipBond = false)
    {
        if (Since(pet, cause, utc) >= Rules[cause].Pause)
        {
            pet.Mood = Math.Max(Least, pet.Mood - mood / Math.Sqrt(design.Temper.Patience));
            if (!skipBond) Affect(pet, cause, utc, today, detail);
            Notice(pet, utc, today);
        }
        Done(utc);
    }

    private void Affect(PetRecord pet, BondCause cause, DateTime utc, DateOnly today, string detail = "")
    {
        pet.FeltAt[cause] = utc;
        Change(pet, cause, Rules[cause].By, utc, today, detail);
    }

    /// <summary>Within the daily loss limit and never dropping below the reached level. Every change is written down with its cause.</summary>
    private void Change(PetRecord pet, BondCause cause, double by, DateTime utc, DateOnly today, string detail)
    {
        if (pet.BondDay != today) (pet.BondDay, pet.BondToday, pet.LostToday) = (today, 0, 0);
        var before = StageOf(pet.Bond);
        var levelBefore = LevelOf(pet.Bond);
        var counts = cause != BondCause.Friend;   // a recommendation leaves the whole first day to the user
        if (by < 0)
            by = -Math.Min(-by, Math.Min(MostLossADay - pet.LostToday, pet.Bond - Levels[levelBefore - 1]));
        by = Math.Round(by, 2);
        if (Math.Abs(by) < 0.05) return;
        pet.Bond += by;
        if (by < 0) pet.LostToday -= by; else if (counts) pet.BondToday += by;
        var change = new BondChange(utc.ToLocalTime(), cause, by, detail);
        pet.Bonds.Add(change);
        while (pet.Bonds.Count > MostEntries)
        {
            var oldest = pet.Bonds[0];
            pet.Bonds.RemoveAt(0);
            var key = DateOnly.FromDateTime(oldest.At).ToString("yyyy-MM-dd", System.Globalization.CultureInfo.InvariantCulture);
            pet.BondDaySums ??= new();
            pet.BondDaySums[key] = Math.Round(pet.BondDaySums.GetValueOrDefault(key) + oldest.By, 2);
        }
        var level = LevelOf(pet.Bond);
        // A new stage has an entry of its own, which says it all.
        if (StageOf(pet.Bond) is var now && now > before) Write(pet, utc, today, DiaryKind.Bond, now.ToString());
        else if (level > levelBefore) Write(pet, utc, today, DiaryKind.LevelUp, level.ToString(System.Globalization.CultureInfo.InvariantCulture));
        Bonded?.Invoke(change);
        if (level > levelBefore) LeveledUp?.Invoke(level);
    }

    private void Learn(PetRecord pet, Snack snack, DateTime utc, DateOnly today, DiaryKind kind)
    {
        if (pet.Tasted.Contains(snack)) return;
        pet.Tasted.Add(snack);
        Write(pet, utc, today, kind, snack.ToString());
    }

    private bool Once(PetRecord pet, DateTime utc, DateOnly today, DiaryKind kind)
    {
        if (pet.Firsts.Contains(kind)) return false;
        // A save from before this list was kept: the diary and its archive know.
        var known = pet.Diary.Any(d => d.Kind == kind);
        var complete = true;
        if (!known && _file != null && IdOf(pet) is { } id) known = Archived(id, out complete).Any(d => d.Kind == kind);
        if (known) { pet.Firsts.Add(kind); return false; }
        // Better a moment later than twice.
        if (!complete) return false;
        pet.Firsts.Add(kind);
        Write(pet, utc, today, kind);
        return true;
    }

    /// <summary>What happens on most days, but not on the day on which it happened for the first time: that has its own entry.</summary>
    private void Daily(PetRecord pet, DateTime utc, DateOnly today, DiaryKind first, DiaryKind kind)
    {
        if (!pet.Diary.Any(d => d.Kind == first && d.Day == today)) OnceToday(pet, utc, today, kind);
    }

    /// <summary>A diary that says the same thing ten times a day is no fun to read.</summary>
    private bool OnceToday(PetRecord pet, DateTime utc, DateOnly today, DiaryKind kind, string detail = "")
    {
        if (pet.Diary.Any(d => d.Kind == kind && d.Day == today)) return false;
        Write(pet, utc, today, kind, detail);
        return true;
    }

    private void Write(PetRecord pet, DateTime utc, DateOnly today, DiaryKind kind, string detail = "")
    {
        var variantCount = _pet is { } d ? Math.Max(1, d.DiaryVariantCount(TopicOf(kind, detail))) : 6;
        var prev = pet.Diary.LastOrDefault(e => e.Kind == kind);
        int variant;
        if (variantCount <= 1) variant = 0;
        else
        {
            var pick = _random.Next(variantCount);
            if (variantCount > 8)
            {
                // Plenty to choose from: nothing that is still in the reader's mind.
                var recent = pet.Diary.Where(e => e.Kind == kind).TakeLast(variantCount - 3).Select(e => e.Variant).ToHashSet();
                var fresh = Enumerable.Range(0, variantCount).Where(v => !recent.Contains(v)).ToList();
                pick = fresh[_random.Next(fresh.Count)];
            }
            else if (prev != null && pick == (prev.Variant % variantCount + variantCount) % variantCount)
                pick = (pick + 1 + _random.Next(variantCount - 1)) % variantCount;
            variant = pick;
        }
        pet.Diary.Add(new DiaryEntry(today, kind, detail, TimeOnly.FromDateTime(utc.ToLocalTime()), variant));
        ArchiveOverflow(pet);
    }

    private static string TopicOf(DiaryKind kind, string detail) => kind switch
    {
        DiaryKind.Loves => "loves",
        DiaryKind.Dislikes => "dislikes",
        DiaryKind.FirstTry => "firstTry",
        DiaryKind.MealGood => "mealGood",
        DiaryKind.BoredOfFood => "boredOfFood",
        DiaryKind.MissedFav => "missedFav",
        DiaryKind.FirstDrink => "firstDrink",
        DiaryKind.FirstLift => "firstLift",
        DiaryKind.FirstStroke => "firstStroke",
        DiaryKind.Bond => "bond" + detail,
        DiaryKind.LevelUp => "levelUp",
        DiaryKind.HomePiece => "homePiece",
        _ => kind.ToString().ToLowerInvariant(),
    };

    /// <summary>All diary entries for a pet across archived months and the active log, oldest first.</summary>
    public IReadOnlyList<DiaryEntry> AllDiary(string id)
    {
        var active = Of(id).Diary;
        if (_file == null) return active;
        var archived = Archived(id, out _);
        return archived.Count == 0 ? active : Merge(archived, active);
    }

    internal int ChoiceDiaryDays(string id, DateOnly today)
    {
        if (Household.Pets.GetValueOrDefault(id)?.MetOn == null) return 0;
        // The diary shows one page for today even before any entries are written.
        return 1 + AllDiary(id).Where(entry => entry.Day < today).Select(entry => entry.Day).Distinct().Count();
    }

    /// <summary>Both lists, oldest first. What is in both counts once: a crash between writing a month and saving the
    /// rest leaves the same entries in the two places.</summary>
    private static List<DiaryEntry> Merge(IReadOnlyList<DiaryEntry> first, IReadOnlyList<DiaryEntry> second)
    {
        var there = first.GroupBy(d => d).ToDictionary(g => g.Key, g => g.Count());
        var all = first.ToList();
        foreach (var entry in second)
            if (there.GetValueOrDefault(entry) > 0) there[entry]--;
            else all.Add(entry);
        return all.OrderBy(d => d.Day).ThenBy(d => d.At).ToList();
    }

    private string DiaryArchiveFolder(string id)
        => Path.Combine(Path.GetDirectoryName(Path.GetFullPath(_file!))!, "pet-diary", id);

    private string? IdOf(PetRecord pet) => Household.Pets.FirstOrDefault(p => ReferenceEquals(p.Value, pet)).Key ?? _pet?.Id;

    /// <param name="complete">False while a month cannot be read; what could be read is returned.</param>
    private IReadOnlyList<DiaryEntry> Archived(string id, out bool complete)
    {
        complete = true;
        if (_archiveCache.TryGetValue(id, out var cached)) return cached;
        if (HasPendingBundle) { complete = false; return Array.Empty<DiaryEntry>(); }
        var folder = DiaryArchiveFolder(id);
        var list = new List<DiaryEntry>();
        var busy = false;
        if (Directory.Exists(folder))
            foreach (var file in Directory.EnumerateFiles(folder, "????-??.json").OrderBy(f => f, StringComparer.Ordinal))
            {
                var month = ReadMonth(file, 1, out var whole, out var locked);
                list.AddRange(month);
                complete &= whole;
                busy |= locked;
            }
        // A busy file is tried again the next time.
        if (!busy && complete) _archiveCache[id] = list;
        return list;
    }

    /// <summary>A month of the archive. A damaged one is copied aside and never counts as whole.</summary>
    private static List<DiaryEntry> ReadMonth(string file, int tries, out bool whole, out bool locked)
    {
        (whole, locked) = (true, false);
        if (!File.Exists(file)) return new();
        if (DataFile.ReadText(file, tries) is not { } text) { (whole, locked) = (false, true); return new(); }
        var unread = new List<UnreadItem>();
        List<DiaryEntry>? read = null;
        try { read = DataFile.Parse<List<DiaryEntry>>(text, Json, unread); }
        catch (JsonException) { }
        if (read != null && unread.Count == 0) return read;
        whole = false;
        DataFile.SetAside(file);
        return read ?? new();
    }

    /// <summary>Moves whole old months out of the diary. An entry only leaves it once its month is safely written.</summary>
    private void ArchiveOverflow(PetRecord pet)
    {
        if (pet.Diary.Count <= MostEntries) return;
        if (_file == null)
        {
            pet.Diary.RemoveAt(1);
            return;
        }
        if (HasPendingBundle || IdOf(pet) is not { Length: > 0 } petId) return;

        while (pet.Diary.Count > MostEntries)
        {
            var oldestMonth = pet.Diary.Select(d => (d.Day.Year, d.Day.Month)).Min();
            var newestMonth = pet.Diary.Select(d => (d.Day.Year, d.Day.Month)).Max();
            if (oldestMonth == newestMonth) break;
            var batch = pet.Diary.Where(d => d.Day.Year == oldestMonth.Year && d.Day.Month == oldestMonth.Month).ToList();
            var archiveFile = Path.Combine(DiaryArchiveFolder(petId), $"{oldestMonth.Year:0000}-{oldestMonth.Month:00}.json");
            var written = false;
            try
            {
                var existing = ReadMonth(archiveFile, 5, out var whole, out _);
                // What cannot be read must not be replaced; the diary keeps everything until it can.
                written = whole && DataFile.Write(archiveFile, Merge(existing, batch), Json);
            }
            catch (Exception e) when (e is IOException or UnauthorizedAccessException) { AuditLog.Warn("没能归档桌宠日记：" + e.Message); }
            if (!written) break;
            _archiveCache.Remove(petId);
            pet.Diary.RemoveAll(d => d.Day.Year == oldestMonth.Year && d.Day.Month == oldestMonth.Month);
        }
    }

    // ── the file ─────────────────────────────────────────────────────────────
    private void Done(DateTime utc)
    {
        if (Facts.Use < long.MaxValue - 1) Facts.Use++;
        _savedAt = utc;
        Save();
        Changed?.Invoke();
    }

    private const int MostBackups = 7;
    private bool _damaged;
    private string BackupFolder => Path.Combine(Path.GetDirectoryName(Path.GetFullPath(_file!))!, PetBundleStorage.DailyFolder);

    public void Save()
    {
        if (_followWrite) return;
        if (_file == null) return;
        if (_waitingForBundle || HasPendingBundle)
        {
            if (!_waitingForBundle) WaitForBundle(holdingLiveSave: true);
            ResumeBundleSave();
            return;
        }
        if (IsWaiting)
        {
            // What happened since the start is little; what is in the file is everything.
            if (Open(tries: 1) is not { } read) return;
            Household = read;
        }
        if (!CanCare) return;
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
            var today = Path.Combine(BackupFolder, PetBundleStorage.DailyFile);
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
        catch (PetBundleException e) when (e.Reason == PetBundleProblem.NewerVersion) { IsWaiting = true; return null; }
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
            catch (Exception e) when (e is JsonException or PetBundleException) { }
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
            CheckFormat(root);
            known = PutBack(root);
            CheckFormat(root);
            // Without this a bad name would be taken for a bad entry beside it.
            if (root["Pets"] is JsonObject pets)
                foreach (var (id, pet) in pets.ToList())
                {
                    if (pet == null) { pets.Remove(id); continue; }
                    DropNames<Snack>(pet, id, nameof(PetRecord.Pantry), unread);
                    DropNames<BondCause>(pet, id, nameof(PetRecord.FeltAt), unread);
                }
        }
        catch (Exception e) when (e is ArgumentException or OverflowException) { throw new JsonException(e.Message, e); }
        var read = DataFile.Parse<PetHousehold>(root, Json, unread) ?? throw new JsonException("empty");
        foreach (var pet in read.Pets.Values)
        {
            // Keep quantities above the new cap for older saves instead of throwing food away.
            foreach (var snack in pet.Pantry.Keys.ToList()) pet.Pantry[snack] = Math.Max(0, pet.Pantry[snack]);
            (pet.Fed, pet.Watered, pet.Mood, pet.Bond) = (Sound(pet.Fed), Sound(pet.Watered), Sound(pet.Mood), Math.Max(0, pet.Bond));
            if (known.Count > 0) pet.Diary = pet.Diary.OrderBy(d => d.Day).ThenBy(d => d.At).ToList();
        }
        read.Kept = unread.Count == 0 ? null : unread.Select(u => new KeptValue(u.Path, JsonSerializer.SerializeToElement(u.Value))).ToList();
        lost = unread.Count(u => !known.Contains(Mark(u.Path, u.Value)));
        return read;
        static double Sound(double value) => Math.Clamp(value, 0, 100);
    }

    private static void CheckFormat(JsonObject root)
    {
        if (!root.TryGetPropertyValue(nameof(PetHousehold.Format), out var value)) return;
        if (value is not JsonValue json || !json.TryGetValue<int>(out var format) || format < 0) throw new JsonException("Invalid pet save format.");
        if (format > PetHousehold.CurrentFormat) throw PetBundle.Newer();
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
