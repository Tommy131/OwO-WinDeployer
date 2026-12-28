using System.Windows;
using OwOWinDeployer.App.Services.Link.Input;
using Xunit;

namespace OwOWinDeployer.App.Tests;

public sealed class InputStateTests
{
    private static readonly Point Edge = new(799, 300), Inside = new(798, 300);
    internal static readonly InputDesktop Desktop = new(new InputScreen(new Rect(0, 0, 800, 600)));

    internal sealed class Clock : TimeProvider
    {
        private long _now;
        private readonly List<Timer> _timers = [];
        public override long TimestampFrequency => 1000;
        public override long GetTimestamp() => Volatile.Read(ref _now);
        public override DateTimeOffset GetUtcNow() => DateTimeOffset.FromUnixTimeMilliseconds(1_798_416_000_000 + GetTimestamp());
        public void Advance(long milliseconds, bool fireTimers = true)
        {
            Interlocked.Add(ref _now, milliseconds);
            if (fireTimers) foreach (var timer in _timers.ToArray()) timer.Fire();
        }

        public override ITimer CreateTimer(TimerCallback callback, object? state, TimeSpan dueTime, TimeSpan period)
        {
            var timer = new Timer(this, callback, state);
            _timers.Add(timer);
            timer.Change(dueTime, period);
            return timer;
        }

        private sealed class Timer(Clock clock, TimerCallback callback, object? state) : ITimer
        {
            private long _next, _period;
            public bool Change(TimeSpan dueTime, TimeSpan period)
            {
                _next = dueTime == Timeout.InfiniteTimeSpan ? long.MaxValue : clock.GetTimestamp() + (long)dueTime.TotalMilliseconds;
                _period = (long)period.TotalMilliseconds;
                return true;
            }
            public void Fire()
            {
                if (clock.GetTimestamp() < _next) return;
                _next = _period < 0 ? long.MaxValue : clock.GetTimestamp() + _period;
                callback(state);
            }
            public void Dispose() => _next = long.MaxValue;
            public ValueTask DisposeAsync() { Dispose(); return ValueTask.CompletedTask; }
        }
    }

    private sealed class Rig(bool wins = true)
    {
        public readonly Clock Clock = new();
        public readonly List<InputAction> Actions = [];
        private InputState? _state;
        public InputState State => _state ??= Create();
        private InputState Create()
        {
            var state = new InputState(Clock, Actions.Add) { Desktop = Desktop, Edge = InputEdge.Right };
            state.Open(wins);
            return state;
        }
        public InputPacket[] Sent => Actions.Where(a => a.Effect == InputEffect.Send).Select(a => a.Packet).ToArray();
        public InputPacket[] Injected => Actions.Where(a => a.Effect == InputEffect.Inject).Select(a => a.Packet).ToArray();
        public InputPacket Cross(bool pet = false)
        {
            Assert.True(State.Move(Inside, Edge, false, pet));
            Assert.Equal(InputRole.Sending, State.Role);
            return Assert.Single(Sent.Where(p => p.Kind == InputKind.Enter));
        }
        public void Receive(bool carrying = false, bool blocked = false)
            => State.Receive(new(InputKind.Enter, 7, 32767 | (carrying ? 65536 : 0), (int)InputEdge.Right), blocked);
        public void Key(int scan, bool down = true) => State.Key(scan, down, Inside, false);
        public bool Effect(InputEffect kind) => Actions.Any(a => a.Effect == kind);
    }

    [Theory]
    [InlineData(InputEdge.Left, InputEdge.Right, 0, 200)]
    [InlineData(InputEdge.Right, InputEdge.Left, 799, 200)]
    [InlineData(InputEdge.Top, InputEdge.Bottom, 200, 0)]
    [InlineData(InputEdge.Bottom, InputEdge.Top, 200, 599)]
    public void AllFourEdgesCrossAndMirror(InputEdge edge, InputEdge opposite, int x, int y)
    {
        var rig = new Rig();
        rig.State.Edge = edge;
        var point = new Point(x, y);
        var previous = edge switch
        {
            InputEdge.Left => point + new Vector(1, 0), InputEdge.Right => point - new Vector(1, 0),
            InputEdge.Top => point + new Vector(0, 1), _ => point - new Vector(0, 1),
        };
        Assert.True(rig.State.Move(previous, point, false, false));
        Assert.Equal(edge, (InputEdge)Assert.Single(rig.Sent).B);
        Assert.Equal(opposite, InputDesktop.Opposite(edge));
    }

