using System.Text.RegularExpressions;
using System.Runtime.CompilerServices;
using System.Windows;
using OwOWinDeployer.App.Services.Pets;
using OwOWinDeployer.App.ViewModels.Shell;
using OwOWinDeployer.App.ViewModels.Tools;
using OwOWinDeployer.App.Views.Pet;
using OwOWinDeployer.Core.I18n;
using Xunit;

namespace OwOWinDeployer.App.Tests;

[Collection("Language")]
public class PetCareTests
{
    private static readonly DateTime Noon = new(2026, 1, 1, 12, 0, 0, DateTimeKind.Utc);
    private static readonly DateOnly Day = new(2026, 1, 1);
    private static PetDesign Pet(string id) => PetLibrary.Get(id);
    private static PetCare With(string id, string? file = null)
    {
        var care = new PetCare(file, new Random(1));
        care.Welcome(Pet(id), Noon, Day);
        return care;
    }

    [Fact]
    public void HungerIsSlow_StopsInTime_AndThirstComesFirst()
    {
        var care = With("owl");
        double Hours(Func<PetRecord, bool> until) { for (var h = 0.0; ; h += 0.1) { if (until(care.Of("owl"))) return h; care.Spend(TimeSpan.FromHours(0.1), Noon, Day); } }
        care.Of("owl").Fed = care.Of("owl").Watered = 100;
        Assert.InRange(Hours(p => p.Watered < PetCare.Wants), 1.5, 2.6);
        Assert.InRange(Hours(p => p.Fed < PetCare.Wants), 1, 3);          // four hours in all
        for (var i = 0; i < 100; i++) care.Spend(TimeSpan.FromHours(1), Noon, Day);
        Assert.Equal(PetCare.Least, care.Of("owl").Fed);
        Assert.Equal(PetCare.Least, care.Of("owl").Watered);
        Assert.True(care.Of("owl").Mood >= 40);
        Assert.Equal(1, care.Of("owl").Bond);                             // for meeting that day; waiting costs nothing
    }

    [Fact]
    public void TheHamster_IsHungrySooner()
    {
        double After(string id) { var care = With(id); care.Spend(TimeSpan.FromHours(1), Noon, Day); return care.Of(id).Fed; }
        Assert.True(After("hamster") < After("owl"));
    }

    [Fact]
    public void Eating_DependsOnTaste_AndOnlyWhatIsEatenIsGone()
    {
        var care = With("cat");
        int Left(Snack s) => care.Left("cat", s);
        care.Of("cat").Fed = 30;
        var (fish, greens) = (Left(Snack.Fish), Left(Snack.CatGrass));
        Assert.Equal(Serving.Pushed, care.Feed(Snack.CatGrass, Noon, Day));
        Assert.Equal(greens, Left(Snack.CatGrass));
        Assert.Equal(30, care.Of("cat").Fed);
        Assert.Equal(Serving.Loved, care.Feed(Snack.Fish, Noon, Day));
        Assert.Equal(fish - 1, Left(Snack.Fish));
        Assert.Equal(Serving.Eaten, care.Feed(Snack.Shrimp, Noon, Day));
        care.Of("cat").Fed = 95;
        Assert.Equal(Serving.Full, care.Feed(Snack.Fish, Noon, Day));
        Assert.Equal(fish - 1, Left(Snack.Fish));
        (care.Of("cat").Fed, care.Of("cat").Pantry[Snack.Chicken]) = (30, 0);
        Assert.Equal(Serving.None, care.Feed(Snack.Chicken, Noon, Day));
        Assert.Equal(Serving.None, care.Feed(Snack.Seeds, Noon, Day));    // not what a cat eats
        Assert.Equal(new[] { DiaryKind.Met, DiaryKind.Dislikes, DiaryKind.Loves, DiaryKind.LevelUp, DiaryKind.FirstTry }, care.Of("cat").Diary.Select(d => d.Kind));
    }

    [Fact]
    public void Water_IsAlwaysThere_ButNotAlwaysWanted()
    {
        var care = With("owl");
        care.Of("owl").Watered = 20;
        Assert.Equal(new[] { Serving.Eaten, Serving.Eaten, Serving.Eaten, Serving.Full }, Enumerable.Range(0, 4).Select(_ => care.Feed(Snack.Water, Noon, Day)));
        Assert.Empty(care.Of("owl").Pantry);
    }

    [Fact]
    public void EachPet_HasItsOwnPantryAndFeelings()
    {
        var care = With("owl");
        (care.Of("owl").Fed, care.Of("owl").Bond) = (30, 120);
        care.Feed(Snack.Mealworm, Noon, Day);
        Assert.Equal("owl", care.Welcome(Pet("hamster"), Noon, Day));     // it has heard about the user
        Assert.InRange(care.Of("hamster").Bond, 10, 20);
        // Both eat mealworms, each its own.
        Assert.Equal((PetCare.FirstSnacks - 1, PetCare.FirstSnacks), (care.Left("owl", Snack.Mealworm), care.Left("hamster", Snack.Mealworm)));
        Assert.Null(care.Welcome(Pet("hamster"), Noon, Day));

        // The one that rests recovers, and does not get hungry with the other one.
        var fed = care.Of("owl").Fed;
        care.Spend(TimeSpan.FromHours(2), Noon, Day);
        Assert.Equal(fed, care.Of("owl").Fed);
        Assert.Equal(85, care.Feelings("owl", Noon.AddHours(8)).Fed);
        care.Welcome(Pet("owl"), Noon.AddHours(8), Day);
        Assert.Equal(85, care.Of("owl").Fed);
        Assert.True(care.Of("owl").Bond > 120);
    }

