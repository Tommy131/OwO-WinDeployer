using System.Text.Json;
using System.Text.Json.Serialization;
using System.IO;

namespace OwOWinDeployer.App.Services.Pets;

/// <summary>What a pet can be given. The names in the files are the same in camel case.</summary>
public enum Snack { Seeds, Berry, Fish, Greens, Cookie, Water }

public static class Snacks
{
    /// <summary>What the pantry holds. There is always enough water.</summary>
    public static readonly Snack[] Stored = { Snack.Seeds, Snack.Berry, Snack.Fish, Snack.Greens, Snack.Cookie };
}

/// <summary>How well a pet knows the user. It only ever grows.</summary>
public enum BondStage { New, Known, Close, Trusting, Inseparable }

/// <summary>How a pet takes something that is offered to it.</summary>
public enum Taste { Fine, Loved, Disliked }

/// <summary>What came of offering something. <c>Pushed</c> and <c>Full</c> leave the snack in the pantry.</summary>
public enum Serving { Eaten, Loved, Pushed, Full, None }

/// <summary>What is written into the diary. The names are also the keys of the text (<c>pets.diary.&lt;name&gt;</c>).</summary>
public enum DiaryKind { Met, FirstLift, FirstStroke, FirstDrink, Loves, Dislikes, Bond, Days }

/// <param name="Detail">The snack, the stage or the number of days, depending on the kind.</param>
public sealed record DiaryEntry(DateOnly Day, DiaryKind Kind, string Detail = "");

/// <summary>What belongs to one pet: how it feels, and what it has been through with the user. The feelings go from 0 to 100.</summary>
public sealed class PetRecord
{
    public double Fed { get; set; } = 80;
    public double Watered { get; set; } = 80;
    public double Mood { get; set; } = 70;
    public double Bond { get; set; }
    /// <summary>How much of the bond grew on <see cref="BondDay"/>; there is a limit for each day.</summary>
    public double BondToday { get; set; }
    public DateOnly BondDay { get; set; }
    public DateOnly? MetOn { get; set; }
    /// <summary>In UTC: since when another pet is on the desktop.</summary>
    public DateTime? RestingSince { get; set; }
    /// <summary>In UTC.</summary>
    public DateTime StrokedAt { get; set; }
    /// <summary>What the user has found out about its taste.</summary>
    public List<Snack> Tasted { get; set; } = new();
    public List<DiaryEntry> Diary { get; set; } = new();
}

/// <summary>Everything that is saved. The household belongs to the user, whichever pet is there; the rest to each pet.</summary>
public sealed class PetHousehold
{
    public int Format { get; set; } = 1;
    public Dictionary<Snack, int> Pantry { get; set; } = new();
    public int DaysTogether { get; set; }
    public DateOnly? LastDay { get; set; }
    public int KeysTowardsSnack { get; set; }
    public string? Current { get; set; }
    public Dictionary<string, PetRecord> Pets { get; set; } = new();
}

/// <summary>How the pets feel and what is in the pantry. Only the pet on the desktop gets hungry, only while the user is
/// at the computer, and never so much that it suffers; the others rest and recover. Nothing here ever punishes an absence.</summary>
public sealed class PetCare
{
    /// <summary>Below this a pet shows that it would like something.</summary>
    public const double Wants = 40;
    /// <summary>Hunger and thirst stop here.</summary>
    public const double Least = 20;
    /// <summary>From here on it is full.</summary>
    public const double Full = 92;
    public const int MostSnacks = 99, KeysForSnack = 1500, DailySnacks = 3, FirstSnacks = 4;
    public const double MostBondADay = 20;
    /// <summary>The points at which the next <see cref="BondStage"/> begins.</summary>
    public static readonly double[] Stages = { 0, 30, 100, 250, 500 };
    private const int MostEntries = 200;
    private static readonly TimeSpan StrokePause = TimeSpan.FromMinutes(5), SaveEvery = TimeSpan.FromMinutes(1);
    private static readonly int[] DaysToRemember = { 7, 30, 100, 200, 365, 500, 1000 };

    // What an hour at the computer costs: hungry after about four hours, thirsty after two.
    private const double HungerPerHour = 15, ThirstPerHour = 28, MoodPerHour = 12, RestPerHour = 25;

    private static readonly Lazy<PetCare> _shared = new(() => new PetCare(Path.Combine(AppPaths.DataRoot, "pet-care.json")));
    /// <summary>The one of this computer.</summary>
    public static PetCare Shared => _shared.Value;

    private static readonly JsonSerializerOptions Json = new() { WriteIndented = true, Converters = { new JsonStringEnumConverter() } };