    [Fact]
    public void MixedDpiEdgeProportionSkipsGapsAndInteriorSeams()
    {
        var desktop = new InputDesktop(new InputScreen(new Rect(-800, -600, 800, 600), 1.5, 1.5),
            new InputScreen(new Rect(0, -600, 1600, 600), 2, 2), new InputScreen(new Rect(0, 200, 800, 400)));
        Assert.False(desktop.TryCross(InputEdge.Right, new(-2, -300), new(-1, -300), out _));
        Assert.False(desktop.TryCross(InputEdge.Right, new(1598, 100), new(1599, 100), out _));
        Assert.False(desktop.TryCross(InputEdge.Right, new(1598, -561), new(1599, -561), out _));
        Assert.True(desktop.TryCross(InputEdge.Right, new(1598, -300), new(1599, -300), out var upper));
        Assert.True(desktop.TryCross(InputEdge.Right, new(798, 400), new(799, 400), out var lower));
        Assert.InRange(upper, 14500, 15000);
        Assert.InRange(lower, 47000, 48000);
        var other = new InputDesktop(new InputScreen(new Rect(0, 0, 1080, 1200), 1.25, 1.25));
        Assert.InRange(other.AtEdge(InputEdge.Left, upper).Y, 285, 296);
        Assert.InRange(other.AtEdge(InputEdge.Left, lower).Y, 842, 865);
    }

    [Fact]
    public void ButtonsFullScreenAndCornersBlockCrossingWithAFullScreenOverride()
    {
        var rig = new Rig();
        rig.State.Button(2, true, Inside);
        Assert.False(rig.State.Move(Inside, Edge, false, true));
        rig.State.Button(2, false, Inside);
        Assert.False(rig.State.Move(new(798, 39), new(799, 39), false, false));
        Assert.False(rig.State.Move(Inside, Edge, true, false));
        rig.State.AvoidFullScreen = false;
        Assert.False(rig.State.Move(Inside, Edge, false, false, blocked: true));
        Assert.True(rig.State.Move(Inside, Edge, true, false));
    }

    [Fact]
    public void ScanCodesAndExtendedBitSurviveAndHeldModifiersAreReleasedOnlyHere()
    {
        var rig = new Rig();
        rig.Key(0x11D);
        rig.Key(0x138);
        var enter = rig.Cross();
        Assert.Equal(new[] { 0x11D, 0x138 }, rig.Injected.Select(p => p.A).Order());
        Assert.All(rig.Injected, p => Assert.Equal(0, p.B));
        rig.Key(0x11D, false);
        rig.Key(0x138, false);
        rig.Key(0x15B);
        rig.Key(0x0F);
        rig.Key(0x0F, false);
        rig.Key(0x15B, false);
        Assert.Equal(new[] { 0x15B, 0x0F, 0x0F, 0x15B },
            rig.Sent.Where(p => p.Kind == InputKind.Key && p.Lease == enter.Lease).Select(p => p.A));
    }

    [Theory]
    [InlineData(0x15B, 0, 0x26)]
    [InlineData(0x1D, 0x38, 0x153)]
    public void SecureChordsReturnAndNeverSendTheFinalKey(int modifier, int secondModifier, int key)
    {
        var rig = new Rig();
        rig.Cross();
        rig.Key(modifier);
        if (secondModifier != 0) rig.Key(secondModifier);
        rig.Key(key);
        Assert.Equal(InputRole.Local, rig.State.Role);
        Assert.DoesNotContain(rig.Sent, p => p.Kind == InputKind.Key && p.A == key);
        Assert.Equal(key != 0x153, rig.Effect(InputEffect.LockLocal));
    }

