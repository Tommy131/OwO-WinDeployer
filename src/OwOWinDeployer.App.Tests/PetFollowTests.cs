using System.Buffers.Binary;
using System.Text.Json;
using System.Windows;
using OwOWinDeployer.App.Services.Infra;
using OwOWinDeployer.App.Services.Pets;
using OwOWinDeployer.App.Views.Common;
using OwOWinDeployer.App.Views.Pet;
using Xunit;

namespace OwOWinDeployer.App.Tests;

[Collection("Language")]
public sealed partial class PetFollowTests : IDisposable
{
    [Fact]
    public void OpenDialogsDeferTheAutomaticChoiceWithoutConsumingIt()
    {
        var pair = NewPair();
        pair.Connect();
        Assert.False(pair.A.Follow.ClaimChoicePrompt(dialogOpen: true));
        Assert.True(pair.A.Follow.ChoicePromptPending);
        Assert.False(pair.A.Follow.ClaimChoicePrompt(active: false, dialogOpen: true));
        Assert.True(pair.A.Follow.ClaimChoicePrompt(dialogOpen: false));
        Assert.False(pair.A.Follow.ChoicePromptPending);
        Assert.False(pair.A.Follow.ClaimChoicePrompt());
    }

    [Fact]
    public void HelloExchangesOnlyBoundedProgressAndLeavesTheSavesUnchanged()
    {
        var pair = NewPair();
        pair.A.Care.Rename("owl", "Hoot", Noon);
        pair.A.Care.CallUser("Private nickname", Noon);
        var record = pair.A.Care.Of("owl");
        record.MetOn = Day.AddDays(-3);
        record.Diary.Add(new(Day.AddDays(-2), DiaryKind.Musing, "Private diary entry"));
        record.Diary.Add(new(Day.AddDays(-2), DiaryKind.Musing, "Another private entry"));
        pair.A.Preview = () => PetChoicePreview.For(pair.A.Care, Owl, Day);
        pair.B.Preview = () => new("Luna", 1, 0);
        var sent = new List<byte[]>();
        pair.Link.Sending = bytes => sent.Add(bytes);
        pair.Connect();

        var local = pair.B.Follow.PeerChoicePreview;
        var remote = pair.A.Follow.PeerChoicePreview;
        Assert.Equal(new PetChoicePreview("Hoot", pair.A.Care.Level("owl"), 3), local);
        Assert.Equal(new PetChoicePreview("Luna", 1, 0), remote);
        Assert.All(sent, bytes =>
        {
            Assert.Equal((byte)PetFollow.Kind.Hello, bytes[0]);
            if (bytes.Length == 25) return;
            Assert.InRange(bytes.Length - 25, 4, PetChoicePreview.MaxBytes);
            Assert.Contains(PetChoicePreview.Read(bytes.AsSpan(25)), new[] { local, remote });
        });
        Assert.True(pair.A.Care.CanCare);
        Assert.True(pair.B.Care.CanCare);
        Assert.Null(PetHome.Load(pair.A.Root));
        Assert.Equal(0, PetFollowText.ChoiceDefault(local, remote));
        Assert.Equal(1, PetFollowText.ChoiceDefault(remote, local));
        Assert.Equal(2, PetFollowText.ChoiceDefault(local, local));
        Assert.Equal(2, PetFollowText.ChoiceDefault(local! with { DiaryDays = 0 }, remote! with { DiaryDays = 9 }));
        var text = PetFollowText.ChoiceBody(local, remote, "Laptop");
        Assert.Contains("Hoot", text);
        Assert.Contains("Luna", text);
        Assert.Contains($"Lv.{local!.Level}", text);
    }

    [Fact]
    public void LegacyHelloAndInvalidPreviewsKeepTheOriginalChoice()
    {
        var pair = NewPair();
        pair.A.Preview = () => new("Hoot", 4, 3);
        pair.Connect();
        Assert.Null(pair.A.Follow.PeerChoicePreview);
        var invalid = Packet(PetFollow.Kind.Hello, 0, Guid.Empty).Concat(new byte[] { 1, 0, 0, 0xff }).ToArray();
        pair.Link.Inject(pair.A, invalid);
        Assert.Null(pair.A.Follow.PeerChoicePreview);
        Assert.Null(new PetChoicePreview("Fake\nName", 1, 0).Encode());
        Assert.Null(new PetChoicePreview("Fake\u202eName", 1, 0).Encode());
        Assert.Null(new PetChoicePreview(new string('x', 49), 1, 0).Encode());
        Assert.Null(PetChoicePreview.Read([255, 0, 0, (byte)'x']));
        Assert.Null(PetChoicePreview.Read(new byte[PetChoicePreview.MaxBytes + 1]));
        Assert.Equal(2, PetFollowText.ChoiceDefault(pair.A.Follow.LocalChoicePreview, null));
        Assert.DoesNotContain("Hoot", PetFollowText.ChoiceBody(pair.A.Follow.LocalChoicePreview, null, "Laptop"));
        Assert.True(pair.A.Follow.CanChoose);
    }

    [Fact]
    public void ResettingTheOwnerRecordLetsBothDevicesChooseAgain()
    {
        var pair = Start();
        pair.Link.Disconnect();
        pair.A.Care.Rename("owl", "Owner progress", Noon);
        File.WriteAllText(Path.Combine(pair.A.Root, "pet-home.json"), "broken");
        pair.A.Restart();
        pair.Connect();
        Assert.True(pair.A.Follow.CanReset);
        pair.A.Follow.ResetDamaged();
        pair.Tick(9);
        Assert.True(pair.A.Follow.CanChoose);
        Assert.True(pair.A.Care.CanCare);
        Assert.False(pair.B.Care.CanCare);
        pair.A.Follow.Choose(keepHere: true);
        pair.Link.Drain();
        Assert.True(pair.A.Care.CanCare);
        Assert.False(pair.B.Care.CanCare);
        Assert.Equal("Owner progress", pair.B.Care.Household.Names["owl"]);
        Assert.NotEmpty(PetBundle.Backups(pair.B.Root));
    }

    [Fact]
    public void CommittedSeedWithLostStageIsRepairedFromTheOwner()
    {
        var pair = NewPair();
        pair.Connect();
        pair.A.Follow.Choose(keepHere: true);
        pair.Link.Pass(PetFollow.Kind.Seed);
        pair.Link.Pass(PetFollow.Kind.Saved);
        pair.Link.Disconnect();
        File.Delete(Path.Combine(pair.B.Root, "pet-follow.stage"));
        pair.B.Restart();
        pair.A.Care.Rename("owl", "Committed owner", Noon);
        pair.Connect();
        pair.Tick(9);
        Assert.True(pair.A.Care.CanCare);
        Assert.False(pair.B.Care.CanCare);
        Assert.Equal("Committed owner", pair.B.Care.Household.Names["owl"]);
        Assert.Contains(PetBundle.Backups(pair.B.Root), b => b.PetNames.Contains("Other owl"));
        Assert.Equal(PetHome.Load(pair.A.Root)!.Ticket, PetHome.Load(pair.B.Root)!.Ticket);
    }

    [Fact]
    public void ResettingTheMirrorWhileTheOwnerIsOnlineDoesNotActivateBoth()
    {
        var pair = Start();
        pair.Link.Disconnect();
        File.WriteAllText(Path.Combine(pair.B.Root, "pet-home.json"), "broken");
        pair.B.Restart();
        pair.Connect();
        pair.B.Follow.ResetDamaged();
        Assert.False(pair.B.Care.CanCare);
        Assert.True(pair.A.Care.CanCare);
        pair.Tick(9);
        Assert.False(pair.B.Follow.CanChoose);
        Assert.False(pair.B.Care.CanCare);
        Assert.True(pair.A.Care.CanCare);
        Assert.Equal(PetHome.Load(pair.A.Root)!.Ticket, PetHome.Load(pair.B.Root)!.Ticket);
        CheckSave(pair.B);
    }