    private readonly string? _file;
    private readonly Random _random;
    private DateTime _savedAt;
    private PetDesign? _pet;

    /// <param name="file">Null keeps everything in memory.</param>
    public PetCare(string? file, Random? random = null)
    {
        (_file, _random) = (file, random ?? new Random());
        Household = Read(file);
        foreach (var snack in Snacks.Stored) Household.Pantry.TryAdd(snack, FirstSnacks);
    }

    /// <summary>Something changed that is worth showing. Raised on the calling thread, which is the one of the UI.</summary>
    public event Action? Changed;

    public PetHousehold Household { get; }

    // ── the pets ─────────────────────────────────────────────────────────────
    public PetRecord Of(string id) => Household.Pets.TryGetValue(id, out var pet) ? pet : Household.Pets[id] = new PetRecord();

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
            if (best.Value != null) { record.Bond += Math.Min(20, best.Value.Bond * 0.1); friend = best.Key; }
            Write(record, today, DiaryKind.Met);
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
        var settled = pet.Fed < Wants || pet.Watered < Wants ? 40 : 65;
        var step = hours * MoodPerHour;
        pet.Mood = pet.Mood > settled ? Math.Max(settled, pet.Mood - step) : Math.Min(settled, pet.Mood + step);
        if (StartDay(today)) { Done(utc); return; }
        if (utc - _savedAt >= SaveEvery) Done(utc);
    }

    private static double Fall(double from, double by) => from <= Least ? from : Math.Max(Least, from - by);

    /// <summary>The first time on a day: one more day together, and something for the pantry.</summary>
    private bool StartDay(DateOnly today)
    {
        // Also after the clock was set back: a day counts once.
        if (Household.LastDay is { } last && today <= last) return false;
        Household.LastDay = today;
        Household.DaysTogether++;
        for (var i = 0; i < DailySnacks; i++) Stock();
        if (_pet is { } pet && DaysToRemember.Contains(Household.DaysTogether)) Write(Of(pet.Id), today, DiaryKind.Days, Household.DaysTogether.ToString());
        return true;
    }

    // ── what the user does ───────────────────────────────────────────────────
    /// <summary>Offer something to the pet on the desktop.</summary>
    public Serving Feed(Snack snack, DateTime utc, DateOnly today)
    {
        if (snack == Snack.Water) return Drink(utc, today);
        if (_pet is not { } design || Household.Pantry[snack] <= 0) return Serving.None;
        var pet = Of(design.Id);
        var taste = design.TasteOf(snack);
        if (taste == Taste.Disliked)
        {
            // Not eaten, so nothing is lost by finding out.
            Learn(pet, snack, today, DiaryKind.Dislikes);
            Done(utc);
            return Serving.Pushed;
        }
        if (pet.Fed >= Full) return Serving.Full;
        Household.Pantry[snack]--;
        pet.Fed = Math.Min(100, pet.Fed + 18);
        Cheer(design, pet, taste == Taste.Loved ? 14 : 6);
        Befriend(pet, taste == Taste.Loved ? 4 : 2, today);
        if (taste == Taste.Loved) Learn(pet, snack, today, DiaryKind.Loves); else if (!pet.Tasted.Contains(snack)) pet.Tasted.Add(snack);
        Done(utc);
        return taste == Taste.Loved ? Serving.Loved : Serving.Eaten;
    }

    private Serving Drink(DateTime utc, DateOnly today)
    {
        if (_pet is not { } design) return Serving.None;
        var pet = Of(design.Id);
        if (pet.Watered >= Full) return Serving.Full;
        pet.Watered = Math.Min(100, pet.Watered + 35);
        Cheer(design, pet, 3);
        Befriend(pet, 1, today);
        Once(pet, today, DiaryKind.FirstDrink);
        Done(utc);
        return Serving.Eaten;
    }

    public void Stroke(DateTime utc, DateOnly today)
    {
        if (_pet is not { } design) return;
        var pet = Of(design.Id);
        // Always nice, but it only counts now and then.
        if (utc - pet.StrokedAt < StrokePause && utc >= pet.StrokedAt) return;
        pet.StrokedAt = utc;
        Cheer(design, pet, 6);
        Befriend(pet, 1.5, today);
        Once(pet, today, DiaryKind.FirstStroke);
        Done(utc);
    }

    public void Lift(DateTime utc, DateOnly today)
    {
        if (_pet is not { } design || !Once(Of(design.Id), today, DiaryKind.FirstLift)) return;
        Done(utc);
    }

    /// <summary>One more character typed. Which one is neither known nor asked here.</summary>
    /// <returns>Whether that earned a snack.</returns>
    public Snack? Type(DateTime utc)
    {
        if (++Household.KeysTowardsSnack < KeysForSnack) return null;
        Household.KeysTowardsSnack = 0;
        return Earn(utc);
    }

    /// <summary>A snack for the pantry, whatever for. Every way to get one ends here, so another one is easy to add.</summary>
    public Snack? Earn(DateTime utc)
    {
        var snack = Stock();
        Done(utc);
        return snack;
    }

    private Snack? Stock()
    {
        // What is short comes first, so that nothing runs out for good.
        var room = Household.Pantry.Where(p => p.Value < MostSnacks && p.Key != Snack.Water).ToList();
        if (room.Count == 0) return null;
        var total = room.Sum(p => 1.0 / (1 + p.Value));
        var at = _random.NextDouble() * total;
        var chosen = room[^1].Key;
        foreach (var (snack, count) in room)
            if ((at -= 1.0 / (1 + count)) <= 0) { chosen = snack; break; }
        Household.Pantry[chosen]++;
        return chosen;
    }

    // ── what follows from it ─────────────────────────────────────────────────
    /// <summary>An impatient pet has bigger ups and downs.</summary>
    private static void Cheer(PetDesign design, PetRecord pet, double by) => pet.Mood = Math.Min(100, pet.Mood + by / Math.Sqrt(design.Temper.Patience));

    private void Befriend(PetRecord pet, double by, DateOnly today)
    {
        if (pet.BondDay != today) (pet.BondDay, pet.BondToday) = (today, 0);
        by = Math.Min(by, MostBondADay - pet.BondToday);
        if (by <= 0) return;
        var before = StageOf(pet.Bond);
        pet.Bond += by;
        pet.BondToday += by;
        if (StageOf(pet.Bond) is var now && now != before) Write(pet, today, DiaryKind.Bond, now.ToString());
    }

    private static void Learn(PetRecord pet, Snack snack, DateOnly today, DiaryKind kind)
    {
        if (pet.Tasted.Contains(snack)) return;
        pet.Tasted.Add(snack);
        Write(pet, today, kind, snack.ToString());
    }

    private static bool Once(PetRecord pet, DateOnly today, DiaryKind kind)
    {
        if (pet.Diary.Any(d => d.Kind == kind)) return false;
        Write(pet, today, kind);
        return true;
    }

    private static void Write(PetRecord pet, DateOnly today, DiaryKind kind, string detail = "")
    {
        pet.Diary.Add(new DiaryEntry(today, kind, detail));
        if (pet.Diary.Count > MostEntries) pet.Diary.RemoveAt(1);   // the first meeting stays
    }

    // ── the file ─────────────────────────────────────────────────────────────
    private void Done(DateTime utc)
    {
        _savedAt = utc;
        Save();
        Changed?.Invoke();
    }

    public void Save()
    {
        if (_file == null) return;
        try
        {
            Directory.CreateDirectory(Path.GetDirectoryName(_file)!);
            // Written beside it first: a crash in between must not cost the memories.
            File.WriteAllText(_file + ".tmp", JsonSerializer.Serialize(Household, Json));
            File.Move(_file + ".tmp", _file, overwrite: true);
        }
        catch (Exception e) when (e is IOException or UnauthorizedAccessException) { /* the next change tries again */ }
    }

    private static PetHousehold Read(string? file)
    {
        if (file == null || !File.Exists(file)) return new();
        try
        {
            var read = JsonSerializer.Deserialize<PetHousehold>(File.ReadAllText(file), Json) ?? new();
            foreach (var pet in read.Pets.Values)
                (pet.Fed, pet.Watered, pet.Mood, pet.Bond) = (Sound(pet.Fed), Sound(pet.Watered), Sound(pet.Mood), Math.Max(0, pet.Bond));
            foreach (var snack in read.Pantry.Keys.ToList()) read.Pantry[snack] = Math.Clamp(read.Pantry[snack], 0, MostSnacks);
            return read;
        }
        catch (Exception e) when (e is JsonException or IOException or UnauthorizedAccessException or NotSupportedException)
        {
            // Kept aside instead of being overwritten: somebody may be able to repair it.
            try { File.Copy(file, file + ".broken", overwrite: true); } catch (Exception x) when (x is IOException or UnauthorizedAccessException) { }
            AuditLog.App("桌宠存档无法读取，已另存为 .broken：" + e.Message);
            return new();
        }
        static double Sound(double value) => Math.Clamp(value, 0, 100);
    }
}
