using System.Text.Json;
using System.Windows.Media;
using OwOWinDeployer.App.Services.Infra;
using OwOWinDeployer.App.Services.Pets;
using OwOWinDeployer.App.ViewModels.Tools;
using OwOWinDeployer.App.Views.Pet;
using OwOWinDeployer.Core.I18n;
using Xunit;

namespace OwOWinDeployer.App.Tests;

[Collection("Language")]
public sealed class PetHomeTests
{
    private static readonly DateOnly Day = new(2026, 12, 1);
    private static readonly string[] Everybody = [.. PetLibrary.BuiltInIds, "my-pet-1"];
    private static DateTime At(int day, int hour = 20) => Day.AddDays(day).ToDateTime(new(hour, 0), DateTimeKind.Local).ToUniversalTime();
    private static PetCare With(string id, int day = 0)
    {
        var care = new PetCare(null, new Random(1));
        care.Welcome(PetLibrary.Get(id), At(day), Day.AddDays(day));
        return care;
    }
    private static void Live(PetCare care, int day, int hour = 20) => care.Spend(TimeSpan.FromMinutes(1), At(day, hour), Day.AddDays(day));
    private static PetHomeState Home(PetCare care, string id) => care.Of(id).Home!;

    [Fact]
    public void HomeIsEmptyOnTheFirstDay_AndOnePieceMovesInADay()
    {
        var care = With("owl");
        Live(care, 0);
        Assert.Empty(Home(care, "owl").Had);
        for (var i = 0; i < 40; i++) care.Greet(At(0), Day);
        Assert.Empty(Home(care, "owl").Had);

        Live(care, 1);
        Live(care, 1, 22);
        Assert.Equal("lamp", Assert.Single(Home(care, "owl").Had).Key);
        Home(care, "owl").Found.UnionWith(["maps", "pinecone"]);
        Live(care, 1, 23);
        Assert.Single(Home(care, "owl").Had);
        Live(care, 2);
        Assert.Equal(2, Home(care, "owl").Had.Count);
        Live(care, 3);
        Assert.Equal(3, Home(care, "owl").Had.Count);
        Live(care, 4);
        Assert.Equal(3, Home(care, "owl").Had.Count);
        Assert.Equal(3, care.Of("owl").Diary.Count(d => d.Kind == DiaryKind.HomePiece));
    }

    [Fact]
    public void ClockThatIsSetBack_BringsNothing()
    {
        var care = With("owl");
        Live(care, 5);
        Home(care, "owl").Found.UnionWith(["maps", "pinecone"]);
        Assert.Single(Home(care, "owl").Had);
        for (var day = 4; day >= 1; day--) Live(care, day);
        Assert.Single(Home(care, "owl").Had);
    }

    [Fact]
    public void SaveFromBefore_CountsTheEarlierDays_ButStartsEmpty()
    {
        var care = With("cat");
        var pet = care.Of("cat");
        pet.Home = null;
        pet.Diary.Clear();
        pet.Bonds.Clear();
        for (var i = 1; i <= 9; i++) pet.Diary.Add(new(Day.AddDays(-i), DiaryKind.Musing, "x"));
        pet.BondDaySums[Day.AddDays(-20).ToString("yyyy-MM-dd")] = 2;
        Live(care, 0);
        Assert.Equal(11, Home(care, "cat").Days.Count);
        Assert.Equal("blanket", Assert.Single(Home(care, "cat").Had).Key);
        Live(care, 1);
        Assert.Equal(["blanket", "teaser"], Home(care, "cat").Had.Keys);
    }

    [Fact]
    public void Habits_CountOnlyForWhoHasThem_AfterAPause_AndDailyOnesOnceADay()
    {
        var care = With("budgie");
        for (var i = 0; i < 100; i++) care.Practise("dance", At(0).AddMinutes(i), Day);
        Assert.Single(Home(care, "budgie").HabitDays["dance"]);
        care.Practise("nap", At(0), Day);
        Assert.False(Home(care, "budgie").Counts.ContainsKey("nap"));

        var cat = With("cat");
        for (var i = 0; i < 60; i++) cat.Practise("nap", At(0).AddMinutes(i), Day);
        Assert.Equal(2, Home(cat, "cat").Counts["nap"]);
        cat.Practise("nap", At(0).AddHours(-3), Day);
        Assert.Equal(3, Home(cat, "cat").Counts["nap"]);
        for (var i = 1; i < 60; i++) cat.Practise("nap", At(i), Day.AddDays(i));
        Assert.Equal(10, Home(cat, "cat").Counts["nap"]);
    }

    [Fact]
    public void Friends_GiveSomethingAfterThreeDays_AndAreNotShownToAPetAlone()
    {
        var care = With("owl");
        Assert.DoesNotContain(care.HomePieces("owl"), p => p.From == HomeSource.Friend);
        for (var day = 0; day < 6; day++)
        {
            care.Welcome(PetLibrary.Get("cat"), At(day, 10), Day.AddDays(day));
            care.Welcome(PetLibrary.Get("owl"), At(day, 11), Day.AddDays(day));
            Live(care, day);
        }
        Assert.Contains(care.HomePieces("owl"), p => p.From == HomeSource.Friend);
        Assert.Equal(PetHomes.FriendDays, Home(care, "owl").Friends["cat"].Count);
        Assert.Contains("gift-cat", Home(care, "owl").Had.Keys);
        Assert.Contains("gift-owl", Home(care, "cat").Had.Keys);
        Assert.DoesNotContain("gift-owl", Home(care, "owl").Had.Keys);
    }

