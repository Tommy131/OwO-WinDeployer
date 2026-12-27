using System.IO;
using OwOWinDeployer.App.Services.Pets;
using OwOWinDeployer.App.ViewModels.Tools;
using Xunit;

namespace OwOWinDeployer.App.Tests;

/// <summary>#76: songs that a pet loves.</summary>
[Collection("Language")]
public class FavouriteSongTests
{
    private static readonly DateTime Noon = new(2026, 12, 27, 12, 0, 0, DateTimeKind.Utc);
    private static readonly DateOnly Day = new(2026, 12, 27);
    private const string Song = "Blue - Someone";

    private static PetDesign Pet(string id) => PetLibrary.Get(id);
    private static PetCare With(string id, string? file = null) { var care = new PetCare(file, new Random(1)); care.Welcome(Pet(id), Noon, Day); return care; }

    [Fact]
    public void EachPet_HasItsOwnSongs_AndTheyAreStillThereAfterARestart()
    {
        var folder = Directory.CreateTempSubdirectory("owo-songs-").FullName;
        try
        {
            var file = Path.Combine(folder, "pet-care.json");
            var care = With("owl", file);
            Assert.True(care.LoveSong("owl", Song, true, Noon));
            Assert.False(care.LoveSong("owl", " blue  -  SOMEONE ", true, Noon));   // the same one
            Assert.True(care.LoveSong("cat", "Red - Nobody", true, Noon));

            var again = new PetCare(file);
            Assert.True(again.LikesSong("owl", "blue - someone"));
            Assert.False(again.LikesSong("cat", Song));
            Assert.False(again.LikesSong("hamster", Song));
            Assert.False(again.LikesSong("owl", null));
            Assert.True(again.LoveSong("owl", Song, false, Noon));
            Assert.Empty(again.Of("owl").Songs);
            Assert.Single(again.Of("cat").Songs);
        }
        finally { Directory.Delete(folder, true); }
    }

    [Fact]
    public void AFavourite_CountsOnceADay_HoweverOftenItPlays()
    {
        var care = With("owl");
        var pet = care.Of("owl");
        care.HearFavourite(Song, Noon, Day);
        Assert.DoesNotContain(pet.Bonds, b => b.Cause == BondCause.Song);   // not one of its songs

        care.LoveSong("owl", Song, true, Noon);
        for (var i = 0; i < 20; i++) care.HearFavourite(Song, Noon.AddMinutes(4 * i), Day);
        Assert.Single(pet.Bonds, b => b.Cause == BondCause.Song);
        Assert.Equal(Song, Assert.Single(pet.Diary, d => d.Kind == DiaryKind.Song).Detail);
        care.HearFavourite(Song, Noon.AddDays(1), Day.AddDays(1));
        Assert.Equal(2, pet.Bonds.Count(b => b.Cause == BondCause.Song));
    }

    [Fact]
    public void TheList_HasALimit_AndLongNamesAreCut()
    {
        var care = With("owl");
        var title = new string('x', 500);
        Assert.True(care.LoveSong("owl", title, true, Noon));
        Assert.Equal(PetCare.MostSongLetters, care.Of("owl").Songs[0].Length);
        Assert.True(care.LikesSong("owl", title));
        for (var i = 0; i < 200; i++) care.LoveSong("owl", "Song " + i, true, Noon);
        Assert.Equal(PetCare.MostSongs, care.Of("owl").Songs.Count);
        Assert.False(care.LoveSong("owl", "  ", true, Noon));
    }

    [Fact]
    public void ThePage_ShowsTheNewestSongFirst()
    {
        var care = With("owl");
        var status = new PetStatus(Pet("owl"), care);
        Assert.False(status.HasSongs);
        care.LoveSong("owl", "One", true, Noon);
        care.LoveSong("owl", "Two", true, Noon);
        status.Update();
        Assert.Equal(new[] { "Two", "One" }, status.Songs);
    }
}
