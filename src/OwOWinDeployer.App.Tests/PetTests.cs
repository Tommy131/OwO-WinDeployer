using System.Runtime.CompilerServices;
using System.Text.Json;
using OwOWinDeployer.App.Services.Infra;
using OwOWinDeployer.App.Services.Pets;
using OwOWinDeployer.App.Views.Pet;
using Xunit;

namespace OwOWinDeployer.App.Tests;

[Collection("Language")]
public class PetTests
{
    private static readonly string Root = Path.GetFullPath(Path.Combine(Path.GetDirectoryName(Here())!, "..", ".."));

    private const string Small = """
        { "format": 1, "id": "tiny-pet", "name": { "en": "Tiny" },
          "eyes": { "left": [82, 66], "size": 24, "lid": "#FFFFFF", "dark": "#000000" }, "arm": { "fill": "#112233" },
          "parts": { "body": [ { "oval": [110, 90, 100, 100], "fill": "#445566" } ], "pupils": [ { "oval": [82, 66, 10, 10], "fill": "#000000", "mirror": true } ] } }
        """;

    [Fact]
    public void BuiltInPets_AreComplete_AndSpeakAllLanguages()
    {
        foreach (var id in PetLibrary.BuiltInIds)
        {
            var pet = PetLibrary.Get(id);
            Assert.Equal(id, pet.Id);
            Assert.All(new[] { "zh", "en", "de" }, l => Assert.True(pet.Speaks(l), $"{id} {l}"));
            foreach (var part in new[] { PetPart.Body, PetPart.Pupils, PetPart.Mouth, PetPart.MouthOpen, PetPart.Cheeks, PetPart.Foot }) Assert.NotEmpty(pet[part]);
        }
        Assert.Equal(new[] { "owl", "budgie", "budgie-blue" }, PetLibrary.BuiltInIds.Where(id => PetLibrary.Get(id).Flies));
        Assert.Equal("owl", PetLibrary.Get("no-such-pet").Id);
        Assert.Equal("owl", new AppSettings().KeyWidgetPet);
    }

    [Fact]
    public void EveryBuiltInPet_HasACharacterOfItsOwn()
    {
        var pets = PetLibrary.BuiltInIds.Select(PetLibrary.Get).ToList();
        var before = OwOWinDeployer.Core.I18n.Localizer.Current;
        try
        {
            foreach (var language in new[] { "zh", "en", "de" })
            {
                OwOWinDeployer.Core.I18n.Localizer.SetLanguage(language);
                var all = pets.SelectMany(p => PetDesign.Occasions.SelectMany(o => p.Lines(o).Select(l => (p.Id, o, l)))).ToList();
                foreach (var pet in pets)
                {
                    Assert.NotEqual("", pet.About);
                    Assert.All(PetDesign.Occasions, o => Assert.True(pet.Lines(o).Count >= 2, $"{language} {pet.Id} {o}"));
                }
                Assert.Equal(all.Count, all.Select(x => (x.Id, x.l)).Distinct().Count());
                // Nobody borrows a line from somebody else.
                Assert.Equal(all.Count, all.Select(x => x.l).Distinct().Count());
                var lines = new PetLines(new Random(1)) { Design = pets[^1] };
                Assert.All(Enumerable.Range(0, 30), _ => Assert.Contains(lines.Pick("hello"), pets[^1].Lines("hello")));
            }
        }
        finally { OwOWinDeployer.Core.I18n.Localizer.SetLanguage(before); }
        Assert.Equal(pets.Count, pets.Select(p => p.Temper).Distinct().Count());
        Assert.Equal(pets.Count, pets.Select(p => p.Farewell).Distinct().Count());
        Assert.Equal(Farewell.Wave, PetDesign.Parse(Small).Farewell);
        Assert.Equal(PetDesign.Antics.Length, PetActs.Antics.Length);
    }