    [Fact]
    public void Friendship_HasNoDailyGainCap_AndRecordsStageUp()
    {
        var care = With("owl");
        for (var i = 0; i < 40; i++) { care.Of("owl").Watered = 20; care.Feed(Snack.Water, Noon, Day); }
        Assert.True(care.Of("owl").Bond > PetCare.MostFriendBonus);
        Assert.Equal(BondStage.Known, care.Stage("owl"));
        Assert.Contains(care.Of("owl").Diary, d => d is { Kind: DiaryKind.Bond, Detail: "Known" });
        Assert.Equal(BondStage.Inseparable, PetCare.StageOf(9999));
        Assert.Equal(20, PetCare.LevelOf(9999));
        Assert.Equal(1, PetCare.StageShare(9999));
        Assert.Equal(0.5, PetCare.StageShare(15));
    }

    [Fact]
    public void Stroking_CountsNowAndThen()
    {
        var care = With("owl");
        for (var i = 0; i < 20; i++) care.Stroke(Noon.AddSeconds(i), Day);
        Assert.Equal(1.5, care.Of("owl").Bond);
        care.Stroke(Noon.AddMinutes(10), Day);
        Assert.Equal(1.5, care.Of("owl").Bond);   // 30-min cooldown prevents farming
        care.Stroke(Noon.AddMinutes(31), Day);
        Assert.Equal(3, care.Of("owl").Bond);
    }

    [Fact]
    public void Levels_Calories_TimedSupply_AndExchange_WorkAsDesigned()
    {
        // #6 Level floor protection and daily loss limit (after 3-day newcomer poke grace)
        var care = With("cat");
        care.Of("cat").Bond = 35; // Lv.5 (floor 30)
        for (var i = 0; i < 10; i++) care.Annoy(BondCause.Overpoked, Noon.AddMinutes(i), Day.AddDays(3));
        Assert.Equal(30, care.Of("cat").Bond);
        Assert.Equal(5, care.Level("cat"));

        // #7 Calorie-based fullness (catgrass 6%, meat 30%, clamped at 100)
        care.Of("cat").Fed = 50;
        Assert.Equal(Serving.Loved, care.Feed(Snack.Fish, Noon, Day));
        Assert.Equal(50 + Snacks.Nutrition(Snack.Fish).Fullness, care.Of("cat").Fed);
        care.Of("cat").Fed = 90;
        care.Feed(Snack.Shrimp, Noon, Day);
        Assert.Equal(100, care.Of("cat").Fed);

        // #8 Timed 3h supply (max 2 drops) and rollback safety
        var totalBefore = Pet("cat").Menu.Sum(s => care.Left("cat", s));
        Assert.Equal(0, care.CheckSupply(Noon.AddHours(-1))); // clock rollback: 0
        var added = care.CheckSupply(Noon.AddHours(10));     // capped at 2 drops (2..6 snacks)
        Assert.InRange(added, 2, 6);
        Assert.Equal(totalBefore + added, Pet("cat").Menu.Sum(s => care.Left("cat", s)));

        // #9 Food exchange (exact value, remainder discarded, target full rejected)
        care.Of("cat").Pantry[Snack.Shrimp] = 4; // 18 each
        care.Of("cat").Pantry[Snack.Fish] = 1;   // 22 each
        // 2 Shrimp (36) -> 1 Fish (22), 14 wasted
        var ex = care.Exchange("cat", Snack.Shrimp, 2, "cat", Snack.Fish, Noon);
        Assert.True(ex.Ok);
        Assert.Equal(1, ex.Received);
        Assert.Equal(14, ex.WastedValue);
        Assert.Equal(2, care.Left("cat", Snack.Shrimp));
        Assert.Equal(2, care.Left("cat", Snack.Fish));

        care.Of("cat").Pantry[Snack.Fish] = PetCare.MostSnacks;
        var fullEx = care.PreviewExchange("cat", Snack.Shrimp, 2, "cat", Snack.Fish);
        Assert.False(fullEx.Ok);
        Assert.Equal("full", fullEx.Reason);
    }

    [Fact]
    public void Snacks_ComeWithTheDay_AndWithTyping()
    {
        var care = With("owl");
        int All() => Pet("owl").Menu.Sum(s => care.Left("owl", s));
        var before = All();
        care.Spend(TimeSpan.FromSeconds(1), Noon, Day);
        care.Spend(TimeSpan.FromSeconds(1), Noon, Day);
        care.Spend(TimeSpan.FromSeconds(1), Noon, Day.AddDays(-1));       // the clock was set back
        Assert.Equal(before + PetCare.DailySnacks, All());
        Assert.Equal(1, care.Household.DaysTogether);
        care.Spend(TimeSpan.FromSeconds(1), Noon, Day.AddDays(30));       // away for a month: nothing is lost
        Assert.Equal(2, care.Household.DaysTogether);
        before = All();
        Assert.Equal(1, Enumerable.Range(0, PetCare.KeysForSnack).Count(_ => care.Type(Noon) != null));
        Assert.Equal(before + 1, All());
        Assert.All(care.Of("owl").Pantry.Keys, s => Assert.Contains(s, Pet("owl").Menu));
        foreach (var s in Pet("owl").Menu) care.Of("owl").Pantry[s] = PetCare.MostSnacks;
        Assert.Null(care.Earn(Pet("owl"), Noon));
        Assert.Contains(care.Earn(Pet("cat"), Noon)!.Value, Pet("cat").Menu);
    }

