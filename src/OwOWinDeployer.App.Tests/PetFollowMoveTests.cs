using System.Windows;
using OwOWinDeployer.App.Services.Pets;
using OwOWinDeployer.App.Views.Pet;
using Xunit;

namespace OwOWinDeployer.App.Tests;

public sealed partial class PetFollowTests
{
    [Fact]
    public void FiveKeysBringThePetEvenWithoutAVisibleDeskPetAndItCanReturnAfterFifteenSeconds()
    {
        var pair = TypingPair();
        pair.A.Follow.PeerSide = () => PetSide.Up;
        Press(pair, pair.B, 4);
        Assert.True(pair.A.Follow.Owns);
        Press(pair, pair.B, 1);
        Assert.True(pair.B.Care.CanCare);
        Assert.Equal(PetSide.Up, pair.A.Care.CrossingSide);
        Assert.Equal(PetSide.Down, pair.B.Care.CrossingSide);
        pair.Tick(14);
        Press(pair, pair.A);
        Assert.True(pair.B.Follow.Owns);
        pair.Tick(1);
        Assert.True(pair.A.Care.CanCare);
        Assert.Equal(3, PetHome.Load(pair.A.Root)!.Number);
    }

    [Fact]
    public void AVisiblePetStaysWhenTheOtherDesktopHidesItButGoesWhenAsked()
    {
        var pair = TypingPair();
        pair.B.Hidden = true;
        Press(pair, pair.B, 10);
        pair.Use(pair.B, 20);
        Assert.True(pair.A.Follow.Owns);
        Assert.True(pair.B.Follow.RequestMove(PetMoveReason.Asked));
        pair.Link.Drain();
        Assert.True(pair.B.Care.CanCare);
    }

    [Fact]
    public void APetHiddenOnBothDesktopsStillFollowsTheKeys()
    {
        var pair = TypingPair();
        pair.A.Hidden = pair.B.Hidden = true;
        Press(pair, pair.B);
        Assert.True(pair.B.Care.CanCare);
    }

    [Fact]
    public void MouseAndNonTextKeysUseTheOriginalWait()
    {
        var pair = TypingPair();
        for (var i = 0; i < 10; i++) pair.B.Follow.CountKey(text: false);
        pair.Use(pair.B, 11);
        Assert.True(pair.A.Follow.Owns);
        pair.Use(pair.B, 2);
        Assert.True(pair.B.Care.CanCare);
    }

    [Fact]
    public void TwoPeopleTypingTogetherKeepThePetInPlace()
    {
        var pair = TypingPair();
        for (var i = 0; i < 12; i++)
        {
            Press(pair, pair.A);
            Press(pair, pair.B);
            pair.Tick(1);
            Assert.True(pair.A.Care.CanCare);
        }
        pair.Tick(3);
        Assert.True(pair.A.Care.CanCare);
        Press(pair, pair.B);
        Assert.True(pair.B.Care.CanCare);
        Assert.Single(pair.A.Crossings);
    }

    [Theory]
    [InlineData(true)]
    [InlineData(false)]
    public void MissingConsentOnEitherComputerUsesTheOriginalWait(bool missingOnOwner)
    {
        var pair = TypingPair();
        (missingOnOwner ? pair.A : pair.B).Follow.ListenForTyping(false);
        Press(pair, pair.B);
        Assert.True(pair.A.Follow.Owns);
        pair.Use(pair.B, 13);
        Assert.True(pair.B.Care.CanCare);
    }

    [Fact]
    public void FourSecondWindowAndThreeSecondsOfQuietAreBothRequired()
    {
        var pair = TypingPair();
        Press(pair, pair.B, 1);
        pair.Tick(5);
        Press(pair, pair.B, 4);
        Assert.True(pair.A.Follow.Owns);
        Press(pair, pair.A, 1, text: false);
        Press(pair, pair.B, 1);
        pair.Tick(2);
        Assert.True(pair.A.Follow.Owns);
        pair.Tick(1);
        Press(pair, pair.B);
        Assert.True(pair.B.Care.CanCare);
    }

    [Theory]
    [InlineData(true, (int)PetTravelState.Awake)]
    [InlineData(false, (int)PetTravelState.Asleep)]
    [InlineData(false, (int)PetTravelState.Out)]
    public void TypingCanBringThePetFromALockedDeskSleepOrAnOuting(bool locked, int travel)
    {
        var pair = TypingPair();
        pair.A.Idle = TimeSpan.Zero;
        pair.A.Locked = locked;
        pair.A.Travel = (PetTravelState)travel;
        var settled = 0;
        pair.A.Care.PreparingDeparture += () => settled++;
        Press(pair, pair.B);
        Assert.True(pair.B.Care.CanCare);
        Assert.Equal(1, settled);
    }