    [Fact]
    public void DefaultCustomAndDisabledShortcutsAndTripleEscapeIgnoreRepeats()
    {
        var rig = new Rig();
        rig.Key(0x1D);
        rig.Key(0x38);
        rig.Key(0x58);
        Assert.Equal(InputRole.Sending, rig.State.Role);
        rig.Key(0x58, false);
        rig.Key(0x58);
        Assert.Equal(InputRole.Local, rig.State.Role);
        rig.Key(0x58, false);
        rig.State.Shortcut = default;
        rig.Key(0x58);
        Assert.Equal(InputRole.Local, rig.State.Role);
        rig.Key(0x58, false);
        rig.State.Shortcut = new(0x57, 3);
        rig.Key(0x57);
        Assert.Equal(InputRole.Sending, rig.State.Role);
        rig.Key(0x57, false);
        rig.Key(1);
        rig.Key(1);
        rig.Key(1, false);
        rig.Clock.Advance(1000);
        for (var i = 0; i < 2; i++) { rig.Key(1); rig.Key(1, false); }
        Assert.Equal(InputRole.Sending, rig.State.Role);
        rig.Key(1);
        Assert.Equal(InputRole.Local, rig.State.Role);
    }

    [Theory]
    [InlineData("move")]
    [InlineData("key")]
    [InlineData("button")]
    [InlineData("wheel")]
    public void LocalUserWinsAndRemoteHoldsAreReleased(string local)
    {
        var rig = new Rig();
        rig.Receive();
        rig.State.Receive(new(InputKind.Key, 7, 0x11D, 1), false);
        rig.State.Receive(new(InputKind.Button, 7, 1, 1), false);
        var blocked = local switch
        {
            "move" => rig.State.Move(new(200, 200), new(210, 210), false, false),
            "key" => rig.State.Key(0x20, true, Inside, false),
            "button" => rig.State.Button(1, true, Inside),
            _ => rig.State.Wheel(120, false),
        };
        Assert.False(blocked);
        Assert.Equal(InputRole.Local, rig.State.Role);
        Assert.Contains(new InputPacket(InputKind.Key, 7, 0x11D, 0), rig.Injected);
        Assert.Contains(rig.Actions, a => a.Effect == (local == "button" ? InputEffect.Relinquish : InputEffect.Inject)
            && a.Packet == new InputPacket(InputKind.Button, 7, 1, 0));
        Assert.Equal(InputKind.Return, rig.Sent[^1].Kind);
    }

    [Fact]
    public void HeartbeatEvery250MillisecondsAndThreeSecondsOfSilenceUnwindBothEnds()
    {
        var a = new Rig();
        var b = new Rig();
        var enter = a.Cross();
        b.State.Receive(enter, false);
        b.State.Receive(new(InputKind.Key, enter.Lease, 0x1D, 1), false);
        b.State.Receive(new(InputKind.Button, enter.Lease, 1, 1), false);
        a.Clock.Advance(249);
        a.State.Tick();
        Assert.DoesNotContain(a.Sent, p => p.Kind == InputKind.Heartbeat);
        a.Clock.Advance(1);
        a.State.Tick();
        b.State.Receive(a.Sent[^1], false);
        Assert.Equal(InputKind.Heartbeat, a.Sent[^1].Kind);
        Assert.Equal(InputKind.Reply, b.Sent[^1].Kind);
        a.State.Receive(b.Sent[^1], false);
        List<string> why = [];
        a.State.Ended = why.Add;
        a.Clock.Advance(2999);
        b.Clock.Advance(2999);
        a.State.Tick();
        b.State.Tick();
        Assert.True(a.State.Stalled);
        Assert.Equal(InputRole.Sending, a.State.Role);
        Assert.Equal(InputRole.Receiving, b.State.Role);
        a.Clock.Advance(1);
        b.Clock.Advance(1);
        a.State.Tick();
        b.State.Tick();
        Assert.True(a.Effect(InputEffect.Lost));
        Assert.Contains("3 秒", Assert.Single(why));
        Assert.True(a.Effect(InputEffect.Place));
        Assert.True(b.Effect(InputEffect.Lost));
        Assert.Contains(b.Injected, p => p is { Kind: InputKind.Key, B: 0 });
        Assert.Contains(b.Injected, p => p is { Kind: InputKind.Button, B: 0 });
    }