    [Theory]
    [InlineData(true, true)]
    [InlineData(false, true)]
    [InlineData(true, false)]
    [InlineData(false, false)]
    public void BrokenSpareDesignIsOmittedButBrokenActiveDesignStaysHome(bool active, bool unreadable)
    {
        var pair = Start();
        var designs = Directory.CreateDirectory(Path.Combine(pair.A.Root, "pets"));
        var path = Path.Combine(designs.FullName, "missing.pet.json");
        File.WriteAllText(path, "{}");
        using var locked = unreadable ? File.Open(path, FileMode.Open, FileAccess.Read, FileShare.None) : null;
        if (active) pair.A.Selected = "missing";
        pair.Use(pair.B, 75);
        if (active)
        {
            Assert.True(pair.A.Care.CanCare);
            Assert.Equal("pets.follow.activeDesignUnavailable", pair.A.Follow.ErrorKey);
            pair.Deliver = false;
            pair.Use(pair.B, 125);
            pair.Link.Pass(PetFollow.Kind.Want);
            Assert.False(pair.Link.Has(PetFollow.Kind.Offer));
        }
        else
        {
            Assert.True(pair.B.Care.CanCare);
            Assert.Equal("pets.follow.partial", pair.A.Follow.ErrorKey);
            Assert.Equal("pets.follow.partial", pair.B.Follow.ErrorKey);
            CheckSave(pair.B);
        }
    }

    [Fact]
    public void ActivatingTheMainWindowCanClaimAPreviouslyDeferredChoiceOnlyOnce()
    {
        var pair = NewPair();
        pair.Connect();
        Assert.False(pair.A.Follow.ClaimChoicePrompt(active: false));
        Assert.False(pair.A.Follow.ClaimChoicePrompt(active: true, mayDisturb: false));
        Assert.True(pair.A.Follow.ClaimChoicePrompt(active: true));
        Assert.False(pair.A.Follow.ClaimChoicePrompt(active: true));
    }

    [Theory]
    [InlineData(true)]
    [InlineData(false)]
    public void AnOutingSettlesOnlyAfterTheReceiverIsReady(bool accept)
    {
        var pair = Start();
        pair.A.Travel = PetTravelState.Out;
        var settled = 0;
        pair.A.Care.PreparingDeparture += () =>
        {
            settled++;
            pair.A.Care.Of("owl").Diary.Add(new(Day, DiaryKind.Outing, "Accepted outing"));
        };
        pair.Deliver = false;
        pair.Use(pair.B, 75);
        pair.Link.Pass(PetFollow.Kind.Want);
        Assert.Equal(0, settled);
        Assert.True(pair.A.Care.CanCare);
        pair.B.Ready = accept;
        pair.Link.Pass(PetFollow.Kind.Probe);
        Assert.Equal(0, settled);
        if (!accept)
        {
            pair.Link.Pass(PetFollow.Kind.Rejected);
            Assert.Equal(0, settled);
            return;
        }
        pair.Link.Pass(PetFollow.Kind.Ready);
        pair.Link.Pass(PetFollow.Kind.Offer);
        pair.Link.Pass(PetFollow.Kind.Saved);
        pair.Link.Pass(PetFollow.Kind.Yours, sender: "A");
        Assert.Equal(1, settled);
        Assert.True(pair.B.Care.CanCare);
        Assert.Single(pair.B.Care.AllDiary("owl"), d => d.Detail == "Accepted outing");
    }
    private readonly string _root = Directory.CreateTempSubdirectory("pet-follow-").FullName;
    private static readonly DateOnly Day = new(2026, 12, 27);
    private static readonly DateTime Noon = new(2026, 12, 27, 12, 0, 0, DateTimeKind.Utc);
    private static readonly PetDesign Owl = PetLibrary.FindBuiltIn("owl")!;

    [Theory]
    [InlineData((int)PetTravelState.Awake, true, false, false, false)]
    [InlineData((int)PetTravelState.Dozing, false, true, false, true)]
    [InlineData((int)PetTravelState.Asleep, false, true, true, true)]
    [InlineData((int)PetTravelState.Out, false, true, false, false)]
    [InlineData((int)PetTravelState.Dizzy, false, true, false, true)]
    [InlineData((int)PetTravelState.Awake, false, false, false, false)]
    public void DepartureAndArrivalHaveSeparatePresenceRules(int travelState, bool locked, bool mayDisturb, bool bedtime, bool animate)
    {
        var state = (PetTravelState)travelState;
        var idle = TimeSpan.FromSeconds(12);
        var p = new PetPresence(mayDisturb, locked ? TimeSpan.Zero : idle, locked, bedtime, State: state);
        Assert.True(p.CanGive(idle));
        Assert.Equal(mayDisturb && !locked && !bedtime, p.CanReceive);
        Assert.Equal(animate, p.Animate);
        Assert.Equal(state == PetTravelState.Dizzy, p.WaitForDizziness);
        Assert.Equal(p.CanReceive, (p with { Visible = false }).CanReceive);
        Assert.False((p with { Visible = false }).Animate);
        Assert.True((p with { Visible = false }).CanGive(idle));
    }

    [Fact]
    public void LockedSenderSettlesAnOutingBeforeTakingItsSnapshot()
    {
        var pair = Start();
        pair.A.Ready = false;
        pair.A.Locked = true;
        var prepared = 0;
        pair.A.Care.PreparingDeparture += () =>
        {
            prepared++;
            pair.A.Care.Of("owl").Diary.Add(new(Day, DiaryKind.Outing, "Finished outing"));
        };
        pair.B.Idle = pair.A.Idle = TimeSpan.Zero;
        pair.Tick(75);
        Assert.True(pair.B.Care.CanCare);
        Assert.Equal(1, prepared);
        Assert.Single(pair.B.Care.AllDiary("owl"), d => d.Detail == "Finished outing");
    }

    [Fact]
    public void InitialChoiceKeepsBothSavesLiveUntilTheUserChooses()
    {
        var pair = NewPair();
        pair.Connect();
        Assert.True(pair.A.Follow.ClaimChoicePrompt());
        Assert.False(pair.A.Follow.ClaimChoicePrompt());
        pair.A.Care.Rename("owl", "Kept progress", Noon);
        pair.B.Care.Rename("owl", "Backed up progress", Noon);
        pair.A.Follow.Choose(true);
        pair.Link.Drain();
        Assert.Equal("Kept progress", pair.B.Care.Household.Names["owl"]);
        Assert.Contains(PetBundle.Backups(pair.B.Root), b => b.PetNames.Contains("Backed up progress"));
    }

    [Fact]
    public void UnpairArchivesAnUncommittedSeedAndReleasesTheLocalPet()
    {
        var pair = NewPair();
        pair.Connect();
        pair.A.Follow.Choose(true);
        pair.Link.Pass(PetFollow.Kind.Seed);
        Assert.False(pair.B.Care.CanCare);
        pair.Link.Disconnect();
        pair.Link.Paired = false;
        pair.Tick(1);
        Assert.True(pair.B.Care.CanCare);
        Assert.Equal("Other owl", pair.B.Care.Household.Names["owl"]);
        Assert.Single(Directory.GetFiles(pair.B.Root, "pet-follow-abandoned-*.stage"));
        Assert.False(File.Exists(Path.Combine(pair.A.Root, "pet-follow.choice")));
    }

    [Theory]
    [InlineData("pet-home.json")]
    [InlineData("pet-follow.stage")]
    public void LockedMetadataRetriesAndDamagedMetadataCanBeSetAside(string name)
    {
        var pair = NewPair();
        var path = Path.Combine(pair.A.Root, name);
        using (File.Open(path, FileMode.Create, FileAccess.ReadWrite, FileShare.None))
        {
            pair.A.Restart();
            Assert.False(pair.A.Care.CanCare);
            Assert.False(pair.A.Follow.CanReset);
        }
        File.Delete(path);
        pair.Tick(4);
        Assert.True(pair.A.Care.CanCare);
        File.WriteAllText(path, "broken");
        pair.A.Restart();
        Assert.True(pair.A.Follow.CanReset);
        pair.A.Follow.ResetDamaged();
        Assert.True(pair.A.Care.CanCare);
        Assert.Single(Directory.GetFiles(pair.A.Root, name + ".damaged-*"));
        CheckSave(pair.A);
    }