    [Fact]
    public void Character_ChangesWhatAPetDoes()
    {
        int Clicks(string id)
        {
            var pokes = new PokeRhythm { Patience = PetLibrary.Get(id).Temper.Patience };
            var at = new DateTime(2026, 1, 1, 0, 0, 0, DateTimeKind.Utc);
            for (var n = 1; ; n++) if (pokes.At(at = at.AddSeconds(0.3), false, false) == Poke.Annoyed) return n;
        }
        Assert.True(Clicks("cat") < Clicks("budgie") && Clicks("budgie") < Clicks("owl"));

        double Naps(string id) => Enumerable.Range(0, 60).Average(seed =>
        {
            var plan = new IdlePlan(new Random(seed)) { Sleepy = PetLibrary.Get(id).Temper.Sleepy };
            return Enumerable.Range(60, 140).Count(s => plan.At(TimeSpan.FromSeconds(s), true) == Doing.Asleep);
        });
        Assert.True(Naps("cat") > 1.5 * Naps("budgie"));

        var random = new Random(4);
        var chosen = Enumerable.Range(0, 300).Select(_ => PetActs.Antic(PetLibrary.Get("cat"), random)).ToList();
        Assert.True(chosen.Count(a => a == PetActs.Yawn || a == PetActs.StretchOut) > 200);
        Assert.Equal(PetDesign.Antics.Length, chosen.Distinct().Count());
    }

    [Fact]
    public void ASmallFile_IsEnough_AndMirrorDrawsTheOtherSide()
    {
        var pet = PetDesign.Parse(Small);
        Assert.Equal(2, pet[PetPart.Pupils].Count);
        Assert.Equal(new System.Windows.Point(138, 66), pet.RightEye);
        Assert.Equal(new System.Windows.Point(56, 106), pet.Shoulder);
        // The arms of a small bird start on its body.
        var bird = PetLibrary.Get("budgie");
        Assert.True(bird[PetPart.Body][0].Outline.FillContains(bird.Shoulder));
        Assert.Equal(138, pet[PetPart.Pupils][1].Outline.Bounds.X + 5, 3);
    }

    [Theory]
    [InlineData("\"tiny-pet\"", "\"../evil\"", "id")]
    [InlineData("\"tiny-pet\"", "\"UPPER\"", "id")]
    [InlineData("\"format\": 1", "\"format\": 2", "format")]
    [InlineData("#445566", "red", "color")]
    [InlineData("[110, 90, 100, 100]", "[110, 90, 9e5, 100]", "value")]
    [InlineData("[110, 90, 100, 100]", "[110, 90, 900, 100]", "outside")]
    [InlineData("[110, 90, 100, 100]", "[110, 90]", "value")]
    [InlineData("\"oval\": [110, 90, 100, 100]", "\"path\": \"M 1,1 nonsense\"", "path")]
    [InlineData("\"body\"", "\"wheels\"", "unknownPart")]
    [InlineData("\"body\"", "\"3\"", "unknownPart")]
    [InlineData("\"size\": 24", "\"size\": \"big\"", "value")]
    [InlineData("\"eyes\"", "\"ears\"", "missing")]
    [InlineData("\"arm\"", "\"temper\": { \"chatty\": 9 }, \"arm\"", "value")]
    [InlineData("\"arm\"", "\"temper\": { \"likes\": [\"homework\"] }, \"arm\"", "value")]
    [InlineData("\"arm\"", "\"lines\": { \"party\": {} }, \"arm\"", "unknownLines")]
    [InlineData("\"arm\"", "\"menu\": [\"fish\", \"can\"], \"arm\"", "value")]
    [InlineData("\"arm\"", "\"menu\": [\"fish\", \"can\", \"fish\"], \"arm\"", "value")]
    [InlineData("\"arm\"", "\"menu\": [\"fish\", \"can\", \"water\"], \"arm\"", "value")]
    [InlineData("\"arm\"", "\"menu\": [\"fish\", \"can\", \"shrimp\"], \"tastes\": { \"loves\": [\"seeds\"] }, \"arm\"", "value")]
    [InlineData("\"arm\"", "\"tastes\": { \"loves\": [\"homework\"] }, \"arm\"", "value")]
    [InlineData("\"arm\"", "\"tastes\": { \"loves\": [\"water\"] }, \"arm\"", "value")]
    [InlineData("\"arm\"", "\"tastes\": { \"loves\": [\"corn\"], \"dislikes\": [\"corn\"] }, \"arm\"", "value")]
    [InlineData("\"arm\"", "\"farewell\": \"explode\", \"arm\"", "value")]
    [InlineData("\"arm\"", "\"farewell\": \"asleep\", \"arm\"", "value")]
    [InlineData("\"arm\"", "\"diary\": { \"homework\": {} }, \"arm\"", "value")]
    [InlineData("\"Tiny\"", "\"line\\nbreak\"", "value")]
    [InlineData("{ \"format\"", "\"format\"", "json")]
    public void BadFiles_AreRefusedWithAReason(string from, string to, string reason)
    {
        Assert.Contains(from, Small);
        var e = Assert.Throws<PetDesignException>(() => PetDesign.Parse(Small.Replace(from, to)));
        Assert.Equal(reason, e.Reason);
        Assert.DoesNotContain("pets.err", e.Message);
    }