    [Fact]
    public void Everything_SurvivesARestart_AndABrokenFileIsKept()
    {
        var folder = Path.Combine(Path.GetTempPath(), "owo-care-" + Guid.NewGuid().ToString("N"));
        var file = Path.Combine(folder, "pet-care.json");
        try
        {
            var care = With("cat", file);
            care.Of("cat").Fed = 30;
            care.Feed(Snack.Fish, Noon, Day);
            var again = new PetCare(file);
            Assert.Equal(PetCare.FirstSnacks - 1, again.Left("cat", Snack.Fish));
            Assert.Equal(care.Of("cat").Diary, again.Of("cat").Diary);
            Assert.Equal(care.Of("cat").Bond, again.Of("cat").Bond);
            Assert.Equal("cat", again.Household.Current);

            Directory.Delete(Path.Combine(folder, "pet-backups"), true);
            File.WriteAllText(file, "{ broken");
            again = new PetCare(file);
            Assert.Empty(again.Household.Pets);
            Assert.Equal(PetTroubleKind.Lost, again.Household.Trouble!.Kind);
            Assert.Equal("{ broken", File.ReadAllText(again.Household.Trouble.File!));
        }
        finally { Directory.Delete(folder, true); }
    }

    [Fact]
    public void EveryPet_HasAFavourite_AndNothingElseIsInTheFileNeeded()
    {
        foreach (var id in PetLibrary.BuiltInIds)
            foreach (var taste in new[] { Taste.Loved, Taste.Disliked }) Assert.Single(Pet(id).Menu, s => Pet(id).TasteOf(s) == taste);
        for (var i = 0; i < 40; i++)
        {
            var pet = PetDesign.Parse($$"""{ "format": 1, "id": "pet-{{i}}", "name": { "en": "X" }, "eyes": { "left": [82, 66], "size": 24, "lid": "#FFFFFF", "dark": "#000000" }, "arm": { "fill": "#112233" }, "parts": { "body": [ { "oval": [110, 90, 100, 100] } ], "pupils": [ { "oval": [82, 66, 10, 10] } ] } }""");
            Assert.Equal(1, pet.Menu.Count(s => pet.TasteOf(s) == Taste.Loved));
            Assert.Equal(1, pet.Menu.Count(s => pet.TasteOf(s) == Taste.Disliked));
            Assert.Equal(new Point(110, 90), pet.MouthAt);
        }
    }

    /// <summary>By what these animals really eat.</summary>
    [Fact]
    public void EveryKind_GetsOnlyWhatItEats()
    {
        Snack[] meat = { Snack.Meat, Snack.Cricket, Snack.Moth, Snack.Mealworm, Snack.Fish, Snack.Chicken, Snack.Shrimp, Snack.Can };
        Snack[] plants = { Snack.Seeds, Snack.Millet, Snack.Greens, Snack.Carrot, Snack.Apple, Snack.Broccoli, Snack.Corn, Snack.Nut, Snack.Berry };
        Assert.All(Pet("owl").Menu, s => Assert.Contains(s, meat));
        Assert.All(new[] { "budgie", "budgie-blue" }, id => Assert.All(Pet(id).Menu, s => Assert.Contains(s, plants)));
        Assert.All(Pet("cat").Menu, s => Assert.Contains(s, meat.Append(Snack.CatGrass)));
        Assert.All(Pet("hamster").Menu, s => Assert.Contains(s, plants.Append(Snack.Mealworm)));
        foreach (var id in PetLibrary.BuiltInIds)
        {
            Assert.InRange(Pet(id).Menu.Count, Snacks.FewestOnMenu, Snacks.MostOnMenu);
            Assert.DoesNotContain(Snack.Cookie, Pet(id).Menu);
            Assert.NotEqual("", Pet(id).Habit);
        }
    }

    // ── ups and downs ────────────────────────────────────────────────────────
    private static readonly BondCause[] Annoying = { BondCause.Poked, BondCause.Overpoked, BondCause.Grabbed, BondCause.Overstroked, BondCause.Sick, BondCause.Pestered, BondCause.Woken };

    [Fact]
    public void PlayingBringsCloser_AndAnnoyingCosts_WithACauseForEachChange()
    {
        var care = With("owl");
        var told = new List<BondChange>();
        care.Bonded += told.Add;
        care.Of("owl").Bond = 50;
        var afterGrace = Day.AddDays(3);
        for (var i = 0; i < 5; i++) care.Greet(Noon.AddSeconds(i), afterGrace);
        care.Carry(Noon, afterGrace);
        Assert.Equal(51, care.Of("owl").Bond);
        var mood = care.Of("owl").Mood;
        care.Annoy(BondCause.Poked, Noon, afterGrace);
        care.Annoy(BondCause.Poked, Noon.AddSeconds(5), afterGrace);             // one fit of anger, not two
        Assert.Equal(49.5, care.Of("owl").Bond);
        Assert.True(care.Of("owl").Mood < mood);
        Assert.Equal(new[] { BondCause.Greet, BondCause.Carry, BondCause.Poked }, told.Select(t => t.Cause));
        Assert.Equal(told, care.Of("owl").Bonds);
        Assert.Contains(care.Of("owl").Diary, d => d.Kind == DiaryKind.Annoyed);
        // Whatever annoys costs something, and nothing else does.
        Assert.All(PetCare.Rules, r => Assert.Equal(Annoying.Contains(r.Key), r.Value.By < 0));
    }

    [Fact]
    public void Losses_HaveALimit_AndNeverUndoAStage()
    {
        var care = With("owl");
        care.Of("owl").Bond = 60;
        var afterGrace = Day.AddDays(3);
        for (var i = 0; i < 50; i++) care.Annoy(BondCause.Overpoked, Noon.AddMinutes(i), afterGrace);
        Assert.Equal(60 - PetCare.MostLossADay, care.Of("owl").Bond);
        for (var day = 4; day < 25; day++) for (var i = 0; i < 20; i++) care.Annoy(BondCause.Overpoked, Noon.AddMinutes(i), Day.AddDays(day));
        Assert.Equal(45, care.Of("owl").Bond);
        Assert.Equal(BondStage.Known, care.Stage("owl"));
        var fresh = With("cat");
        fresh.Annoy(BondCause.Poked, Noon, Day.AddDays(3));
        Assert.Equal(0, fresh.Of("cat").Bond);
        Assert.Empty(fresh.Of("cat").Bonds);                              // what changed nothing is not listed
    }

