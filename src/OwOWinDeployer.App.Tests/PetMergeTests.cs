using System.Buffers.Binary;
using System.Text;
using System.Text.Json;
using System.Text.RegularExpressions;
using OwOWinDeployer.App.Services.Pets;
using Xunit;

namespace OwOWinDeployer.App.Tests;

public sealed class PetMergeTests
{
    private static readonly DateOnly Day = new(2026, 12, 27);
    private static readonly DateTime Noon = Day.ToDateTime(new(12, 0), DateTimeKind.Utc);
    private static readonly JsonSerializerOptions Json = PetCare.BundleJson;

    [Fact]
    public void DiaryKeepsEarlierOnceEverAndDailyEntriesAndUnionsTheArchives()
    {
        var (basis, left, right) = Households();
        Pet(left).Diary = [new(Day, DiaryKind.FirstDrink, At: new(12, 0)), new(Day, DiaryKind.Song, "Late", new(12, 0)),
            new(Day, DiaryKind.Musing, "Same", new(12, 0)), new(Day, DiaryKind.Musing, "Only left")];
        Pet(right).Diary = [new(Day.AddDays(-1), DiaryKind.FirstDrink, At: new(14, 0)), new(Day, DiaryKind.Song, "Early", new(8, 0)),
            new(Day, DiaryKind.Musing, "Same", new(10, 0)), new(Day, DiaryKind.Musing, "Only right")];
        const string archive = @"pet-diary\owl\2025-01.json";
        var old = new DateOnly(2025, 1, 15);
        var a = new Dictionary<string, byte[]?> { [archive] = Bytes(new[] { new DiaryEntry(old, DiaryKind.Musing, "Left archive") }) };
        var b = new Dictionary<string, byte[]?> { [archive] = Bytes(new[] { new DiaryEntry(old, DiaryKind.Musing, "Right archive") }) };
        var merged = Read(Pack(basis), Pack(left, a), Pack(right, b));
        var diary = Pet(merged.Household).Diary;
        Assert.Equal(Day.AddDays(-1), Assert.Single(diary, d => d.Kind == DiaryKind.FirstDrink).Day);
        Assert.Equal("Early", Assert.Single(diary, d => d.Kind == DiaryKind.Song).Detail);
        Assert.Equal(new TimeOnly(10, 0), Assert.Single(diary, d => d.Detail == "Same").At);
        Assert.Equal(5, diary.Count);
        Assert.Equal(2, JsonSerializer.Deserialize<List<DiaryEntry>>(merged.Files[archive]!, Json)!.Count);
    }

    [Fact]
    public void CrossingsAddUpForTheLaterDayAndTheFirstOneIsToldOnce()
    {
        var (basis, left, right) = Households();
        (Pet(basis).CrossingDay, Pet(basis).CrossingsToday) = (Day, 1);
        (Pet(left).CrossingDay, Pet(left).CrossingsToday, Pet(left).LastCrossingUtc, Pet(left).RecentCarries) = (Day, 3, 300, [100, 200, 300]);
        (Pet(right).CrossingDay, Pet(right).CrossingsToday, Pet(right).LastCrossingUtc, Pet(right).RecentCarries) = (Day, 2, 400, [100, 250, 400]);
        Pet(left).Diary = [new(Day, DiaryKind.CrossFirst, "One", new(9, 0)), new(Day, DiaryKind.CrossSent, "One", new(10, 0))];
        Pet(right).Diary = [new(Day.AddDays(1), DiaryKind.CrossFirst, "Two", new(9, 0)), new(Day, DiaryKind.CrossSent, "Two", new(11, 0))];
        var pet = Pet(Read(basis, left, right).Household);
        Assert.Equal((Day, 4, 400L), (pet.CrossingDay, pet.CrossingsToday, pet.LastCrossingUtc));
        Assert.Equal(new long[] { 200, 250, 300, 400 }, pet.RecentCarries);
        Assert.Equal(new[] { "One", "One" }, pet.Diary.Select(d => d.Detail));

        Pet(left).CrossingsToday = Pet(right).CrossingsToday = 6;
        Assert.Equal(6, Pet(Read(basis, left, right).Household).CrossingsToday);
        Pet(right).CrossingDay = Day.AddDays(1);
        Pet(right).CrossingsToday = 1;
        pet = Pet(Read(basis, left, right).Household);
        Assert.Equal((Day.AddDays(1), 1), (pet.CrossingDay, pet.CrossingsToday));
    }

