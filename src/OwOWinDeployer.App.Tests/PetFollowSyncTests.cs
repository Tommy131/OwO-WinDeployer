using System.Windows;
using System.Text;
using System.Text.RegularExpressions;
using OwOWinDeployer.App.Services.Audio;
using OwOWinDeployer.App.Services.Pets;
using OwOWinDeployer.App.ViewModels.Tools;
using Xunit;

namespace OwOWinDeployer.App.Tests;

public sealed partial class PetFollowTests
{
    [Fact]
    public void LiveCopyRefreshesSelectionNamesAndDiaryWithoutReplacingThePage()
    {
        var pair = StartSync();
        var folder = PetLibrary.Folder;
        PetLibrary.Use(Path.Combine(pair.B.Root, "pets"));
        try
        {
            var page = new PetsViewModel(pair.B.Care);
            foreach (var chosen in new[] { "hamster", "cat" })
            {
                pair.A.Selected = chosen;
                pair.Tick(1);
                Assert.Equal(chosen, page.Current?.Design.Id);
                Assert.Equal(chosen, page.Picked?.Design.Id);
            }
            page.NextCommand.Execute(null);
            var picked = page.Picked!.Design.Id;
            page.ShowPantryCommand.Execute(null);
            var before = pair.B.Care.SaveGeneration;
            pair.A.Care.Rename("cat", "Miso", Noon);
            pair.A.Care.CallUser("Alex", Noon);
            pair.Tick(1);
            Assert.Equal("Miso", page.Current?.Name);
            Assert.Equal("Alex", pair.B.Care.Household.UserName);
            pair.A.Care.Of("cat").Diary.Add(new(Day, DiaryKind.Musing, "New diary entry"));
            pair.Tick(1);
            Assert.Equal("New diary entry", Assert.Single(pair.B.Care.AllDiary("cat")).Detail);
            Assert.Equal(picked, page.Picked?.Design.Id);
            Assert.True(page.IsPantryTab);
            Assert.Equal(before, pair.B.Care.SaveGeneration);
            Assert.False(pair.B.Care.CanCare);
        }
        finally { PetLibrary.Use(folder); }
    }

    [Fact]
    public void CopyDebouncesEditsCapsDriftAndSendsNothingAtRest()
    {
        var pair = StartSync();
        var manifests = 0;
        pair.Link.Sending = bytes => { if (bytes[0] == (byte)PetFollow.Kind.SyncManifest) manifests++; };
        pair.Tick(13);
        Assert.Equal(0, manifests);
        pair.A.Care.Of("owl").Pantry[Snack.Seeds] = 8;
        pair.Tick(1);
        Assert.Equal(0, manifests);
        pair.A.Care.Of("owl").Pantry[Snack.Seeds] = 7;
        pair.Tick(2);
        Assert.Equal(0, manifests);
        pair.Tick(1);
        Assert.Equal(1, manifests);
        for (var i = 0; i <= 10; i++)
        {
            pair.A.Care.Of("owl").Pantry[Snack.Seeds] = i;
            pair.Tick(1);
        }
        Assert.Equal(2, manifests);
        pair.A.Care.Of("owl").Fed -= 1;
        pair.Tick(2);
        Assert.Equal(2, manifests);
        pair.Tick(64);
        Assert.Equal(3, manifests);
        var backups = PetBundle.Backups(pair.B.Root).Count;
        pair.A.Care.Rename("owl", "Another name", Noon);
        pair.Tick(1);
        Assert.Equal(backups, PetBundle.Backups(pair.B.Root).Count);
    }

