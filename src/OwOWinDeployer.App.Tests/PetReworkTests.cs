using System.IO;
using System.Text.Json;
using System.Text.Json.Serialization;
using OwOWinDeployer.App.Services.Pets;
using OwOWinDeployer.App.ViewModels.Tools;
using OwOWinDeployer.App.Views.Pet;
using OwOWinDeployer.Core.I18n;
using Xunit;

namespace OwOWinDeployer.App.Tests;

[Collection("Language")]
public sealed class PetReworkTests : IDisposable
{
    private static readonly DateTime Noon = new(2026, 1, 1, 12, 0, 0, DateTimeKind.Utc);
    private static readonly DateOnly Day = new(2026, 1, 1);
    private static readonly JsonSerializerOptions Json = new() { Converters = { new JsonStringEnumConverter() } };
    private readonly string _folder = Path.Combine(Path.GetTempPath(), "owo-rework-" + Guid.NewGuid().ToString("N"));
    private string Save => Path.Combine(_folder, "pet-care.json");
    private string Month(string month) => Path.Combine(_folder, "pet-diary", "cat", month + ".json");

    public void Dispose() { if (Directory.Exists(_folder)) Directory.Delete(_folder, true); }

    private static PetCare With(string id, string? file = null)
    {
        var care = new PetCare(file, new Random(1));
        care.Welcome(PetLibrary.Get(id), Noon, Day);
        return care;
    }

    /// <summary>400 entries of two months, so that the next one moves the older month out.</summary>
    private static void Fill(PetRecord pet)
    {
        pet.Diary.Clear();
        for (var i = 0; i < 400; i++)
            pet.Diary.Add(new DiaryEntry(new DateOnly(2025, i < 200 ? 11 : 12, 1 + i % 28), DiaryKind.Hungry, "", new TimeOnly(i / 60 % 24, i % 60)));
    }

    private static void WriteOne(PetCare care) => care.Annoy(BondCause.Grabbed, Noon, Day);

    [Fact]
    public void FirstTimes_AreRemembered_AfterTheirMonthWasArchived()
    {
        var care = With("cat", Save);
        care.Lift(Noon, Day);
        care.Stroke(Noon, Day);
        var firsts = care.Of("cat").Diary.Where(d => d.Kind is DiaryKind.FirstLift or DiaryKind.FirstStroke).ToList();
        Fill(care.Of("cat"));
        care.Of("cat").Diary.AddRange(firsts.Select(d => d with { Day = new DateOnly(2025, 11, 1) }));
        // As an older version saved it: no list of first times.
        care.Of("cat").Firsts.Clear();
        WriteOne(care);
        Assert.DoesNotContain(care.Of("cat").Diary, d => d.Kind == DiaryKind.FirstLift);

        var again = With("cat", Save);
        again.Lift(Noon.AddDays(1), Day.AddDays(1));
        again.Stroke(Noon.AddDays(1), Day.AddDays(1));
        Assert.Single(again.AllDiary("cat"), d => d.Kind == DiaryKind.FirstLift);
        Assert.Single(again.AllDiary("cat"), d => d.Kind == DiaryKind.FirstStroke);
        Assert.Contains(DiaryKind.FirstLift, again.Of("cat").Firsts);
    }

    [Fact]
    public void Archiving_Twice_AfterACrash_KeepsEverythingOnce()
    {
        var care = With("cat", Save);
        Fill(care.Of("cat"));
        care.Rename("cat", "x", Noon);
        var before = File.ReadAllBytes(Save);
        WriteOne(care);
        var all = care.AllDiary("cat").Count;
        // The month is written, the household is not: as after a crash in between.
        File.WriteAllBytes(Save, before);

        var again = With("cat", Save);
        Assert.Equal(400, again.AllDiary("cat").Count);
        WriteOne(again);
        Assert.Equal(all, again.AllDiary("cat").Count);
        Assert.Equal(200, JsonSerializer.Deserialize<List<DiaryEntry>>(File.ReadAllText(Month("2025-11")), Json)!.Count);
    }

    [Theory]
    [InlineData(false)]
    [InlineData(true)]
    public void AMonthThatCannotBeRead_IsNotOverwritten_AndTheDiaryStaysWhole(bool locked)
    {
        var care = With("cat", Save);
        Fill(care.Of("cat"));
        Directory.CreateDirectory(Path.GetDirectoryName(Month("2025-11"))!);
        File.WriteAllText(Month("2025-11"), "[ broken");
        var held = locked ? new FileStream(Month("2025-11"), FileMode.Open, FileAccess.Read, FileShare.None) : null;
        try { WriteOne(care); }
        finally { held?.Dispose(); }

        Assert.Equal("[ broken", File.ReadAllText(Month("2025-11")));
        Assert.Equal(401, care.Of("cat").Diary.Count);
        if (!locked) Assert.Equal("[ broken", File.ReadAllText(Assert.Single(Directory.GetFiles(Path.GetDirectoryName(Month("2025-11"))!, "*.broken-*"))));
    }

