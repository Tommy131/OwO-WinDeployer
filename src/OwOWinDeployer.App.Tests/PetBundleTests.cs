using System.Text;
using System.Text.Json;
using OwOWinDeployer.App.Services.Pets;
using OwOWinDeployer.Core.I18n;
using Xunit;

namespace OwOWinDeployer.App.Tests;

public sealed class PetBundleTests : IDisposable
{
    private readonly string _root = Directory.CreateTempSubdirectory("pet-bundle-").FullName;
    private const string Month = @"pet-diary\owl\2025-01.json", Custom = @"pets\mine.pet.json";
    private const string Moods = "song-moods.json";
    private static readonly DateOnly OldDay = new(2025, 1, 1);
    private string Source => Path.Combine(_root, "source");
    private string Target => Path.Combine(_root, "target");
    private static string Care(string root) => Path.Combine(root, "pet-care.json");

    [Fact]
    public void FullSaveRoundTripsAndRefreshesTheLiveCare()
    {
        var (source, target) = Pair();
        Put(Target, @"pets\replaced\old.pet.json", Design("old"));
        Put(Target, "settings.json", """{"KeyWidgetPet":"cat","KeyWidgetBedtime":true}""");
        var localSettings = File.ReadAllText(Path.Combine(Target, "settings.json"));
        Assert.Equal("old", Assert.Single(target.AllDiary("owl")).Detail);
        var changed = 0;
        target.Changed += () =>
        {
            changed++;
            Assert.Equal(250, target.Of("owl").Bond);
            Assert.Equal("new", Assert.Single(target.AllDiary("owl")).Detail);
            Assert.Equal("mine", target.PendingKeyWidgetPet);
        };

        Assert.Equal("mine", PetBundle.Restore(target, PetBundle.Pack(source, "mine"), "cat"));
        Assert.Equal(1, changed);
        Assert.Equal(12, target.Left("owl", Snack.Seeds));
        Assert.Equal("Owl of Mine", target.Household.Names["owl"]);
        Assert.Equal("friend", target.Household.UserName);
        Assert.Equal("Some song", Assert.Single(target.Of("owl").Songs));
        Assert.Equal(Design("mine"), File.ReadAllText(Path.Combine(Target, Custom)));
        Assert.Equal(File.ReadAllText(Path.Combine(Source, Moods)), File.ReadAllText(Path.Combine(Target, Moods)));
        Assert.False(File.Exists(Path.Combine(Target, @"pets\replaced\old.pet.json")));
        Assert.Equal(localSettings, File.ReadAllText(Path.Combine(Target, "settings.json")));

        var reopened = new PetCare(Care(Target));
        Assert.Equal("mine", reopened.PendingKeyWidgetPet);
        reopened.AcknowledgeKeyWidgetPet("cat");
        Assert.Equal("mine", reopened.PendingKeyWidgetPet);
        reopened.AcknowledgeKeyWidgetPet("mine");
        Assert.Null(new PetCare(Care(Target)).PendingKeyWidgetPet);
        Assert.Equal(250, reopened.Of("owl").Bond);
        Assert.Equal("new", Assert.Single(reopened.AllDiary("owl")).Detail);
    }

    [Theory]
    [InlineData(@"..\pet-care.json")]
    [InlineData(@"C:\pet-care.json")]
    [InlineData(@"pets\NUL.pet.json")]
    [InlineData(@"pets\mine:stream.pet.json")]
    [InlineData(@"pets\a\b.pet.json")]
    [InlineData(@"pets/mine.pet.json")]
    [InlineData(@"pet-diary\owl\2025-13.json")]
    [InlineData("PET-CARE.JSON")]
    public void UnsafeOrDuplicatePathsLeaveTheTargetAlone(string path)
    {
        var files = new Dictionary<string, byte[]?> { ["pet-care.json"] = "{}"u8.ToArray(), [path] = "{}"u8.ToArray() };
        Reject(PetBundle.Encode(files, "owl"), PetBundleProblem.Invalid);
    }

    [Theory]
    [InlineData(Month, "[] garbage")]
    [InlineData(Month, """[{"Day":"2025-02-01","Kind":"Met"}]""")]
    [InlineData(Custom, "{}")]
    [InlineData(Moods, """{"0123456789ABCDEF01234567":null}""")]
    [InlineData("pet-care.json", """{"Pets":{"..":{}}}""")]
    [InlineData("pet-care.json", """{"Pets":{"owl":null}}""")]
    [InlineData("pet-care.json", """{"Pets":{"owl":{"Fed":"bad"}}}""")]
    public void OneMalformedFileRejectsTheWholeBundle(string path, string json)
    {
        var files = new Dictionary<string, byte[]?> { ["pet-care.json"] = "{}"u8.ToArray(), [path] = Encoding.UTF8.GetBytes(json) };
        Reject(PetBundle.Encode(files, "owl"), PetBundleProblem.Invalid);
    }