    [Fact]
    public void CustomNames_AndThreeDayPokeGrace_Work()
    {
        var folder = Path.Combine(Path.GetTempPath(), "owo-name-" + Guid.NewGuid().ToString("N"));
        var file = Path.Combine(folder, "pet-care.json");
        try
        {
            var care = With("owl", file);
            Assert.Equal(Pet("owl").Name, care.DisplayName(Pet("owl")));
            care.Rename("owl", "  Mochi  ", Noon);
            Assert.Equal("Mochi", care.DisplayName(Pet("owl")));
            var reloaded = new PetCare(file);
            Assert.Equal("Mochi", reloaded.DisplayName(Pet("owl")));
            reloaded.Rename("owl", "   ", Noon);
            Assert.Equal(Pet("owl").Name, reloaded.DisplayName(Pet("owl")));

            care.Of("owl").Bond = 20;
            for (var d = 0; d < 3; d++)
                care.Annoy(BondCause.Overpoked, Noon.AddMinutes(d * 10), Day.AddDays(d));
            Assert.Equal(20, care.Of("owl").Bond);

            care.Annoy(BondCause.Poked, Noon.AddMinutes(40), Day.AddDays(3));
            Assert.Equal(18.5, care.Of("owl").Bond);
        }
        finally { if (Directory.Exists(folder)) Directory.Delete(folder, true); }
    }

    [Theory]
    [InlineData("cat", 1)]
    [InlineData("owl", 3)]
    public void OfferingMoreThanItWants_IsPolitelyRefused_ButNotForever(string id, int polite)
    {
        var care = With(id);
        care.Of(id).Bond = 50;
        var snack = Pet(id).Menu.First(s => Pet(id).TasteOf(s) == Taste.Fine);
        Serving Offer(double seconds) { care.Of(id).Fed = 98; return care.Feed(snack, Noon.AddSeconds(seconds), Day); }
        for (var i = 0; i < polite; i++) Assert.Equal(Serving.Full, Offer(i));
        Assert.Equal(Serving.Pestered, Offer(polite));
        Assert.Equal(49, care.Of(id).Bond);
        Assert.Contains(care.Of(id).Diary, d => d.Kind == DiaryKind.Stuffed);
        Assert.Equal(PetCare.FirstSnacks, care.Left(id, snack));          // nothing was eaten
        Assert.Equal(Serving.Full, Offer(600));                           // after a while it has forgotten
    }

    [Fact]
    public void Whirling_IsFunForSome_OnceInAWhile()
    {
        var bold = With("budgie");
        Assert.True(bold.Whirl(Noon, Day));
        Assert.True(bold.Of("budgie").Bond > 0);
        bold.Of("budgie").Bond = 50;
        Assert.False(bold.Whirl(Noon.AddMinutes(1), Day));                // again at once is too much for anybody
        Assert.Equal(48, bold.Of("budgie").Bond);

        var timid = With("hamster");
        timid.Of("hamster").Bond = 50;
        Assert.False(timid.Whirl(Noon, Day));
        Assert.Equal(48, timid.Of("hamster").Bond);
        timid.Of("hamster").Bond = 300;                                   // trusts the user by now
        Assert.True(timid.Whirl(Noon.AddHours(1), Day));
        Assert.Equal(new[] { DiaryKind.Dizzy, DiaryKind.Ride }, timid.Of("hamster").Diary.Select(d => d.Kind).Where(k => k is DiaryKind.Dizzy or DiaryKind.Ride));
    }

    [Fact]
    public void WhatItIsMissing_IsWrittenDownOnce_UntilThatIsBetter()
    {
        var care = With("cat");
        int Written(DiaryKind kind) => care.Of("cat").Diary.Count(d => d.Kind == kind);
        void Pass(DateOnly day) { for (var i = 0; i < 5; i++) care.Spend(TimeSpan.FromSeconds(1), Noon, day); }
        Pass(Day);
        Assert.Null(care.Need);
        care.Of("cat").Watered = 38;
        Pass(Day);
        Assert.Equal(PetNeed.Thirsty, care.Need);
        Assert.Equal(1, Written(DiaryKind.Thirsty));
        Pass(Day.AddDays(1));                                             // still the same thirst
        Assert.Equal(1, Written(DiaryKind.Thirsty));
        care.Feed(Snack.Water, Noon, Day.AddDays(1));
        Pass(Day.AddDays(1));
        care.Of("cat").Watered = 38;
        Pass(Day.AddDays(1));
        Assert.Equal(2, Written(DiaryKind.Thirsty));

        (care.Of("cat").Watered, care.Of("cat").Mood) = (80, 60);
        for (var i = 0; i < 4; i++) care.Annoy(BondCause.Overpoked, Noon.AddMinutes(i), Day.AddDays(1));
        Assert.Equal(PetNeed.Glum, care.Need);
        Assert.Equal(1, Written(DiaryKind.Glum));
        Assert.NotNull(care.Of("cat").Diary[^1].At);
    }

    [Fact]
    public void FastTyping_IsAdmired_AndARecordIsWrittenDown()
    {
        var care = With("owl");
        care.Admire(200, Noon, Day);
        Assert.Equal(0, care.Household.FastestTyping);
        care.Admire(380, Noon, Day);
        care.Admire(350, Noon, Day.AddDays(1));                           // fast, but no record
        care.Admire(450, Noon, Day.AddDays(2));
        Assert.Equal(new[] { "380", "450" }, care.Of("owl").Diary.Where(d => d.Kind == DiaryKind.Typing).Select(d => d.Detail));
    }