    [Fact]
    public void AwayCommandsWaitForOwnersCopyAndSurfaceRefusal()
    {
        var pair = StartSync();
        pair.A.Care.Welcome(Owl, Noon, Day);
        pair.Tick(1);
        Assert.True(pair.B.Follow.AskOwner(new(PetAction.Select, "cat")));
        pair.Link.Pass(PetFollow.Kind.PetCommand);
        pair.Link.Pass(PetFollow.Kind.PetCommandDone);
        Assert.Equal("owl", pair.B.Selected);
        Assert.Equal("cat", pair.A.Selected);
        pair.Tick(1);
        Assert.Equal("cat", pair.B.Selected);
        Send(new(PetAction.Rename, "cat", Text: "Miso", User: "Alex"));
        Assert.Equal("Miso", pair.B.Care.Household.Names["cat"]);
        Assert.Equal("Alex", pair.B.Care.Household.UserName);
        Send(new(PetAction.Favourite, "owl", Text: "Evening", Flag: true), seconds: 4);
        Assert.Contains("Evening", pair.B.Care.Of("owl").Songs);
        var key = SongMoods.Fingerprint("Evening");
        Send(new(PetAction.Mood, Text: key, Mood: MusicMood.Calm), seconds: 4);
        Assert.Contains(key, File.ReadAllText(Path.Combine(pair.B.Root, PetBundle.Moods)));
        var menu = Owl.Menu.OrderByDescending(s => Snacks.Nutrition(s).Fullness).ToArray();
        var count = pair.B.Care.Left("owl", menu[0]);
        Send(new(PetAction.Exchange, "owl", "owl", From: menu[0], To: menu[^1], Count: 1), seconds: 4);
        Assert.Equal(count - 1, pair.B.Care.Left("owl", menu[0]));
        Send(new(PetAction.Exchange, "owl", "owl", From: menu[0], To: menu[^1], Count: 1_000));
        Assert.Equal("pets.follow.commandRefused", pair.B.Follow.SyncNoticeKey);
        pair.Advance(TimeSpan.FromMinutes(5));
        pair.B.Follow.Poll();
        Assert.Null(pair.B.Follow.SyncNoticeKey);
        Assert.Equal(count - 1, pair.A.Care.Left("owl", menu[0]));
        Assert.Equal(Serving.None, pair.B.Care.Feed(menu[0], Noon, Day));
        var source = Regex.Replace(Owl.Source, "\"id\"\\s*:\\s*\"owl\"", "\"id\":\"my-owl\"");
        Send(new(PetAction.Install, Design: Encoding.UTF8.GetBytes(source)));
        var file = Path.Combine(pair.B.Root, "pets", "my-owl.pet.json");
        Assert.True(File.Exists(file));
        Assert.Equal("my-owl", pair.B.Selected);
        Send(new(PetAction.Remove, "my-owl"));
        Assert.False(File.Exists(file));
        Assert.Equal("owl", pair.B.Selected);
        pair.Link.Disconnect();
        Assert.False(pair.B.Follow.CanAskOwner);

        void Send(PetCommand command, int seconds = 1)
        {
            Assert.True(pair.B.Follow.AskOwner(command));
            pair.Link.Drain();
            pair.Tick(seconds);
        }
    }

    [Theory]
    [InlineData(0)]
    [InlineData(1)]
    [InlineData(2)]
    [InlineData(3)]
    [InlineData(4)]
    public void LiveCopyResumesAfterAnyMessageIsLost(int delivered)
    {
        var pair = StartSync();
        pair.Deliver = false;
        pair.A.Care.Rename("owl", "Latest", Noon);
        pair.Tick(1);
        if (delivered >= 1) pair.Link.Pass(PetFollow.Kind.SyncManifest);
        if (delivered >= 2) pair.Link.Pass(PetFollow.Kind.SyncRequest);
        if (delivered >= 3) pair.Link.Pass(PetFollow.Kind.SyncParts);
        if (delivered >= 4) pair.Link.Pass(PetFollow.Kind.SyncSaved);
        pair.Link.Disconnect();
        pair.B.Restart();
        pair.Deliver = true;
        pair.Connect();
        pair.Tick(12);
        Assert.Equal("Latest", pair.B.Care.DisplayName(Owl));
        Assert.True(pair.A.Follow.Owns);
        Assert.False(pair.B.Follow.Owns);
    }