    [Theory]
    [InlineData(true)]
    [InlineData(false)]
    public void RejectionOrReturningUserReleasesTheSenderAndBacksOff(bool reject)
    {
        var pair = Start();
        pair.Deliver = false;
        pair.Use(pair.B, 75);
        pair.Link.Pass(PetFollow.Kind.Want);
        Assert.False(pair.A.Care.CanCare);
        if (reject)
        {
            pair.B.Ready = false;
            pair.Link.Pass(PetFollow.Kind.Offer);
            pair.Link.Pass(PetFollow.Kind.Rejected);
        }
        else
        {
            pair.A.Idle = TimeSpan.Zero;
            pair.Tick(1);
        }
        Assert.True(pair.A.Care.CanCare);
        pair.Link.Pass(PetFollow.Kind.Want);
        Assert.True(pair.A.Care.CanCare);
    }

    [Fact]
    public void MissingRecoveryCopyStillAllowsTakingOverFromTheLocalSave()
    {
        var pair = Start();
        pair.Link.Disconnect();
        pair.B.Follow.Recover();
        pair.Connect();
        Assert.True(PetHome.Load(pair.A.Root)!.CopyMissing);
        pair.Link.Disconnect();
        Assert.True(pair.A.Follow.CanRecover);
        pair.A.Follow.Recover();
        Assert.True(pair.A.Care.CanCare);
        CheckSave(pair.A);
    }

    [Fact]
    public void SkippedDesignDoesNotBlockTheRecoveryCopyAndBothSidesReportIt()
    {
        var pair = Start();
        pair.Link.Disconnect();
        pair.B.Follow.Recover();
        var designs = Directory.CreateDirectory(Path.Combine(pair.B.Root, "pets"));
        File.WriteAllText(Path.Combine(designs.FullName, "missing.pet.json"), "{}");
        pair.B.Selected = "missing";
        pair.B.Care.Household.Current = "missing";
        pair.Connect();
        pair.Tick(9);
        Assert.False(PetHome.Load(pair.A.Root)!.CopyMissing);
        Assert.Equal("pets.follow.partial", pair.A.Follow.ErrorKey);
        Assert.Equal("pets.follow.partial", pair.B.Follow.ErrorKey);
        Assert.Equal("owl", pair.A.Care.Household.Current);
        CheckSave(pair.A);
    }

    [Fact]
    public void WorkerCompletionRejectsAChangedSnapshotBeforeSendingAnOffer()
    {
        var pair = Start();
        using var posted = new System.Collections.Concurrent.BlockingCollection<Action>();
        pair.A.Attach(action => posted.Add(action));
        pair.Deliver = false;
        pair.Use(pair.B, 75);
        pair.Link.Pass(PetFollow.Kind.Want);
        Assert.False(pair.A.Care.CanCare);
        Assert.True(posted.TryTake(out var completion, TimeSpan.FromSeconds(10)));
        pair.A.Care.Of("owl").Bond = 333;
        completion!();
        Assert.False(pair.Link.Has(PetFollow.Kind.Offer));
        Assert.True(pair.A.Care.CanCare);
        Assert.Equal(333, new PetCare(Path.Combine(pair.A.Root, "pet-care.json")).Of("owl").Bond);
    }

    [Fact]
    public void WorkerStagesAndInstallsBeforePublishingOnTheCallingThread()
    {
        var pair = Start();
        using var posted = new System.Collections.Concurrent.BlockingCollection<Action>();
        pair.B.Attach(action => posted.Add(action));
        pair.Deliver = false;
        pair.Use(pair.B, 75);
        pair.Link.Pass(PetFollow.Kind.Want);
        pair.Link.Pass(PetFollow.Kind.Offer);
        Assert.True(posted.TryTake(out var completion, TimeSpan.FromSeconds(10)));
        Assert.True(File.Exists(Path.Combine(pair.B.Root, "pet-follow.stage")));
        Assert.False(pair.Link.Has(PetFollow.Kind.Saved));
        completion!();
        pair.Link.Pass(PetFollow.Kind.Saved);
        pair.Link.Pass(PetFollow.Kind.Yours, sender: "A");
        Assert.True(posted.TryTake(out completion, TimeSpan.FromSeconds(10)));
        Assert.Equal("B", PetHome.Load(pair.B.Root)!.Owner);
        Assert.False(pair.B.Care.CanCare);
        completion!();
        Assert.True(pair.B.Care.CanCare);
        CheckSave(pair.B);
    }

    [Fact]
    public void CrossingHonorsReducedMotion()
    {
        Assert.True(KeyWidgetWindow.AnimateCrossing(true, true, true, false));
        Assert.False(KeyWidgetWindow.AnimateCrossing(false, true, true, false));
        Assert.False(KeyWidgetWindow.AnimateCrossing(true, true, true, true));
    }

    [Fact]
    public void TwentyCrossingsKeepLevelFoodAndDiaryAndRefreshTheSave()
    {
        var pair = Start();
        var source = pair.A;
        var target = pair.B;
        for (var i = 0; i < 20; i++)
        {
            var old = target.Care.Household;
            var replaced = 0;
            void Changed() => replaced++;
            target.Care.BundleReplaced += Changed;
            pair.Use(target, 75);
            target.Care.BundleReplaced -= Changed;
            Assert.NotSame(old, target.Care.Household);
            Assert.Equal(1, replaced);
            Assert.Equal(PetCrossing.Depart, source.Crossings.Last());
            Assert.Equal(PetCrossing.Arrive, target.Crossings.Last());
            Assert.Single(new[] { source, target }, n => n.Follow.Owns);
            Assert.True(target.Care.CanCare);
            Assert.False(source.Care.CanCare);
            CheckSave(target);
            (source, target) = (target, source);
        }
        Assert.Equal(21, PetHome.Load(source.Root)!.Number);
        Assert.Equal(21, PetHome.Load(target.Root)!.Number);
        Assert.Equal(20, pair.A.Crossings.Count);
        Assert.Equal(20, pair.B.Crossings.Count);
        Assert.Single(PetBundle.Backups(pair.B.Root), b => Path.GetFileName(b.File).StartsWith("kept-"));
    }

    [Theory]
    [InlineData(0)]
    [InlineData(1)]
    [InlineData(2)]
    [InlineData(3)]
    public void DisconnectAtEveryHandoffBoundaryThenRestart(int delivered)
    {
        var pair = Start();
        pair.Deliver = false;
        pair.Use(pair.B, 75);
        pair.Link.Pass(PetFollow.Kind.Want);
        if (delivered >= 1) pair.Link.Pass(PetFollow.Kind.Offer);
        if (delivered >= 2) pair.Link.Pass(PetFollow.Kind.Saved);
        if (delivered >= 3) pair.Link.Pass(PetFollow.Kind.Yours, sender: "A");
        pair.Link.Disconnect();
        Assert.Equal(delivered < 2, pair.A.Follow.Owns);
        Assert.Equal(delivered == 3, pair.B.Follow.Owns);
        Assert.True(new[] { pair.A, pair.B }.Count(n => n.Care.CanCare) <= 1);

        pair.A.Restart();
        pair.B.Restart();
        pair.Deliver = true;
        pair.Connect();
        Assert.Equal(delivered < 2, pair.A.Follow.Owns);
        Assert.Equal(delivered >= 2, pair.B.Follow.Owns);
        CheckSave(delivered < 2 ? pair.A : pair.B);
    }

