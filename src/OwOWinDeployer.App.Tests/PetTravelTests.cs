using System.Text.Json;
using System.Text.Json.Nodes;
using OwOWinDeployer.App.Services.Infra;
using OwOWinDeployer.App.Services.Pets;
using OwOWinDeployer.App.Views.Pet;
using Xunit;

namespace OwOWinDeployer.App.Tests;

public sealed class PetTravelTests
{
    [Theory]
    [InlineData("owl")]
    [InlineData("budgie")]
    [InlineData("budgie-blue")]
    [InlineData("hamster")]
    [InlineData("cat")]
    public void EveryBuiltInHasAllTravelWordsWithinTheExistingLimits(string id)
    {
        var design = PetLibrary.FindBuiltIn(id)!;
        using var json = JsonDocument.Parse(design.Source);
        var root = json.RootElement;
        foreach (var language in new[] { "en", "zh", "de" })
        {
            foreach (var group in new[] { "carryLift", "carryEdge", "carryThrough", "carryDrop", "carryAgain", "wayClosed", "sendGo", "sendArrive", "callHurry", "callHome" })
            {
                var lines = root.GetProperty("lines").GetProperty(group).GetProperty(language);
                Assert.InRange(lines.GetArrayLength(), 2, 20);
                Assert.All(lines.EnumerateArray(), line => Assert.InRange(line.GetString()!.Length, 1, 80));
            }
            foreach (var topic in PetCrossingWords.Thoughts.Concat(Enum.GetValues<DiaryKind>().Where(k => k.ToString().StartsWith("Cross")).Select(PetCrossingDiary.Topic)))
                Assert.All(root.GetProperty("diary").GetProperty(topic).GetProperty(language).EnumerateArray(),
                    line => Assert.InRange(line.GetString()!.Length, 1, 200));
            Assert.Equal(root.GetProperty("lines").GetProperty("callHome").GetProperty(language).GetArrayLength(), design.CallHomeItems!.Length);
        }
    }

    [Fact]
    public void FallbackAlternatesAndSouvenirsFollowTheSelectedLine()
    {
        var source = JsonNode.Parse(PetLibrary.FindBuiltIn("owl")!.Source)!.AsObject();
        source.Remove("lines");
        source.Remove("diary");
        source.Remove("callHomeItems");
        var custom = PetDesign.Parse(source.ToJsonString());
        var lines = new PetLines(new Random(5)) { Design = custom };
        var first = lines.Travel("callHome");
        var second = lines.Travel("callHome");
        Assert.NotEmpty(first.Text);
        Assert.NotEqual(first.Text, second.Text);
        Assert.NotEqual(first.Item, second.Item);
        Assert.NotEmpty(custom.Diary("thoughtNewDesk"));
    }

    [Fact]
    public void DiaryCapsEachDayAndPersistsFirstsAndRapidCarryCounts()
    {
        var now = new DateTime(2026, 12, 28, 12, 0, 0, DateTimeKind.Utc);
        var pet = new PetRecord();
        var move = new PetMove(PetMoveReason.Carried, PetSide.Right);
        for (var i = 0; i < 10; i++)
        {
            Assert.Equal(i >= 3, PetCrossingDiary.Arrive(pet, null, move, "  A\u202E\n" + new string('B', 40), now.AddSeconds(i)));
            pet = JsonSerializer.Deserialize<PetRecord>(JsonSerializer.SerializeToUtf8Bytes(pet))!;
        }
        Assert.Equal(new[] { DiaryKind.CrossFirst, DiaryKind.CrossMany }, pet.Diary.Select(e => e.Kind));
        Assert.All(pet.Diary, e => Assert.Equal("A" + new string('B', 23), e.Detail));
        Assert.False(PetCrossingDiary.Arrive(pet, null, move, "Desk", now.AddDays(1)));
        Assert.Single(pet.Diary, e => e.Kind == DiaryKind.CrossFirst);
        Assert.Equal(DiaryKind.CrossCarried, pet.Diary.Last().Kind);
    }

    [Fact]
    public void CaptionSettingUsesTheSpareFlagAndRestoreMakesAnEdit()
    {
        var settings = new AppSettings { KeyWidgetTripNarration = true };
        var habits = PetHabits.Read(settings);
        var bytes = habits.Encode(writtenBySender: true);
        Assert.Equal(7, bytes.Length);
        Assert.Equal(96, bytes[0] & 96);
        Assert.Equal(habits, PetHabits.Decode(bytes));
        bytes[0] &= 63;
        var old = PetHabits.Decode(bytes);
        Assert.NotNull(old);
        Assert.False(old.Narration);
        old.Apply(settings);
        Assert.False(settings.KeyWidgetTripNarration);
        var saved = new JsonObject
        {
            [nameof(AppSettings.PetHabitRevision)] = JsonSerializer.SerializeToNode(new PetHabitRevision("A", "B", 3, "B")),
            [nameof(AppSettings.KeyWidgetTripNarration)] = false,
        };
        var restored = new JsonObject { [nameof(AppSettings.KeyWidgetTripNarration)] = true };
        PetHabits.RestoreRevision(restored, saved, otherComputer: true);
        Assert.Equal(new PetHabitRevision("A", "B", 4, "A"), restored[nameof(AppSettings.PetHabitRevision)]!.Deserialize<PetHabitRevision>());
    }

    [Fact]
    public void SceneSelectionKeepsCallsDistinctAndHonorsBothToggles()
    {
        var called = new PetMove(PetMoveReason.Asked, PetSide.Up, Called: true);
        Assert.Equal(called, PetMove.Read(called.Encode()));
        Assert.Equal("called", PetCrossingWords.NarrationGroup(called, PetCrosses.Fly, true, true));
        Assert.Equal("fly", PetCrossingWords.NarrationGroup(called, PetCrosses.Fly, true, false));
        Assert.Null(PetCrossingWords.NarrationGroup(called, PetCrosses.Fly, false, true));
        Assert.False(KeyWidgetWindow.AnimateCrossing(false, true, true, false));
        Assert.InRange(PetTripWindow.AskedSeconds(3.2, false, false), 3.8, 4);
        Assert.True(PetTripWindow.AskedSeconds(3.2, true, true) < 3.2);
        Assert.Equal(PetFace.Dizzy, PetTripWindow.CarryLanding(PetCrosses.Dig, 0.8).Face);
        Assert.Equal(0, PetTripWindow.CarryLanding(PetCrosses.Climb, 0.8).Tilt);
        var lines = new PetLines(new Random(5));
        Assert.NotEqual(lines.TravelVariant("turn", 2), lines.TravelVariant("turn", 2));
    }
}

public sealed partial class PetFollowTests
{
    [Fact]
    public void CrossingDiaryIsCommittedOnceAndTravelsBackWithThePet()
    {
        var pair = Start();
        var first = new AppSettings { KeyWidgetTripNarration = true };
        var second = new AppSettings();
        pair.A.Follow.UseHabits(first, () => { });
        pair.B.Follow.UseHabits(second, () => { });
        pair.Link.Drain();
        Assert.True(second.KeyWidgetTripNarration);
        Assert.True(pair.A.Follow.RequestMove(PetMoveReason.Asked));
        pair.Link.Drain();
        Assert.Single(pair.B.Care.AllDiary("owl"), e => e.Kind == DiaryKind.CrossFirst);
        Assert.True(pair.A.Follow.RequestMove(PetMoveReason.Asked));
        pair.Link.Drain();
        Assert.True(pair.A.Care.CanCare);
        Assert.Single(pair.A.Care.AllDiary("owl"), e => e.Kind == DiaryKind.CrossFirst);
    }
}
