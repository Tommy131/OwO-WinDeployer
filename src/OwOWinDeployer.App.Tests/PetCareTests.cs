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
        Assert.Equal(0, care.Of("owl").Bond);                             // never less, and nothing for waiting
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
        int Left(Snack s) => care.Household.Pantry[s];
        care.Of("cat").Fed = 30;
        var (fish, greens) = (Left(Snack.Fish), Left(Snack.Greens));
        Assert.Equal(Serving.Pushed, care.Feed(Snack.Greens, Noon, Day));
        Assert.Equal(greens, Left(Snack.Greens));
        Assert.Equal(30, care.Of("cat").Fed);
        Assert.Equal(Serving.Loved, care.Feed(Snack.Fish, Noon, Day));
        Assert.Equal(fish - 1, Left(Snack.Fish));
        Assert.Equal(Serving.Eaten, care.Feed(Snack.Cookie, Noon, Day));
        care.Of("cat").Fed = 95;
        Assert.Equal(Serving.Full, care.Feed(Snack.Fish, Noon, Day));
        Assert.Equal(fish - 1, Left(Snack.Fish));
        care.Household.Pantry[Snack.Berry] = 0;
        Assert.Equal(Serving.None, care.Feed(Snack.Berry, Noon, Day));
        Assert.Equal(new[] { DiaryKind.Met, DiaryKind.Dislikes, DiaryKind.Loves }, care.Of("cat").Diary.Select(d => d.Kind));
    }

    [Fact]
    public void Water_IsAlwaysThere_ButNotAlwaysWanted()
    {
        var care = With("owl");
        care.Of("owl").Watered = 20;
        Assert.Equal(new[] { Serving.Eaten, Serving.Eaten, Serving.Eaten, Serving.Full }, Enumerable.Range(0, 4).Select(_ => care.Feed(Snack.Water, Noon, Day)));
        Assert.DoesNotContain(Snack.Water, care.Household.Pantry.Keys);
    }

    [Fact]
    public void ThePantryIsShared_AndEachPetKeepsItsOwnFeelings()
    {
        var care = With("owl");
        (care.Of("owl").Fed, care.Of("owl").Bond) = (30, 120);
        care.Feed(Snack.Cookie, Noon, Day);
        var cookies = care.Household.Pantry[Snack.Cookie];
        Assert.Equal("owl", care.Welcome(Pet("hamster"), Noon, Day));     // it has heard about the user
        Assert.InRange(care.Of("hamster").Bond, 10, 20);
        Assert.Equal(cookies, care.Household.Pantry[Snack.Cookie]);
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
    public void Friendship_GrowsOnlySoMuchADay_AndIsWrittenDown()
    {
        var care = With("owl");
        for (var i = 0; i < 100; i++) { care.Of("owl").Watered = 20; care.Feed(Snack.Water, Noon, Day); }
        Assert.Equal(PetCare.MostBondADay, care.Of("owl").Bond);
        care.Of("owl").Watered = 20;
        for (var i = 0; i < 100; i++) { care.Of("owl").Watered = 20; care.Feed(Snack.Water, Noon, Day.AddDays(1)); }
        Assert.Equal(BondStage.Known, care.Stage("owl"));
        Assert.Contains(care.Of("owl").Diary, d => d is { Kind: DiaryKind.Bond, Detail: "Known" });
        Assert.Equal(BondStage.Inseparable, PetCare.StageOf(9999));
        Assert.Equal(1, PetCare.StageShare(9999));
        Assert.Equal(0.5, PetCare.StageShare(15));
    }

    [Fact]
    public void Stroking_CountsNowAndThen()
    {
        var care = With("owl");
        for (var i = 0; i < 20; i++) care.Stroke(Noon.AddSeconds(i), Day);
        Assert.Equal(1.5, care.Of("owl").Bond);
        care.Stroke(Noon.AddMinutes(6), Day);
        Assert.Equal(3, care.Of("owl").Bond);
    }

    [Fact]
    public void Snacks_ComeWithTheDay_AndWithTyping()
    {
        var care = With("owl");
        int All() => care.Household.Pantry.Values.Sum();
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
        foreach (var s in Snacks.Stored) care.Household.Pantry[s] = PetCare.MostSnacks;
        Assert.Null(care.Earn(Noon));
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
            Assert.Equal(care.Household.Pantry, again.Household.Pantry);
            Assert.Equal(care.Of("cat").Diary, again.Of("cat").Diary);
            Assert.Equal(care.Of("cat").Bond, again.Of("cat").Bond);
            Assert.Equal("cat", again.Household.Current);

            File.WriteAllText(file, "{ broken");
            Assert.Empty(new PetCare(file).Household.Pets);
            Assert.Equal("{ broken", File.ReadAllText(file + ".broken"));
        }
        finally { Directory.Delete(folder, true); }
    }

    [Fact]
    public void EveryPet_HasAFavourite_AndNothingElseIsInTheFileNeeded()
    {
        foreach (var id in PetLibrary.BuiltInIds) Assert.Contains(Snacks.Stored, s => Pet(id).TasteOf(s) == Taste.Loved);
        for (var i = 0; i < 40; i++)
        {
            var pet = PetDesign.Parse($$"""{ "format": 1, "id": "pet-{{i}}", "name": { "en": "X" }, "eyes": { "left": [82, 66], "size": 24, "lid": "#FFFFFF", "dark": "#000000" }, "arm": { "fill": "#112233" }, "parts": { "body": [ { "oval": [110, 90, 100, 100] } ], "pupils": [ { "oval": [82, 66, 10, 10] } ] } }""");
            Assert.Equal(1, Snacks.Stored.Count(s => pet.TasteOf(s) == Taste.Loved));
            Assert.Equal(1, Snacks.Stored.Count(s => pet.TasteOf(s) == Taste.Disliked));
            Assert.Equal(new Point(110, 90), pet.MouthAt);
        }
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
                    if (topic is "loves" or "dislikes" or "days") Assert.Contains("42", text);
                    written.Add(text);
                }
            Assert.Equal(written.Count, written.Distinct().Count());

            var care = With("cat");
            foreach (var kind in Enum.GetValues<DiaryKind>())
                care.Of("cat").Diary.Add(new DiaryEntry(Day, kind, kind switch { DiaryKind.Bond => "Close", DiaryKind.Days => "30", DiaryKind.Loves or DiaryKind.Dislikes => "Fish", _ => "" }));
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
        care.Feed(Snack.Greens, Noon, Day.AddDays(3));
        var status = new PetStatus(Pet("cat"), care);
        var journal = status.Journal;
        Assert.Equal((3, 3), (journal.Number, journal.Count));            // two days, and today
        Assert.NotNull(journal.Page!.Thought);
        Assert.False(journal.NewerCommand.CanExecute(null));
        journal.OlderCommand.Execute(null);
        Assert.Equal(Snack.Greens, Assert.Single(journal.Page.Notes).Snack);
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
            page.UseCommand.Execute(page.Picked);
            Assert.Equal(page.Picked!.Design.Id, settings.KeyWidgetPet);
            Assert.True(page.Picked.IsCurrent && !page.CanPick);
            page.NextCommand.Execute(null);
            Assert.Equal(0, page.PickedIndex);
        }
        finally { settings.KeyWidgetPet = before; }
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

    private static string Here([CallerFilePath] string path = "") => path;
}