    [Fact]
    public void StayPutUntilContinuousUseAndBothPetsAreReady()
    {
        var pair = Start();
        pair.Use(pair.B, 8);
        Assert.True(pair.A.Follow.Owns);
        pair.Use(pair.A, 5);
        pair.Use(pair.B, 8);
        Assert.True(pair.A.Follow.Owns);

        pair.B.Ready = false;
        pair.Use(pair.B, 75);
        Assert.True(pair.A.Follow.Owns);

        pair.B.Ready = true;
        pair.A.Idle = pair.B.Idle = TimeSpan.Zero;
        pair.Tick(75);
        Assert.True(pair.A.Follow.Owns);
        pair.Use(pair.B, 20);
        Assert.True(pair.B.Follow.Owns);

        pair.Use(pair.A, 25);
        Assert.True(pair.B.Follow.Owns);
        pair.Use(pair.A, 50);
        Assert.True(pair.A.Follow.Owns);
    }

    [Fact]
    public void MirrorCannotCareAndUnpairedCareStillWorks()
    {
        var pair = NewPair();
        pair.A.Care.Rename("owl", "Before pairing", Noon);
        Assert.Equal("Before pairing", pair.A.Care.Household.Names["owl"]);
        pair.Connect();
        pair.A.Follow.Choose(keepHere: true);
        pair.Link.Drain();
        var mirror = pair.B.Care;
        var snapshot = JsonSerializer.Serialize(mirror.Household);
        Assert.Equal(Serving.None, mirror.Feed(Snack.Water, Noon, Day));
        mirror.Stroke(Noon, Day);
        mirror.Spend(TimeSpan.FromHours(2), Noon, Day);
        mirror.Rename("owl", "Away", Noon);
        mirror.Welcome(Owl, Noon, Day);
        mirror.Dawn(Noon, null);
        mirror.Dream(Noon, Day);
        mirror.Outing(TimeSpan.FromHours(1), Noon, Day);
        mirror.Earn(Owl, Noon);
        mirror.Of("cat");
        using var tasks = new DailyTasks(mirror, () => Owl, () => new(_ => true, 0, 0, 0, false));
        Assert.False(tasks.IsActive);
        Assert.Empty(tasks.Today());
        Assert.Equal(snapshot, JsonSerializer.Serialize(mirror.Household));
        Assert.True(pair.B.Follow.IsAway);
        Assert.Equal("A", pair.B.Follow.PeerName);
    }

    [Fact]
    public void KeepTheOtherPetAndPreserveLocalPreferences()
    {
        var pair = NewPair();
        pair.B.Selected = "cat";
        pair.B.Care.Rename("cat", "B's cat", Noon);
        const string preferences = """{"KeyWidgetBedtime":true,"KeyWidgetBedtimeFrom":1220,"KeyWidgetMusic":false,"KeyWidgetReminders":true}""";
        var settings = Path.Combine(pair.A.Root, "settings.json");
        File.WriteAllText(settings, preferences);
        pair.Connect();
        Assert.True(pair.A.Follow.CanChoose);
        pair.A.Follow.Choose(keepHere: false);
        pair.Link.Drain();

        Assert.True(pair.B.Follow.Owns);
        Assert.False(pair.A.Follow.Owns);
        Assert.Equal("cat", pair.A.Selected);
        Assert.Equal("B's cat", pair.A.Care.Household.Names["cat"]);
        Assert.Equal(preferences, File.ReadAllText(settings));
        var backup = Assert.Single(PetBundle.Backups(pair.A.Root));
        var (files, _) = PetBundleStorage.ReadBackup(pair.A.Root, backup.File, detailsOnly: false);
        Assert.Equal(259, PetCare.ParseBundleHousehold(PetBundle.DecodeText(files[PetBundle.Care]!)).Pets["owl"].Bond);
    }

    [Theory]
    [InlineData(true)]
    [InlineData(false)]
    public void InitialChoiceSurvivesRestartBeforeCommit(bool keepHere)
    {
        var pair = NewPair();
        pair.Connect();
        pair.A.Follow.Choose(keepHere);
        if (!keepHere) pair.Link.Pass(PetFollow.Kind.Choose);
        pair.Link.Pass(PetFollow.Kind.Seed);
        pair.Link.Disconnect();
        pair.A.Restart();
        pair.B.Restart();
        pair.Connect();
        Assert.Equal(keepHere, pair.A.Follow.Owns);
        Assert.Equal(!keepHere, pair.B.Follow.Owns);
        Assert.Single(PetBundle.Backups((keepHere ? pair.B : pair.A).Root));
    }

    [Fact]
    public void OfflineRecoveryBacksUpTheOlderOwnersDivergentSaveAndResyncs()
    {
        var pair = Start();
        pair.A.Care.Rename("owl", "Offline progress", Noon);
        Assert.False(pair.B.Follow.CanRecover);
        pair.Link.Disconnect();
        Assert.True(pair.B.Follow.CanRecover);
        Assert.False(pair.B.Care.CanCare);
        pair.B.Follow.Recover();
        pair.B.Care.Rename("owl", "Recovered", Noon);

        pair.Connect();
        pair.Tick(6);
        Assert.False(pair.A.Follow.Owns);
        Assert.True(pair.B.Follow.Owns);
        Assert.Equal("Recovered", pair.A.Care.Household.Names["owl"]);
        var backup = Assert.Single(PetBundle.Backups(pair.A.Root), b => Path.GetFileName(b.File).StartsWith("kept-"));
        Assert.Contains("Offline progress", backup.PetNames);
        pair.Link.Disconnect();
        Assert.True(pair.A.Follow.CanRecover);
    }

    [Fact]
    public void MalformedUnsolicitedAndUnpermittedFramesCannotChangeTheSave()
    {
        var pair = Start();
        pair.B.Idle = TimeSpan.Zero;
        pair.A.Idle = TimeSpan.FromMinutes(1);
        pair.Tick(75);
        // Stop transfer before testing forged acknowledgements and recovery claims.
        pair.A.Ready = false;
        pair.Use(pair.A, 75);
        var source = pair.B;
        var mirror = pair.A;
        var before = File.ReadAllBytes(Path.Combine(mirror.Root, "pet-care.json"));
        pair.Link.Inject(mirror, Packet(PetFollow.Kind.Recovered, long.MaxValue, Guid.NewGuid()));
        pair.Link.Inject(source, Packet(PetFollow.Kind.Saved, 3, Guid.NewGuid()));
        pair.Link.Inject(mirror, [255, 0]);
        Assert.True(source.Follow.Owns);
        Assert.False(mirror.Follow.Owns);
        Assert.Equal(before, File.ReadAllBytes(Path.Combine(mirror.Root, "pet-care.json")));

        pair.Link.Disconnect();
        pair.Link.Inject(mirror, Packet(PetFollow.Kind.Recovered, 3, Guid.NewGuid()));
        Assert.False(mirror.Follow.Owns);
    }

    [Theory]
    [InlineData(true)]
    [InlineData(false)]
    public void InvalidBundleOrFailedStageWriteDoesNotEarnAnAck(bool corruptPayload)
    {
        var pair = Start();
        pair.Deliver = false;
        pair.Use(pair.B, 75);
        pair.Link.Pass(PetFollow.Kind.Want);
        if (!corruptPayload) Directory.CreateDirectory(Path.Combine(pair.B.Root, "pet-follow.stage"));
        pair.Link.Pass(PetFollow.Kind.Offer, edit: corruptPayload ? bytes => bytes[25] ^= 0xff : null);
        Assert.False(pair.Link.Has(PetFollow.Kind.Saved));
        Assert.True(pair.A.Follow.Owns);
        Assert.False(pair.B.Follow.Owns);
        Assert.NotNull(pair.B.Follow.ErrorKey);
        pair.Link.Disconnect();
        Assert.True(pair.A.Care.CanCare);
        CheckSave(pair.A);
        CheckSave(pair.B);
    }

