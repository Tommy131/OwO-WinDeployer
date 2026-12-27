using System.Net.Http;
using OwOWinDeployer.App.Services.Pets;
using OwOWinDeployer.App.Services.Software;
using OwOWinDeployer.App.ViewModels;
using OwOWinDeployer.App.ViewModels.Tools;
using OwOWinDeployer.App.Views.Pet;
using OwOWinDeployer.Core.I18n;
using OwOWinDeployer.Core.Models;
using Xunit;

namespace OwOWinDeployer.App.Tests;

/// <summary>#78–#81: names, a richer diary, and a pet that faints from watching the typing.</summary>
[Collection("Language")]
public class PetNamesAndFaintTests
{
    private static readonly DateTime Noon = new(2026, 12, 27, 11, 0, 0, DateTimeKind.Utc);
    private static readonly DateOnly Day = new(2026, 12, 27);

    private static PetCare WithPet(string id = "owl", int seed = 1)
    {
        var care = new PetCare(null, new Random(seed));
        care.Welcome(PetLibrary.Get(id), Noon, Day);
        return care;
    }

    [Theory]
    [InlineData("zh", "谢谢你，{user}。", "小明", "谢谢你，小明。")]
    [InlineData("zh", "谢谢你，{user}。", null, "谢谢你。")]
    [InlineData("zh", "{user}，我喝完了", "", "我喝完了")]
    [InlineData("en", "{user}, you said hello first.", null, "You said hello first.")]
    [InlineData("en", "Thank you, {user}. Really.", " Jo ", "Thank you, Jo. Really.")]
    [InlineData("en", "I like {user} and {me}", null, "I like you and Hoot")]
    [InlineData("de", "{user}! {me} ist hier!", null, "Hoot ist hier!")]
    [InlineData("en", "No names, {0}", "Jo", "No names, {0}")]
    public void NamesFitIntoTheWords_AndAreLeftOutWhenThereIsNone(string language, string text, string? user, string expected)
    {
        var before = Localizer.Current;
        try { Localizer.SetLanguage(language); Assert.Equal(expected, PetWords.Fill(text, user, "Hoot")); }
        finally { Localizer.SetLanguage(before); }
    }

    [Fact]
    public void ThePetUsesBothNames_ButNotInEveryLine()
    {
        var lines = new PetLines(new Random(3)) { Design = PetLibrary.Get("owl"), Names = () => ("Jo", "Hoot") };
        var said = Enumerable.Range(0, 200).Select(_ => lines.Pick("hello")).ToList();
        Assert.Contains(said, s => s.Contains("Jo"));
        Assert.Contains(said, s => !s.Contains("Jo"));
        Assert.Contains(said, s => s.Contains("Hoot"));
        Assert.DoesNotContain(said, s => s.Contains('{'));
        // Without a name nothing is left over either.
        lines.Names = () => (null, "Hoot");
        Assert.DoesNotContain(Enumerable.Range(0, 200).Select(_ => lines.Pick("hello")), s => s.Contains('{'));
    }

    [Fact]
    public void WhatThePetCallsTheUser_IsKeptAndCanBeTakenBack()
    {
        var care = WithPet();
        care.CallUser("  " + new string('x', 40), Noon);
        Assert.Equal(new string('x', PetWords.MostLetters), care.Household.UserName);
        care.CallUser(" ", Noon);
        Assert.Null(care.Household.UserName);
    }

    [Fact]
    public void AFaintBringsSomething_ButOnlyTwiceADay()
    {
        var care = WithPet();
        var gifts = Enumerable.Range(0, 5).Select(i => care.Faint(450, Noon.AddMinutes(30 * i), Day).Gift).ToList();
        Assert.Equal(PetCare.MostFaintGifts, gifts.Count(g => g != FaintGift.None));
        Assert.Equal(FaintGift.None, gifts[^1]);
        Assert.NotEqual(FaintGift.None, care.Faint(450, Noon.AddDays(1), Day.AddDays(1)).Gift);
        Assert.Single(care.Of("owl").Diary, d => d.Kind == DiaryKind.Fainted && d.Day == Day);
        Assert.Equal(FaintGift.None, care.Faint(PetCare.FastTyping - 1, Noon.AddDays(2), Day.AddDays(2)).Gift);
    }

    [Fact]
    public void EveryKindOfGiftReallyArrives()
    {
        var seen = new HashSet<FaintGift>();
        for (var seed = 0; seed < 60; seed++)
        {
            var care = WithPet("hamster", seed);
            var pet = care.Of("hamster");
            var (bond, food, mood) = (pet.Bond, Food(care), pet.Mood);
            var (gift, snack) = care.Faint(450, Noon, Day);
            seen.Add(gift);
            Assert.Equal(gift == FaintGift.Bond, pet.Bond > bond);
            Assert.Equal(gift == FaintGift.Snack, Food(care) == food + 1);
            Assert.Equal(gift == FaintGift.Snack, snack != null);
            Assert.True(pet.Mood > mood);
        }
        Assert.Equal(3, seen.Count);
        static int Food(PetCare care) => PetLibrary.Get("hamster").Menu.Sum(s => care.Left("hamster", s));
    }