    [Fact]
    public void HomesKeepWhatEitherComputerHas_AndCountADayOnce()
    {
        var (basis, left, right) = Households();
        PetHomeState Home(DateOnly[] days, int naps, int stock, params (string Key, DateOnly On)[] had) => new()
        {
            Days = days.ToHashSet(), Counts = new() { ["nap"] = naps, [PetHomes.Stock] = stock }, HabitDays = new() { ["dance"] = days.ToHashSet() },
            Friends = new() { ["cat"] = days.ToHashSet() }, Had = had.ToDictionary(h => h.Key, h => h.On),
        };
        Pet(basis).Home = Home([Day.AddDays(-2)], 2, 10, ("lamp", Day.AddDays(-1)));
        Pet(left).Home = Home([Day.AddDays(-2), Day], 5, 12, ("lamp", Day.AddDays(-1)), ("maps", Day));
        Pet(right).Home = Home([Day.AddDays(-2), Day.AddDays(-1), Day], 3, 20, ("lamp", Day.AddDays(-1)), ("maps", Day.AddDays(-1)), ("books", Day));
        Pet(left).Home!.Found = ["maps"];
        Pet(right).Home!.Found = ["pinecone"];
        var home = Pet(Read(basis, left, right).Household).Home!;
        Assert.Equal(3, home.Days.Count);
        Assert.Equal(3, home.HabitDays["dance"].Count);
        Assert.Equal(3, home.Friends["cat"].Count);
        Assert.Equal((6, 20), (home.Counts["nap"], home.Counts[PetHomes.Stock]));
        Assert.Equal(["maps", "pinecone"], home.Found.Order());
        Assert.Equal(["books", "lamp", "maps"], home.Had.Keys.Order());
        Assert.Equal(Day.AddDays(-1), home.Had["maps"]);

        Pet(right).Home = null;
        Assert.Equal(2, Pet(Read(basis, left, right).Household).Home!.Had.Count);
    }

    [Fact]
    public void BondCombinesBothDeltasWithoutUndoingAReachedStage()
    {
        var (basis, left, right) = Households();
        (Pet(basis).Bond, Pet(left).Bond, Pet(right).Bond) = (100, 92, 102);
        Assert.Equal(100, Pet(Read(basis, left, right).Household).Bond);
        Pet(left).Bond = 115;
        Assert.Equal(117, Pet(Read(basis, left, right).Household).Bond);
    }

    [Fact]
    public void BondHistoryUnionsAndDailyLossStaysWithinTheLimit()
    {
        var (basis, left, right) = Households();
        foreach (var save in new[] { basis, left, right })
        {
            Pet(save).BondDay = Day;
            Pet(save).Bond = 145;
            Pet(save).Bonds.Add(new(Noon.AddDays(-1), BondCause.Meal, 2));
            Pet(save).BondDaySums["2026-01-01"] = 20;
        }
        Pet(left).BondDaySums["2026-01-01"] = 22;
        Pet(right).BondDaySums["2026-01-01"] = 23;
        var l = Pet(left);
        var r = Pet(right);
        l.Bond = r.Bond = 137;
        l.LostToday = r.LostToday = 8;
        l.Bonds.Add(new(Noon, BondCause.Overpoked, -8));
        r.Bonds.Add(new(Noon.AddMinutes(2), BondCause.Overpoked, -8));
        var merged = Pet(Read(basis, left, right).Household);
        Assert.Equal(135, merged.Bond);
        Assert.Equal(PetCare.MostLossADay, merged.LostToday);
        Assert.Equal(25, merged.BondDaySums["2026-01-01"]);
        Assert.Equal(new double[] { 2, -8, -2 }, merged.Bonds.Select(p => p.By));
    }

    [Fact]
    public void PantryAddsDeltasAndPaysTheSameDeliveryAndTaskOnlyOnce()
    {
        var (basis, left, right) = Households();
        Pet(basis).Pantry = new() { [Snack.Berry] = 4, [Snack.Fish] = 4, [Snack.Seeds] = 4, [Snack.Cookie] = 4 };
        Pet(left).Pantry = new() { [Snack.Berry] = 7, [Snack.Fish] = 1, [Snack.Seeds] = 10, [Snack.Cookie] = 20 };
        Pet(right).Pantry = new() { [Snack.Berry] = 6, [Snack.Fish] = 1, [Snack.Seeds] = 9, [Snack.Cookie] = 20 };
        left.MergeFacts = new() { Rewards = new() { ["supply:1"] = [new("owl", Snack.Berry)],
            ["task:1:AboutOpened"] = [new("owl", Snack.Seeds)] } };
        right.MergeFacts = new() { Rewards = new() { ["supply:1"] = [new("owl", Snack.Berry)],
            ["task:1:AboutOpened"] = [new("owl", Snack.Seeds)] } };
        var merged = Pet(Read(basis, left, right).Household);
        Assert.Equal(8, merged.Pantry[Snack.Berry]);
        Assert.Equal(0, merged.Pantry[Snack.Fish]);
        Assert.Equal(14, merged.Pantry[Snack.Seeds]);
        Assert.Equal(PetCare.MostSnacks, merged.Pantry[Snack.Cookie]);
    }