    [Fact]
    public void OfflineRecoveryCanUseAnAcknowledgedCopyBeforeTheCommitArrives()
    {
        var pair = Start();
        pair.A.Care.Rename("owl", "Last copy received", Noon);
        pair.Deliver = false;
        pair.Use(pair.B, 75);
        pair.Link.Pass(PetFollow.Kind.Want);
        pair.Link.Pass(PetFollow.Kind.Offer);
        pair.Link.Pass(PetFollow.Kind.Saved);
        pair.Link.Disconnect();
        pair.B.Follow.Recover();
        Assert.True(pair.B.Care.CanCare);
        Assert.False(pair.A.Care.CanCare);
        Assert.Equal("Last copy received", pair.B.Care.Household.Names["owl"]);
        pair.Deliver = true;
        pair.Connect();
        pair.Tick(6);
        Assert.Equal(PetHome.Load(pair.A.Root)!.Ticket, PetHome.Load(pair.B.Root)!.Ticket);
        CheckSave(pair.B);
    }

    [Fact]
    public void SenderCanTakeItsPetBackWhenTheCommitWasLost()
    {
        var pair = Start();
        pair.Deliver = false;
        pair.Use(pair.B, 75);
        pair.Link.Pass(PetFollow.Kind.Want);
        pair.Link.Pass(PetFollow.Kind.Offer);
        pair.Link.Pass(PetFollow.Kind.Saved);
        pair.Link.Disconnect();
        pair.A.Follow.Recover();
        Assert.True(pair.A.Follow.Owns);
        Assert.False(pair.B.Follow.Owns);

        pair.Deliver = true;
        pair.Connect();
        pair.Use(pair.B, 90);
        Assert.False(pair.A.Follow.Owns);
        Assert.True(pair.B.Follow.Owns);
        Assert.Equal(4, PetHome.Load(pair.B.Root)!.Number);
        CheckSave(pair.B);
    }

    [Theory]
    [InlineData(true)]
    [InlineData(false)]
    public void RePairOffersAChoiceAndIgnoresHomesFromPreviousPartners(bool keepHere)
    {
        var pair = Start();
        pair.Link.Disconnect();
        Assert.False(pair.A.Follow.PartnerRemoved);
        Assert.True(pair.A.Care.CanCare);

        new PetHome("C", 42) { Partner = "retired", Ticket = Guid.NewGuid() }.Save(pair.B.Root);
        pair.B.Restart("C");
        pair.B.Care.Rename("owl", "New computer's owl", Noon);
        pair.Tick(1);
        Assert.True(pair.A.Follow.AwaitingNewPartner);

        pair.Connect();
        pair.Link.Inject(pair.A, Packet(PetFollow.Kind.Recovered, 2, Guid.NewGuid()));
        Assert.True(pair.A.Follow.CanChoose);
        Assert.True(pair.A.Care.CanCare);
        Assert.True(pair.B.Care.CanCare);
        Assert.Equal("B", PetHome.Load(pair.A.Root)!.Partner);
        Assert.Equal("retired", PetHome.Load(pair.B.Root)!.Partner);
        pair.A.Follow.Choose(keepHere);
        pair.Link.Drain();
        Assert.Equal(keepHere, pair.A.Care.CanCare);
        Assert.Equal(!keepHere, pair.B.Care.CanCare);
        Assert.Equal("C", PetHome.Load(pair.A.Root)!.Partner);
        Assert.Equal("A", PetHome.Load(pair.B.Root)!.Partner);
        Assert.Equal(1, PetHome.Load(pair.A.Root)!.Number);
        var losing = keepHere ? pair.B : pair.A;
        var expectedName = keepHere ? "New computer's owl" : Owl.Name;
        Assert.Contains(PetBundle.Backups(losing.Root), backup => backup.PetNames.Contains(expectedName));
        pair.Use(losing, 75);
        Assert.True(losing.Care.CanCare);
    }

    [Fact]
    public void RePairWhileAwayRequiresRecoveryBeforeChoosing()
    {
        var pair = Start();
        pair.Link.Disconnect();
        new PetHome("C", 42) { Partner = "retired", Ticket = Guid.NewGuid() }.Save(pair.A.Root);
        pair.A.Restart("C");
        pair.Connect();
        Assert.False(pair.B.Follow.CanChoose);
        Assert.True(pair.B.Follow.IsAway);
        Assert.True(pair.B.Follow.CanRecover);
        Assert.Contains("A", PetFollowText.Status(pair.B.Follow));
        pair.B.Follow.Recover();
        pair.Tick(6);
        Assert.True(pair.B.Follow.CanChoose);
        pair.B.Follow.Choose(keepHere: true);
        pair.Link.Drain();
        Assert.True(pair.B.Care.CanCare);
        Assert.False(pair.A.Care.CanCare);
        CheckSave(pair.B);
    }

    [Theory]
    [InlineData(true)]
    [InlineData(false)]
    public void OnlinePeerWithPetsOffLeavesStatusAndAllowsRecovery(bool turnOffHere)
    {
        var pair = Start();
        Assert.False(pair.B.Follow.CanRecover);
        pair.Link.AllowA = turnOffHere;
        pair.Link.AllowB = !turnOffHere;
        pair.Tick(1);
        Assert.True(pair.Link.Connected);
        Assert.True(pair.B.Follow.IsAway);
        Assert.True(pair.B.Follow.CanRecover);
        Assert.Contains("A", PetFollowText.Status(pair.B.Follow));
        pair.B.Follow.Recover();
        Assert.True(pair.B.Care.CanCare);
        pair.Link.AllowA = pair.Link.AllowB = true;
        pair.Tick(6);
        Assert.False(pair.A.Care.CanCare);
        Assert.True(pair.B.Care.CanCare);
    }

    [Fact]
    public void LateAttachLeavesTheLivePetAloneUntilThePetsChannelOpens()
    {
        var pair = NewPair();
        var care = pair.A.Care;
        var household = care.Household;
        var notified = 0;
        care.HomeChanged += () => notified++;
        pair.Link.Connected = true;
        pair.Link.AllowA = false;
        pair.A.Attach();
        pair.Tick(5);
        Assert.Same(household, care.Household);
        Assert.True(care.CanCare);
        Assert.Equal(1, notified);   // Once: the menu says why the pet cannot go over.

        pair.Link.AllowA = true;
        pair.A.Attach();
        pair.B.Attach();
        pair.Link.Drain();
        Assert.Same(household, care.Household);
        Assert.True(pair.A.Follow.CanChoose);
        Assert.True(care.CanCare);
        Assert.True(notified > 0);
    }

    [Fact]
    public void InterruptedReplacementRollsBackOwnershipWithTheSave()
    {
        var pair = Start();
        var originalHome = PetHome.Load(pair.B.Root)!;
        var next = originalHome.TransferTo("B") with { Partner = "A", Ticket = Guid.NewGuid() };
        pair.A.Care.Rename("owl", "New copy", Noon);
        var bytes = PetBundle.Pack(pair.A.Care, pair.A.Selected, out _);
        Assert.Throws<PowerCut>(() => pair.B.Care.ReplaceBundle(bytes, pair.B.Selected, _ =>
        {
            if (PetHome.Load(pair.B.Root) == next) throw new PowerCut();
        }, home: next));
        Assert.Equal(next, PetHome.Load(pair.B.Root));

        pair.Link.Disconnect();
        pair.B.Restart();
        Assert.Equal(originalHome, PetHome.Load(pair.B.Root));
        Assert.False(pair.B.Care.CanCare);
        Assert.False(pair.B.Care.Household.Names.ContainsKey("owl"));
        Assert.Null(pair.B.Care.PendingKeyWidgetPet);
        CheckSave(pair.B);
    }

