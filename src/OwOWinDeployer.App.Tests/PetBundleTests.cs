using System.Text;
using System.Text.Json;
using System.IO.Compression;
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

        Assert.Equal("mine", PetBundle.Restore(target, PetBundle.Pack(source, "mine", out _), "cat"));
        Assert.Equal(1, changed);
        Assert.Equal(12, target.Left("owl", Snack.Seeds));
        Assert.Equal("Owl of Mine", target.Household.Names["owl"]);
        Assert.Equal("friend", target.Household.UserName);
        Assert.Equal("Some song", Assert.Single(target.Of("owl").Songs));
        Assert.Equal(Design("mine"), File.ReadAllText(Path.Combine(Target, Custom)));
        Assert.Equal(File.ReadAllText(Path.Combine(Source, Moods)), File.ReadAllText(Path.Combine(Target, Moods)));
        Assert.True(File.Exists(Path.Combine(Target, @"pets\replaced\old.pet.json")));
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
        var (good, content) = path.EndsWith(".pet.json", StringComparison.OrdinalIgnoreCase) || path.Contains(":stream")
            ? (Custom, Encoding.UTF8.GetBytes(Design("mine")))
            : path.StartsWith("pet-diary", StringComparison.Ordinal) ? (Month, "[]"u8.ToArray())
            : (PetBundle.Care, "{}"u8.ToArray());
        var files = new Dictionary<string, byte[]?> { [PetBundle.Care] = "{}"u8.ToArray(), [good] = content };
        PetBundle.Validate(PetBundle.Decode(PetBundle.Encode(files, "owl")).Files, "owl");
        if (good != PetBundle.Care) files.Remove(good);
        files[path] = content;
        var bytes = PetBundle.Encode(files, "owl");
        Assert.Equal(PetBundleProblem.Invalid, Assert.Throws<PetBundleException>(() => PetBundle.Decode(bytes)).Reason);
        Reject(bytes, PetBundleProblem.Invalid);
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
        waiting.Of("owl").Bond = 77;
        waiting.Save();
        Assert.Equal(future, File.ReadAllText(Care(Source)));
        Assert.Empty(Directory.GetFiles(Source, "pet-care.waiting-*.json"));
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
        var next = PetBundle.Pack(source, "mine", out _);
        for (var i = 0; i < 10; i++)
        {
            target.Of("owl").Bond = i;
            PetBundle.Restore(target, next, i == 0 ? "cat" : "mine");
            if (i != 0) continue;
            using var backup = ZipFile.OpenRead(Assert.Single(BackupFiles()));
            Assert.Equal("cat", ReadEntry(backup, "selection"));
            Assert.Equal(0, PetCare.ParseBundleHousehold(ReadEntry(backup, "pet-care.json")).Pets["owl"].Bond);
            Assert.Equal(Design("mine"), ReadEntry(backup, "before/" + Custom.Replace('\\', '/')));
            using var diary = JsonDocument.Parse(ReadEntry(backup, "before/" + Month.Replace('\\', '/')));
            using var moods = JsonDocument.Parse(ReadEntry(backup, "before/" + Moods));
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
        var previous = PetBundle.Pack(target, "cat", out _);
        Assert.Throws<Interrupted>(() => target.ReplaceBundle(PetBundle.Pack(source, "mine", out _), "cat", written =>
        {
            if (written == after) throw new Interrupted();
        }));
        Assert.True(PetBundleStorage.IsPending(Care(Target)));
        var reopened = new PetCare(Care(Target));
        Assert.False(PetBundleStorage.IsPending(Care(Target)));
        Assert.Equal(previous, PetBundle.Pack(reopened, "cat", out _));
        Assert.Null(reopened.PendingKeyWidgetPet);
        Assert.False(File.Exists(Path.Combine(Target, Custom)));
        Assert.True(File.Exists(Path.Combine(Target, oldCustom)));
    }

    [Fact]
    public void IoFailureRollsBackBeforeReturning()
    {
        var (source, target) = Pair();
        var previous = PetBundle.Pack(target, "cat", out _);
        var changed = false;
        target.Changed += () => changed = true;
        Assert.Throws<IOException>(() => target.ReplaceBundle(PetBundle.Pack(source, "mine", out _), "cat", _ => throw new IOException()));
        Assert.False(changed);
        Assert.False(PetBundleStorage.IsPending(Care(Target)));
        Assert.Equal(previous, PetBundle.Pack(target, "cat", out _));
        Assert.Equal(previous, PetBundle.Pack(new PetCare(Care(Target)), "cat", out _));
    }

    [Fact]
    public void LiveEditsSurviveLockedRollbackAndSaveRetries()
    {
        var (source, target) = Pair();
        FileStream? held = null;
        try
        {
            Assert.Throws<IOException>(() => target.ReplaceBundle(PetBundle.Pack(source, "mine", out _), "cat", written =>
            {
                if (written != 1) return;
                held = new FileStream(Care(Target), FileMode.Open, FileAccess.Read, FileShare.Read);
                throw new IOException();
            }));
            Assert.True(target.IsWaiting);
            target.Of("owl").Bond = 77;
            target.Save();
            Assert.True(target.IsWaiting);
            Assert.Equal(77, PetCare.ParseBundleHousehold(File.ReadAllText(Assert.Single(WaitingCopies()))).Pets["owl"].Bond);
        }
        finally { held?.Dispose(); }
        target.Save();
        Assert.False(target.IsWaiting);
        Assert.Equal(77, new PetCare(Care(Target)).Of("owl").Bond);
    }

    [Fact]
    public void StartupWaitsAndKeepsPlaceholderEditsBeforeLoadingRollback()
    {
        var (source, target) = Pair();
        Assert.Throws<Interrupted>(() => target.ReplaceBundle(PetBundle.Pack(source, "mine", out _), "cat", _ => throw new Interrupted()));
        PetCare waiting;
        using (new FileStream(Care(Target), FileMode.Open, FileAccess.Read, FileShare.Read))
        {
            Assert.False(PetBundle.RecoverAtStart(Target));
            waiting = new PetCare(Care(Target));
            Assert.True(waiting.IsWaiting);
            waiting.Of("owl").Bond = 81;
            waiting.Save();
            Assert.True(waiting.IsWaiting);
        }
        Assert.True(PetBundle.RecoverAtStart(Target));
        waiting = new PetCare(Care(Target));
        Assert.False(waiting.IsWaiting);
        Assert.Equal(81, waiting.Of("owl").Bond);
        Assert.Equal(23, PetCare.ParseBundleHousehold(File.ReadAllText(Assert.Single(
            Directory.GetFiles(Target, "*.rollback")))).Pets["owl"].Bond);
        Assert.Equal(81, PetCare.ParseBundleHousehold(File.ReadAllText(Assert.Single(WaitingCopies()))).Pets["owl"].Bond);
        Assert.True(PetBundle.RecoverAtStart(Target));
        Put(Target, PetBundle.Care, """{"DaysTogether":431}""");
        Assert.Equal(431, new PetCare(Care(Target)).Household.DaysTogether);
    }

    [Fact]
    public void RecoverySkipsUnchangedFilesThatDenyWrites()
    {
        var (source, target) = Pair();
        Assert.Throws<Interrupted>(() => target.ReplaceBundle(PetBundle.Pack(source, "mine", out _), "cat", _ => throw new Interrupted()));
        using var held = new FileStream(Path.Combine(Target, Moods), FileMode.Open, FileAccess.Read, FileShare.Read);
        Assert.True(PetBundle.RecoverAtStart(Target));
    }

    [Fact]
    public void RecoveryChoosesNewestValidWaitingCopy()
    {
        var (source, target) = Pair();
        Assert.Throws<Interrupted>(() => target.ReplaceBundle(PetBundle.Pack(source, "mine", out _), "cat", _ => throw new Interrupted()));
        var when = DateTime.UtcNow;
        foreach (var (suffix, content, offset) in new[]
        {
            ("earlier", """{"DaysTogether":12}""", 1),
            ("later", """{"DaysTogether":19}""", 2),
            ("invalid", """{"DaysTogether":"broken"}""", 3),
        })
        {
            var name = $"pet-care.waiting-{suffix}.json";
            Put(Target, name, content);
            File.SetLastWriteTimeUtc(Path.Combine(Target, name), when.AddSeconds(offset));
        }
        Assert.Equal(19, new PetCare(Care(Target)).Household.DaysTogether);
        Assert.Equal(3, WaitingCopies().Length);
    }

    [Fact]
    public void TroubleIsLocalAndCannotBeRecreatedByKeptEntries()
    {
        var (source, target) = Pair();
        const string unc = @"\\example.invalid\share\save.json";
        source.Household.Trouble = new(PetTroubleKind.Lost, File: unc);
        source.Household.Kept = [new("$.Trouble", JsonSerializer.SerializeToElement(new { Kind = "Lost", File = unc }))];
        var files = PetBundle.Decode(PetBundle.Pack(source, "owl", out _)).Files;
        var exported = PetBundle.DecodeText(files[PetBundle.Care]!);
        Assert.DoesNotContain("example.invalid", exported);
        Assert.Equal(unc, source.Household.Trouble.File);
        files[PetBundle.Care] = JsonSerializer.SerializeToUtf8Bytes(source.Household, PetCare.BundleJson);
        PetBundle.Restore(target, PetBundle.Encode(files, "owl"), "cat");
        Assert.Null(target.Household.Trouble);
        Assert.Null(new PetCare(Care(Target)).Household.Trouble);
        Assert.DoesNotContain("example.invalid", File.ReadAllText(Care(Target)));
    }

    [Fact]
    public void BadLocalDesignsAreReportedOnPackAndCopiedVerbatimOnRestore()
    {
        var (source, target) = Pair();
        const string broken = @"pets\broken.pet.json", large = @"pets\large.pet.json";
        var huge = new string('x', PetBundle.MaxSaveBytes + 1);
        foreach (var root in new[] { Source, Target })
        {
            Put(root, broken, "broken");
            Put(root, large, huge);
        }
        var bytes = PetBundle.Pack(source, "mine", out var skipped);
        Assert.Equal(new[] { broken, large }, skipped);
        Assert.Equal("mine", PetBundle.Restore(target, bytes, "cat"));
        using var backup = ZipFile.OpenRead(Assert.Single(BackupFiles()));
        Assert.Equal("broken", ReadEntry(backup, "before/pets/broken.pet.json"));
        Assert.Equal(huge, ReadEntry(backup, "before/pets/large.pet.json"));
        Assert.True(File.Exists(Path.Combine(Target, large)));
        Assert.Equal("broken", File.ReadAllText(Path.Combine(Target, broken)));
    }

    [Fact]
    public void DamagedJournalIsQuarantinedAndReportedUntilDismissed()
    {
        var (_, target) = Pair();
        Put(Target, "pet-bundle.pending", "PK damaged archive");
        Assert.True(PetBundle.RecoverAtStart(Target));
        Assert.False(PetBundleStorage.IsPending(Care(Target)));
        target = new PetCare(Care(Target));
        Assert.False(target.IsWaiting);
        Assert.Equal(23, target.Of("owl").Bond);
        var file = target.Household.Trouble!.File!;
        Assert.Equal("PK damaged archive", File.ReadAllText(file));
        target.DismissTrouble();
        Assert.Null(new PetCare(Care(Target)).Household.Trouble);
        Assert.Equal("PK damaged archive", File.ReadAllText(Path.ChangeExtension(file, ".pending")));
    }

    [Fact]
    public void LockedDesignFailsPackAndOmittedDesignSurvivesRestore()
    {
        var (source, target) = Pair();
        using (new FileStream(Path.Combine(Source, Custom), FileMode.Open, FileAccess.Read, FileShare.None))
            Assert.Equal(PetBundleProblem.ReadFailed,
                Assert.Throws<PetBundleException>(() => PetBundle.Pack(source, "mine", out _)).Reason);

        Put(Target, Custom, Design("local"));
        Put(Target, @"pets\other.pet.json", Design("mine"));
        var bytes = PetBundle.Pack(source, "mine", out _);
        PetBundle.Restore(target, bytes, "cat");
        Assert.Equal(Design("local"), File.ReadAllText(Path.Combine(Target, Custom)));
        Assert.False(File.Exists(Path.Combine(Target, @"pets\other.pet.json")));
        Assert.Contains(Directory.GetFiles(Path.Combine(Target, "pets"), "handoff-*"),
            f => File.ReadAllText(f) == Design("mine"));
        using var backup = ZipFile.OpenRead(Assert.Single(BackupFiles()));
        Assert.Equal(Design("mine"), ReadEntry(backup, "before/pets/other.pet.json"));
    }

    [Fact]
    public void HandoffBackupListsNamesAndRestoresThroughTheSameSwap()
    {
        var (source, target) = Pair();
        target.Household.Names["owl"] = "Desktop owl";
        Put(Target, @"pets\desk.pet.json", Design("desk"));
        PetBundle.Restore(target, PetBundle.Pack(source, "mine", out _), "desk");
        var backup = Assert.Single(PetBundle.Backups(Target));
        Assert.Contains("Desktop owl", backup.PetNames);
        Assert.Contains("desk", backup.PetNames);
        Assert.Equal(DateTimeOffset.UtcNow.Date, backup.Time.UtcDateTime.Date);
        Assert.Equal("desk", PetBundle.RestoreBackup(target, backup.File, "mine"));
        Assert.Equal("Desktop owl", target.Household.Names["owl"]);
        Assert.Equal(23, target.Of("owl").Bond);
        Assert.Equal("old", Assert.Single(target.AllDiary("owl")).Detail);
        Assert.Equal(Design("desk"), File.ReadAllText(Path.Combine(Target, @"pets\desk.pet.json")));
        Assert.Equal(2, PetBundle.Backups(Target).Count);
    }

    [Fact]
    public void FailedAndDuplicateAttemptsDoNotRotateGoodBackups()
    {
        var (source, target) = Pair();
        var bytes = PetBundle.Pack(source, "mine", out _);
        for (var i = 0; i < 10; i++) PetBundle.Restore(target, bytes, "cat");
        var stable = BackupFiles();
        Assert.Equal(2, stable.Length);
        for (var i = 0; i < 10; i++)
            Assert.Throws<IOException>(() => target.ReplaceBundle(bytes, "cat", _ => throw new IOException()));
        Assert.Equal(stable.Order(), BackupFiles().Order());
    }

    [Fact]
    public void DailyBackupsMoveWithTheHandoffAndNewSaveHasAnImmediateBackup()
    {
        var (source, target) = Pair();
        var old = Path.Combine(PetBundleStorage.DailyFolder, "pet-care-2024-01-01.json");
        Put(Target, old, """{"Current":"cat"}""");
        var today = Path.Combine(Target, PetBundleStorage.DailyFolder, PetBundleStorage.DailyFile);
        var bytes = PetBundle.Pack(source, "mine", out _);
        Assert.Throws<Interrupted>(() => target.ReplaceBundle(bytes, "cat", written =>
        {
            if (written == 7) throw new Interrupted();
        }));
        Assert.False(File.Exists(Path.Combine(Target, old)));
        Assert.True(File.Exists(today));
        Assert.True(PetBundle.RecoverAtStart(Target));
        Assert.True(File.Exists(Path.Combine(Target, old)));
        PetBundle.Restore(target, bytes, "cat");
        Assert.False(File.Exists(Path.Combine(Target, old)));
        Assert.Equal(File.ReadAllBytes(Care(Target)), File.ReadAllBytes(today));
        using var backup = ZipFile.OpenRead(Assert.Single(BackupFiles()));
        Assert.Equal("""{"Current":"cat"}""", ReadEntry(backup, "before/" + old.Replace('\\', '/')));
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

    private static string ReadEntry(ZipArchive zip, string name)
    {
        using var reader = new StreamReader(zip.GetEntry(name)!.Open());
        return reader.ReadToEnd();
    }

    private string[] BackupFiles() => Directory.GetFiles(Path.Combine(Target, "pet-bundle-backups"), "*.zip");
    private string[] WaitingCopies() => Directory.GetFiles(Target, "pet-care.waiting-*.json");
    public void Dispose() => Directory.Delete(_root, recursive: true);
    private sealed class Interrupted : Exception { }
}