    [Fact]
    public void LatestUseSuppliesFeelingsNeedsDreamsAndUnknownFieldsWithoutWallClockOrdering()
    {
        var (basis, left, right) = Households();
        left.MergeFacts = new() { Use = 12 };
        right.MergeFacts = new() { Use = 10 };
        Pet(left).Fed = 54;
        Pet(left).Watered = 32;
        Pet(left).Mood = 26;
        Pet(left).Needs = [PetNeed.Thirsty];
        Pet(left).Dreams = new() { Morning = Day, Had = ["bedtime.1"] };
        Pet(right).Dreams = new() { Morning = Day.AddDays(10), Had = ["computer.2"] };
        Pet(left).RestingSince = Noon.AddDays(-90);
        Pet(right).RestingSince = Noon.AddYears(10);
        left.More = new() { ["LaterField"] = JsonSerializer.SerializeToElement("winner") };
        right.More = new() { ["LaterField"] = JsonSerializer.SerializeToElement("other") };
        left.Kept = [new("$.Pets['owl'].Pantry['FutureStarter']", JsonSerializer.SerializeToElement(4))];
        right.Kept = [new("$.Pets['owl'].Pantry['FutureOther']", JsonSerializer.SerializeToElement(7))];
        var merged = Read(basis, left, right).Household;
        Assert.Equal("winner", merged.More!["LaterField"].GetString());
        Assert.Contains("FutureStarter", Assert.Single(merged.Kept!).Path);
        var pet = Pet(merged);
        Assert.Equal((54d, 32d, 26d), (pet.Fed, pet.Watered, pet.Mood));
        Assert.Equal(PetNeed.Thirsty, Assert.Single(pet.Needs));
        Assert.Equal("bedtime.1", Assert.Single(pet.Dreams!.Had));
        Assert.Equal(Pet(left).RestingSince, pet.RestingSince);
    }

    [Fact]
    public void TastesFirstsSongsAndMoodsUseTheCommonSaveForRemovals()
    {
        var (basis, left, right) = Households();
        Pet(basis).Tasted = [Snack.Berry];
        Pet(basis).Firsts = [DiaryKind.FirstStroke];
        Pet(basis).Songs = ["Old"];
        Pet(left).Tasted = [Snack.Seeds];
        Pet(left).Songs = ["New"];
        Pet(right).Tasted = [Snack.Berry, Snack.Fish];
        Pet(right).Firsts = [DiaryKind.FirstStroke, DiaryKind.FirstDrink];
        Pet(right).Songs = ["Old", "Other"];
        var old = new string('A', 24);
        var added = new string('B', 24);
        var before = new Dictionary<string, byte[]?> { [PetBundle.Moods] = Bytes(new Dictionary<string, string> { [old] = "Calm" }) };
        var after = new Dictionary<string, byte[]?> { [PetBundle.Moods] = Bytes(new Dictionary<string, string> { [old] = "Calm", [added] = "Sad" }) };
        var merged = Read(Pack(basis, before), Pack(left), Pack(right, after));
        var pet = Pet(merged.Household);
        Assert.Equal(new[] { Snack.Seeds, Snack.Fish }, pet.Tasted);
        Assert.Equal(DiaryKind.FirstDrink, Assert.Single(pet.Firsts));
        Assert.Equal(new[] { "New", "Other" }, pet.Songs.Order());
        Assert.Equal(added, Assert.Single(JsonSerializer.Deserialize<Dictionary<string, string>>(merged.Files[PetBundle.Moods]!, Json)!).Key);
    }