    [Fact]
    public void HugeFiles_AreRefused()
    {
        Assert.Equal("tooBig", Assert.Throws<PetDesignException>(() => PetDesign.Parse(Small + new string(' ', PetDesign.MaxFileBytes))).Reason);
        var many = string.Join(",", Enumerable.Repeat("{ \"oval\": [110, 90, 10, 10] }", 200));
        Assert.Equal("tooMany", Assert.Throws<PetDesignException>(() => PetDesign.Parse(Small.Replace("{ \"oval\": [110, 90, 100, 100], \"fill\": \"#445566\" }", many))).Reason);
    }

    [Fact]
    public void Library_InstallsReplacesCopiesAndReportsProblems()
    {
        var folder = Path.Combine(Path.GetTempPath(), "owo-pets-" + Guid.NewGuid().ToString("N"));
        var before = PetLibrary.Folder;
        PetLibrary.Use(folder);
        try
        {
            Assert.Equal(PetLibrary.BuiltInIds, PetLibrary.Pets.Select(p => p.Design.Id));
            PetLibrary.Install(PetDesign.Parse(Small));
            PetLibrary.Install(PetDesign.Parse(Small.Replace("Tiny", "Other")));
            Assert.Equal("Other", PetLibrary.Get("tiny-pet").Name);
            Assert.Equal(PetLibrary.BuiltInIds.Length + 1, PetLibrary.Pets.Count);
            Assert.Throws<PetDesignException>(() => PetLibrary.Install(PetLibrary.Get("cat")));

            var copy = PetDesign.Load(PetLibrary.SaveAsTemplate(PetLibrary.Get("cat")));
            Assert.Matches("^my-pet-1-[a-z0-9]{4}$", copy.Id);
            Assert.Equal(PetLibrary.Get("cat")[PetPart.Body].Count, copy[PetPart.Body].Count);
            Assert.NotEqual(PetLibrary.Get("cat").Name, copy.Name);
            Assert.Matches("my-pet-2-[a-z0-9]{4}\\.pet\\.json$", PetLibrary.SaveAsTemplate(copy));

            // The replaced one was kept, and a file that cannot be loaded counts as somebody's work too.
            Assert.Equal(Small, File.ReadAllText(Assert.Single(Directory.GetFiles(Path.Combine(folder, "replaced")))));
            Assert.False(PetLibrary.Clashes(PetLibrary.Get("tiny-pet")));
            var damaged = Path.Combine(folder, "by-hand.pet.json");
            File.WriteAllText(damaged, Small.Replace("tiny-pet", "hand-pet") + "!");
            var newcomer = PetDesign.Parse(Small.Replace("tiny-pet", "hand-pet"));
            Assert.True(PetLibrary.Clashes(newcomer));
            var beside = PetLibrary.InstallBeside(newcomer);
            Assert.Matches("^hand-pet-[a-z0-9]{4}$", beside.Id);
            Assert.True(File.Exists(damaged));
            Assert.Contains(PetLibrary.Pets, p => p.Design.Id == beside.Id);
            File.Delete(damaged);

            File.WriteAllText(Path.Combine(folder, "broken.pet.json"), "{");
            File.WriteAllText(Path.Combine(folder, "false-cat.pet.json"), Small.Replace("tiny-pet", "cat"));
            PetLibrary.Reload();
            Assert.Equal(2, PetLibrary.Problems.Count);
            Assert.Equal(2, PetLibrary.BrokenFiles.Count);
            Assert.Equal("owl", PetLibrary.Pets[0].Design.Id);
            PetLibrary.Remove(PetLibrary.Pets.First(p => p.Design.Id == "tiny-pet"));
            Assert.DoesNotContain(PetLibrary.Pets, p => p.Design.Id == "tiny-pet");
        }
        finally { PetLibrary.Use(before); Directory.Delete(folder, true); }
    }