    [Fact]
    public void IdeasComeNowAndThen_NeverTooMany_AndDoNotRepeat()
    {
        var care = WithPet();
        var utc = Noon;
        for (var day = 0; day < 4; day++)
            for (var minute = 0; minute < 14 * 60; minute++)
                care.Spend(TimeSpan.FromMinutes(1), utc = Noon.AddDays(day).AddMinutes(minute), Day.AddDays(day));
        var ideas = care.Of("owl").Diary.Where(d => d.Kind is DiaryKind.Musing or DiaryKind.Incident).ToList();
        Assert.All(ideas.GroupBy(d => d.Day), g => Assert.InRange(g.Count(), 2, PetCare.MostIdeas));
        foreach (var kind in ideas.GroupBy(d => d.Kind)) Assert.Equal(Math.Min(kind.Count(), 13), kind.TakeLast(13).Select(d => d.Variant).Distinct().Count());
    }

    [Fact]
    public void EverydayThingsAreWrittenDownOnce_ButNotBesideTheirFirstTime()
    {
        var care = WithPet();
        care.Stroke(Noon, Day);
        care.Stroke(Noon.AddHours(1), Day);
        Assert.DoesNotContain(care.Of("owl").Diary, d => d.Kind == DiaryKind.Petted);
        for (var hour = 0; hour < 3; hour++) { care.Stroke(Noon.AddDays(1).AddHours(hour), Day.AddDays(1)); care.Greet(Noon.AddDays(1).AddHours(hour), Day.AddDays(1)); }
        Assert.Single(care.Of("owl").Diary, d => d.Kind == DiaryKind.Petted);
        Assert.Single(care.Of("owl").Diary, d => d.Kind == DiaryKind.Greeted);
    }

    [Fact]
    public void TheNewestPageAlwaysHasTheThoughtOfTheMoment_AndPagesOfADayAreNumbered()
    {
        var care = new PetCare(null, new Random(1));
        var today = DateOnly.FromDateTime(DateTime.Now);
        care.Welcome(PetLibrary.Get("owl"), DateTime.UtcNow, today);
        for (var i = 0; i < 7; i++) care.Of("owl").Diary.Add(new DiaryEntry(today, DiaryKind.Musing, "", new TimeOnly(9, i), i));
        var status = new PetStatus(PetLibrary.Get("owl"), care);
        foreach (var height in new[] { 90.0, 150, 210, 360, 5000 })
        {
            status.SetPagination(height, _ => 60);
            Assert.True(status.Journal.Page!.HasThought);
            Assert.Equal(status.Journal.Count, status.Journal.Number);
            var pages = new List<DiaryPage> { status.Journal.Page };
            while (status.Journal.OlderCommand.CanExecute(null)) { status.Journal.OlderCommand.Execute(null); pages.Insert(0, status.Journal.Page!); }
            Assert.Single(pages, p => p.HasThought);
            Assert.Equal(care.Of("owl").Diary.Count, pages.Sum(p => p.Notes.Count));
            if (pages.Count > 1) Assert.Equal(Enumerable.Range(1, pages.Count), pages.Select(p => p.Part));
            else Assert.Equal(0, pages[0].Part);
            Assert.All(pages, p => Assert.Equal(p.Part > 0, p.Weekday.Contains(" · ")));
            while (status.Journal.NewerCommand.CanExecute(null)) status.Journal.NewerCommand.Execute(null);
        }
    }

    [Fact]
    public async Task ABatchTakesTheRecommendedToolchain()
    {
        static CatalogItem Item(string id, string url) => new() { Id = id, Name = id, Install = new() { Method = "portable", Url = url, ExtractTo = "x" } };
        var item = Item("mingw", "…");
        Assert.True(WinLibs.NeedsAddress(item));
        await WinLibs.FillAsync(item, _ => Task.FromResult(new List<WinLibsVariant> { new("best", "https://example.com/a.zip", true), new("other", "https://example.com/b.zip", false) }));
        Assert.Equal("https://example.com/a.zip", item.Install.Url);
        Assert.False(WinLibs.NeedsAddress(item));

        // No connection: nothing is made up.
        var offline = Item("mingw-builds", "…");
        await WinLibs.FillAsync(offline, _ => throw new HttpRequestException("offline"));
        Assert.Equal("…", offline.Install.Url);
        Assert.False(WinLibs.NeedsAddress(Item("ffmpeg", "…")));
    }

    [Theory]
    [InlineData("…", false)]
    [InlineData("", false)]
    [InlineData(null, false)]
    [InlineData("https://example.com/a.zip", true)]
    public void APlaceholderIsNoAddress(string? url, bool expected)
        => Assert.Equal(expected, OwOWinDeployer.Core.Engine.Installers.PortableInstaller.IsAddress(url));
}
