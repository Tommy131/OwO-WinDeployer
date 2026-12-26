using System.Text.Json;
using System.Text.Json.Serialization;
using OwOWinDeployer.App.Services.Infra;
using OwOWinDeployer.App.Services.Pets;
using Xunit;

namespace OwOWinDeployer.App.Tests;

public sealed class DataFileTests : IDisposable
{
    public enum Kind { One, Two }
    public sealed class Entry { public string Name { get; set; } = ""; public int Port { get; set; } = 21; public Kind Kind { get; set; } }
    public sealed class Config
    {
        public string Title { get; set; } = "default";
        public string? Note { get; set; }
        public int Size { get; set; } = 5;
        public List<Entry> Items { get; set; } = new();
        public Dictionary<string, Entry> ById { get; set; } = new();
    }

    private static readonly JsonSerializerOptions Options = new() { Converters = { new JsonStringEnumConverter() } };
    private readonly string _folder = Path.Combine(Path.GetTempPath(), "owo-data-" + Guid.NewGuid().ToString("N"));
    private string File_ => Path.Combine(_folder, "config.json");

    public DataFileTests() => Directory.CreateDirectory(_folder);
    public void Dispose() => Directory.Delete(_folder, true);

    private Config Read(string text) { File.WriteAllText(File_, text); return DataFile.Read<Config>(File_, Options)!; }
    private string[] Copies() => Directory.GetFiles(_folder, "*.broken-*");

    [Fact]
    public void AGoodFile_IsReadAsItIs()
    {
        var read = Read("""{ "Title": "mine", "Note": null, "Size": 9, "Items": [ { "Name": "a", "Kind": "Two" } ] }""");
        Assert.Equal(("mine", null, 9, Kind.Two), (read.Title, read.Note, read.Size, read.Items.Single().Kind));
        Assert.Empty(Copies());
        Assert.Null(DataFile.Read<Config>(Path.Combine(_folder, "missing.json"), Options));
    }

    [Fact]
    public void OneBadValue_CostsOnlyThatValue()
    {
        const string text = """{ "Title": "mine", "Size": "big", "Items": null, "ById": { "my-pet.1": { "Name": "x", "Port": [] }, "it's": { "Kind": "Three" }, "good": { "Port": 5 } } }""";
        var read = Read(text);
        Assert.Equal(("mine", 5), (read.Title, read.Size));
        Assert.Empty(read.Items);
        Assert.Equal(("x", 21), (read.ById["my-pet.1"].Name, read.ById["my-pet.1"].Port));
        Assert.Equal(Kind.One, read.ById["it's"].Kind);
        Assert.Equal(5, read.ById["good"].Port);
        Assert.Equal(text, File.ReadAllText(Assert.Single(Copies())));
        // The next start finds the same damage and needs no second copy.
        DataFile.Read<Config>(File_, Options);
        Assert.Single(Copies());
    }

    [Fact]
    public void ABadEntryOfAList_GoesAsAWhole()
        => Assert.Equal(new[] { "a", "d" }, Read("""{ "Items": [ { "Name": "a" }, { "Name": "b", "Port": "x" }, null, { "Name": "c", "Kind": "Three" }, { "Name": "d" } ] }""").Items.Select(i => i.Name));

    [Theory]
    [InlineData("")]
    [InlineData("{ broken")]
    [InlineData("[1, 2]")]
    [InlineData("null")]
    public void AFileWithNothingToUse_IsKeptAside(string text)
    {
        File.WriteAllText(File_, text);
        Assert.Null(DataFile.Read<Config>(File_, Options));
        Assert.Equal(text, File.ReadAllText(Assert.Single(Copies())));
    }

    [Fact]
    public void AFileInUse_IsNotOverwritten()
    {
        File.WriteAllText(File_, """{ "Title": "mine" }""");
        using (new FileStream(File_, FileMode.Open, FileAccess.Read, FileShare.None))
        {
            Assert.Null(DataFile.Read<Config>(File_, Options));
            Assert.False(DataFile.CanWrite(File_));
        }
        Assert.False(DataFile.Write(File_, new Config(), Options));
        Assert.Equal("mine", DataFile.Read<Config>(File_, Options)!.Title);
        Assert.True(DataFile.Write(File_, new Config { Title = "new" }, Options));
        Assert.Equal("new", DataFile.Read<Config>(File_, Options)!.Title);
        Assert.Empty(Copies());
    }

    // ── the pets ──
    private static readonly DateTime Noon = new(2026, 7, 1, 12, 0, 0, DateTimeKind.Utc);
    private static readonly DateOnly Day = new(2026, 7, 1);
    private string PetFile => Path.Combine(_folder, "pet-care.json");
    private string Backups => Path.Combine(_folder, "pet-backups");

    private PetCare Saved()
    {
        var care = new PetCare(PetFile, new Random(1));
        care.Welcome(PetLibrary.Get("cat"), Noon, Day);
        care.Welcome(PetLibrary.Get("budgie-blue"), Noon, Day);
        care.Of("cat").Bond = 123;
        care.Of("budgie-blue").Bond = 45;
        care.Of("budgie-blue").Pantry = new() { [Snack.Seeds] = 3, [Snack.Berry] = 5 };
        care.Save();
        return care;
    }

