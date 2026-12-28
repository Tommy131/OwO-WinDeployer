using System.Text.Json;
using System.Text.Json.Serialization;
using OwOWinDeployer.Core.I18n;

namespace OwOWinDeployer.App.Services.Pets;

/// <summary>Where a decoration comes from: days on the desktop, what the pet likes to do, a trip, or another pet.</summary>
public enum HomeSource { Days, Habit, Trip, Friend }

/// <param name="Counts">What is counted for a habit, or the id of the friend.</param>
/// <param name="Need">So many days or times; 1 for something found on a trip.</param>
public sealed record HomePiece(string Key, HomeSource From, int Need = 1, string Counts = "");

/// <summary>What a pet has collected for its home. Days are kept as dates, so that two computers can put theirs together
/// without counting one twice.</summary>
public sealed class PetHomeState
{
    /// <summary>The first days it was on the desktop, as many as the last decoration needs.</summary>
    public HashSet<DateOnly> Days { get; set; } = new();
    public Dictionary<string, int> Counts { get; set; } = new();
    /// <summary>For habits that count once a day.</summary>
    public Dictionary<string, HashSet<DateOnly>> HabitDays { get; set; } = new();
    /// <summary>The days on which it met another pet of the house, by its id.</summary>
    public Dictionary<string, HashSet<DateOnly>> Friends { get; set; } = new();
    /// <summary>What it found on trips.</summary>
    public HashSet<string> Found { get; set; } = new();
    /// <summary>Trips since the last find on which something happened.</summary>
    public int EmptyTrips { get; set; }
    /// <summary>What stands in the home, and since when.</summary>
    public Dictionary<string, DateOnly> Had { get; set; } = new();
    /// <inheritdoc cref="PetRecord.More" />
    [JsonExtensionData] public Dictionary<string, JsonElement>? More { get; set; }
}

/// <summary>The homes of the pets and how their decorations are earned. How they look is in <c>Homes/*.home.json</c>.</summary>
public static class PetHomes
{
    /// <summary>The home of every pet that has none of its own.</summary>
    public const string Cabin = "cabin";
    public const int FriendDays = 3, LuckyTrip = 8, FindShare = 15;
    /// <summary>The same thing counts again only after this, so that nobody can hurry it.</summary>
    public static readonly TimeSpan HabitPause = TimeSpan.FromMinutes(30);
    internal const string Stock = "stock", Bedtime = "bedtime", Daylight = "daylight", Loved = "loved", Greet = "greet", Annoyed = "annoyed";
    private static readonly HashSet<string> Daily = new() { "dance", "sad", Annoyed, Bedtime, Daylight };

    // Before the table that uses it.
    private static readonly int[] DaySteps = { 1, 7, 30, 60 };

    private static readonly Dictionary<string, HomePiece[]> Own = new()
    {
        ["budgie"] = Pieces(["swing", "vine", "flags", "crown"], [new("bell", HomeSource.Habit, 5, "dance"), new("millet", HomeSource.Habit, 8, Loved), new("mirror", HomeSource.Habit, 20, Greet)], ["sunflower", "pinwheel", "pebbles"]),
        ["budgie-blue"] = Pieces(["moon", "chime", "cloud", "stars"], [new("poems", HomeSource.Habit, 10, "hum"), new("apple", HomeSource.Habit, 8, Loved), new("gramophone", HomeSource.Habit, 3, "sad")], ["dandelion", "rain", "postcard"]),
        ["cat"] = Pieces(["blanket", "teaser", "cushion", "lights"], [new("box", HomeSource.Habit, 10, "nap"), new("fish", HomeSource.Habit, 8, Loved), new("sign", HomeSource.Habit, 5, Annoyed)], ["wreath", "chime", "bottle"]),
        ["hamster"] = Pieces(["bed", "mushroom", "wheel", "acorns"], [new("seeds", HomeSource.Habit, 8, Loved), new("corn", HomeSource.Habit, 30, Stock), new("ladder", HomeSource.Habit, 20, "stretch")], ["button", "clover", "mailbox"]),
        ["owl"] = Pieces(["lamp", "books", "telescope", "stars"], [new("nightcap", HomeSource.Habit, 5, Bedtime), new("moth", HomeSource.Habit, 8, Loved), new("clock", HomeSource.Habit, 5, Daylight)], ["maps", "pinecone", "fireflies"]),
        [Cabin] = Pieces(["lantern", "flowers", "rug", "lights"], [], []),
    };
    public static int MostDays => DaySteps[^1];