    [Fact]
    public void ControlledKeyboardDoesNotCountOnEitherEnd()
    {
        var pair = TypingPair();
        pair.B.Follow.KeysGoToPeer = () => true;
        Press(pair, pair.B);
        pair.Use(pair.B, 20);
        Assert.True(pair.A.Follow.Owns);
        pair.A.Follow.KeysGoToPeer = () => true;
        pair.B.Follow.KeysGoToPeer = () => false;
        Press(pair, pair.A);
        Press(pair, pair.B);
        Assert.True(pair.B.Care.CanCare);
    }

    [Fact]
    public void LockingDoesNotEraseARecentLocalKeyPress()
    {
        var pair = TypingPair();
        Press(pair, pair.A, 1, text: false);
        pair.A.Locked = true;
        Press(pair, pair.B);
        Assert.True(pair.A.Follow.Owns);
        pair.Tick(3);
        Press(pair, pair.B);
        Assert.True(pair.B.Care.CanCare);
    }

    [Theory]
    [InlineData("gone")]
    [InlineData("silent")]
    [InlineData("lost")]
    public void ThePetComesInOnlyAfterItWentOutOfSightOverThere(string end)
    {
        var pair = Start();
        pair.A.Animated = true;
        Assert.True(pair.A.Follow.RequestMove(PetMoveReason.Asked));
        pair.Link.Drain();
        Assert.True(pair.B.Follow.Owns);
        Assert.Equal([PetCrossing.Depart], pair.A.Crossings);
        Assert.Empty(pair.B.Crossings);
        Assert.True(pair.B.Care.ArrivalAwaited);
        pair.Tick(3);
        Assert.Empty(pair.B.Crossings);
        if (end == "gone") { pair.A.Care.Departing(false); pair.Link.Drain(); }
        else if (end == "lost") pair.Link.Disconnect();
        else pair.Tick(3);
        Assert.Equal([PetCrossing.Arrive], pair.B.Crossings);
        Assert.False(pair.B.Care.ArrivalAwaited);
    }

    [Theory]
    [InlineData(true)]
    [InlineData(false)]
    public void AskedIgnoresIdleAndPauseAndPreventsAutomaticReturnForSixtySeconds(bool callFromMirror)
    {
        var pair = Start();
        pair.A.Idle = pair.B.Idle = TimeSpan.Zero;
        pair.A.Follow.ListenForTyping(true);
        pair.B.Follow.ListenForTyping(true);
        var from = callFromMirror ? pair.B : pair.A;
        Assert.True(from.Follow.RequestMove(PetMoveReason.Asked));
        pair.Link.Drain();
        Assert.True(pair.B.Care.CanCare);
        Assert.Single(pair.A.Crossings);
        Assert.Single(pair.B.Crossings);
        pair.Use(pair.A, 59);
        Press(pair, pair.A);
        Assert.True(pair.B.Care.CanCare);
        pair.Tick(1);
        Assert.True(pair.A.Care.CanCare);
    }

    [Fact]
    public void TwoSimultaneousRequestsOnlyMoveOnce()
    {
        var pair = Start();
        Assert.True(pair.B.Follow.RequestMove(PetMoveReason.Asked));
        Assert.True(pair.A.Follow.RequestMove(PetMoveReason.Asked));
        Assert.Equal("pets.follow.moveBusy", pair.A.Follow.MoveProblem);
        Assert.Equal("pets.follow.moveBusy", pair.B.Follow.MoveProblem);
        pair.Link.Drain();
        Assert.True(pair.B.Care.CanCare);
        Assert.Equal(2, PetHome.Load(pair.B.Root)!.Number);
        Assert.Single(pair.A.Crossings);
        Assert.Single(pair.B.Crossings);
    }

    [Fact]
    public void MoveActionsExplainOfflinePermissionsAndTheFirstChoice()
    {
        var pair = NewPair();
        pair.Connect();
        Assert.Equal("B", pair.A.Follow.MovePeerName);
        Assert.Equal("pets.follow.moveChoose", pair.A.Follow.MoveProblem);
        Assert.False(pair.A.Follow.RequestMove(PetMoveReason.Asked));
        pair.Link.Disconnect();
        Assert.Equal("pets.follow.moveOffline", pair.A.Follow.MoveProblem);
        pair.Link.Connected = true;
        pair.Link.AllowA = false;
        Assert.Equal("pets.follow.moveLocalOff", pair.A.Follow.MoveProblem);
        Assert.Equal("pets.follow.moveRemoteOff", pair.B.Follow.MoveProblem);
        pair.Link.Paired = false;
        Assert.Null(pair.A.Follow.MovePeerName);
    }