    [Fact]
    public void Pets_OneBadValue_LeavesEverythingElse()
    {
        Saved();
        var text = File.ReadAllText(PetFile);
        var start = text.IndexOf("\"budgie-blue\": {", StringComparison.Ordinal);
        File.WriteAllText(PetFile, text[..start] + text[start..].Replace("\"Seeds\": 3", "\"Lasagna\": 3").Replace("\"Bond\": 45", "\"Bond\": \"?\"").Replace("\"Needs\": []", "\"Needs\": null"));
        var care = new PetCare(PetFile);
        Assert.Equal(123, care.Of("cat").Bond);
        Assert.Equal(0, care.Of("budgie-blue").Bond);
        Assert.Equal(5, care.Left("budgie-blue", Snack.Berry));
        Assert.Equal(PetTroubleKind.Partly, care.Household.Trouble!.Kind);
        Assert.Equal(3, care.Household.Trouble.Items);
        Assert.True(File.Exists(care.Household.Trouble.File));

        // The unknown food stays in the file, is not reported again, and nothing is lost by saving.
        care.DismissTrouble();
        care = new PetCare(PetFile);
        Assert.Null(care.Household.Trouble);
        Assert.Contains("Lasagna", File.ReadAllText(PetFile));
        Assert.Equal(5, care.Left("budgie-blue", Snack.Berry));
    }

    [Fact]
    public void Pets_WhatALaterVersionWrote_StaysInTheFile()
    {
        Saved();
        File.WriteAllText(PetFile, File.ReadAllText(PetFile).Replace("\"DaysTogether\"", "\"Weather\": { \"Rain\": [1, 2] }, \"DaysTogether\"").Replace("\"Bond\": 123", "\"Bond\": 123, \"Level\": 7"));
        var care = new PetCare(PetFile);
        Assert.Null(care.Household.Trouble);
        care.Of("cat").Bond = 124;
        care.Save();
        using var file = JsonDocument.Parse(File.ReadAllText(PetFile));
        Assert.Equal(2, file.RootElement.GetProperty("Weather").GetProperty("Rain").GetArrayLength());
        Assert.Equal(7, file.RootElement.GetProperty("Pets").GetProperty("cat").GetProperty("Level").GetInt32());
        Assert.Equal(124, file.RootElement.GetProperty("Pets").GetProperty("cat").GetProperty("Bond").GetDouble());
    }

    [Fact]
    public void Pets_AnUnreadableDiaryEntry_ComesBackOnceItIsKnown()
    {
        Saved();
        var entries = new PetCare(PetFile).Of("cat").Diary.Count;
        var node = System.Text.Json.Nodes.JsonNode.Parse(File.ReadAllText(PetFile))!;
        node["Pets"]!["cat"]!["Diary"]!.AsArray().Add(System.Text.Json.Nodes.JsonNode.Parse("""{ "Day": "2026-06-01", "Kind": "Dreamt", "Detail": "fish" }"""));
        File.WriteAllText(PetFile, node.ToJsonString());
        var care = new PetCare(PetFile);
        Assert.Equal(entries, care.Of("cat").Diary.Count);
        care.Save();
        Assert.Contains("Dreamt", File.ReadAllText(PetFile));
        // As if the next version knew the word.
        File.WriteAllText(PetFile, File.ReadAllText(PetFile).Replace("Dreamt", "Hungry"));
        care = new PetCare(PetFile);
        Assert.Equal(new DiaryEntry(new(2026, 6, 1), DiaryKind.Hungry, "fish"), care.Of("cat").Diary[0]);
        Assert.Null(care.Household.Kept);
    }

    [Fact]
    public void Pets_ABackupTakesTheirPlace_WhenNothingCanBeRead()
    {
        Saved();
        if (Directory.Exists(Backups)) Directory.Delete(Backups, true);   // from before it had a friend
        new PetCare(PetFile).Save();
        Assert.Single(Directory.GetFiles(Backups));
        File.WriteAllText(PetFile, "\0\0\0");
        var care = new PetCare(PetFile);
        Assert.Equal(123, care.Of("cat").Bond);
        Assert.Equal((PetTroubleKind.Backup, DateOnly.FromDateTime(DateTime.Now)), (care.Household.Trouble!.Kind, care.Household.Trouble.Backup));
        care.Save();
        Assert.Equal(123, new PetCare(PetFile).Of("cat").Bond);
    }

    [Fact]
    public void Pets_KeepsSevenBackups_AndNeverADamagedOne()
    {
        Directory.CreateDirectory(Backups);
        for (var d = 1; d <= 9; d++) File.WriteAllText(Path.Combine(Backups, $"pet-care-2026-01-{d:00}.json"), "{}");
        File.WriteAllText(PetFile, "{ broken");
        var care = new PetCare(PetFile);
        care.Save();
        Assert.Equal(9, Directory.GetFiles(Backups).Length);
        care.Save();
        var left = Directory.GetFiles(Backups).Select(Path.GetFileName).Order().ToList();
        Assert.Equal(7, left.Count);
        Assert.Equal("pet-care-2026-01-04.json", left[0]);
        Assert.DoesNotContain(Directory.GetFiles(Backups), f => File.ReadAllText(f) == "{ broken");
    }

    [Fact]
    public void Pets_WhileTheFileIsInUse_NothingIsSaved_AndItIsPickedUpLater()
    {
        Saved();
        PetCare care;
        using (new FileStream(PetFile, FileMode.Open, FileAccess.Read, FileShare.None))
        {
            care = new PetCare(PetFile);
            Assert.True(care.IsWaiting);
            care.Of("cat").Bond = 1;
            care.Save();
        }
        care.Save();
        Assert.False(care.IsWaiting);
        Assert.Equal(123, care.Of("cat").Bond);
        Assert.Equal(123, new PetCare(PetFile).Of("cat").Bond);
    }
}
