using System.Text;
using System.Text.Json;
using OwOWinDeployer.App.Services.Pets;
using Xunit;

namespace OwOWinDeployer.App.Tests;

public sealed class PetChoiceSaveTests
{
    private const string Design = """
        { "format": 1, "id": "tiny-pet", "name": { "en": "Tiny" },
          "eyes": { "left": [82, 66], "size": 24, "lid": "#FFFFFF", "dark": "#000000" }, "arm": { "fill": "#112233" },
          "parts": { "body": [ { "oval": [110, 90, 100, 100], "fill": "#445566" } ], "pupils": [ { "oval": [82, 66, 10, 10], "fill": "#000000", "mirror": true } ] } }
        """;
    private static readonly DateOnly Day = new(2026, 12, 4);

    [Fact]
    public void FirstMeetingAndAnotherCopyOfTheSamePetKeepTheSimpleChoice()
    {
        var here = Save("owl", new PetRecord { Bond = 12 });
        var there = Save("cat", new PetRecord { MetOn = Day, Diary = [new(Day, DiaryKind.Met)] });
        Assert.False(PetChoiceSave.NeedsMultipleChoice(here, there));
        Assert.False(PetChoiceSave.NeedsMultipleChoice(here, Save("owl", new PetRecord { Bond = 70 })));
        Assert.True(PetChoiceSave.NeedsMultipleChoice(here, Save("cat", new PetRecord { Diary = [new(Day, DiaryKind.Musing)] })));
    }

    [Fact]
    public void ConflictUsesTheChosenDesignAndRecordAndKeepsTheLeadingHouseholdCounters()
    {
        var here = Save("tiny-pet", new PetRecord { Bond = 6, Songs = ["Here"], Pantry = { [Snack.Seeds] = 2 } }, Design);
        var there = Save("tiny-pet", new PetRecord { Bond = 20, Songs = ["There"], Pantry = { [Snack.Seeds] = 9 } },
            Design.Replace("#445566", "#CCDDFF"), days: 13);
        Assert.True(there.Entries["tiny-pet"].Progress.CompareTo(here.Entries["tiny-pet"].Progress) > 0);
        Assert.Same(there, PetChoiceSave.Ahead(here, there));
        var lead = Save("owl", new PetRecord { Bond = 80 }, days: 13);
        var files = new Dictionary<string, byte[]?>(lead.Files);
        lead.Household.Tasks = new DailyTaskState { Day = Day };
        files[PetBundle.Care] = JsonSerializer.SerializeToUtf8Bytes(lead.Household, PetCare.BundleJson);
        lead = new PetChoiceSave(files, "owl");
        var result = PetChoiceSave.Read(PetChoiceSave.Combine(lead,
            [(here, "tiny-pet"), (lead, "owl")], "tiny-pet", there));
        Assert.Equal(13, result.Household.DaysTogether);
        Assert.Equal(Day, result.Household.Tasks?.Day);
        Assert.Equal(2, result.Household.Pets.Count);
        Assert.Equal("tiny-pet", result.Household.Current);
        Assert.Equal(new[] { "Here" }, result.Household.Pets["tiny-pet"].Songs);
        Assert.Equal(2, result.Household.Pets["tiny-pet"].Pantry[Snack.Seeds]);
        Assert.Contains("#445566", PetBundle.DecodeText(result.Files[@"pets\tiny-pet.pet.json"]!));
        Assert.Throws<PetBundleException>(() => PetChoiceSave.Combine(lead, [], "tiny-pet"));
        Assert.Throws<PetBundleException>(() => PetChoiceSave.Combine(lead, [(here, "tiny-pet"), (there, "tiny-pet")], "tiny-pet"));
    }

    [Theory]
    [InlineData(true)]
    [InlineData(false)]
    public void CombinedSaveMustFitBothTransferLimits(bool bytes)
    {
        var here = WithArchivedDiary("owl", bytes ? 4 : 1024, bytes ? PetBundle.MaxSaveBytes : 2);
        var there = WithArchivedDiary("cat", bytes ? 5 : 1024, bytes ? PetBundle.MaxSaveBytes : 2);
        Assert.Equal(PetBundleProblem.TooLarge,
            Assert.Throws<PetBundleException>(() => PetChoiceSave.Combine(here, [(here, "owl"), (there, "cat")], "owl")).Reason);
    }

    private static PetChoiceSave WithArchivedDiary(string id, int count, int size)
    {
        var save = Save(id, new PetRecord { Bond = 12 });
        var files = new Dictionary<string, byte[]?>(save.Files, StringComparer.OrdinalIgnoreCase);
        var body = new byte[size];
        Array.Fill(body, (byte)' ');
        body[0] = (byte)'[';
        body[1] = (byte)']';
        for (var i = 0; i < count; i++) files[$@"pet-diary\{id}\{1900 + i / 12:0000}-{1 + i % 12:00}.json"] = body;
        return new(files, id);
    }

    private static PetChoiceSave Save(string id, PetRecord pet, string? design = null, int days = 1)
    {
        var household = new PetHousehold { Current = id, DaysTogether = days, Pets = { [id] = pet } };
        var files = new Dictionary<string, byte[]?>(StringComparer.OrdinalIgnoreCase)
        {
            [PetBundle.Care] = JsonSerializer.SerializeToUtf8Bytes(household, PetCare.BundleJson),
        };
        if (design != null) files[$@"pets\{id}.pet.json"] = Encoding.UTF8.GetBytes(design);
        return new(files, id);
    }
}