    [Fact]
    public void AClockThatWasFarAhead_StartsTheWaitAgain_AndPaysNothingTwice()
    {
        var care = With("cat");
        var cat = PetLibrary.Get("cat");
        void Empty() { foreach (var s in cat.Menu) care.Of("cat").Pantry[s] = 0; }

        Empty();
        Assert.True(care.CheckSupply(Noon.AddDays(30)) > 0);
        Empty();
        Assert.Equal(0, care.CheckSupply(Noon.AddHours(1)));                 // corrected
        Assert.Equal(PetCare.SupplyInterval, care.NextSupplyIn(Noon.AddHours(1)));
        Assert.True(care.CheckSupply(Noon.AddHours(4)) > 0);

        // Back by hand and forward again: the hours that had food are not paid for again.
        var paid = Noon.AddHours(4);
        Assert.Equal(0, care.CheckSupply(paid.AddHours(-10)));
        Assert.Equal(0, care.CheckSupply(paid.AddHours(1)));
        Assert.Equal(TimeSpan.FromHours(2), care.NextSupplyIn(paid.AddHours(1)));
        Assert.True(care.CheckSupply(paid.AddHours(3)) > 0);
        // A small adjustment changes nothing.
        var last = care.Household.LastSupplyUtc;
        care.CheckSupply(paid.AddHours(3).AddMinutes(-1));
        Assert.Equal(last, care.Household.LastSupplyUtc);
    }

    [Fact]
    public void EachLevel_GetsADiaryEntry_AStageOnlyItsOwn_AndAJumpOnlyTheLast()
    {
        var care = With("owl");
        var told = new List<int>();
        care.LeveledUp += told.Add;
        for (var i = 0; i < 30; i++) { care.Of("owl").Watered = 20; care.Feed(Snack.Water, Noon, Day); }   // 1 + 30
        var levels = care.Of("owl").Diary.Where(d => d.Kind == DiaryKind.LevelUp).Select(d => d.Detail);
        Assert.Equal(new[] { "2", "3", "4" }, levels);
        Assert.Single(care.Of("owl").Diary, d => d.Kind == DiaryKind.Bond);
        Assert.Equal(new[] { 2, 3, 4, 5 }, told);

        // What another pet told is a jump of up to 20.
        care.Of("owl").Bond = 900;
        told.Clear();
        care.Welcome(PetLibrary.Get("cat"), Noon, Day);
        Assert.Equal(care.Level("cat"), Assert.Single(told));
        Assert.Equal(care.Level("cat").ToString(), Assert.Single(care.Of("cat").Diary, d => d.Kind == DiaryKind.LevelUp).Detail);
        Assert.True(PetActs.Proud.Seconds < 2);
    }

    [Theory]
    [InlineData("zh")]
    [InlineData("en")]
    [InlineData("de")]
    public void TheLevelEntry_HasVariants_AndEveryBuiltInPetItsOwnLine(string language)
    {
        var before = Localizer.Current;
        try
        {
            Localizer.SetLanguage(language);
            foreach (var id in PetLibrary.BuiltInIds)
            {
                var pet = PetLibrary.Get(id);
                Assert.InRange(pet.DiaryVariantCount("levelUp"), 5, 8);
                Assert.Contains("7", pet.Diary("levelUp", "7"));
                Assert.NotEqual(Localizer.T("pets.diary.levelUp"), pet.Diary("levelUp"));
            }
        }
        finally { Localizer.SetLanguage(before); }
    }

    [Fact]
    public void Exchange_GainsNothing_AndNeverCutsAnOldSurplus()
    {
        var care = With("cat");
        var cat = PetLibrary.Get("cat");
        int Value(string id) => PetLibrary.Get(id).Menu.Sum(s => care.Left(id, s) * Snacks.Nutrition(s).Fullness);
        Assert.Equal("unmet", care.PreviewExchange("owl", PetLibrary.Get("owl").Menu[0], 1, "cat", cat.Menu[0]).Reason);

        care.Of("cat").Pantry[Snack.Chicken] = 50;                          // from an older version
        care.Of("cat").Pantry[Snack.Fish] = 0;
        var before = Value("cat");
        Assert.True(care.Exchange("cat", Snack.Chicken, 3, "cat", Snack.Fish, Noon).Ok);
        Assert.True(Value("cat") <= before);
        Assert.Equal(47, care.Left("cat", Snack.Chicken));
        Assert.Equal("full", care.PreviewExchange("cat", Snack.Fish, 2, "cat", Snack.Chicken).Reason);
        care.CheckSupply(Noon.AddHours(10));
        Assert.Equal(47, care.Left("cat", Snack.Chicken));
    }

    [Fact]
    public void GainsOnly_DoesNotShowNetSumsAsGains()
    {
        var care = With("owl");
        var record = care.Of("owl");
        record.BondDaySums["2025-12-01"] = 5;
        var vm = new PetBondViewModel(new PetStatus(PetLibrary.Get("owl"), care), care, Day);
        var old = new DateOnly(2025, 12, 1);
        Assert.True(vm.CalendarMarks.ContainsKey(old));
        Assert.False(vm.HidesRolledUp);
        vm.ShowCommand.Execute("1");
        Assert.False(vm.CalendarMarks.ContainsKey(old));
        Assert.DoesNotContain(vm.ActiveDays, d => d == old);
        Assert.True(vm.HidesRolledUp);
    }

    [Fact]
    public void EightHoursOfAttention_AddOnlyWhatThePausesAllow()
    {
        var care = With("owl");
        var start = care.Of("owl").Bond;
        for (var s = 0; s < 8 * 3600; s += 5)
        {
            var at = Noon.AddSeconds(s);
            care.Stroke(at, Day);
            care.Greet(at, Day);
            care.Carry(at, Day);
        }
        // Sixteen half hours of 1.5 + 0.5 + 0.5.
        Assert.Equal(start + 40, care.Of("owl").Bond, 2);
    }
}