    [Theory]
    [InlineData(true)]
    [InlineData(false)]
    public void HabitsStartWithTheChosenOwnerAndStaySeparateFromComputerSettings(bool keepHere)
    {
        var pair = NewPair();
        var here = new AppSettings { KeyWidgetMusic = true, KeyWidgetScale = 1.5, KeyWidgetShowKeys = true, QuotaWatch = true };
        var there = new AppSettings { KeyWidgetBedtime = false, KeyWidgetBedtimeFrom = 1080, KeyWidgetBedtimeTo = 510,
            KeyWidgetTrips = false, KeyWidgetFarewell = false, KeyWidgetBedtimeWake = true, KeyWidgetReminders = true,
            KeyWidgetReminderMinutes = 30, KeyWidgetClickThrough = true };
        var wanted = PetHabits.Read(keepHere ? here : there);
        pair.A.Follow.UseHabits(here, () => { });
        pair.B.Follow.UseHabits(there, () => { });
        pair.Connect();
        Assert.Null(here.PetHabitRevision);
        Assert.Null(there.PetHabitRevision);
        pair.A.Follow.Choose(keepHere);
        pair.Link.Drain();
        pair.Tick(9);
        Assert.Equal(wanted, PetHabits.Read(here));
        Assert.Equal(wanted, PetHabits.Read(there));
        Assert.True(here.KeyWidgetMusic && here.KeyWidgetShowKeys && here.QuotaWatch);
        Assert.Equal(1.5, here.KeyWidgetScale);
        Assert.False(there.KeyWidgetMusic || there.KeyWidgetShowKeys || there.QuotaWatch);
        Assert.True(there.KeyWidgetClickThrough);
        Assert.Equal(1L, here.PetHabitRevision?.Number);
    }

    [Fact]
    public void HabitsOfflineEditsSurviveSettingsRoundTripAndConvergeWithoutEcho()
    {
        var pair = Start();
        var here = new AppSettings();
        var there = new AppSettings();
        var writes = 0;
        pair.A.Follow.UseHabits(here, () => { });
        pair.B.Follow.UseHabits(there, () => writes++);
        pair.Tick(6);
        Assert.NotNull(there.PetHabitRevision);
        pair.Link.Disconnect();
        pair.Link.AllowB = false;
        pair.Connect();
        Assert.False(pair.A.Follow.HabitsShared);
        here.KeyWidgetBedtimeTo = 90;
        here.PetHabitRevision = here.PetHabitRevision!.Edit();
        there.KeyWidgetBedtimeTo = 990;
        there.PetHabitRevision = there.PetHabitRevision!.Edit();
        var persisted = JsonSerializer.Deserialize<AppSettings>(JsonSerializer.Serialize(there))!;
        Assert.Equal(there.PetHabitRevision, persisted.PetHabitRevision);
        pair.B.Follow.UseHabits(persisted, () => writes++);
        pair.A.Follow.HabitsChanged();
        pair.B.Follow.HabitsChanged();
        pair.Tick(5);
        Assert.Equal(90, here.KeyWidgetBedtimeTo);
        pair.Link.Disconnect();
        pair.Link.AllowB = true;
        pair.Connect();
        pair.Tick(8);
        Assert.Equal(990, here.KeyWidgetBedtimeTo);
        Assert.Equal(here.PetHabitRevision!.Number, persisted.PetHabitRevision!.Number);
        Assert.Equal(pair.B.Link.Id, here.PetHabitRevision.Writer);
        var saved = writes;
        pair.Tick(12);
        Assert.Equal(saved, writes);

        var bad = Packet(PetFollow.Kind.Habits, 50, Guid.Empty).Concat(new byte[] { 32, 160, 5, 0, 0, 30, 0 }).ToArray();
        pair.Link.Inject(pair.A, bad);
        Assert.Equal(990, here.KeyWidgetBedtimeTo);
    }

    [Theory]
    [InlineData(0, 480, 30, true)]
    [InlineData(1440, 480, 30, false)]
    [InlineData(0, 1440, 30, false)]
    [InlineData(0, 481, 30, true)]
    [InlineData(0, 480, 45, false)]
    public void HabitsCheckTimesAndIntervals(int from, int to, int every, bool valid)
    {
        var habits = new PetHabits(true, from, to, true, true, true, every, false);
        var bytes = habits.Encode(true);
        Assert.Equal(valid ? habits : null, PetHabits.Decode(bytes));
        Assert.Null(PetHabits.Decode(bytes[..^1]));
        bytes[0] |= 128;
        Assert.Null(PetHabits.Decode(bytes));
    }

    [Theory]
    [InlineData(false)]
    [InlineData(true)]
    public void RestoredHabitsUseTheLocalDeviceAndAdvanceItsRevision(bool otherComputer)
    {
        var local = new AppSettings { PetHabitRevision = new("A", "B", 24, "B") };
        var backup = new AppSettings { KeyWidgetBedtime = false,
            PetHabitRevision = otherComputer ? new("C", "D", 120, "C") : new("A", "B", 5, "A") };
        var source = JsonSerializer.SerializeToUtf8Bytes(backup);
        var restored = JsonSerializer.Deserialize<AppSettings>(AppRestore.Merge("settings.json", source,
            JsonSerializer.SerializeToUtf8Bytes(local), otherComputer))!;
        Assert.False(restored.KeyWidgetBedtime);
        Assert.Equal(new PetHabitRevision("A", "B", 25, "A"), restored.PetHabitRevision);
        if (otherComputer) Assert.Null(JsonSerializer.Deserialize<AppSettings>(
            AppRestore.Merge("settings.json", source, local: null, otherComputer: true))!.PetHabitRevision);
    }

    [Fact]
    public void OfflineNoticeWaitsSuppressesAndOnlyNotifiesOncePerLoss()
    {
        var pair = Start();
        pair.Link.Disconnect();
        pair.B.Bedtime = true;
        pair.Tick(9);
        Assert.False(pair.B.Follow.OfflineNotice);
        pair.Tick(2);
        Assert.False(pair.B.Follow.OfflineNotice);
        pair.B.Bedtime = false;
        pair.B.Ready = false;
        pair.Tick(1);
        Assert.False(pair.B.Follow.OfflineNotice);
        pair.B.Ready = true;
        pair.Tick(1);
        Assert.True(pair.B.Follow.OfflineNotice);
        Assert.True(pair.B.Follow.ClaimOfflineNotice());
        Assert.False(pair.B.Follow.ClaimOfflineNotice());
        Assert.False(pair.A.Follow.OfflineNotice);
        pair.Connect();
        Assert.False(pair.B.Follow.OfflineNotice);
        pair.Link.Disconnect();
        pair.Tick(10);
        Assert.True(pair.B.Follow.ClaimOfflineNotice());
        pair.B.Follow.Recover();
        Assert.False(pair.B.Follow.OfflineNotice);
        Assert.True(pair.B.Follow.Owns);
    }

    [Theory]
    [InlineData(true, false, 1)]
    [InlineData(false, false, 0)]
    [InlineData(false, true, -1)]
    public void ModalOwnerPrefersTheActiveVisibleWindow(bool active, bool mainMinimized, int expected)
    {
        Assert.Equal(expected, ModalWindow.OwnerIndex([(true, mainMinimized, false), (true, false, active), (false, false, true)], 0));
        Assert.Equal(-1, ModalWindow.OwnerIndex([(false, false, false), (true, true, true)], 0));
    }

    [Theory]
    [InlineData(true)]
    [InlineData(false)]
    public void NewChoiceProtocolCanStillSettleWithAFormerPeer(bool chooserIsNew)
    {
        var pair = NewPair();
        var upgraded = chooserIsNew ? pair.A : pair.B;
        upgraded.Follow.EnableSurvey();
        upgraded.Follow.UseHabits(new AppSettings(), () => { });
        pair.Connect();
        pair.Tick(9);
        Assert.True(pair.A.Follow.CanChoose);
        Assert.Null(pair.A.Follow.MultipleChoice);
        pair.A.Follow.Choose(keepHere: true);
        pair.Link.Drain();
        Assert.True(pair.A.Follow.Owns);
        Assert.False(pair.B.Follow.Owns);
    }