    [Fact]
    public void CopyDropsCorruptPartsAndOlderRevisions()
    {
        var pair = StartSync();
        byte[]? oldManifest = null;
        pair.Link.Sending = bytes =>
        {
            if (bytes[0] == (byte)PetFollow.Kind.SyncManifest) oldManifest ??= (byte[])bytes.Clone();
        };
        pair.Deliver = false;
        pair.A.Care.Rename("owl", "Updated", Noon);
        pair.Tick(1);
        pair.Link.Pass(PetFollow.Kind.SyncManifest);
        pair.Link.Pass(PetFollow.Kind.SyncRequest);
        pair.Link.Pass(PetFollow.Kind.SyncParts, edit: bytes => bytes[^1] ^= 0xff);
        Assert.NotEqual("Updated", pair.B.Care.DisplayName(Owl));
        pair.Deliver = true;
        pair.Tick(6);
        Assert.Equal("Updated", pair.B.Care.DisplayName(Owl));
        pair.A.Care.Rename("owl", "Newest", Noon);
        pair.Tick(2);
        Assert.Equal("Newest", pair.B.Care.DisplayName(Owl));
        pair.Link.Inject(pair.B, oldManifest!);
        Assert.False(pair.Link.Has(PetFollow.Kind.SyncRequest));
        Assert.Equal("Newest", pair.B.Care.DisplayName(Owl));
    }

    [Fact]
    public void WholeCopyValidationRejectsInvalidCareWithMatchingPartHashes()
    {
        var pair = StartSync();
        var home = PetHome.Load(pair.B.Root)!;
        var files = PetSync.Divide(PetBundle.Pack(pair.A.Care, "owl", out _));
        files[PetBundle.Care] = Encoding.UTF8.GetBytes("""{"Pets":{"bad/id":{}}}""");
        var parts = PetSync.Describe(files);
        byte[]? request = null;
        pair.Link.Sending = bytes =>
        {
            if (bytes[0] == (byte)PetFollow.Kind.SyncRequest) request = bytes[25..];
        };
        pair.Link.Inject(pair.B, Packet(PetFollow.Kind.SyncManifest, home.Number, home.Ticket)
            .Concat(PetSync.Manifest(long.MaxValue, parts)).ToArray());
        Assert.Null(request);
        pair.Link.Inject(pair.B, Packet(PetFollow.Kind.SyncManifest, home.Number, home.Ticket)
            .Concat(PetSync.Manifest(home.CopyRevision + 1, parts)).ToArray());
        Assert.NotNull(request);
        pair.Link.Inject(pair.B, Packet(PetFollow.Kind.SyncParts, home.Number, home.Ticket)
            .Concat(PetSync.Supply(request!, parts, files)).ToArray());
        Assert.Equal(home, PetHome.Load(pair.B.Root));
        Assert.False(pair.Link.Has(PetFollow.Kind.SyncSaved));
        Assert.Equal(259, pair.B.Care.Of("owl").Bond);
    }

    [Fact]
    public void OldPeerAndDisabledChannelGetNoCopyOrCommand()
    {
        var pair = NewPair();
        pair.Link.SyncA = true;
        var syncData = 0;
        pair.Link.Sending = bytes =>
        {
            if (bytes[0] >= (byte)PetFollow.Kind.SyncManifest && bytes[0] <= (byte)PetFollow.Kind.SeedMerged) syncData++;
        };
        pair.Connect();
        pair.A.Follow.Choose(true);
        pair.Link.Drain();
        pair.A.Care.Rename("owl", "Online owner", Noon);
        pair.Tick(65);
        Assert.True(pair.A.Follow.Owns);
        Assert.False(pair.B.Follow.CanAskOwner);
        Assert.Equal(0, syncData);
        pair.Link.Disconnect();
        pair.Link.SyncB = true;
        pair.Link.AllowB = false;
        pair.Connect();
        pair.Tick(15);
        Assert.Equal(0, syncData);
    }