    [Theory]
    [InlineData(false)]
    [InlineData(true)]
    public void CarryDropsAtThePointerAndCanGoStraightBack(bool earlyDrop)
    {
        var pair = Start();
        var a = ListenCarry(pair.A);
        var b = ListenCarry(pair.B);
        var drop = new Point(-300, 410);
        var pictures = new List<Point?>();
        Point? landed = null;
        pair.B.Follow.CarryPicture = (at, _) => pictures.Add(at);
        pair.B.Follow.CarryLanded = at => landed = at;
        a.Exit(PetSide.Left);
        b.Enter(new(500, 300));
        if (earlyDrop) b.Drop(drop);
        pair.Link.Drain();
        if (!earlyDrop)
        {
            Assert.True(pair.A.Follow.Owns);
            Assert.False(pair.B.Care.CanCare);
            Assert.Null(landed);
            b.Move(new(double.NaN, 20));
            Assert.DoesNotContain(pictures, p => p != null && double.IsNaN(p.Value.X));
            b.Move(new(-290, 400));
            b.Drop(drop);
        }
        pair.Link.Drain();
        Assert.Equal(drop, landed);
        Assert.Contains(earlyDrop ? drop : new Point(500, 300), pictures);
        Assert.Null(pictures.Last());
        Assert.True(pair.B.Care.CanCare);
        b.Exit(PetSide.Right);
        a.Enter(new(10, 150));
        a.Drop(new(25, 30));
        pair.Link.Drain();
        Assert.True(pair.A.Care.CanCare);
        Assert.Equal(3, PetHome.Load(pair.A.Root)!.Number);
        Assert.Empty(pair.A.Crossings);
        Assert.Empty(pair.B.Crossings);
    }

    [Theory]
    [InlineData(false, false)]
    [InlineData(false, true)]
    [InlineData(true, false)]
    [InlineData(true, true)]
    public void CarryCancelOrLossBeforeDropRestoresTheSource(bool deliverRecord, bool disconnect)
    {
        var pair = Start();
        var a = ListenCarry(pair.A);
        var b = ListenCarry(pair.B);
        var returned = 0;
        pair.A.Follow.CarryReturned = () => returned++;
        var ticket = Guid.Empty;
        pair.Link.Sending = bytes =>
        {
            if (bytes[0] == (byte)PetFollow.Kind.MoveIntent) ticket = new(bytes.AsSpan(9, 16));
        };
        a.Exit(PetSide.Right);
        b.Enter(new(40, 50));
        pair.Link.Pass(PetFollow.Kind.MoveIntent);
        pair.Link.Pass(PetFollow.Kind.Ready);
        if (deliverRecord)
        {
            pair.Link.Pass(PetFollow.Kind.Offer);
            Assert.False(pair.Link.Has(PetFollow.Kind.Saved));
            pair.Link.Inject(pair.B, Packet(PetFollow.Kind.Yours, 2, ticket));
            Assert.False(pair.B.Care.CanCare);
        }
        if (disconnect) pair.Link.Disconnect();
        else { b.Cancel(); pair.Link.Drain(); }
        Assert.Equal(1, returned);
        Assert.True(pair.A.Care.CanCare);
        Assert.False(pair.B.Care.CanCare);
        Assert.Equal(1, PetHome.Load(pair.A.Root)!.Number);
    }

    [Theory]
    [InlineData(false)]
    [InlineData(true)]
    public void CarryLossAfterCommitReplaysTheOwnershipAndLandsOnReconnect(bool restart)
    {
        var pair = Start();
        var a = ListenCarry(pair.A);
        var b = ListenCarry(pair.B);
        Point? landed = null;
        a.Exit(PetSide.Right);
        b.Enter(new(20, 70));
        b.Drop(new(50, 80));
        pair.Link.Pass(PetFollow.Kind.MoveIntent);
        pair.Link.Pass(PetFollow.Kind.Ready);
        pair.Link.Pass(PetFollow.Kind.Offer);
        pair.Link.Pass(PetFollow.Kind.Saved);
        pair.Link.Disconnect();
        Assert.False(pair.A.Care.CanCare);
        Assert.False(pair.B.Care.CanCare);
        if (restart)
        {
            pair.B.Restart();
            ListenCarry(pair.B);
        }
        pair.B.Follow.CarryLanded = p => landed = p;
        pair.Connect();
        Assert.True(pair.B.Care.CanCare);
        Assert.Equal(new Point(50, 80), landed);
        Assert.Empty(pair.B.Crossings);
    }

    [Fact]
    public void CancellingBeforeTheCarryIntentArrivesReturnsThePet()
    {
        var pair = Start();
        var a = ListenCarry(pair.A);
        var b = ListenCarry(pair.B);
        var returned = 0;
        pair.A.Follow.CarryReturned = () => returned++;
        a.Exit(PetSide.Right);
        b.Enter(new(20, 70));
        b.Cancel();
        pair.Link.Drain();
        Assert.Equal(1, returned);
        Assert.True(pair.A.Care.CanCare);
        Assert.False(pair.B.Care.CanCare);
    }