    [Fact]
    public void FirstChoiceCancelAndInvalidSurveyLeaveBothOriginals()
    {
        var pair = MultiplePair(connect: false);
        pair.ConnectWithoutDraining();
        pair.Link.Pass(PetFollow.Kind.SurveyHello);
        pair.Link.Pass(PetFollow.Kind.SurveyRequest);
        pair.Link.Pass(PetFollow.Kind.SurveySave, edit: bytes => bytes[25] ^= 0xff);
        pair.Link.Drain();
        Assert.Null(pair.A.Follow.MultipleChoice);
        Assert.False(pair.A.Follow.CanChoose);
        pair.Tick(9);
        Assert.NotNull(pair.A.Follow.MultipleChoice);
        Assert.True(pair.A.Follow.ClaimChoicePrompt());
        AssertSnapshotsUnchanged(pair);

        void AssertSnapshotsUnchanged(Pair p)
        {
            Assert.Null(PetHome.Load(p.A.Root));
            Assert.Null(PetHome.Load(p.B.Root));
            Assert.False(p.Link.Has(PetFollow.Kind.Seed));
            Assert.Equal(9, p.A.Care.Left("owl", Snack.Seeds));
            Assert.Equal(42, p.B.Care.Of("cat").Bond);
            Assert.Empty(PetBundle.Backups(p.A.Root));
            Assert.Empty(PetBundle.Backups(p.B.Root));
        }
    }

    [Theory]
    [InlineData(0)]
    [InlineData(1)]
    [InlineData(2)]
    [InlineData(3)]
    public void MergeKeepsWholeSavesAcrossEveryHandoffMessage(int beforeDisconnect)
    {
        var pair = MultiplePair(connect: true);
        var saves = pair.A.Follow.MultipleChoice!.Value;
        pair.A.Follow.ChooseMultiple(saves.There, new Dictionary<string, bool> { ["owl"] = true, ["cat"] = false }, "cat");
        if (beforeDisconnect >= 1) pair.Link.Pass(PetFollow.Kind.Seed);
        if (beforeDisconnect >= 2) pair.Link.Pass(PetFollow.Kind.Saved);
        if (beforeDisconnect >= 3) pair.Link.Pass(PetFollow.Kind.Mine);
        pair.Link.Disconnect();
        Assert.True(pair.A.Care.CanCare);
        if (beforeDisconnect >= 1) Assert.False(pair.B.Care.CanCare);
        Assert.Equal(beforeDisconnect >= 2, pair.A.Care.Household.Pets.ContainsKey("cat"));
        Assert.Equal(beforeDisconnect >= 3, pair.B.Care.Household.Pets.ContainsKey("owl") && pair.B.Care.Of("owl").Bond == 259);
        if (beforeDisconnect >= 2) pair.A.Restart();
        if (beforeDisconnect >= 1) pair.B.Restart();
        pair.A.Follow.EnableSurvey();
        pair.B.Follow.EnableSurvey();
        pair.Connect();
        pair.Tick(9);
        foreach (var node in new[] { pair.A, pair.B })
        {
            Assert.Equal(new[] { "cat", "owl" }, node.Care.Household.Pets.Keys.Order());
            Assert.Equal("cat", node.Selected);
            Assert.Equal(13, node.Care.Household.DaysTogether);
            Assert.Equal(80, node.Care.Household.FastestTyping);
            Assert.Equal(5, node.Care.Household.Nights.Late);
            Assert.Equal(9, node.Care.Left("owl", Snack.Seeds));
            Assert.Equal(new[] { "Older", "Today" }, node.Care.AllDiary("owl").Select(e => e.Detail));
            Assert.Contains("Cat's song", node.Care.Of("cat").Songs);
            Assert.NotEmpty(PetBundle.Backups(node.Root));
        }
        Assert.True(pair.A.Care.CanCare);
        Assert.False(pair.B.Care.CanCare);
    }

    [Fact]
    public void EarlierOneSideChoiceCanBringBackOnlyMissingPets()
    {
        var pair = MultiplePair(connect: false);
        pair.Connect();
        pair.Tick(9);
        pair.A.Follow.Choose(keepHere: true);
        pair.Link.Drain();
        Assert.True(pair.B.Care.HasKeptPets);
        pair.Link.Disconnect();
        pair.B.Follow.Recover();
        var options = pair.B.Care.BringBackChoices();
        Assert.Equal("cat", Assert.Single(options).Id);
        Assert.Equal("owl", pair.B.Care.BringBack(pair.B.Selected, options));
        Assert.Equal(259, pair.B.Care.Of("owl").Bond);
        Assert.Equal(42, pair.B.Care.Of("cat").Bond);
        Assert.Contains("Cat's song", pair.B.Care.Of("cat").Songs);
        Assert.False(pair.B.Care.HasKeptPets);
    }

    [Theory]
    [InlineData(false)]
    [InlineData(true)]
    public void ACurrentPeerAlwaysGetsTheFullChoiceHoweverLateItStarts(bool lostItsPlace)
    {
        var pair = MultiplePair(connect: false);
        pair.Link.SyncA = pair.Link.SyncB = true;
        if (lostItsPlace)
        {
            // B keeps its save but forgets the shared pet, so A learns only from the greeting that a choice is due.
            pair.Connect();
            pair.Tick(9);
            pair.A.Follow.Choose(keepHere: false);
            pair.Link.Drain();
            Assert.True(pair.B.Follow.Owns);
            pair.Link.Disconnect();
            File.Delete(Path.Combine(pair.B.Root, "pet-home.json"));
            pair.B.Restart();
            pair.B.Follow.EnableSurvey();
        }
        pair.Link.Connected = true;
        pair.A.Link.Open(pair.B.Link.Peer);
        pair.Advance(TimeSpan.FromSeconds(20));
        pair.A.Follow.Poll();
        var early = false;
        pair.A.Care.HomeChanged += () => early |= pair.A.Follow.CanChoose && !pair.A.Follow.CanChooseTogether;
        pair.B.Link.Open(pair.A.Link.Peer);
        pair.Link.Drain();
        pair.Tick(6);
        Assert.False(early);
        Assert.True(pair.A.Follow.CanChoose);
        Assert.True(pair.A.Follow.CanChooseTogether);
    }

    [Fact]
    public void AnAnswerGivenAfterAReconnectionAsksAgainInsteadOfGettingLost()
    {
        var pair = MultiplePair(connect: true);
        Assert.True(pair.A.Follow.ClaimChoicePrompt());
        var saves = pair.A.Follow.MultipleChoice!.Value;
        pair.Link.Disconnect();
        pair.Connect();
        pair.Tick(6);
        Assert.False(pair.A.Follow.ChoicePromptPending);
        var picked = new Dictionary<string, bool> { ["owl"] = true, ["cat"] = false };
        pair.A.Follow.ChooseMultiple(saves.There, picked, "cat");
        Assert.True(pair.A.Follow.ClaimChoicePrompt());
        pair.A.Follow.ChooseMultiple(pair.A.Follow.MultipleChoice!.Value.There, picked, "cat");
        pair.Link.Drain();
        Assert.False(pair.A.Follow.CanChoose);
        Assert.True(pair.B.Care.Household.Pets.ContainsKey("owl"));
    }

    private Pair MultiplePair(bool connect)
    {
        var pair = NewPair();
        pair.A.Care.Household.DaysTogether = 2;
        pair.A.Care.Household.FastestTyping = 145;
        pair.B.Care.Household.DaysTogether = 13;
        pair.B.Care.Household.FastestTyping = 80;
        pair.B.Care.Household.Nights.Late = 5;
        pair.B.Care.Of("cat").Bond = 42;
        pair.B.Care.Of("cat").Songs.Add("Cat's song");
        pair.B.Care.Save();
        pair.A.Follow.EnableSurvey();
        pair.B.Follow.EnableSurvey();
        if (connect)
        {
            pair.Connect();
            pair.Tick(6);
        }
        return pair;
    }

    private sealed class PowerCut : Exception;

    private static byte[] Packet(PetFollow.Kind kind, long number, Guid ticket)
    {
        var bytes = new byte[25];
        bytes[0] = (byte)kind;
        BinaryPrimitives.WriteInt64LittleEndian(bytes.AsSpan(1), number);
        ticket.TryWriteBytes(bytes.AsSpan(9));
        return bytes;
    }

    private static void CheckSave(Node node)
    {
        var care = node.Care;
        Assert.Equal(PetCare.LevelOf(259), care.Level("owl"));
        Assert.Equal(259, care.Of("owl").Bond);
        Assert.Equal(9, care.Left("owl", Snack.Seeds));
        Assert.Equal(["Older", "Today"], care.AllDiary("owl").Select(d => d.Detail).Where(d => d is "Older" or "Today"));
        Assert.Equal("owl", node.Selected);
    }