    [Fact]
    public void Reminders_AreOffUntilAskedFor()
    {
        var s = new OwOWinDeployer.App.Services.Infra.AppSettings();
        Assert.False(s.KeyWidgetReminders);
        Assert.Contains(s.KeyWidgetReminderMinutes, SettingsViewModel.ReminderMinutes);
    }

    [Theory]
    [InlineData("zh")]
    [InlineData("en")]
    [InlineData("de")]
    public void TheHistory_ExplainsEveryChange(string language)
    {
        var before = Localizer.Current;
        try
        {
            Localizer.SetLanguage(language);
            var care = With("cat");
            var at = Noon.ToLocalTime();
            foreach (var cause in Enum.GetValues<BondCause>())
                care.Of("cat").Bonds.Add(new BondChange(at.AddDays((int)cause % 3), cause, Annoying.Contains(cause) ? -1.5 : 2, cause switch { BondCause.Friend => "owl", BondCause.Meal or BondCause.Treat or BondCause.Pestered => "Fish", _ => "" }));
            var history = new PetBondViewModel(new PetStatus(Pet("cat"), care), care, Day.AddDays(2));
            Assert.Equal(3, history.Days.Count);
            var lines = history.Days.SelectMany(d => d.Lines).ToList();
            Assert.Equal(Enum.GetValues<BondCause>().Length, lines.Count);
            var texts = lines.Select(l => l.Text).Concat(new[] { history.Title, history.TotalText });
            Assert.All(texts, t => Assert.DoesNotMatch(@"^$|pets\.|\{\d", t));
            history.ShowCommand.Execute("2");
            Assert.All(history.Days.SelectMany(d => d.Lines), l => Assert.StartsWith("−", l.By));
        }
        finally { Localizer.SetLanguage(before); }
    }

    // ── carried and stroked ──────────────────────────────────────────────────
    [Fact]
    public void ACarriedPet_TrailsBehind_AndComesToRest()
    {
        var dangle = new Dangle();
        for (var i = 0; i < 60; i++) dangle.Move(new Vector(10, 0), 16);
        Assert.InRange(dangle.Angle, 10, 42);                             // to the right: the body hangs to the left
        for (var i = 0; i < 300; i++) dangle.Move(default, 16);
        Assert.InRange(dangle.Angle, -0.5, 0.5);
        Assert.True(dangle.Quiet > 3);
        Assert.False(dangle.IsShaken);
        // A frame that took long must not make it spin.
        for (var i = 0; i < 100; i++) { dangle.Move(new Vector(i % 2 == 0 ? 900 : -900, 0), 60); Assert.InRange(dangle.Angle, -45, 45); }
    }

    [Fact]
    public void Shaking_IsNoticed_AndCarryingInACurveIsNot()
    {
        var shaken = new Dangle();
        for (var i = 0; i < 200; i++) shaken.Move(new Vector(25 * Math.Sign(Math.Sin(i * 0.3)), 0), 16);
        Assert.True(shaken.IsShaken);
        var carried = new Dangle();
        for (var i = 0; i < 400; i++) carried.Move(new Vector(12 * Math.Cos(i * 0.03), 12 * Math.Sin(i * 0.03)), 16);
        Assert.False(carried.IsShaken);
    }

    [Fact]
    public void Stroking_IsBackAndForth_NotPassingBy()
    {
        var watch = new StrokeWatch();
        Assert.DoesNotContain(true, Enumerable.Range(0, 60).Select(i => watch.Move(new Point(i * 4, 50), Noon.AddMilliseconds(16 * i))));
        watch = new StrokeWatch();
        Assert.Contains(true, Enumerable.Range(0, 100).Select(i => watch.Move(new Point(110 + 30 * Math.Sin(i * 0.2), 50), Noon.AddMilliseconds(16 * i))));
        Assert.False(watch.Move(new Point(110, 50), Noon.AddSeconds(20)));
    }

    [Fact]
    public void BeingLifted_StartsAndEndsAtTheDesk_WithoutJumps()
    {
        foreach (var nerves in new[] { 0.0, 0.5, 1 })
        {
            Assert.Equal(0, PetActs.Dangling(0, nerves, 0, false).Rise);
            for (var t = 0.3; t < 8; t += 0.05) Assert.Equal(PetActs.LiftHeight, PetActs.Dangling(t, nerves, 0, true).Rise);
        }
        Assert.Equal(PetActs.LiftHeight, PetActs.Drop.At(0).Rise);
        foreach (var act in new[] { PetActs.Drop, PetActs.Relief })
            Assert.InRange(Math.Abs(act.At(act.Seconds - 0.001).Rise) + Math.Abs(act.At(act.Seconds - 0.001).Stretch * 100) + Math.Abs(act.At(act.Seconds - 0.001).Tilt), 0, 1);
    }

    [Fact]
    public void Food_GetsLess_AndIsGoneAtTheEnd()
    {
        foreach (var id in PetLibrary.BuiltInIds)
        {
            var eat = PetActs.Eat(Pet(id));
            var sizes = Enumerable.Range(0, 320).Select(i => eat.At(i / 100.0)).TakeWhile(p => p.Held != null).Select(p => p.HeldSize).ToList();
            Assert.Equal(1, sizes[0]);
            Assert.Equal(sizes.OrderDescending(), sizes);
            Assert.Null(eat.At(eat.Seconds).Held);
            Assert.Null(PetActs.Sip(Pet(id)).At(3.2).Held);
            Assert.Null(PetActs.PushAway(Pet(id)).At(2.1).Held);
        }
    }