    [Fact]
    public void CarryCannotLeaveBeforeChoiceOrAfterEitherPermissionIsRevoked()
    {
        var pair = NewPair();
        pair.Connect();
        var a = ListenCarry(pair.A);
        var refusal = "";
        pair.A.Follow.CarryRefused = text => refusal = text;
        Assert.False(a.IsCarryingPet!());
        Assert.Equal("pets.follow.moveChoose", refusal);
        pair.A.Follow.Choose(keepHere: true);
        pair.Link.Drain();
        pair.Link.AllowB = false;
        Assert.False(a.IsCarryingPet!());
        Assert.Equal("pets.follow.moveRemoteOff", refusal);
        pair.Link.AllowB = true;
        pair.Link.AllowA = false;
        Assert.False(a.IsCarryingPet!());
        Assert.Equal("pets.follow.moveLocalOff", refusal);
        a.Exit(PetSide.Right);
        Assert.False(pair.Link.Has(PetFollow.Kind.MoveIntent));
        Assert.True(pair.A.Care.CanCare);
    }

    [Fact]
    public void MalformedMoveMetadataIsIgnored()
    {
        var pair = Start();
        var ticket = Guid.NewGuid();
        foreach (var invalid in new byte[][] { [], [0], [1, 0, 0, 0], [255, 0, 0], [1, 9, 0], [2, 0, 1], [0, 0, 2] })
            pair.Link.Inject(pair.B, Packet(PetFollow.Kind.MoveIntent, 2, ticket).Concat(invalid).ToArray());
        pair.Link.Inject(pair.B, Packet(PetFollow.Kind.MoveIntent, long.MaxValue, ticket).Concat(new byte[] { 1, 0, 0 }).ToArray());
        Assert.False(pair.Link.Has(PetFollow.Kind.Ready));
        Assert.True(pair.A.Care.CanCare);
        Assert.False(pair.B.Care.CanCare);
    }

    [Fact]
    public void TypingSendsOnlyTheRequestAndNoKeyData()
    {
        var pair = TypingPair();
        byte[]? request = null;
        pair.Link.Sending = bytes =>
        {
            if (bytes[0] == (byte)PetFollow.Kind.WantQuick) request = bytes;
        };
        Press(pair, pair.B);
        var home = PetHome.Load(pair.A.Root)!;
        Assert.Equal(2, home.Number);
        Assert.NotNull(request);
        Assert.Equal(25, request.Length);
    }

    [Fact]
    public void LockOrDisconnectStopsScenesWithoutUndoingOwnership()
    {
        var pair = Start();
        var stopA = 0;
        var stopB = 0;
        pair.A.Care.CrossingStopped += () => stopA++;
        pair.B.Care.CrossingStopped += () => stopB++;
        Assert.True(pair.A.Follow.RequestMove(PetMoveReason.Asked));
        pair.Link.Drain();
        pair.B.Locked = true;
        pair.Tick(1);
        Assert.Equal(1, stopB);
        pair.Link.Disconnect();
        Assert.Equal(1, stopA);
        Assert.True(pair.B.Care.CanCare);
        Assert.False(pair.A.Care.CanCare);
    }

    private Pair TypingPair()
    {
        var pair = Start();
        pair.A.Follow.ListenForTyping(true);
        pair.B.Follow.ListenForTyping(true);
        pair.Tick(60);
        return pair;
    }

    private static void Press(Pair pair, Node node, int times = 5, bool text = true)
    {
        for (var i = 0; i < times; i++) node.Follow.CountKey(text);
        pair.Link.Drain();
    }

    private static FakeCarry ListenCarry(Node node)
    {
        var carry = new FakeCarry();
        node.Follow.IsLifted = () => true;
        node.Follow.AttachCarry(carry);
        return carry;
    }

    private sealed class FakeCarry : IPetCarry
    {
        public Func<bool>? IsCarryingPet { get; set; }
        public event Action<PetSide, double>? CarriedOut;
        public event Action<Point>? CarriedIn;
        public event Action<Point>? CarryMoved;
        public event Action<Point>? CarryDropped;
        public event Action? CarryCancelled;
        internal void Exit(PetSide side) => CarriedOut?.Invoke(side, 0.5);
        internal void Enter(Point p) => CarriedIn?.Invoke(p);
        internal void Move(Point p) => CarryMoved?.Invoke(p);
        internal void Drop(Point p) => CarryDropped?.Invoke(p);
        internal void Cancel() => CarryCancelled?.Invoke();
    }
}