    private Pair NewPair()
    {
        var pair = new Pair(_root);
        var pet = pair.A.Care.Of("owl");
        pet.Bond = 259;
        pet.Pantry[Snack.Seeds] = 9;
        pet.Diary.Add(new(Day, DiaryKind.Musing, "Today"));
        pair.A.Care.Save();
        var archive = Directory.CreateDirectory(Path.Combine(pair.A.Root, "pet-diary", "owl")).FullName;
        File.WriteAllText(Path.Combine(archive, "2026-11.json"), """[{"Day":"2026-11-01","Kind":"Musing","Detail":"Older"}]""");
        pair.B.Care.Rename("owl", "Other owl", Noon);
        return pair;
    }

    private Pair Start()
    {
        var pair = NewPair();
        pair.Connect();
        pair.A.Follow.Choose(keepHere: true);
        pair.Link.Drain();
        Assert.True(pair.A.Follow.Owns);
        Assert.False(pair.B.Follow.Owns);
        return pair;
    }

    public void Dispose() => Directory.Delete(_root, recursive: true);

    private sealed class Clock : TimeProvider
    {
        public long Ticks;
        public override long GetTimestamp() => Ticks;
        public override long TimestampFrequency => TimeSpan.TicksPerSecond;
    }

    private sealed class Pair
    {
        private readonly Clock _time = new();
        public readonly Wire Link = new();
        public readonly Node A, B;
        public bool Deliver = true;

        public Pair(string root)
        {
            A = new Node(root, "A", Link, _time);
            B = new Node(root, "B", Link, _time);
            A.Restart();
            B.Restart();
            Link.A = A;
            Link.B = B;
        }

        public void Connect()
        {
            ConnectWithoutDraining();
            Link.Drain();
        }

        public void ConnectWithoutDraining()
        {
            Link.Connected = true;
            A.Link.Open(B.Link.Peer);
            B.Link.Open(A.Link.Peer);
        }

        public void Use(Node here, int seconds)
        {
            A.Idle = A == here ? TimeSpan.Zero : TimeSpan.FromMinutes(1);
            B.Idle = B == here ? TimeSpan.Zero : TimeSpan.FromMinutes(1);
            Tick(seconds);
        }

        public void Tick(int seconds)
        {
            for (var i = 0; i < seconds; i++)
            {
                _time.Ticks += TimeSpan.TicksPerSecond;
                A.Follow.Poll();
                B.Follow.Poll();
                if (Deliver) Link.Drain();
            }
        }

        public void Advance(TimeSpan elapsed) => _time.Ticks += elapsed.Ticks;
    }

    private sealed class Node(string root, string id, Wire wire, Clock time)
    {
        public readonly string Root = Directory.CreateDirectory(Path.Combine(root, id)).FullName;
        public PetCare Care = null!;
        public PetFollow Follow = null!;
        public Endpoint Link = null!;
        public bool Ready = true;
        public bool Locked;
        public bool Bedtime;
        public bool Hidden;
        public PetTravelState Travel;
        public TimeSpan Idle = TimeSpan.FromMinutes(1);
        public string Selected = "owl";
        public List<PetCrossing> Crossings = [];
        public bool Animated;

        public void Restart(string? fingerprint = null)
        {
            Link = new(fingerprint ?? Link?.Id ?? id, wire);
            Care = new(Path.Combine(Root, "pet-care.json"));
            Care.Crossing += Crossings.Add;
            var care = Care;
            Care.Crossing += way => { if (Animated && way == PetCrossing.Depart) care.Departing(true); };
            Attach();
        }

        public Func<PetChoicePreview?>? Preview;

        public void Attach(Action<Action>? post = null)
        {
            if (Follow != null) Link = new(Link.Id, wire);
            Follow = new(Link, Care, () => Selected, s =>
            {
                Selected = s;
                Care.AcknowledgeKeyWidgetPet(s);
            }, () => new(Ready, Idle, Locked, Bedtime, !Hidden, Travel), time, post, () => Preview?.Invoke());
        }
    }

    private sealed class Wire
    {
        public Node A = null!, B = null!;
        public bool Connected;
        public bool Paired = true;
        public bool AllowA = true, AllowB = true;
        public bool SyncA, SyncB;
        public bool PetsOpen => Connected && Paired && AllowA && AllowB;
        public PetPeer Other(string id) => (id == A.Link.Id ? B : A).Link.Peer;
        private readonly List<(string Sender, byte[] Bytes)> _frames = [];
        public Action<byte[]>? Sending;
        public void Send(string sender, byte[] bytes)
        {
            if (!PetsOpen) return;
            if (IsSync(bytes) && !(sender == A.Link.Id ? SyncA : SyncB)) return;
            Sending?.Invoke(bytes);
            _frames.Add((sender, bytes));
        }
        public void Disconnect()
        {
            Connected = false;
            _frames.Clear();
            A.Link.Close(B.Link.Peer);
            B.Link.Close(A.Link.Peer);
        }
        public void Inject(Node target, byte[] bytes)
        {
            if (IsSync(bytes) && !(target == A ? SyncA : SyncB)) return;
            target.Link.Receive((target == A ? B : A).Link.Peer, bytes);
        }
        private static bool IsSync(byte[] bytes) => bytes.Length > 0
            && bytes[0] >= (byte)PetFollow.Kind.SyncHello && bytes[0] <= (byte)PetFollow.Kind.SeedMerged;
        public void Drain()
        {
            for (var i = 0; _frames.Count != 0; i++)
            {
                Assert.True(i < 100);
                PassAt(0);
            }
        }
        public bool Has(PetFollow.Kind kind) => _frames.Exists(f => f.Bytes[0] == (byte)kind);
        public void Pass(PetFollow.Kind kind, string? sender = null, Action<byte[]>? edit = null) =>
            PassAt(_frames.FindIndex(f => f.Bytes[0] == (byte)kind && (sender == null || f.Sender == sender)), edit);
        private void PassAt(int index, Action<byte[]>? edit = null)
        {
            Assert.True(index >= 0);
            var (sender, bytes) = _frames[index];
            _frames.RemoveAt(index);
            edit?.Invoke(bytes);
            Inject(sender == A.Link.Id ? B : A, bytes);
        }
    }

    private sealed class Endpoint(string id, Wire wire) : IPetLink
    {
        public string Id => id;
        public PetPeer Peer => new(id, id);
        public string? NameOf(string id) => IsPaired(id) ? id : null;
        public bool IsPaired(string id) => wire.Paired && wire.Other(Id).Id == id;
        public bool IsOpen(string id) => wire.PetsOpen && IsPaired(id);
        public PetPeer? PairedPeer => wire.Paired ? wire.Other(Id) : null;
        public PetPeerAccess Access(string otherId)
        {
            if (!IsPaired(otherId) || !wire.Connected) return PetPeerAccess.Offline;
            var local = id == wire.A.Link.Id ? wire.AllowA : wire.AllowB;
            if (!local) return PetPeerAccess.LocalDisabled;
            return (id == wire.A.Link.Id ? wire.AllowB : wire.AllowA) ? PetPeerAccess.Open : PetPeerAccess.RemoteDisabled;
        }
        public bool IsOffline(string id) => IsPaired(id) && !wire.Connected;
        public PetPeer? OpenPeer => wire.PetsOpen ? wire.Other(Id) : null;
        public event Action<PetPeer>? Opened;
        public event Action<PetPeer>? Closed;
        public event Action<PetPeer, byte[]>? Received;
        public void Open(PetPeer peer) => Opened?.Invoke(peer);
        public void Close(PetPeer peer) => Closed?.Invoke(peer);
        public void Receive(PetPeer peer, byte[] bytes) => Received?.Invoke(peer, bytes);
        public void Send(PetPeer peer, byte[] bytes) => wire.Send(id, bytes);
    }
}