    [Theory]
    [InlineData(0)]
    [InlineData(1)]
    [InlineData(2)]
    [InlineData(3)]
    [InlineData(4)]
    [InlineData(5)]
    public void OfflineTakeoverMergesBothHistoriesAndRecoversAfterReconnect(int delivered)
    {
        var pair = StartSync();
        pair.A.Care.Rename("owl", "Cached", Noon);
        pair.Tick(2);
        pair.Link.Disconnect();
        pair.B.Follow.Recover();
        Assert.Equal("Cached", pair.B.Care.DisplayName(Owl));
        pair.A.Care.Of("owl").Bond += 14;
        pair.B.Care.Of("owl").Bond += 17;
        pair.A.Care.Of("owl").Diary.Add(new(Day.AddDays(40), DiaryKind.Musing, "On A"));
        pair.B.Care.Of("owl").Diary.Add(new(Day.AddDays(80), DiaryKind.Musing, "On B"));
        pair.A.Care.Save();
        pair.B.Care.Save();
        pair.Advance(TimeSpan.FromDays(90));
        pair.Connect();
        pair.Deliver = false;
        pair.Tick(1);
        if (delivered >= 1)
        {
            pair.Link.Pass(PetFollow.Kind.SyncRecovery);
            pair.Link.Pass(PetFollow.Kind.Recovered);
            pair.Tick(1);
        }
        if (delivered >= 2) pair.Link.Pass(PetFollow.Kind.SyncManifest);
        if (delivered >= 3) pair.Link.Pass(PetFollow.Kind.SyncRequest);
        if (delivered >= 4) pair.Link.Pass(PetFollow.Kind.SyncParts);
        if (delivered >= 5) pair.Link.Pass(PetFollow.Kind.SyncSaved);
        pair.Link.Disconnect();
        pair.A.Restart();
        pair.B.Restart();
        pair.Deliver = true;
        pair.Connect();
        pair.Tick(22);
        foreach (var node in new[] { pair.A, pair.B })
        {
            Assert.Equal(290, node.Care.Of("owl").Bond);
            Assert.Contains(node.Care.AllDiary("owl"), d => d.Detail == "On A");
            Assert.Contains(node.Care.AllDiary("owl"), d => d.Detail == "On B");
        }
        Assert.False(pair.A.Follow.Owns);
        Assert.True(pair.B.Follow.Owns);
        Assert.Single(Directory.GetFiles(Path.Combine(pair.A.Root, "pet-bundle-backups"), "kept-2-*.zip"));
        Assert.Single(Directory.GetFiles(Path.Combine(pair.B.Root, "pet-bundle-backups"), "kept-merge-*.petbundle"));
    }

    // An earlier trial version handed over a plain copy after a takeover and never recorded that the merge was done.
    [Fact]
    public void ATakeoverSettledByAnOlderVersionDoesNotKeepThePetInPlace()
    {
        var pair = StartSync();
        pair.Link.Disconnect();
        pair.B.Follow.Recover();
        pair.B.Care.Of("owl").Diary.Add(new(Day.AddDays(80), DiaryKind.Musing, "On B"));
        pair.B.Care.Save();
        var owner = PetHome.Load(pair.B.Root)!;
        Assert.True(owner is { Recovered: true, MergeApplied: false });
        (owner with { Partner = owner.Owner }).Save(pair.A.Root);
        pair.A.Restart();
        pair.B.Restart();
        pair.Connect();
        pair.Tick(22);
        Assert.Null(pair.A.Follow.MoveProblem);
        Assert.Null(pair.B.Follow.MoveProblem);
        Assert.Contains(pair.A.Care.AllDiary("owl"), d => d.Detail == "On B");
        pair.B.Care.Rename("owl", "Free", Noon);
        pair.Tick(2);
        Assert.Equal("Free", pair.A.Care.DisplayName(Owl));
        Assert.True(pair.A.Follow.RequestMove(PetMoveReason.Asked));
        pair.Link.Drain();
        pair.Tick(3);
        Assert.True(pair.A.Follow.Owns);
    }