    [Fact]
    public void TruncationAndSizeAndCountLimitsAreCheckedBeforeWriting()
    {
        var bytes = PetBundle.Encode(new() { ["pet-care.json"] = "{}"u8.ToArray() }, "owl");
        Reject(bytes[..^1], PetBundleProblem.Invalid);
        Reject(new byte[PetBundle.MaxBytes + 1], PetBundleProblem.TooLarge);
        var tooMany = PetBundle.Encode(Enumerable.Range(0, PetBundle.MaxFiles + 1)
            .ToDictionary(i => $@"pets\pet-{i}.pet.json", _ => (byte[]?)null), "owl", journal: true);
        Reject(tooMany, PetBundleProblem.TooLarge);
        Reject(PetBundle.Encode(new() { ["pet-care.json"] = new byte[PetBundle.MaxSaveBytes + 1] }, "owl"), PetBundleProblem.TooLarge);
    }

    [Fact]
    public void NewerFormatsHaveALocalizableReasonAndOldSavesStillOpen()
    {
        var future = """{"Format":2,"Pets":{"owl":{"Bond":900}}}""";
        var error = Reject(PetBundle.Encode(new() { ["pet-care.json"] = Encoding.UTF8.GetBytes(future) }, "owl"), PetBundleProblem.NewerVersion);
        Assert.Equal("pets.err.format", error.MessageKey);
        Assert.Equal(Localizer.T("pets.err.format"), error.Message);
        var newerEnvelope = PetBundle.Encode(new() { ["pet-care.json"] = "{}"u8.ToArray() }, "owl");
        newerEnvelope[4]++;
        Reject(newerEnvelope, PetBundleProblem.NewerVersion);

        Put(Source, "pet-care.json", future);
        var waiting = new PetCare(Care(Source));
        Assert.True(waiting.IsWaiting);
        waiting.Save();
        Assert.Equal(future, File.ReadAllText(Care(Source)));
        Put(Source, "pet-care.json", """{"Pets":{"owl":{"Bond":23}}}""");
        var old = new PetCare(Care(Source));
        Assert.Equal(PetHousehold.CurrentFormat, old.Household.Format);
        Assert.Equal(23, old.Of("owl").Bond);
        var oldBytes = PetBundle.Encode(new() { ["pet-care.json"] = File.ReadAllBytes(Care(Source)) }, "owl");
        var target = new PetCare(Care(Target));
        Assert.Equal("owl", PetBundle.Restore(target, oldBytes, "cat"));
        Assert.Equal(23, target.Of("owl").Bond);
        Put(Source, "pet-care.json", """{"Format":0,"Pets":{"owl":{"Bond":24}}}""");
        Assert.Equal(24, new PetCare(Care(Source)).Of("owl").Bond);
    }

    [Fact]
    public void BackupsKeepTheWholePreviousSaveAndRetainSeven()
    {
        var (source, target) = Pair();
        Put(Target, Custom, Design("mine"));
        var next = PetBundle.Pack(source, "mine");
        for (var i = 0; i < 10; i++)
        {
            target.Of("owl").Bond = i;
            PetBundle.Restore(target, next, i == 0 ? "cat" : "mine");
            if (i != 0) continue;
            var backup = File.ReadAllBytes(Assert.Single(BackupFiles()));
            var (files, selected) = PetBundle.Decode(backup);
            Assert.Equal("cat", selected);
            Assert.Equal(0, PetBundle.Validate(files, selected).Household.Pets["owl"].Bond);
            Assert.Equal(Design("mine"), PetBundle.DecodeText(files[Custom]!));
            using var diary = JsonDocument.Parse(files[Month]!);
            using var moods = JsonDocument.Parse(files[Moods]!);
            Assert.Equal("old", diary.RootElement[0].GetProperty("Detail").GetString());
            Assert.Equal("Sad", moods.RootElement.GetProperty("0123456789ABCDEF01234567").GetString());
        }
        Assert.Equal(7, BackupFiles().Length);
    }