    // ── on the page ──────────────────────────────────────────────────────────
    [Theory]
    [InlineData("zh")]
    [InlineData("en")]
    [InlineData("de")]
    public void EveryPet_WritesItsOwnDiary_InEveryLanguage(string language)
    {
        var before = Localizer.Current;
        try
        {
            Localizer.SetLanguage(language);
            var written = PetDesign.DiaryTopics.Select(t => Localizer.T("pets.diary." + t)).ToList();
            foreach (var id in PetLibrary.BuiltInIds)
                foreach (var topic in PetDesign.DiaryTopics)
                {
                    var text = Pet(id).Diary(topic, "42");
                    Assert.DoesNotMatch(@"^$|pets\.|\{\d", text);
                    if (topic is "loves" or "dislikes" or "days" or "typing" or "firstTry" or "mealGood" or "boredOfFood" or "missedFav") Assert.Contains("42", text);
                    written.Add(text);
                }
            Assert.Equal(written.Count, written.Distinct().Count());

            var care = With("cat");
            foreach (var kind in Enum.GetValues<DiaryKind>())
                care.Of("cat").Diary.Add(new DiaryEntry(Day, kind, kind switch
                {
                    DiaryKind.Bond => "Close",
                    DiaryKind.Days => "30",
                    DiaryKind.Typing => "420",
                    DiaryKind.Loves or DiaryKind.Dislikes or DiaryKind.FirstTry or DiaryKind.MealGood or DiaryKind.BoredOfFood or DiaryKind.MissedFav => "Fish",
                    _ => ""
                }));
            var status = new PetStatus(Pet("cat"), care);
            status.Journal.OlderCommand.Execute(null);
            Assert.Equal(care.Of("cat").Diary.Count, status.Journal.Page!.Notes.Count);
            var texts = status.Journal.Page.Notes.Select(d => d.Text).Concat(status.Tastes.Select(t => t.Spoken)).Concat(status.BondSteps.Select(b => b.Name))
                .Concat(new[] { status.BondText, status.BondHint, status.BondNext, status.FedText, status.WateredText, status.MoodText, status.JournalTitle, status.Journal.PlaceText, status.Journal.Page.Date, status.Journal.Page.Weekday });
            Assert.All(texts, t => Assert.DoesNotMatch(@"^$|pets\.|\{\d", t));
            Assert.All(Enum.GetValues<BondStage>(), s => Assert.True(Localizer.Has("pets.bond." + s.ToString().ToLowerInvariant() + ".hint")));
            Assert.All(Enum.GetValues<Snack>(), s => Assert.True(Localizer.Has($"pets.snack.{s.ToString().ToLowerInvariant()}.about")));
            Assert.All(SettingsViewModel.Cards, c => Assert.True(Localizer.Has(c.TitleKey) && Localizer.Has("settings.section." + c.Section + ".desc"), c.TitleKey));
        }
        finally { Localizer.SetLanguage(before); }
    }

    [Fact]
    public void TheDiary_HasAPageForEachDay_AndKeepsTheReadersPlace()
    {
        var care = With("cat");
        care.Stroke(Noon, Day);
        care.Feed(Snack.CatGrass, Noon, Day.AddDays(3));
        var status = new PetStatus(Pet("cat"), care);
        var journal = status.Journal;
        Assert.Equal((3, 3), (journal.Number, journal.Count));            // two days, and today
        Assert.NotNull(journal.Page!.Thought);
        Assert.False(journal.NewerCommand.CanExecute(null));
        journal.OlderCommand.Execute(null);
        Assert.Equal(Snack.CatGrass, Assert.Single(journal.Page.Notes).Snack);
        journal.OlderCommand.Execute(null);
        Assert.Equal(2, journal.Page.Notes.Count);
        Assert.False(journal.OlderCommand.CanExecute(null));

        // Something happens while an old page is open.
        var turned = 0;
        journal.PropertyChanged += (_, e) => { if (e.PropertyName == nameof(PetJournal.Page)) turned++; };
        care.Feed(Snack.Fish, Noon, DateOnly.FromDateTime(DateTime.Now));
        status.Update();
        status.Update();
        Assert.Equal((1, 0), (journal.Number, turned));
        Assert.False(new PetStatus(Pet("owl"), care).Journal.IsOpen);     // they have not met
    }

    [Fact]
    public void WhatAPetWritesNow_FollowsHowItFeels()
    {
        var care = With("hamster");
        string Now(double fed, double watered, double mood)
        {
            (care.Of("hamster").Fed, care.Of("hamster").Watered, care.Of("hamster").Mood) = (fed, watered, mood);
            return new PetStatus(Pet("hamster"), care).Journal.Page!.Thought!.Text;
        }
        Assert.Equal(Pet("hamster").Diary("thoughtHungry"), Now(25, 30, 90));
        Assert.Equal(Pet("hamster").Diary("thoughtThirsty"), Now(60, 30, 90));
        Assert.Equal(Pet("hamster").Diary("thoughtGlum"), Now(60, 60, 30));
        Assert.Equal(Pet("hamster").Diary("thoughtHappy"), Now(60, 60, 90));
        Assert.Equal(Pet("hamster").Diary("thoughtFine"), Now(60, 60, 60));
        care.Welcome(Pet("owl"), Noon, Day);
        Assert.Equal(Pet("hamster").Diary("thoughtResting"), Now(25, 30, 30));
    }