    [Fact]
    public async Task Community_SkipsWhatItCannotTrust()
    {
        var files = new Dictionary<string, string>
        {
            ["index.json"] = """{ "format": 1, "pets": [ "tiny-pet.pet.json", "../../evil.pet.json", "http://x/y.pet.json", "other.txt", "broken.pet.json", "wrong-name.pet.json", "cat.pet.json" ] }""",
            ["tiny-pet.pet.json"] = Small, ["broken.pet.json"] = "{", ["wrong-name.pet.json"] = Small, ["cat.pet.json"] = Small.Replace("tiny-pet", "cat"),
        };
        var asked = new List<string>();
        var pets = await PetCommunity.LoadAsync(f => { lock (asked) asked.Add(f); return Task.FromResult(files[f]); });
        Assert.Equal("tiny-pet", Assert.Single(pets).Id);
        Assert.DoesNotContain(asked, f => f.Contains('/'));
    }

    [Theory]
    [InlineData("Desktop-Pet.md")]
    [InlineData("Desktop-Pet-zh.md")]
    public void Guide_ShowsAWorkingExample_AndNamesEverything(string file)
    {
        var guide = File.ReadAllText(Path.Combine(Root, "docs", "wiki", file));
        Assert.Equal("my-pet", PetDesign.Parse(guide.Split("```json")[1].Split("```")[0]).Id);
        foreach (var name in Enum.GetNames<PetPart>().Select(JsonNamingPolicy.CamelCase.ConvertName).Concat(PetDesign.Occasions).Concat(PetDesign.DiaryTopics).Concat(Snacks.Food.Select(s => JsonNamingPolicy.CamelCase.ConvertName(s.ToString()))).Concat(PetDesign.Farewells.Select(w => JsonNamingPolicy.CamelCase.ConvertName(w.ToString())))) Assert.Contains($"`{name}`", guide);
    }

    /// <summary>Runs for every pull request that touches <c>pets/</c>.</summary>
    [Fact]
    public void ContributedPets_AreValidAndListed()
    {
        var folder = Path.Combine(Root, "pets");
        var listed = PetCommunity.ReadIndex(File.ReadAllText(Path.Combine(folder, "index.json")));
        using var index = JsonDocument.Parse(File.ReadAllText(Path.Combine(folder, "index.json")));
        Assert.Equal(index.RootElement.GetProperty("pets").GetArrayLength(), listed.Count);
        Assert.Equal(Directory.EnumerateFiles(folder, "*.pet.json").Select(Path.GetFileName).Order(), listed.Order());
        foreach (var file in listed)
        {
            var pet = PetDesign.Load(Path.Combine(folder, file));
            Assert.Equal(file, pet.Id + ".pet.json");
            Assert.False(PetLibrary.IsBuiltInId(pet.Id), file);
            Assert.True(pet.Author.Length > 0 && pet.License.Length > 0, $"{file}: author and license are needed");
        }
    }

    [Fact]
    public void Dancing_MovesOnTheBeat_WithoutJumps()
    {
        foreach (var energy in new[] { 0.1, 0.5, 0.9 })
            for (double b = 0; b < PetActs.DanceBeats * 5; b += 0.02)
            {
                PetPose now = PetActs.Dancing(b, energy), next = PetActs.Dancing(b + 0.02, energy);
                Assert.InRange(now.Rise, -6, 20);
                Assert.InRange(Math.Abs(now.Slide), 0, 14);
                if ((int)(b / PetActs.DanceBeats) == (int)((b + 0.02) / PetActs.DanceBeats)) Assert.InRange(Math.Abs(now.Tilt - next.Tilt), 0, 1);
            }
        foreach (var mood in Enum.GetValues<OwOWinDeployer.App.Services.Audio.MusicMood>())
            for (double b = 0; b < 100; b += 0.02)
            {
                PetPose now = PetActs.Dancing(b, 0.5, mood), next = PetActs.Dancing(b + 0.02, 0.5, mood);
                Assert.InRange(now.Rise, -9, 20);
                Assert.InRange(now.Tear, 0, 1);
                if ((int)(b / PetActs.DanceBeats) == (int)((b + 0.02) / PetActs.DanceBeats)) Assert.InRange(Math.Abs(now.Tilt - next.Tilt), 0, 1);
            }
        Assert.True(PetActs.Dancing(0, 0.9).Rise < PetActs.Dancing(0.5, 0.9).Rise);
    }

    private static string Here([CallerFilePath] string path = "") => path;
}