    [Theory]
    [InlineData(1)]
    [InlineData(3)]
    [InlineData(6)]
    public void InterruptedReplacementRecoversAllOldFilesOnOpen(int after)
    {
        var (source, target) = Pair();
        const string oldCustom = @"pets\old.pet.json";
        Put(Target, oldCustom, Design("old"));
        var previous = PetBundle.Pack(target, "cat");
        Assert.Throws<Interrupted>(() => target.ReplaceBundle(PetBundle.Pack(source, "mine"), "cat", written =>
        {
            if (written == after) throw new Interrupted();
        }));
        Assert.True(PetBundleStorage.IsPending(Care(Target)));
        var reopened = new PetCare(Care(Target));
        Assert.False(PetBundleStorage.IsPending(Care(Target)));
        Assert.Equal(previous, PetBundle.Pack(reopened, "cat"));
        Assert.Null(reopened.PendingKeyWidgetPet);
        Assert.False(File.Exists(Path.Combine(Target, Custom)));
        Assert.True(File.Exists(Path.Combine(Target, oldCustom)));
    }

    [Fact]
    public void IoFailureRollsBackBeforeReturning()
    {
        var (source, target) = Pair();
        var previous = PetBundle.Pack(target, "cat");
        var changed = false;
        target.Changed += () => changed = true;
        Assert.Throws<IOException>(() => target.ReplaceBundle(PetBundle.Pack(source, "mine"), "cat", _ => throw new IOException()));
        Assert.False(changed);
        Assert.False(PetBundleStorage.IsPending(Care(Target)));
        Assert.Equal(previous, PetBundle.Pack(target, "cat"));
        Assert.Equal(previous, PetBundle.Pack(new PetCare(Care(Target)), "cat"));
    }

    [Fact]
    public void HomePersistsAndOnlyTheWinningHandoffSupersedes()
    {
        Assert.Null(PetHome.Load(_root));
        var first = new PetHome("desktop");
        Assert.Same(first, first.TransferTo("desktop"));
        var next = first.TransferTo("laptop");
        Assert.Equal(1, next.Number);
        Assert.True(next.IsOwnedBy("laptop"));
        Assert.True(next.Supersedes(first));
        Assert.False(first.Supersedes(next));
        Assert.False(next.Supersedes(next));
        Assert.True(new PetHome("tablet", 1).Supersedes(next));
        Assert.Throws<OverflowException>(() => new PetHome("desktop", long.MaxValue).TransferTo("laptop"));
        first.Save(_root);
        next.Save(_root);
        Assert.Equal(next, PetHome.Load(_root));
    }

    private PetBundleException Reject(byte[] bytes, PetBundleProblem reason)
    {
        Put(Target, "pet-care.json", """{"DaysTogether":12}""");
        var target = new PetCare(Care(Target));
        var error = Assert.Throws<PetBundleException>(() => PetBundle.Restore(target, bytes, "cat"));
        Assert.Equal(reason, error.Reason);
        Assert.Equal(12, target.Household.DaysTogether);
        Assert.Equal(new[] { Care(Target) }, Directory.GetFileSystemEntries(Target));
        return error;
    }

    private (PetCare Source, PetCare Target) Pair()
    {
        var source = new PetCare(Care(Source));
        source.Of("owl").Bond = 250;
        source.Of("owl").Pantry[Snack.Seeds] = 12;
        source.Of("owl").Songs.Add("Some song");
        source.Household.Names["owl"] = "Owl of Mine";
        source.Household.UserName = "friend";
        source.Save();
        Put(Source, Month, JsonSerializer.Serialize(new[] { new DiaryEntry(OldDay, DiaryKind.Song, "new") }, PetCare.BundleJson));
        Put(Source, Custom, Design("mine"));
        Put(Source, Moods, """{"0123456789ABCDEF01234567":"Happy"}""");
        var target = new PetCare(Care(Target));
        target.Of("owl").Bond = 23;
        target.Save();
        Put(Target, Month, JsonSerializer.Serialize(new[] { new DiaryEntry(OldDay, DiaryKind.Song, "old") }, PetCare.BundleJson));
        Put(Target, Moods, """{"0123456789ABCDEF01234567":"Sad"}""");
        return (source, target);
    }

    private static string Design(string id) => PetLibrary.FindBuiltIn("owl")!.Source.Replace("\"owl\"", $"\"{id}\"");

    private static void Put(string root, string relative, string text)
    {
        var path = Path.Combine(root, relative);
        Directory.CreateDirectory(Path.GetDirectoryName(path)!);
        File.WriteAllText(path, text);
    }

    private string[] BackupFiles() => Directory.GetFiles(Path.Combine(Target, "pet-bundle-backups"), "*.petbundle");
    public void Dispose() => Directory.Delete(_root, recursive: true);
    private sealed class Interrupted : Exception { }
}
