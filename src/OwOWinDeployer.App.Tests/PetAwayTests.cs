using System.IO;
using OwOWinDeployer.App.Services.Pets;
using OwOWinDeployer.App.ViewModels.Tools;
using OwOWinDeployer.Core.I18n;
using Xunit;

namespace OwOWinDeployer.App.Tests;

[Collection("Language")]
public class PetAwayTests : IDisposable
{
    private static readonly DateTime Night = new(2026, 1, 1, 23, 0, 0, DateTimeKind.Utc);
    private static readonly DateOnly Eve = new(2026, 1, 1), Morning = new(2026, 1, 2);
    private static readonly TimeSpan Long = TimeSpan.FromMinutes(1);
    private readonly string _folder = Directory.CreateTempSubdirectory("pet-away").FullName;
    public void Dispose() => Directory.Delete(_folder, true);

    private static PetCare With(string id, int seed = 1, string? file = null)
    {
        var care = new PetCare(file, new Random(seed));
        care.Welcome(PetLibrary.Get(id), Night, Eve);
        return care;
    }

    /// <summary>A whole night, asked every ten minutes.</summary>
    private static List<string> Sleep(PetCare care, DateTime from)
    {
        var dreams = new List<string>();
        for (var t = from; t < from.AddHours(7); t = t.AddMinutes(10))
            if (care.Dream(t, Morning) is { } dream) dreams.Add(dream);
        return dreams;
    }

    private static List<DiaryEntry> Entries(PetCare care, DiaryKind kind) => care.Of("cat").Diary.Where(d => d.Kind == kind).ToList();

    /// <summary>A pet file may say that the pet likes nothing on its menu.</summary>
    [Fact]
    public void APetThatDislikesEverything_StillComesHome()
    {
        var picky = PetDesign.Parse("""
            { "format": 1, "id": "picky", "name": { "en": "Picky" }, "menu": ["can", "fish", "chicken"], "tastes": { "dislikes": ["can", "fish", "chicken"] },
              "eyes": { "left": [82, 66], "size": 24, "lid": "#FFFFFF", "dark": "#000000" }, "arm": { "fill": "#112233" },
              "parts": { "body": [ { "oval": [110, 90, 100, 100], "fill": "#445566" } ], "pupils": [ { "oval": [82, 66, 10, 10], "fill": "#000000", "mirror": true } ] } }
            """);
        for (var seed = 0; seed < 60; seed++)
        {
            var care = new PetCare(null, new Random(seed));
            care.Welcome(picky, Night, Eve);
            for (var i = 0; i < 5; i++) care.Outing(Long, Night, Eve);
        }
    }

    [Theory]
    [InlineData(23, 45, 2)]
    [InlineData(2, 0, 1)]
    public void TheNight_IsNamedAfterItsMorning(int hour, int minute, int day)
        => Assert.Equal(new DateOnly(2026, 1, day), PetDreams.MorningOf(new DateTime(2026, 1, 1, hour, minute, 0), 23 * 60 + 30, 6 * 60));

    [Fact]
    public void ABedtimeAfterMidnight_EndsTheSameDay()
        => Assert.Equal(Eve, PetDreams.MorningOf(new DateTime(2026, 1, 1, 3, 0, 0), 60, 7 * 60));

    [Fact]
    public void ANight_HasOneOrTwoDifferentDreams_InTheDiaryOnTheMorning()
    {
        var counts = new HashSet<int>();
        for (var seed = 0; seed < 40; seed++)
        {
            var care = With("cat", seed);
            var dreams = Sleep(care, Night);
            counts.Add(dreams.Count);
            Assert.Equal(dreams.Count, dreams.Select(d => d.Split('.')[0]).Distinct().Count());
            care.Dawn(Night.AddHours(2), Morning);   // still night
            Assert.Empty(Entries(care, DiaryKind.Dream));
            care.Dawn(Night.AddHours(8), null);
            care.Dawn(Night.AddHours(9), null);
            Assert.Equal(dreams, Entries(care, DiaryKind.Dream).Select(d => d.Detail));
            Assert.All(Entries(care, DiaryKind.Dream), d => Assert.Equal(Morning, d.Day));
        }
        Assert.Equal(new[] { 1, 2 }, counts.Order());
    }

    [Fact]
    public void ARestart_OrAClockSetBack_DreamsNoMore_AndAShownDreamIsKept()
    {
        var file = Path.Combine(_folder, "pet-care.json");
        var care = With("cat", 3, file);
        care.Dream(Night, Morning);
        var first = care.Dream(Night.AddMinutes(20), Morning);
        Assert.NotNull(first);

        // Closed in the night; the next start is days later.
        var later = With("cat", 4, file);
        later.Dawn(Night.AddDays(3), null);
        Assert.Equal(first, Assert.Single(Entries(later, DiaryKind.Dream)).Detail);
        Assert.Equal(Morning, Entries(later, DiaryKind.Dream)[0].Day);
        Assert.Empty(Sleep(later, Night));
        Assert.Null(later.Dream(Night.AddDays(-1), Eve));
    }

    [Fact]
    public void ANightWithoutThePet_HasNoDream()
    {
        var care = With("cat");
        care.Dawn(Night.AddHours(8), null);
        Assert.Empty(Entries(care, DiaryKind.Dream));
    }