    [Fact]
    public void EverythingFitsIntoTheSave()
    {
        var care = With("hamster");
        for (var day = 0; day < 90; day++) { care.Practise("stretch", At(day), Day.AddDays(day)); Live(care, day); }
        var home = Home(care, "hamster");
        Assert.Equal(PetHomes.MostDays, home.Days.Count);
        Assert.Equal(["bed", "mushroom", "wheel", "acorns"], PetHomes.Of("hamster").Where(p => p.From == HomeSource.Days && home.Had.ContainsKey(p.Key)).Select(p => p.Key));
        Assert.Contains("ladder", home.Had.Keys);
        var read = JsonSerializer.Deserialize<PetHousehold>(JsonSerializer.Serialize(care.Household, PetCare.BundleJson), PetCare.BundleJson)!.Pets["hamster"].Home!;
        Assert.Equal(home.Had, read.Had);
        Assert.Equal(home.Days, read.Days);
        Assert.Equal(home.Counts, read.Counts);
    }

    [Fact]
    public void EveryPieceHasAPictureAndWordsInEveryLanguage()
    {
        var before = Localizer.Current;
        try
        {
            foreach (var language in new[] { "zh", "en", "de" })
            {
                Localizer.SetLanguage(language);
                foreach (var pet in Everybody)
                {
                    Assert.DoesNotContain("pets.home", PetHomes.TitleOf(pet));
                    foreach (var piece in PetHomes.Of(pet))
                    {
                        Assert.True(PetHomeArt.Of(pet).Has(piece.Key), pet + piece.Key);
                        Assert.DoesNotContain("pets.home", PetHomes.NameOf(pet, piece.Key));
                    }
                }
                var care = With("owl");
                foreach (var pet in Everybody)
                {
                    var design = PetLibrary.Get(pet);
                    var had = care.Of(design.Id).Home = new();
                    foreach (var all in new[] { false, true })
                    {
                        if (all) foreach (var piece in PetHomes.Of(design.Id)) had.Had[piece.Key] = Day;
                        Assert.All(new PetHomeViewModel(design, care, [], false, Colors.Gray).Rows, r => Assert.DoesNotContain("pets.home", r.Spoken));
                    }
                }
            }
        }
        finally { Localizer.SetLanguage(before); }
    }

    [Fact]
    public void Pictures_StayInTheirField_AndMoveOnlyWhatMoves() => Sta.Run(() =>
    {
        foreach (var pet in Everybody)
            foreach (var dark in new[] { false, true })
            {
                var motions = new List<PetHomeMotion>();
                var (art, design) = (PetHomeArt.Of(pet), PetLibrary.Get("owl"));
                var empty = art.Draw(design, [], dark);
                var full = art.Draw(design, PetHomes.Of(pet).Select(p => p.Key), dark, motions);
                var field = PetHomeArt.Field;
                field.Inflate(12, 12);          // the soft light of a lamp may reach over the edge
                Assert.True(field.Contains(full.Bounds), $"{pet}: {full.Bounds}");
                Assert.True(full.Children.Count > empty.Children.Count);
                Assert.All(motions, m => Assert.True(m.Seconds > 0));
                foreach (var piece in PetHomes.Of(pet)) Assert.False(art.DrawPiece(design, piece.Key, dark).Bounds.IsEmpty, pet + piece.Key);
            }
        Assert.Empty(PetHomeArt.Of("owl").DrawPiece(PetLibrary.Get("owl"), "unknown", false).Children);
    });

    [Fact]
    public void PetOnTheDesktop_IsNotShownInItsHome()
    {
        var care = With("cat");
        var saved = SettingsStore.Load();
        var kept = (saved.KeyWidgetNoticeAccepted, saved.ShowKeyWidget, saved.KeyWidgetShowPet);
        (saved.KeyWidgetNoticeAccepted, saved.ShowKeyWidget, saved.KeyWidgetShowPet) = (true, true, true);
        SettingsStore.Save(saved);
        using var settings = new ViewModels.Shell.SettingsViewModel();
        var vm = new PetsViewModel(care) { Settings = settings };
        var current = vm.Mine.ToList().FindIndex(c => c.IsCurrent);
        Assert.Equal(vm.Mine.Count, vm.Homes.Count);
        Assert.Equal(PetPlace.Desk, vm.Homes[current].Place);
        Assert.All(vm.Homes.Where((_, i) => i != current), h => Assert.Equal(PetPlace.Home, h.Place));
        vm.PickedIndex = current;
        Assert.False(vm.IsAtHome);
        settings.KeyWidgetShowPet = false;
        Assert.True(vm.IsAtHome);
        Assert.Equal(PetPlace.Home, vm.Homes[current].Place);
        saved = SettingsStore.Load();
        (saved.KeyWidgetNoticeAccepted, saved.ShowKeyWidget, saved.KeyWidgetShowPet) = kept;
        SettingsStore.Save(saved);
    }
}