    [Fact]
    public void SharedDatesAndTasksCountOnceAndTypingCombines()
    {
        var (basis, left, right) = Households();
        basis.DaysTogether = 2;
        left.DaysTogether = right.DaysTogether = 4;
        left.MergeFacts = new() { Days = [Day, Day.AddDays(1)] };
        right.MergeFacts = new() { Days = [Day, Day.AddDays(2)] };
        left.Nights = new() { Late = 2, Counted = new() { [Day] = false, [Day.AddDays(1)] = false } };
        right.Nights = new() { Late = 1, AllNighters = 1, Counted = new() { [Day] = true, [Day.AddDays(2)] = false } };
        (basis.KeysTowardsSnack, left.KeysTowardsSnack, right.KeysTowardsSnack) = (10, 14, 16);
        (left.FastestTyping, right.FastestTyping) = (315, 390);
        left.Tasks = new() { Day = Day, Offered = ["AboutOpened", "DiskCleaned"], Done = ["AboutOpened"] };
        right.Tasks = new() { Day = Day, Offered = ["DiskCleaned", "AboutOpened"], Done = ["DiskCleaned"] };
        var merged = Read(basis, left, right).Household;
        Assert.Equal(5, merged.DaysTogether);
        Assert.Equal((2, 1), (merged.Nights.Late, merged.Nights.AllNighters));
        Assert.Equal(20, merged.KeysTowardsSnack);
        Assert.Equal(390, merged.FastestTyping);
        Assert.Equal(new[] { "AboutOpened", "DiskCleaned" }, merged.Tasks!.Done);
    }