    // Lifting the pet changes its diary, so a copy is often being written just when it reaches the screen edge.
    [Theory]
    [InlineData(true, false)]
    [InlineData(false, false)]
    [InlineData(true, true)]
    public void AMoveWaitsForTheCopyThatIsBeingWritten(bool ownerWrites, bool called)
    {
        var pair = StartSync();
        using var written = new System.Collections.Concurrent.BlockingCollection<Action>();
        pair.Link.Disconnect();
        (ownerWrites ? pair.A : pair.B).Attach(written.Add);
        pair.Connect();
        void Settle()
        {
            for (var i = 0; i < 6; i++)
            {
                while (written.TryTake(out var done, 150)) done();
                pair.Link.Drain();
            }
        }
        pair.Tick(3);
        Settle();
        var a = ListenCarry(pair.A);
        var b = ListenCarry(pair.B);
        Point? landed = null;
        pair.B.Follow.CarryLanded = at => landed = at;
        pair.A.Care.Rename("owl", "Lifted", Noon);
        pair.A.Follow.Poll();
        if (!ownerWrites) pair.Link.Pass(PetFollow.Kind.SyncManifest);
        Assert.Null(pair.A.Follow.MoveProblem);
        if (called) Assert.True(pair.B.Follow.RequestMove(PetMoveReason.Asked));
        else
        {
            Assert.True(a.IsCarryingPet!());
            a.Exit(PetSide.Right);
            b.Enter(new(20, 300));
        }
        pair.Link.Drain();
        Assert.True(pair.A.Follow.Owns);
        if (!called) b.Drop(new(400, 300));
        Settle();
        Assert.True(pair.B.Follow.Owns);
        Assert.False(pair.A.Follow.Owns);
        Assert.Equal("Lifted", pair.B.Care.DisplayName(Owl));
        if (!called) Assert.Equal(new Point(400, 300), landed);
    }

    [Fact]
    public void AMoveThatWaitsTooLongIsCalledOff()
    {
        var pair = StartSync();
        using var written = new System.Collections.Concurrent.BlockingCollection<Action>();
        pair.Link.Disconnect();
        pair.B.Attach(written.Add);
        pair.Connect();
        pair.Tick(3);
        while (written.TryTake(out var done, 150)) { done(); pair.Link.Drain(); }
        var returned = false;
        pair.A.Follow.CarryReturned = () => returned = true;
        var a = ListenCarry(pair.A);
        ListenCarry(pair.B);
        pair.A.Care.Rename("owl", "Lifted", Noon);
        pair.A.Follow.Poll();
        pair.Link.Pass(PetFollow.Kind.SyncManifest);
        a.Exit(PetSide.Right);
        pair.Link.Drain();
        Assert.False(returned);
        pair.Tick(11);
        Assert.True(returned);
        Assert.True(pair.A.Follow.Owns);
    }

    [Fact]
    public void LargeSaveSendsOnlyTheChangedHouseholdPart()
    {
        var pair = StartSync();
        var folder = Path.Combine(pair.A.Root, "pet-diary", "owl");
        for (var i = 1; i <= 8; i++)
        {
            var date = $"2025-{i:D2}";
            var entry = "[{\"Day\":\"" + date + "-01\",\"Kind\":\"Musing\",\"Detail\":\"Archive\"}]";
            File.WriteAllText(Path.Combine(folder, date + ".json"), entry.PadRight(31 * 1024 * 1024 / 8));
        }
        pair.A.Follow.DesignsChanged();
        pair.Tick(2);
        Assert.Equal(8, Directory.GetFiles(Path.Combine(pair.B.Root, "pet-diary", "owl"), "2025-*.json").Length);
        var sizes = new List<int>();
        pair.Link.Sending = bytes => { if (bytes[0] == (byte)PetFollow.Kind.SyncParts) sizes.Add(bytes.Length); };
        pair.A.Care.Rename("owl", "Large book", Noon);
        pair.Tick(2);
        Assert.InRange(Assert.Single(sizes), 1, 8192);
        Assert.Equal("Large book", pair.B.Care.DisplayName(Owl));
    }

    [Fact]
    public void LostCopyAcknowledgementDoesNotCountCopiedBondTwiceAtTakeover()
    {
        var pair = StartSync();
        pair.A.Care.Of("owl").Bond += 14;
        pair.A.Care.Rename("owl", "Copied", Noon);
        pair.Deliver = false;
        pair.Tick(1);
        pair.Link.Pass(PetFollow.Kind.SyncManifest);
        pair.Link.Pass(PetFollow.Kind.SyncRequest);
        pair.Link.Pass(PetFollow.Kind.SyncParts);
        pair.Link.Disconnect();
        pair.B.Follow.Recover();
        pair.B.Care.Of("owl").Bond += 17;
        pair.Deliver = true;
        pair.Connect();
        pair.Tick(22);
        Assert.Equal(290, pair.A.Care.Of("owl").Bond);
        Assert.Equal(290, pair.B.Care.Of("owl").Bond);
    }