    [Fact]
    public void MatchingEdgeReturnsToProportionalPointUnlessAButtonIsDown()
    {
        var a = new Rig();
        var b = new Rig();
        var enter = a.Cross();
        b.State.Receive(enter, false);
        b.State.Receive(new(InputKind.Wheel, enter.Lease, -120, 1), false);
        b.State.Receive(new(InputKind.Button, enter.Lease, 1, 1), false);
        b.State.Receive(new(InputKind.Move, enter.Lease, -160, 800), false);
        Assert.Equal(InputRole.Receiving, b.State.Role);
        b.State.Receive(new(InputKind.Button, enter.Lease, 1, 0), false);
        b.State.Receive(new(InputKind.Move, enter.Lease, -160, 0), false);
        Assert.Equal(InputKind.Return, b.Sent[^1].Kind);
        a.State.Receive(b.Sent[^1], false);
        Assert.Equal(InputRole.Local, a.State.Role);
        Assert.InRange(a.Actions.Last(x => x.Effect == InputEffect.Place).Point.Y, 349, 351);
        Assert.Contains(b.Injected, p => p is { Kind: InputKind.Wheel, A: -120, B: 1 });
    }

    [Fact]
    public void BlockedEnterAndHigherIntegrityMidSessionAreReportedAndDiscardInput()
    {
        var rig = new Rig();
        rig.Receive(blocked: true);
        Assert.Equal(InputKind.Blocked, rig.Sent[^1].Kind);
        Assert.Empty(rig.Injected);
        rig.Receive();
        rig.State.Receive(new(InputKind.Key, 7, 0x21, 1), false);
        rig.State.Receive(new(InputKind.Key, 7, 0x22, 1), true);
        Assert.Equal(InputKind.Blocked, rig.Sent[^1].Kind);
        Assert.DoesNotContain(rig.Injected, p => p.A == 0x22);
        Assert.Contains(rig.Injected, p => p is { A: 0x21, B: 0 });
    }

    [Fact]
    public void HookIgnoresTaggedInputAndWindowsSyntheticFollowups()
    {
        Assert.False(InputShare.IsPhysical(InputShare.Marker, 0, 0x10));
        Assert.False(InputShare.IsPhysical(InputShare.Marker, 0, 1));
        Assert.False(InputShare.IsPhysical(0, 0x10, 0x10));
        Assert.False(InputShare.IsPhysical(0, 1, 1));
        Assert.True(InputShare.IsPhysical(0, 0x81, 0x10));
        Assert.True(InputShare.IsPhysical(0, 0, 1));
        // Mouse software replaces the wheel with events of its own. They belong to whoever has the pointer.
        Assert.True(InputShare.WheelIsForPeer(0, sending: true));
        Assert.False(InputShare.WheelIsForPeer(0, sending: false));
        Assert.False(InputShare.WheelIsForPeer(InputShare.Marker, sending: true));
    }

    [Fact]
    public void CarryMovesAndDropsWithoutPressingOrReleasingThePeerMouseButton()
    {
        var a = new Rig();
        var b = new Rig();
        a.State.Button(1, true, Inside);
        Assert.False(a.State.Move(Inside, Edge, false, false));
        b.State.Receive(a.Cross(pet: true), false);
        Assert.True(a.Effect(InputEffect.CarriedOut));
        Assert.True(b.Effect(InputEffect.CarriedIn));
        b.State.Receive(new(InputKind.Move, 1, 800, 160), false);
        Assert.True(b.Effect(InputEffect.CarryMoved));
        Assert.True(a.State.Button(1, false, Inside));
        b.State.Receive(a.Sent[^1], false);
        Assert.True(b.Effect(InputEffect.CarryDropped));
        Assert.DoesNotContain(b.Injected, p => p.Kind == InputKind.Button);
    }

    [Fact]
    public void HeldCarryReturnsThroughTheMatchingEdgeAndDropsLocally()
    {
        var a = new Rig();
        var b = new Rig();
        a.State.Button(1, true, Inside);
        b.State.Receive(a.Cross(pet: true), false);
        b.State.Receive(new(InputKind.Move, 1, -800, 160), false);
        a.State.Receive(b.Sent[^1], false);
        Assert.True(b.Effect(InputEffect.CarriedOut));
        Assert.True(a.Effect(InputEffect.CarriedIn));
        Assert.Equal(InputRole.Local, a.State.Role);
        Assert.True(a.State.Button(1, false, Inside));
        Assert.True(a.Effect(InputEffect.CarryDropped));
        b.State.Receive(a.Sent[^1], false);
        b.State.Close(false);
        Assert.False(b.Effect(InputEffect.CarryCancelled));
        Assert.DoesNotContain(b.Injected, p => p.Kind == InputKind.Button);
    }

