using System.Windows;
using OwOWinDeployer.App.Services.Link.Input;
using OwOWinDeployer.App.Services.Link;
using OwOWinDeployer.App.Services.Link.Typing;
using OwOWinDeployer.App.Services.Pets;
using Xunit;

namespace OwOWinDeployer.App.Tests;

public sealed class InputReviewTests
{
    [Theory]
    [InlineData(0xA1, 0x36, 1, 0x36)]     // right Shift: the hook calls it an extended key, no keyboard does
    [InlineData(0x90, 0x45, 1, 0x45)]     // Num Lock
    [InlineData(0x13, 0x45, 0, InputPacket.PauseScan)]
    [InlineData(0xA3, 0x1D, 1, 0x11D)]
    [InlineData(0x41, 0x1E, 0, 0x1E)]
    public void HookKeysBecomeTheScanCodesOfAKeyboard(int key, int scan, uint flags, int expected)
        => Assert.Equal(expected, WindowsInput.HookScan(key, scan, flags));

    [Fact]
    public void HookGapIntegrityAltGrAndKeypadAreDistinguished()
    {
        Assert.True(WindowsInput.MissedHook(10, 20, 170));
        Assert.False(WindowsInput.MissedHook(20, 20, 170));
        Assert.False(WindowsInput.MissedHook(10, 20, 169));
        Assert.False(WindowsInput.IntegrityAllows(0x3000, 0x3000));
        Assert.True(WindowsInput.IntegrityAllows(0x3000, 0x2000));
        Assert.True(WindowsInput.AltGrControl(0x21D, 0));
        Assert.True(WindowsInput.AltGrControl(0x1D, 0x10));
        Assert.False(WindowsInput.AltGrControl(0x1D, 0));
        Assert.False(WindowsInput.AltGrControl(0x1D, 0x11));
        Assert.Equal(0x67, WindowsInput.KeypadVirtualKey(0x47));
        Assert.Equal(0, WindowsInput.KeypadVirtualKey(0x147));
    }

    [Fact]
    public void InputBulkBudgetLeavesRoomForUrgentFramesOnATenMegabitLine()
    {
        Assert.Equal(64 * 1024, LinkWire.BulkChunkLimit(false));
        var chunk = LinkWire.BulkChunkLimit(true);
        Assert.Equal(16 * 1024, chunk);
        // One chunk being written and one socket buffer, before network retransmissions.
        Assert.True(TimeSpan.FromSeconds(2 * chunk * 8d / 10_000_000) < TimeSpan.FromMilliseconds(100));
    }

    [Fact]
    public void ASingleJitterEventDoesNotEndControlButIntentionalMovementDoes()
    {
        var clock = new InputStateTests.Clock();
        var state = new InputState(clock, _ => { }) { Desktop = InputStateTests.Desktop };
        state.Open(true);
        state.Receive(new(InputKind.Enter, 6, 32767, (int)InputEdge.Right), false);
        Assert.True(state.Move(new(3, 300), new(4, 300), false, false));
        clock.Advance(201);
        Assert.True(state.Move(new(4, 300), new(5, 300), false, false));
        Assert.Equal(InputRole.Receiving, state.Role);
        Assert.True(state.Move(new(5, 300), new(9, 300), false, false));
        Assert.False(state.Move(new(9, 300), new(13, 300), false, false));
        Assert.Equal(InputRole.Local, state.Role);
    }

    [Fact]
    public void AdapterUsesUiEligibilityAndDeliversScreenPointsAndLiveSides()
    {
        var input = new InputCarry();
        var ui = new Queue<Action>();
        var refused = 0;
        var cancelled = 0;
        var checks = 0;
        var ready = false;
        var adapter = new PetCarryAdapter(input, ui.Enqueue, () => cancelled++);
        adapter.IsCarryingPet = () => { checks++; return ready; };
        adapter.Refused = () => { refused++; adapter.Refuse(); };
        adapter.SetLifted(true);
        Assert.False(input.IsCarrying());
        Assert.Equal(1, checks);
        ui.Dequeue()();
        Assert.Equal(1, refused);
        Assert.Equal(1, cancelled);
        ready = true;
        adapter.SetLifted(true);
        Assert.True(input.IsCarrying());
        (PetSide Side, double Fraction) departure = default;
        Point? arrival = null;
        var returned = false;
        adapter.CarriedOut += (side, fraction) => departure = (side, fraction);
        adapter.CarriedIn += at => { arrival = at; returned = adapter.Returning; };
        input.Notify(new(InputEffect.CarriedOut, new(InputKind.Enter, A: 16000, B: (int)InputEdge.Top)));
        input.Notify(new(InputEffect.CarriedIn, Point: new(-20, 30)));
        Assert.Equal((PetSide.Up, 16000d / InputPacket.EdgeUnits), departure);
        Assert.Equal<Point?>(new Point(-20, 30), arrival);
        Assert.False(returned);
        input.Notify(new(InputEffect.CarriedIn, new(default, A: 1), new(15, 30)));
        Assert.True(returned);
        Assert.False(adapter.Returning);
        Assert.Equal(PetSide.Down, PetCarryAdapter.Side(InputEdge.Bottom));
        Assert.Equal(PetSide.Left, PetCarryAdapter.Side(InputEdge.Left));
        Assert.Equal(PetSide.Right, PetCarryAdapter.Side(null));
        adapter.SetLifted(false);
        Assert.False(input.IsCarrying());
    }

    private sealed class Source : ITypingSource
    {
        public int Reads;
        public TypingTarget Target() => new(0, 42);
        public bool IsInteractive() => true;
        public TypingRead Read(TypingTarget target) { Reads++; return default; }
    }

    [Fact]
    public async Task TypingProbeDoesNotReadDuringEitherRouteAndResumesLocally()
    {
        var source = new Source();
        var role = InputRole.Receiving;
        var probe = new TypingProbe(source,
            () => TypingSharing.CaptureAllowed(role == InputRole.Sending, role == InputRole.Receiving));
        await probe.ReadAsync(source.Target());
        role = InputRole.Sending;
        await probe.ReadAsync(source.Target());
        Assert.Equal(0, source.Reads);
        role = InputRole.Local;
        await probe.ReadAsync(source.Target());
        Assert.Equal(1, source.Reads);
    }
}