    [Fact]
    public void ADream_IsAboutTheDay()
    {
        var pet = new PetRecord { LastSnack = Snack.Fish, LastSnackDay = Eve };
        pet.Diary.Add(new DiaryEntry(Eve, DiaryKind.Typing, "420"));
        var seen = new HashSet<string>();
        for (var seed = 0; seed < 100; seed++) seen.Add(PetDreams.Choose(pet, Morning, Array.Empty<string>(), new Random(seed)).Split('.')[0]);
        Assert.Equal(new[] { "ate", "typing" }, seen.Order());
        // Both told: a common one follows. Two days later they are forgotten.
        Assert.Contains(PetDreams.Choose(pet, Morning, new[] { "ate.1", "typing.1" }, new Random(1)).Split('.')[0], PetDreams.Common);
        Assert.Contains(PetDreams.Choose(pet, Morning.AddDays(2), Array.Empty<string>(), new Random(1)).Split('.')[0], PetDreams.Common);
    }

    [Theory]
    [InlineData("zh")]
    [InlineData("en")]
    [InlineData("de")]
    public void EveryDreamAndOuting_HasItsWords(string language)
    {
        var before = Localizer.Current;
        try
        {
            Localizer.SetLanguage(language);
            var dreams = PetDreams.Common.Concat(new[] { "ate", "shaken", "typing", "trip" }).SelectMany(k => Enumerable.Range(1, PetDreams.Variants).Select(n => $"pets.dream.{k}.{n}"));
            var outings = Enum.GetNames<OutingKind>().SelectMany(k => Enumerable.Range(1, PetOutings.Variants).Select(n => $"pets.outing.{k.ToLowerInvariant()}.{n}"));
            Assert.All(dreams.Concat(outings), key => Assert.True(Localizer.Has(key), key));
            Assert.Contains(Localizer.T("pets.snack.fish"), PetStatus.Phrase("dream", "ate.1:Fish"));
            Assert.Contains(PetStatus.Speed(420), PetStatus.Phrase("dream", "typing.1:420"));
            Assert.Equal(Localizer.T("pets.outing.fun.1"), PetStatus.Phrase("outing", "somethingNewer.1"));
        }
        finally { Localizer.SetLanguage(before); }
    }

    [Fact]
    public void Outings_HappenAboutSixInTen_AndTheImpossibleIsJustFun()
    {
        var random = new Random(5);
        var all = Enumerable.Range(0, 4000).Select(_ => PetOutings.Choose(50, 50, true, random)).ToList();
        Assert.InRange(all.Count(k => k != null), 2250, 2550);
        Assert.InRange(all.Count(k => k == OutingKind.Found), 700, 900);
        Assert.Equal(Enum.GetValues<OutingKind>().Length, all.OfType<OutingKind>().Distinct().Count());
        var full = Enumerable.Range(0, 1000).Select(_ => PetOutings.Choose(100, 100, false, random)).ToList();
        Assert.DoesNotContain(full, k => k is OutingKind.Found or OutingKind.Ate or OutingKind.Drank);
    }

    [Fact]
    public void Trips_PayThreeTimesADay_AlsoAfterARestartOrTheClockSetBack()
    {
        var file = Path.Combine(_folder, "pet-care.json");
        var care = With("cat", 1, file);
        Assert.Null(care.Outing(TimeSpan.FromSeconds(5), Night, Eve));
        for (var i = 0; i < 100; i++) care.Outing(Long, Night, Eve);
        Assert.Equal(PetOutings.MostADay, Entries(care, DiaryKind.Outing).Count);
        var again = With("cat", 2, file);
        for (var i = 0; i < 100; i++) again.Outing(Long, Night, Eve);
        for (var i = 0; i < 100; i++) again.Outing(Long, Night.AddDays(-1), Eve.AddDays(-1));
        Assert.Equal(PetOutings.MostADay, Entries(again, DiaryKind.Outing).Count);
        // Another pet does not pay again the same day; the next day does.
        again.Welcome(PetLibrary.Get("owl"), Night, Eve);
        for (var i = 0; i < 100; i++) Assert.Null(again.Outing(Long, Night, Eve));
        again.Welcome(PetLibrary.Get("cat"), Night.AddHours(2), Morning);
        for (var i = 0; i < 100; i++) again.Outing(Long, Night.AddHours(2), Morning);
        Assert.Equal(2 * PetOutings.MostADay, Entries(again, DiaryKind.Outing).Count);
    }

    [Fact]
    public void Outings_StayWithinTheMenu_TheCapAndTheFloor_AndCostNoFriendship()
    {
        foreach (var id in PetLibrary.BuiltInIds)
        {
            var design = PetLibrary.Get(id);
            var care = With(id);
            var pet = care.Of(id);
            var bond = pet.Bond;
            foreach (var snack in design.Menu) pet.Pantry[snack] = PetCare.MostSnacks - 1;
            var today = Eve;
            for (var i = 0; i < 300; i++)
            {
                (pet.Fed, pet.Watered, pet.Mood) = (PetCare.Least + 1, PetCare.Least + 1, PetCare.Least + 1);
                if (care.Outing(Long, Night, today = today.AddDays(1)) is { } told && told.Split(':') is { Length: 2 } parts)
                    Assert.Contains(Enum.Parse<Snack>(parts[1]), design.Menu);
                Assert.All(new[] { pet.Fed, pet.Watered, pet.Mood }, v => Assert.InRange(v, PetCare.Least, 100));
            }
            Assert.All(pet.Pantry, p => { Assert.Contains(p.Key, design.Menu); Assert.InRange(p.Value, 0, PetCare.MostSnacks); });
            Assert.Equal(bond, pet.Bond);
        }
    }
}