    [Theory]
    [InlineData(false)]
    [InlineData(true)]
    public void APetPickedUpWithTheSharedMouseComesBackAcrossTheEdge(bool released)
    {
        var a = new Rig();
        var b = new Rig();
        b.State.Receive(a.Cross(), false);
        Assert.True(a.State.Button(1, true, Inside));
        b.State.Receive(a.Sent[^1], false);
        var out1 = new InputPacket(InputKind.Move, 1, -800, 0);
        for (var i = 0; i < 60; i++) b.State.Receive(out1, false);
        Assert.Equal(InputRole.Receiving, b.State.Role);
        // The pet may be lifted only after the pointer is already at the edge. Pushing on is enough.
        b.State.PetHeld = () => true;
        b.State.Receive(out1, false);
        Assert.Equal(InputRole.Local, b.State.Role);
        Assert.True(b.Effect(InputEffect.CarriedOut));
        Assert.Equal(new[] { 1, 0 }, b.Injected.Where(p => p is { Kind: InputKind.Button, A: 1 }).Select(p => p.B));
        if (released) Assert.True(a.State.Button(1, false, Inside));
        a.State.Receive(b.Sent[^1], false);
        Assert.Equal(InputRole.Local, a.State.Role);
        Assert.Equal(0, a.Actions.Single(x => x.Effect == InputEffect.CarriedIn).Packet.A);
        if (!released)
        {
            Assert.False(a.Effect(InputEffect.CarryDropped));
            Assert.True(a.State.Button(1, false, Inside));
        }
        Assert.Single(a.Actions.Where(x => x.Effect == InputEffect.CarryDropped));
        Assert.Equal(InputKind.CarryEnd, a.Sent[^1].Kind);
        Assert.False(a.State.Button(1, true, Inside));
        Assert.False(a.State.Button(1, false, Inside));
    }

    // Windows never saw the press that went to the other computer, so its button state says nothing about the hold.
    [Theory]
    [InlineData(false)]
    [InlineData(true)]
    public void ThePetStaysInTheHandAfterTheReturnUntilTheButtonIsReleased(bool releaseMissed)
    {
        var a = new Rig();
        a.Cross();
        a.State.Button(1, true, Inside);
        a.State.Receive(new(InputKind.Return, a.Sent[0].Lease, 32767 | 65536), false);
        a.State.Reconcile(_ => false, _ => false);
        Assert.True(a.Effect(InputEffect.CarriedIn));
        Assert.False(a.Effect(InputEffect.CarryCancelled));
        if (releaseMissed)
        {
            Assert.False(a.State.Button(1, true, Inside));
            Assert.Single(a.Actions.Where(x => x.Effect == InputEffect.CarryDropped));
            Assert.False(a.State.Button(1, false, Inside));
        }
        else Assert.True(a.State.Button(1, false, Inside));
        Assert.Single(a.Actions.Where(x => x.Effect == InputEffect.CarryDropped));
        Assert.Equal(new(InputKind.CarryEnd, a.Sent[0].Lease), a.Sent[^1]);
    }

    [Fact]
    public void ReleasingDuringTheReturnStillDropsOnTheComputerThatReceivedThePet()
    {
        var a = new Rig();
        var b = new Rig();
        a.State.Button(1, true, Inside);
        b.State.Receive(a.Cross(pet: true), false);
        b.State.Receive(new(InputKind.Move, 1, -800, 0), false);
        Assert.True(a.State.Button(1, false, Inside));
        a.State.Receive(b.Sent[^1], false);
        Assert.True(a.Effect(InputEffect.CarriedIn));
        Assert.True(a.Effect(InputEffect.CarryDropped));
        Assert.Equal(InputKind.CarryEnd, a.Sent[^1].Kind);
        Assert.DoesNotContain(b.Injected, p => p.Kind == InputKind.Button);
    }

    [Fact]
    public void InterruptAfterThePetReturnsCancelsTheCarryOnTheOtherComputerToo()
    {
        var a = new Rig();
        var b = new Rig();
        a.State.Button(1, true, Inside);
        b.State.Receive(a.Cross(pet: true), false);
        b.State.Receive(new(InputKind.Move, 1, -800, 0), false);
        a.State.Receive(b.Sent[^1], false);
        for (var i = 0; i < 3; i++) { a.Key(1); a.Key(1, false); }
        b.State.Receive(a.Sent[^1], false);
        Assert.True(a.Effect(InputEffect.CarryCancelled));
        Assert.True(b.Effect(InputEffect.CarryCancelled));
    }