    [Fact]
    public void BothTogetherKeepsBothDiariesAtFirstPairing()
    {
        var pair = NewPair();
        pair.Link.SyncA = pair.Link.SyncB = true;
        pair.A.Follow.EnableSurvey();
        pair.B.Follow.EnableSurvey();
        pair.B.Care.Of("owl").Diary.Add(new(Day, DiaryKind.Musing, "Other diary"));
        pair.Connect();
        pair.Tick(5);
        Assert.True(pair.A.Follow.CanChooseTogether);
        pair.A.Follow.ChooseTogether();
        pair.Link.Drain();
        pair.Tick(5);
        foreach (var node in new[] { pair.A, pair.B })
        {
            Assert.Contains(node.Care.AllDiary("owl"), d => d.Detail == "Other diary");
            Assert.Contains(node.Care.AllDiary("owl"), d => d.Detail == "Today");
            Assert.Equal("pets.follow.merged", node.Follow.SyncNoticeKey);
        }
    }

    [Fact]
    public void InterruptedCopyWriteRollsBackCareSelectionAndRevision()
    {
        var pair = StartSync();
        var mirror = pair.B.Care;
        var home = PetHome.Load(pair.B.Root)!;
        var (files, selected) = PetBundle.Decode(PetBundle.Pack(pair.A.Care, "cat", out _));
        var candidate = home with { CopyRevision = home.CopyRevision + 1 };
        files[PetBundle.Care] = Encoding.UTF8.GetBytes("""{"Names":{"owl":"Different"}}""");
        Assert.Throws<IOException>(() => PetBundleStorage.Replace(mirror.BundleFile, files, mirror.Snapshot(), selected,
            "owl", written =>
            {
                if (written != 2) return;
                var manifest = PetSync.Manifest(candidate.CopyRevision, PetSync.Describe(PetSync.Divide(PetBundle.Encode(files, selected))));
                pair.Link.Inject(pair.B, Packet(PetFollow.Kind.SyncManifest, home.Number, home.Ticket).Concat(manifest).ToArray());
                Assert.False(pair.Link.Has(PetFollow.Kind.SyncRequest));
                throw new IOException("Interrupted test write.");
            }, candidate,
            copy: true, skipBackup: true));
        Assert.Equal(home, PetHome.Load(pair.B.Root));
        Assert.Equal("owl", pair.B.Selected);
        Assert.Null(mirror.PendingKeyWidgetPet);
        Assert.False(PetBundleStorage.IsPending(mirror.BundleFile));
        Assert.DoesNotContain("Different", File.ReadAllText(mirror.BundleFile));
    }

    [Fact]
    public void DamagedBaseContentIsDiscardedEvenWhenItIsStillAValidBundle()
    {
        var pair = NewPair();
        var save = PetBundle.Pack(pair.A.Care, "owl", out _);
        PetBundleStorage.RememberSyncBase(pair.A.Root, "B", save);
        Assert.Equal(save, Assert.Single(PetBundleStorage.ReadSyncBases(pair.A.Root, "B")));
        var path = Assert.Single(Directory.GetFiles(pair.A.Root, "pet-follow-base-*.current"));
        var stored = File.ReadAllBytes(path);
        stored[0] ^= 0xff;
        File.WriteAllBytes(path, stored);
        Assert.Empty(PetBundleStorage.ReadSyncBases(pair.A.Root, "B"));
    }

    private Pair StartSync()
    {
        var pair = NewPair();
        pair.Link.SyncA = pair.Link.SyncB = true;
        pair.Connect();
        pair.A.Follow.Choose(true);
        pair.Link.Drain();
        pair.Tick(12);
        Assert.True(pair.B.Follow.CanAskOwner);
        return pair;
    }
}