    private static HomePiece[] Pieces(string[] days, HomePiece[] habits, string[] trips)
        => days.Select((key, i) => new HomePiece(key, HomeSource.Days, DaySteps[i])).Concat(habits).Concat(trips.Select(key => new HomePiece(key, HomeSource.Trip))).ToArray();

    public static string HomeOf(string pet) => pet != Cabin && Own.ContainsKey(pet) ? pet : Cabin;

    /// <summary>Everything that can stand in the home of this pet, in the order in which it moves in when several wait.
    /// Each built-in pet has a present for the others.</summary>
    public static IReadOnlyList<HomePiece> Of(string pet)
        => [.. Own[HomeOf(pet)], .. PetLibrary.BuiltInIds.Where(id => id != pet).Select(id => new HomePiece(GiftKey(id), HomeSource.Friend, FriendDays, id))];

    public static string GiftKey(string from) => "gift-" + from;
    public static bool IsDaily(string habit) => Daily.Contains(habit);

    /// <summary>What is counted, up to what is needed.</summary>
    public static int Progress(PetHomeState? home, HomePiece piece) => home == null ? 0 : Math.Min(piece.Need, piece.From switch
    {
        HomeSource.Days => home.Days.Count,
        HomeSource.Trip => home.Found.Contains(piece.Key) ? 1 : 0,
        HomeSource.Friend => home.Friends.GetValueOrDefault(piece.Counts)?.Count ?? 0,
        _ => IsDaily(piece.Counts) ? home.HabitDays.GetValueOrDefault(piece.Counts)?.Count ?? 0 : home.Counts.GetValueOrDefault(piece.Counts),
    });

    public static string TitleOf(string pet) => Localizer.T($"pets.home.{HomeOf(pet)}");
    /// <summary>A decoration that only a newer version knows is simply something for the home.</summary>
    public static string NameOf(string pet, string key)
    {
        var name = "pets.home." + (key.StartsWith("gift-", StringComparison.Ordinal) ? "gift." + key["gift-".Length..] : $"{HomeOf(pet)}.{key}");
        return Localizer.Has(name) ? Localizer.T(name) : TitleOf(pet);
    }
}

public sealed partial class PetCare
{
    private readonly Dictionary<string, DateTime> _practised = new();

    /// <summary>Null for a pet that has never been on the desktop. A save from before the homes starts with the days that
    /// can still be told from it.</summary>
    private static PetHomeState? HomeOf(PetRecord pet)
    {
        if (pet.MetOn == null) return null;
        if (pet.Home is { } home) return home;
        var days = pet.Bonds.Select(b => DateOnly.FromDateTime(b.At)).Concat(pet.Diary.Select(d => d.Day));
        foreach (var key in pet.BondDaySums.Keys)
            if (DateOnly.TryParseExact(key, "yyyy-MM-dd", System.Globalization.CultureInfo.InvariantCulture, System.Globalization.DateTimeStyles.None, out var day)) days = days.Append(day);
        return pet.Home = new() { Days = days.Distinct().Order().Take(PetHomes.MostDays).ToHashSet() };
    }

    /// <summary>The presents are only shown once there is somebody to exchange them with.</summary>
    public IReadOnlyList<HomePiece> HomePieces(string id)
    {
        var alone = Household.Pets.Count(p => p.Value.MetOn != null) < 2;
        var had = Household.Pets.GetValueOrDefault(id)?.Home?.Had;
        return PetHomes.Of(id).Where(p => !alone || p.From != HomeSource.Friend || had?.ContainsKey(p.Key) == true).ToList();
    }

    /// <summary>The pet on the desktop does something it is known for.</summary>
    public void Practise(string habit, DateTime utc, DateOnly today)
    {
        if (!CanCare || _pet is not { } design || !Practised(design.Id, Of(design.Id), habit, today, utc)) return;
        Done(utc);
    }

    /// <param name="utc">When given, the habit counts again only after a pause.</param>
    private bool Practised(string id, PetRecord pet, string habit, DateOnly today, DateTime? utc = null)
    {
        if (PetHomes.Of(id).FirstOrDefault(p => p.From == HomeSource.Habit && p.Counts == habit) is not { } piece || HomeOf(pet) is not { } home) return false;
        if (PetHomes.Progress(home, piece) >= piece.Need) return false;
        if (PetHomes.IsDaily(habit)) return Dates(home.HabitDays, habit).Add(today);
        if (utc is { } now)
        {
            // A clock that was set back does not lock anything.
            if (_practised.TryGetValue(id + habit, out var last) && now >= last && now - last < PetHomes.HabitPause) return false;
            _practised[id + habit] = now;
        }
        home.Counts[habit] = home.Counts.GetValueOrDefault(habit) + 1;
        return true;
    }