    [Fact]
    public void TheStage_GoesRound_AndLookingIsNotChoosing()
    {
        using var settings = new SettingsViewModel();
        var before = settings.KeyWidgetPet;
        try
        {
            settings.KeyWidgetPet = "owl";
            using var page = new PetsViewModel(new PetCare(null)) { Settings = settings };
            Assert.Equal("owl", page.Picked!.Design.Id);
            Assert.False(page.CanPick);
            page.PreviousCommand.Execute(null);
            Assert.Equal(page.Mine.Count - 1, page.PickedIndex);
            Assert.True(page.CanPick && page.Says.Length > 0);
            Assert.Equal("owl", settings.KeyWidgetPet);
            // Its pantry can be looked at, but only the one on the desktop is fed.
            Assert.Equal(page.Picked!.Design.Menu.Append(Snack.Water), page.Shelves.Select(s => s.Snack));
            Assert.False(page.CanFeed);
            page.UseCommand.Execute(page.Picked);
            Assert.True(page.CanFeed);
            Assert.Equal(page.Picked!.Design.Id, settings.KeyWidgetPet);
            Assert.True(page.Picked.IsCurrent && !page.CanPick);
            page.NextCommand.Execute(null);
            Assert.Equal(0, page.PickedIndex);
        }
        finally { settings.KeyWidgetPet = before; }
    }

    /// <summary>The words and the hint must say the same as what the pet then does.</summary>
    [Fact]
    public void TheHint_KnowsHowMuchStillFits()
    {
        var before = Localizer.Current;
        try
        {
            Localizer.SetLanguage("zh");
            var care = With("cat");
            PetStatus At(double fed, double mood = 65) { (care.Of("cat").Fed, care.Of("cat").Watered, care.Of("cat").Mood) = (fed, 80, mood); return new PetStatus(Pet("cat"), care); }
            foreach (var start in new[] { 20.0, 57, 80, 91 })
            {
                var status = At(start);
                var tip = status.FedTip;
                var snack = status.Food;
                var eaten = 0;
                while (care.Feed(snack, Noon.AddHours(eaten), Day) is Serving.Eaten or Serving.Loved)
                {
                    eaten++;
                    care.Of("cat").Pantry[snack] = 5;
                }
                Assert.Contains($"再吃 {eaten} 份", tip);
                Assert.Equal(Localizer.T("pets.fed.full"), new PetStatus(Pet("cat"), care).FedText);
            }
            Assert.Equal(Localizer.T("pets.fed.good"), At(91).FedText);
            Assert.Contains(Localizer.T("pets.tip.fedFull"), At(92).FedTip);
            Assert.Equal(Localizer.T("pets.mood.low"), At(80, 44).MoodText);   // as in the diary
            Assert.Contains(Localizer.T("pets.tip.moodMissing"), At(30).MoodTip);
        }
        finally { Localizer.SetLanguage(before); }
    }

    /// <summary>A setting that is moved or added must stay findable: the search uses the same list.</summary>
    [Fact]
    public void EverySettingsCard_IsInTheListForTheSearch_UnderItsSection()
    {
        var folder = Path.GetFullPath(Path.Combine(Path.GetDirectoryName(Here())!, "..", "OwOWinDeployer.App", "Views", "Shell"));
        var shown = Directory.EnumerateFiles(folder, "Settings?*View.xaml").Where(f => Path.GetFileName(f) != "SettingsView.xaml")
            .SelectMany(f => Regex.Matches(File.ReadAllText(f), @"DynamicResource S\.([\w.]+\.title)\}"" FontSize=""14""").Select(m => (m.Groups[1].Value, Path.GetFileNameWithoutExtension(f)["Settings".Length..^"View".Length].ToLowerInvariant()))).ToList();
        Assert.Equal(SettingsViewModel.Cards.Select(c => (c.TitleKey, c.Section)).Order(), shown.Order());
    }

    [Fact]
    public void Settings_OpenASection_AndGoBack()
    {
        using var settings = new SettingsViewModel();
        Assert.True(settings.IsHome);
        settings.OpenCommand.Execute("look");
        Assert.True(settings.IsLook && !settings.IsHome);
        Assert.NotEqual("", settings.SectionTitle);
        settings.HomeCommand.Execute(null);
        Assert.True(settings.IsHome);
    }

    [Fact]
    public void BondHistory_PerDay_Calendar_Range_AndRollupOver400()
    {
        var care = With("owl");
        var baseAt = new DateTime(2026, 2, 1, 10, 0, 0, DateTimeKind.Local);
        for (var i = 0; i < 405; i++)
        {
            var d = baseAt.AddDays(i / 100).AddMinutes(i % 100);
            care.Of("owl").Bonds.Add(new BondChange(d, BondCause.Meal, 2, "Chicken"));
        }
        // Trigger rollup via a real change
        care.Of("owl").Watered = 20;
        care.Feed(Snack.Water, new DateTime(2026, 2, 6, 12, 0, 0, DateTimeKind.Utc), new DateOnly(2026, 2, 6));

        Assert.Equal(400, care.Of("owl").Bonds.Count);
        Assert.NotEmpty(care.Of("owl").BondDaySums);
        Assert.True(care.Of("owl").BondDaySums["2026-02-01"] > 0);

        var vm = new PetBondViewModel(new PetStatus(Pet("owl"), care), care, new DateOnly(2026, 2, 6));
        Assert.True(vm.IsDayMode);
        Assert.Equal(new DateOnly(2026, 2, 6), vm.SelectedDay);
        Assert.True(vm.CalendarMarks.ContainsKey(new DateOnly(2026, 2, 1)));
        Assert.True(vm.PrevDayCommand.CanExecute(null));
        vm.PrevDayCommand.Execute(null);
        Assert.True(vm.SelectedDay < new DateOnly(2026, 2, 6));

        vm.RangeCommand.Execute("1"); // 7 days
        Assert.True(vm.IsRangeMode && vm.Is7Days);
        Assert.NotEmpty(vm.RangeDays);
        vm.SelectDayCommand.Execute(new DateOnly(2026, 2, 1));
        Assert.True(vm.IsDayMode);
        Assert.Equal(new DateOnly(2026, 2, 1), vm.SelectedDay);
    }