    [Fact]
    public void OneSidedEditsWinAndConcurrentEditsUseStoredOrderAndKeepTheOtherDesign()
    {
        var (basis, left, right) = Households();
        basis.UserName = left.UserName = "Old";
        right.UserName = "New";
        basis.Names["owl"] = "Owl";
        left.Names["owl"] = "Early";
        right.Names["owl"] = "Late";
        left.MergeFacts = new() { Use = 90, Edits = new() { ["name:owl"] = Noon.Ticks, ["design:my-owl"] = 5 } };
        right.MergeFacts = new() { Use = 50, Edits = new() { ["name:owl"] = Noon.AddMinutes(1).Ticks, ["design:my-owl"] = 6 } };
        var a = Design("1.0.0");
        var b = Design("2.0.0");
        const string path = @"pets\my-owl.pet.json";
        var merged = Read(Pack(basis), Pack(left, new() { [path] = a }, "cat"), Pack(right, new() { [path] = b }));
        Assert.Equal("New", merged.Household.UserName);
        Assert.Equal("Late", merged.Household.Names["owl"]);
        Assert.Equal("cat", merged.Selected);
        Assert.Equal(b, merged.Files[path]);
        Assert.Equal(a, Assert.Single(merged.Files.Where(f => f.Key.StartsWith(@"pets\replaced\"))).Value);
    }

    [Fact]
    public void MissingOrDamagedBaseUsesHigherCountersAndUnion()
    {
        var (_, left, right) = Households();
        (left.DaysTogether, right.DaysTogether) = (6, 9);
        (left.KeysTowardsSnack, right.KeysTowardsSnack) = (100, 200);
        (Pet(left).Bond, Pet(right).Bond) = (30, 45);
        Pet(left).Tasted = [Snack.Seeds];
        Pet(right).Tasted = [Snack.Berry];
        var a = Pack(left);
        var b = Pack(right);
        var merged = Read(null, a, b).Household;
        Assert.Equal((9, 200, 45d), (merged.DaysTogether, merged.KeysTowardsSnack, Pet(merged).Bond));
        Assert.Equal(new[] { Snack.Seeds, Snack.Berry }, Pet(merged).Tasted);
        Assert.Equal(PetMerge.Combine(null, a, b), PetMerge.Combine([1, 2, 3], a, b));
        Assert.Equal(PetMerge.Combine(null, a, b), PetMerge.Combine(Pack(new() { KeysTowardsSnack = -1 }), a, b));
    }

    [Fact]
    public void ThreeHundredRandomHistoriesMergeSymmetricallyAndRepeatExactly()
    {
        var random = new Random(93254);
        for (var i = 0; i < 300; i++)
        {
            var (basis, left, right) = Households();
            foreach (var house in new[] { basis, left, right })
            {
                var pet = Pet(house);
                pet.Bond = random.Next(500);
                pet.Pantry[Snack.Seeds] = random.Next(21);
                house.KeysTowardsSnack = random.Next(1_500);
                house.MergeFacts = new() { Use = random.Next(20) };
                for (var j = 0; j < 10; j++)
                    pet.Diary.Add(new(Day.AddDays(random.Next(5)), DiaryKind.Musing, random.Next(10).ToString()));
            }
            var before = i % 2 == 0 ? Pack(basis) : null;
            var a = Pack(left);
            var b = Pack(right);
            var merged = PetMerge.Combine(before, a, b);
            Assert.Equal(merged, PetMerge.Combine(before, b, a));
            Assert.Equal(merged, PetMerge.Combine(before, a, b));
            Assert.Equal(merged, PetMerge.Combine(before, merged, merged));
        }
    }

    [Theory]
    [InlineData(@"..\pet-care.json", 10)]
    [InlineData(@"pets\CON.pet.json", 10)]
    [InlineData(@"pet-diary\owl\2026-13.json", 10)]
    [InlineData("PET-CARE.JSON", 2)]
    [InlineData("song-moods.json", 4194305)]
    [InlineData("song-moods.json", -1)]
    public void HostileManifestPathsAndSizesAreRejected(string path, int size)
    {
        var files = new[] { new PetSync.Part(PetBundle.Care, 2, new byte[32]), new PetSync.Part(PetBundle.Selection, 3, new byte[32]),
            new PetSync.Part(path, size, new byte[32]) };
        Assert.Throws<PetBundleException>(() => PetSync.ReadManifest(PetSync.Manifest(1, files)));
    }

    [Fact]
    public void HostileManifestCountsRevisionsHashesAndRequestIndicesAreRejected()
    {
        var files = PetSync.Divide(Pack(new()));
        var parts = PetSync.Describe(files);
        var manifest = PetSync.Manifest(0, parts);
        Assert.Throws<PetBundleException>(() => PetSync.ReadManifest(manifest));
        BinaryPrimitives.WriteInt64LittleEndian(manifest, 1);
        BinaryPrimitives.WriteInt32LittleEndian(manifest.AsSpan(8), int.MaxValue);
        Assert.Throws<PetBundleException>(() => PetSync.ReadManifest(manifest));
        Assert.Throws<PetBundleException>(() => PetSync.Supply(PetSync.Request(1, [0, 0]), parts, files));
        Assert.Throws<PetBundleException>(() => PetSync.Supply(PetSync.Request(1, [int.MaxValue]), parts, files));
        var supply = PetSync.Supply(PetSync.Request(1, [0]), parts, files);
        supply[^1] ^= 0xff;
        Assert.Throws<PetBundleException>(() => PetSync.Accept(supply, parts, new(), [0]));
    }

    [Fact]
    public void BondHistoryKeepsItsCalendarTimeAcrossTimeZones()
    {
        var entry = JsonSerializer.Deserialize<BondChange>("""{"At":"2026-12-27T23:15:00-11:00","Cause":"Meal","By":2}""", Json)!;
        Assert.Equal(new DateTime(2026, 12, 27, 23, 15, 0), entry.At);
        Assert.Contains("2026-12-27T23:15:00", JsonSerializer.Serialize(entry, Json));
    }

    private static PetRecord Pet(PetHousehold house) => house.Pets["owl"];
    private static (PetHousehold Basis, PetHousehold Left, PetHousehold Right) Households() => (New(), New(), New());
    private static PetHousehold New() => new() { Pets = new() { ["owl"] = new() } };
    private static byte[] Bytes<T>(T value) => JsonSerializer.SerializeToUtf8Bytes(value, Json);
    private static byte[] Pack(PetHousehold house, Dictionary<string, byte[]?>? files = null, string selected = "owl")
    {
        files ??= new();
        files[PetBundle.Care] = Bytes(house);
        return PetBundle.Encode(files, selected);
    }
    private static PetChoiceSave Read(PetHousehold basis, PetHousehold left, PetHousehold right) => Read(Pack(basis), Pack(left), Pack(right));
    private static PetChoiceSave Read(byte[]? basis, byte[] left, byte[] right) => PetChoiceSave.Read(PetMerge.Combine(basis, left, right));
    private static byte[] Design(string version)
    {
        var source = PetLibrary.FindBuiltIn("owl")!.Source;
        source = Regex.Replace(source, "\"id\"\\s*:\\s*\"owl\"", "\"id\":\"my-owl\"");
        source = Regex.Replace(source, "\"version\"\\s*:\\s*\"[^\"]+\"", _ => "\"version\":" + JsonSerializer.Serialize(version));
        return Encoding.UTF8.GetBytes(source);
    }
}