    private static HashSet<DateOnly> Dates(Dictionary<string, HashSet<DateOnly>> all, string key) => all.TryGetValue(key, out var days) ? days : all[key] = new();

    /// <summary>Two pets of the house saw each other: one took the place of the other, or they met on a trip.</summary>
    private bool Meet(string one, string other, DateOnly today)
    {
        if (one == other || HomeOf(Of(one)) is not { } a || HomeOf(Of(other)) is not { } b) return false;
        return Visit(a, other) | Visit(b, one);
        bool Visit(PetHomeState home, string friend) => Dates(home.Friends, friend) is { Count: < PetHomes.FriendDays } days && days.Add(today);
    }

    /// <summary>Something happened on the trip: now and then there is something to bring home.</summary>
    private void SearchTrip(PetDesign design, PetRecord pet)
    {
        if (HomeOf(pet) is not { } home) return;
        var left = PetHomes.Of(design.Id).Where(p => p.From == HomeSource.Trip && !home.Found.Contains(p.Key)).ToList();
        if (left.Count == 0) return;
        if (++home.EmptyTrips < PetHomes.LuckyTrip && _random.Next(100) >= PetHomes.FindShare) return;
        home.EmptyTrips = 0;
        home.Found.Add(left[_random.Next(left.Count)].Key);
    }

    private bool SpendAtHome(PetDesign design, PetRecord pet, DateTime utc, DateOnly today)
    {
        if (HomeOf(pet) is not { } home) return false;
        var changed = home.Days.Count < PetHomes.MostDays && home.Days.Add(today);
        if (utc.ToLocalTime().Hour is >= 9 and < 17) changed |= Practised(design.Id, pet, PetHomes.Daylight, today);
        if (PetHomes.Of(design.Id).Any(p => p.Counts == PetHomes.Stock) && design.Menu.Sum(s => Left(design.Id, s)) is var stock && stock > home.Counts.GetValueOrDefault(PetHomes.Stock))
            (home.Counts[PetHomes.Stock], changed) = (stock, true);
        return changed | MoveIn(utc, today);
    }

    /// <summary>What has been earned is put up, one thing a day for each pet and never on its first day.</summary>
    private bool MoveIn(DateTime utc, DateOnly today)
    {
        var changed = false;
        foreach (var (id, pet) in Household.Pets)
        {
            // Days after today count too, so that setting the clock back brings nothing.
            if (HomeOf(pet) is not { } home || home.Had.Values.Any(d => d >= today) || !home.Days.Any(d => d < today)) continue;
            var lived = home.Days.Count(d => d < today);
            if (PetHomes.Of(id).FirstOrDefault(p => !home.Had.ContainsKey(p.Key) && (p.From == HomeSource.Days ? lived : PetHomes.Progress(home, p)) >= p.Need) is not { } piece) continue;
            home.Had[piece.Key] = today;
            Write(pet, utc, today, DiaryKind.HomePiece, piece.Key);
            changed = true;
        }
        return changed;
    }

    /// <summary>The user went to bed in time yesterday, and the pet was there to see it.</summary>
    private bool SleptInTime(DateTimeOffset now, int from, int to)
    {
        if (Household.Current is not { } id || Household.Pets.GetValueOrDefault(id) is not { } pet || HomeOf(pet) is not { } home) return false;
        var minute = now.Hour * 60 + now.Minute;
        if (Household.Nights.Open != null || Views.Pet.Bedtime.IsIt(now.DateTime, from, to)) return false;
        var today = DateOnly.FromDateTime(now.DateTime);
        // The night belongs to the day on which it began.
        var night = minute < from ? today.AddDays(-1) : today;
        if (minute >= from && from > to) return false;
        if (!home.Days.Contains(today.AddDays(-1)) && home.Days.Count < PetHomes.MostDays) return false;
        if (Household.Nights.LastOn == night || Household.Nights.Counted?.ContainsKey(night) == true) return false;
        return Practised(id, pet, PetHomes.Bedtime, night);
    }
}