    [Fact]
    public void AFullScreenAppAlsoBlocksAnEdgeReturnUntilTheOptionIsOff()
    {
        var rig = new Rig();
        rig.Receive();
        rig.State.Receive(new(InputKind.Move, 7, -800, 0), false, fullScreen: true);
        Assert.Equal(InputRole.Receiving, rig.State.Role);
        rig.State.AvoidFullScreen = false;
        rig.State.Receive(new(InputKind.Move, 7, -800, 0), false, fullScreen: true);
        Assert.Equal(InputRole.Local, rig.State.Role);
        Assert.Equal(InputKind.Return, rig.Sent[^1].Kind);
    }

    [Theory]
    [InlineData("lost")]
    [InlineData("lock")]
    [InlineData("permission")]
    [InlineData("escape")]
    [InlineData("exit")]
    public void InterruptedCarryCancelsAtBothEndsAndReleasesVirtualKeys(string reason)
    {
        var a = new Rig();
        var b = new Rig();
        a.State.Button(1, true, Inside);
        b.State.Receive(a.Cross(pet: true), false);
        b.State.Receive(new(InputKind.Key, 1, 0x11D, 1), false);
        if (reason == "lost")
        {
            a.Clock.Advance(3000);
            b.Clock.Advance(3000);
            a.State.Tick();
            b.State.Tick();
        }
        else if (reason == "permission")
        {
            a.State.Close(false);
            b.State.Close(false);
        }
        else
        {
            if (reason == "escape")
                for (var i = 0; i < 3; i++) { a.Key(1); a.Key(1, false); }
            else a.State.Interrupt(blocked: reason == "lock");
            b.State.Receive(a.Sent[^1], false);
        }
        Assert.True(a.Effect(InputEffect.CarryCancelled));
        Assert.True(b.Effect(InputEffect.CarryCancelled));
        Assert.Contains(b.Injected, p => p is { Kind: InputKind.Key, A: 0x11D, B: 0 });
        Assert.DoesNotContain(b.Injected, p => p.Kind == InputKind.Button);
        Assert.Equal(InputRole.Local, a.State.Role);
        Assert.Equal(InputRole.Local, b.State.Role);
    }

    [Fact]
    public void MalformedVersionsLengthsKindsAndRangesAreDropped()
    {
        Assert.False(InputPacket.TryDecode([], out _, out _));
        Assert.False(InputPacket.TryDecode([1, 255, 0, 0, 0, 1], out _, out _));
        InputPacket[] invalid =
        [
            new(InputKind.Enter, 1, 131072, 1), new(InputKind.Enter, 1, 0, 4), new(InputKind.Return, 1, -2),
            new(InputKind.Move, 1, int.MinValue, 0), new(InputKind.Key, 1, 0x100, 1), new(InputKind.Key, 1, 0x11D, 2),
            new(InputKind.Button, 1, 6, 1), new(InputKind.Wheel, 1, 0, 0), new(InputKind.Wheel, 1, 65536, 1),
            new(InputKind.Wheel, 1, 120, 2), new(InputKind.Layout, A: 4, Revision: 8),
            new(InputKind.Layout, A: 1, Revision: -1), new(InputKind.Heartbeat, 0),
        ];
        foreach (var packet in invalid) Assert.False(InputPacket.TryDecode(packet.Encode(1), out _, out _));
        var valid = new InputPacket(InputKind.Key, 2, 0x11D, 1);
        var bytes = valid.Encode(3);
        Assert.True(InputPacket.TryDecode(bytes, out var sequence, out var read));
        Assert.Equal(3u, sequence);
        Assert.Equal(valid, read);
        Assert.False(InputPacket.TryDecode(bytes[..^1], out _, out _));
        Assert.False(InputPacket.TryDecode([.. bytes, 0], out _, out _));
        bytes[0] = 2;
        Assert.False(InputPacket.TryDecode(bytes, out _, out _));
        Assert.False(InputPacket.TryDecode(valid.Encode(0), out _, out _));
        var random = new Random(7);
        for (var i = 0; i < 1000; i++)
        {
            var sample = new byte[random.Next(64)];
            random.NextBytes(sample);
            if (InputPacket.TryDecode(sample, out var n, out var parsed)) Assert.Equal(sample, parsed.Encode(n));
        }
    }
}