    [Fact]
    public void Diary_Pagination_CalendarJump_AndMonthlyArchive()
    {
        var folder = Path.Combine(Path.GetTempPath(), "owo-diary-" + Guid.NewGuid().ToString("N"));
        var file = Path.Combine(folder, "pet-care.json");
        try
        {
            var care = With("cat", file);
            for (var i = 0; i < 420; i++)
            {
                var day = i < 220 ? new DateOnly(2025, 11, 1 + i % 28) : new DateOnly(2025, 12, 1 + (i - 220) % 28);
                var utc = new DateTime(day.Year, day.Month, day.Day, 12, 0, 0, DateTimeKind.Utc).AddMinutes(i % 60);
                care.Of("cat").Fed = 20;
                care.Feed(i % 2 == 0 ? Snack.Shrimp : Snack.Fish, utc, day);
                // Force direct diary writes to exceed 400 across months
                care.Of("cat").Watered = 20;
                care.Of("cat").Mood = 20;
                care.Of("cat").Diary.Add(new DiaryEntry(day, DiaryKind.MealGood, "Fish", new TimeOnly((i / 60) % 24, i % 60)));
            }
            // Write via Spend/Annoy to hit ArchiveOverflow
            care.Of("cat").Mood = 80;
            care.Annoy(BondCause.Grabbed, new DateTime(2026, 1, 5, 12, 0, 0, DateTimeKind.Utc), new DateOnly(2026, 1, 5));

            var archiveFile = Path.Combine(folder, "pet-diary", "cat", "2025-11.json");
            Assert.True(File.Exists(archiveFile));
            Assert.True(care.Of("cat").Diary.Count <= 400);

            var reloaded = new PetCare(file);
            Assert.True(reloaded.AllDiary("cat").Count > 400);

            // Fixed-height pagination on a smaller single-pet store
            var small = With("owl");
            var busyDay = new DateOnly(2026, 1, 10);
            for (var i = 0; i < 5; i++)
                small.Of("owl").Diary.Add(new DiaryEntry(busyDay, DiaryKind.Hungry, "", new TimeOnly(9 + i, 0)));

            var status = new PetStatus(Pet("owl"), small);
            status.SetPagination(150, _ => 90); // 1 note per page
            Assert.True(status.Journal.Count >= 5);
            status.Journal.JumpToDay(busyDay);
            Assert.Equal(busyDay, status.Journal.Page!.Day);
            status.Journal.NewerCommand.Execute(null);
            Assert.Equal(2, status.Journal.Page!.Part);
            var prevLocale = Localizer.Current;
            try
            {
                Localizer.SetLanguage("zh");
                Assert.Contains("（2）", status.Journal.Page!.Date);
            }
            finally { Localizer.SetLanguage(prevLocale); }

            // Reading old page stays put when a new note arrives today
            var pinnedNumber = status.Journal.Number;
            small.Feed(Snack.Water, Noon, DateOnly.FromDateTime(DateTime.Now));
            status.Update();
            Assert.Equal(pinnedNumber, status.Journal.Number);
        }
        finally { if (Directory.Exists(folder)) Directory.Delete(folder, true); }
    }

    [Fact]
    public void FoodDiary_AndVariedLines_WorkWithoutConsecutiveRepeat()
    {
        var care = With("cat");
        care.Of("cat").Fed = 20;
        // Loves on Day 0
        care.Feed(Snack.Fish, Noon, Day);
        // Day 1: try Fine snack -> FirstTry
        care.Of("cat").Fed = 20;
        care.Feed(Snack.Shrimp, Noon.AddDays(1), Day.AddDays(1));
        Assert.Contains(care.Of("cat").Diary, d => d.Kind == DiaryKind.FirstTry && d.Day == Day.AddDays(1));
        // Day 2 & Day 3 same Fine snack -> MealGood + BoredOfFood on Day 3
        care.Of("cat").Fed = 20;
        care.Feed(Snack.Shrimp, Noon.AddDays(2), Day.AddDays(2));
        care.Of("cat").Fed = 20;
        care.Feed(Snack.Shrimp, Noon.AddDays(3), Day.AddDays(3));
        Assert.Contains(care.Of("cat").Diary, d => d.Kind == DiaryKind.MealGood && d.Day == Day.AddDays(2));
        Assert.Contains(care.Of("cat").Diary, d => d.Kind == DiaryKind.BoredOfFood && d.Day == Day.AddDays(3));
        // Day 6: missed favourite >= 5 days after Day 0
        care.Of("cat").Fed = 20;
        care.Feed(Snack.Chicken, Noon.AddDays(6), Day.AddDays(6));
        Assert.Contains(care.Of("cat").Diary, d => d.Kind == DiaryKind.MissedFav && d.Day == Day.AddDays(6));

        // 5+ variants available for recurring diary topics and never consecutive repeat
        Assert.True(Pet("owl").DiaryVariantCount("hungry") >= 5);
        for (var i = 0; i < 6; i++)
        {
            care.Of("cat").Watered = 20;
            care.Of("cat").Needs.Clear();
            care.Spend(TimeSpan.FromHours(1), Noon.AddDays(10 + i), Day.AddDays(10 + i));
        }
        var thirsties = care.Of("cat").Diary.Where(d => d.Kind == DiaryKind.Thirsty).ToList();
        Assert.True(thirsties.Count >= 4);
        for (var i = 1; i < thirsties.Count; i++)
            Assert.NotEqual(thirsties[i - 1].Variant, thirsties[i].Variant);
    }

    private static string Here([CallerFilePath] string path = "") => path;
}
