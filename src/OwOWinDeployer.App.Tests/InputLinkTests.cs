using System.Collections.Concurrent;
using System.Diagnostics;
using System.Net;
using System.Windows;
using OwOWinDeployer.App.Services.Link;
using OwOWinDeployer.App.Services.Link.Input;
using Xunit;

namespace OwOWinDeployer.App.Tests;

public sealed class InputLinkTests
{
    private sealed class SilentDiscovery : ILinkDiscovery
    {
        public Task RunAsync(LinkPeer self, Action<LinkPeer> seen, CancellationToken ct)
            => Task.Delay(Timeout.InfiniteTimeSpan, ct);
    }

    private sealed class FakePlatform : IInputPlatform
    {
        private readonly ConcurrentQueue<Action> _work = new();
        public List<InputPacket> Output { get; } = [];
        public List<Point> Places { get; } = [];
        public bool Running { get; private set; }
        public InputDesktop Desktop => InputStateTests.Desktop;
        public bool Blocked { get; set; }
        public bool FullScreen { get; set; }
        public bool RefusePress { get; set; }
        public Point Cursor { get; set; } = new(400, 300);
        public Point Parking { get; private set; }
        public bool PhysicalDown { get; set; } = true;
        public int Parks { get; private set; }
        public int Starts { get; private set; }
        public bool MoveTimer { get; private set; }
        public bool KeyDown(int scan) => PhysicalDown;
        public bool ButtonDown(int button) => PhysicalDown;
        public void Post(Action action) => _work.Enqueue(action);
        public void Run(Action action) => action();
        public void Pump()
        {
            while (_work.TryDequeue(out var action)) action();
        }
        public bool Start(InputController controller) { Starts++; Running = true; return true; }
        public bool StartMoveTimer(Action tick) { MoveTimer = true; return true; }
        public void StopMoveTimer() => MoveTimer = false;
        public void Stop() => Running = false;
        /// <summary>How far beside the wanted pixel Windows leaves the pointer.</summary>
        public Vector ParkError { get; set; }
        public bool Park(Point point) { Parks++; Parking = point; Cursor = point + ParkError; return true; }
        public bool Place(Point point) { Places.Add(point); Cursor = point; return true; }
        public bool Inject(InputPacket packet, bool receiving)
        {
            if (receiving && RefusePress && packet.B != 0) return false;
            Output.Add(packet);
            return true;
        }
        public void Unpark() => Parking = default;
        public void Relinquish(InputPacket packet) => Output.Add(packet);
        public bool IsLockKey(int scan) => scan == 0x26;
        public void Lock() { }
        public void Dispose() => Stop();
    }

    private sealed class Pair : IDisposable
    {
        private readonly string _root = Path.Combine(Path.GetTempPath(), "owo-input-" + Guid.NewGuid().ToString("N"));
        private readonly CancellationTokenSource _stop = new(TimeSpan.FromSeconds(30));
        public readonly InputStateTests.Clock Clock = new();
        public readonly DeviceHub A, B;
        public readonly FakePlatform First = new(), Second = new();
        public readonly InputController Local;
        public InputController Remote { get; private set; }
        public readonly ConcurrentQueue<InputPacket> Received = new();
        private int _replies;

        private string FirstRoot => Path.Combine(_root, "a");
        private string SecondRoot => Path.Combine(_root, "b");
        public Pair()
        {
            A = new(FirstRoot, "First", new SilentDiscovery());
            B = new(SecondRoot, "Second", new SilentDiscovery());
            Local = Attach(A, First, FirstRoot);
            Remote = Attach(B, Second, SecondRoot);
            B.Received += (_, feature, bytes) =>
            {
                if (feature == "input" && InputPacket.TryDecode(bytes, out uint _, out var packet)) Received.Enqueue(packet);
            };
            A.Received += (_, feature, bytes) =>
            {
                if (feature == "input" && InputPacket.TryDecode(bytes, out uint _, out var packet) && packet.Kind == InputKind.Reply)
                    Interlocked.Increment(ref _replies);
            };
        }

        private InputController Attach(DeviceHub hub, FakePlatform platform, string root)
            => new(hub, platform, Clock, root, call => call(), new InputCarry());

        public async Task Connect()
        {
            A.Start(0, IPAddress.Loopback);
            B.Start(0, IPAddress.Loopback);
            Assert.Equal(PairResult.Done, await A.PairAddressAsync(IPAddress.Loopback, B.Port, B.OpenPairing()!, _stop.Token));
            await Until(() => A.Devices.Single().Online && B.Devices.Single().Online);
        }

        public async Task Enable()
        {
            Assert.True(A.Allow(B.Fingerprint, "input", true));
            Assert.True(B.Allow(A.Fingerprint, "input", true));
            await Until(() => First.Running && Second.Running);
        }

        public async Task Until(Func<bool> done)
        {
            while (true)
            {
                First.Pump();
                Second.Pump();
                if (done()) return;
                await Task.Delay(5, _stop.Token);
            }
        }

        public void SetRight()
        {
            Local.SetEdge(B.Fingerprint, InputEdge.Right);
            First.Pump();
        }

        public async Task Cross()
        {
            SetRight();
            await Until(() => Remote.Preferences is { Edge: InputEdge.Left, PeerAuthored: true });
            var replies = Volatile.Read(ref _replies);
            Assert.True(Local.MouseMove(new(799, 300)));
            // Also wait for the answer to the crossing: arriving later, it would restart the time without an answer.
            await Until(() => Local.Status.Role == InputRole.Sending && Remote.Status.Role == InputRole.Receiving
                && Volatile.Read(ref _replies) > replies);
            First.Pump();
        }

        public void ReloadRemote()
        {
            Remote.Dispose();
            Second.Pump();
            Remote = Attach(B, Second, SecondRoot);
        }

        public void Dispose()
        {
            Local.Dispose();
            Remote.Dispose();
            A.Dispose();
            B.Dispose();
            _stop.Dispose();
            if (Directory.Exists(_root)) Directory.Delete(_root, true);
        }
    }

    [Fact]
    public async Task DrainFlushesDueMovesWithoutWaitingForATimer()
    {
        using var pair = new Pair();
        await pair.Connect();
        await pair.Enable();
        Assert.False(pair.First.MoveTimer);
        await pair.Cross();
        Assert.True(pair.First.MoveTimer);
        Assert.False(pair.Second.MoveTimer);
        pair.Clock.Advance(4, fireTimers: false);
        pair.Local.MouseMove(pair.First.Parking + new Vector(2, 0));
        await pair.Until(() => pair.Received.Any(p => p.Kind == InputKind.Move));
        Assert.True(pair.B.Allow(pair.A.Fingerprint, "input", false));
        await pair.Until(() => !pair.First.MoveTimer);
    }

    /// <summary>Windows may leave the parked pointer a pixel beside the wanted place. That pixel must not be sent with every event.</summary>
    [Theory]
    [InlineData(0, -1)]
    [InlineData(1, 0)]
    public async Task APointerParkedAPixelOff_DoesNotCreepOnTheOtherComputer(int x, int y)
    {
        using var pair = new Pair();
        await pair.Connect();
        await pair.Enable();
        pair.First.ParkError = new(x, y);
        await pair.Cross();
        var rest = pair.First.Cursor;
        Assert.Equal(new Vector(x, y), rest - pair.First.Parking);
        for (var i = 0; i < 20; i++) { pair.Clock.Advance(4); Assert.True(pair.Local.MouseMove(rest)); }
        pair.Clock.Advance(4);
        Assert.True(pair.Local.MouseMove(rest + new Vector(3, 0)));
        pair.Clock.Advance(4);
        await pair.Until(() => pair.Received.Any(p => p.Kind == InputKind.Move));
        var moves = pair.Received.Where(p => p.Kind == InputKind.Move).ToArray();
        Assert.Equal(3 * 16, moves.Sum(p => p.A));
        Assert.Equal(0, moves.Sum(p => p.B));
    }

    [Fact]
    public async Task SourceInterruptionReinstallsAndReleasesPeerInput()
    {
        using var pair = new Pair();
        await pair.Connect();
        await pair.Enable();
        await pair.Cross();
        Assert.True(pair.Local.Key(0x1D, true));
        await pair.Until(() => pair.Second.Output.Any(p => p is { Kind: InputKind.Key, B: 1 }));
        pair.Local.SourceInterrupted();
        await pair.Until(() => pair.First.Starts == 2 && pair.Second.Output.Any(p => p is { Kind: InputKind.Key, B: 0 }));
        Assert.Equal(InputRole.Local, pair.Local.Status.Role);
    }

    [Fact]
    public async Task MovementWaitsInOnePieceWhileTheNetworkStalls()
    {
        using var pair = new Pair();
        await pair.Connect();
        await pair.Enable();
        await pair.Cross();
        var logged = 0;
        pair.Local.Log = _ => logged++;
        // The other computer is not pumped: nothing comes back.
        for (var i = 0; i < 200; i++)
        {
            pair.Clock.Advance(4);
            Assert.True(pair.Local.MouseMove(pair.First.Parking + new Vector(1, 0)));
            pair.First.Pump();
        }
        await Task.Delay(100);
        var soFar = pair.Received.Where(p => p.Kind == InputKind.Move).ToArray();
        Assert.InRange(soFar.Length, 1, 105);
        await pair.Until(() => pair.Received.Where(p => p.Kind == InputKind.Move).Sum(p => p.A) == 200 * 16 || Step());
        Assert.InRange(pair.Received.Count(p => p.Kind == InputKind.Move), 2, 110);
        Assert.Equal(InputRole.Sending, pair.Local.Status.Role);
        Assert.Equal(0, logged);
        bool Step() { pair.Clock.Advance(4); return false; }
    }

    [Fact]
    public async Task ATouchThatPassesTheHooksOnlyEndsControlWhileSomethingIsHeld()
    {
        using var pair = new Pair();
        await pair.Connect();
        await pair.Enable();
        Assert.False(pair.Local.OutlivesMissedInput);
        await pair.Cross();
        await pair.Until(() => pair.Remote.Status.Role == InputRole.Receiving);
        Assert.True(pair.Local.OutlivesMissedInput);
        Assert.True(pair.Remote.OutlivesMissedInput);
        Assert.True(pair.Local.Key(0x1D, true));
        Assert.False(pair.Local.OutlivesMissedInput);
    }

    [Fact]
    public async Task CrossingAndReparkingNeverSendTheDisplacedCursorOffset()
    {
        using var pair = new Pair();
        await pair.Connect();
        await pair.Enable();
        pair.SetRight();
        Assert.True(pair.Local.MouseMove(new(799, 300)));
        Assert.True(pair.Local.MouseMove(new(799, 305)));
        await pair.Until(() => pair.Remote.Status.Role == InputRole.Receiving);
        pair.First.Cursor = new(620, 480);
        for (var i = 0; i < 10; i++) Assert.True(pair.Local.MouseMove(new(622, 481)));
        pair.First.Pump();
        Assert.Equal(2, pair.First.Parks);
        pair.Clock.Advance(4);
        Assert.True(pair.Local.MouseMove(pair.First.Parking + new Vector(2, 0)));
        await pair.Until(() => pair.Received.Any(p => p.Kind == InputKind.Move));
        var move = Assert.Single(pair.Received.Where(p => p.Kind == InputKind.Move));
        Assert.Equal((32, 0), (move.A, move.B));
    }

    [Fact]
    public async Task MissedReleaseDoesNotBlockAnotherAttemptAtTheSameEdge()
    {
        using var pair = new Pair();
        await pair.Connect();
        await pair.Enable();
        pair.SetRight();
        Assert.False(pair.Local.Button(1, true, pair.First.Cursor));
        Assert.False(pair.Local.MouseMove(new(810, 300)));
        pair.First.PhysicalDown = false;
        Assert.True(pair.Local.MouseMove(new(799, 300)));
        await pair.Until(() => pair.Remote.Status.Role == InputRole.Receiving);
    }

    [Fact]
    public async Task BusyPeerRefusesEnterWithoutWaitingForAHeartbeat()
    {
        using var pair = new Pair();
        await pair.Connect();
        await pair.Enable();
        pair.SetRight();
        Assert.False(pair.Remote.Key(0x20, true));
        Assert.True(pair.Local.MouseMove(new(799, 300)));
        await pair.Until(() => pair.Local.Status.Message == "input.busy");
        Assert.Equal(InputRole.Local, pair.Local.Status.Role);
    }

    [Fact]
    public async Task BothPermissionsDefaultOffAndRevocationReleasesHeldInputAtOnce()
    {
        using var pair = new Pair();
        await pair.Connect();
        Assert.DoesNotContain("input", pair.A.Devices.Single().Allowed);
        Assert.DoesNotContain("input", pair.B.Devices.Single().Allowed);
        Assert.True(pair.A.Allow(pair.B.Fingerprint, "input", true));
        await pair.Until(() => pair.B.Devices.Single().RemoteAllowed.Contains("input"));
        var enter = new InputPacket(InputKind.Enter, 8, 32767, (int)InputEdge.Right).Encode(1);
        Assert.False(pair.A.TrySendInput(pair.B.Fingerprint, enter));
        Assert.False(pair.First.Running);
        Assert.False(pair.Second.Running);
        Assert.Null(pair.Local.ActiveEdge);
        await pair.Enable();
        await pair.Cross();
        Assert.True(pair.Local.Key(0x11D, true));
        Assert.True(pair.Local.Button(1, true, pair.First.Cursor));
        await pair.Until(() => pair.Second.Output.Count == 2);
        Assert.True(pair.B.Allow(pair.A.Fingerprint, "input", false));
        await pair.Until(() => !pair.First.Running && !pair.Second.Running);
        Assert.Equal(InputRole.Local, pair.Local.Status.Role);
        Assert.Equal(InputRole.Local, pair.Remote.Status.Role);
        Assert.Contains(pair.Second.Output, p => p is { Kind: InputKind.Key, A: 0x11D, B: 0 });
        Assert.Contains(pair.Second.Output, p => p is { Kind: InputKind.Button, A: 1, B: 0 });
        Assert.False(pair.A.TrySendInput(pair.B.Fingerprint, enter));
    }

    [Fact]
    public async Task ConnectionLossWithHeldKeysUnwindsAndReconnectingRestoresCrossing()
    {
        using var pair = new Pair();
        await pair.Connect();
        await pair.Enable();
        await pair.Cross();
        Assert.True(pair.Local.Key(0x1E, true));
        await pair.Until(() => pair.Second.Output.Any(p => p is { A: 0x1E, B: 1 }));
        var port = pair.B.Port;
        pair.B.Stop();
        await pair.Until(() => !pair.First.Running && !pair.Second.Running);
        Assert.Equal("input.lost", pair.Local.Status.Message);
        Assert.Contains(pair.Second.Output, p => p is { Kind: InputKind.Key, A: 0x1E, B: 0 });
        Assert.Empty(pair.First.Output);
        pair.B.Start(port, IPAddress.Loopback);
        await pair.Until(() => pair.First.Running && pair.Second.Running);
        pair.Local.MouseMove(new(700, 300));
        await pair.Cross();
    }

    [Fact]
    public async Task SimultaneousCrossingKeepsOnlyTheLowerFingerprintInControl()
    {
        using var pair = new Pair();
        await pair.Connect();
        await pair.Enable();
        pair.SetRight();
        await pair.Until(() => pair.Remote.Preferences is { Edge: InputEdge.Left, PeerAuthored: true });
        Assert.True(pair.Local.MouseMove(new(799, 300)));
        Assert.True(pair.Remote.MouseMove(new(0, 300)));
        Assert.Equal(InputRole.Local, pair.Local.Status.Role);
        Assert.Equal(InputRole.Local, pair.Remote.Status.Role);
        await pair.Until(() => pair.Local.Status.Role != InputRole.Local && pair.Remote.Status.Role != InputRole.Local
            && pair.Local.Status.Role != pair.Remote.Status.Role);
        if (string.CompareOrdinal(pair.A.Fingerprint, pair.B.Fingerprint) < 0)
            Assert.Equal(InputRole.Sending, pair.Local.Status.Role);
        else Assert.Equal(InputRole.Sending, pair.Remote.Status.Role);
    }

    [Fact]
    public async Task LayoutMirrorsAndNewestWinsAfterReconnectAndRestart()
    {
        using var pair = new Pair();
        await pair.Connect();
        await pair.Enable();
        pair.Local.SetEdge(pair.B.Fingerprint, InputEdge.Top);
        await pair.Until(() => pair.Remote.Preferences is { Edge: InputEdge.Bottom, PeerAuthored: true });
        var port = pair.B.Port;
        pair.B.Stop();
        await pair.Until(() => !pair.First.Running && !pair.Second.Running);
        pair.Local.SetEdge(pair.B.Fingerprint, InputEdge.Right);
        pair.First.Pump();
        pair.Clock.Advance(100);
        pair.Remote.SetEdge(pair.A.Fingerprint, InputEdge.Top);
        pair.Second.Pump();
        pair.ReloadRemote();
        Assert.Equal(InputEdge.Top, pair.Remote.Preferences.Edge);
        pair.B.Start(port, IPAddress.Loopback);
        await pair.Until(() => pair.Local.Preferences is { Edge: InputEdge.Bottom, PeerAuthored: true });
        Assert.Equal(pair.Remote.Preferences.Revision, pair.Local.Preferences.Revision);
        Assert.Equal<InputEdge?>(InputEdge.Bottom, pair.Local.ActiveEdge);
    }

    [Fact]
    public async Task ThousandMovesCoalesceWithoutDelayingFollowingKeyOrClick()
    {
        using var pair = new Pair();
        await pair.Connect();
        await pair.Enable();
        await pair.Cross();
        var park = pair.First.Parking;
        for (var i = 0; i < 500; i++) Assert.True(pair.Local.MouseMove(park + new Vector(1, 0)));
        Assert.True(pair.Local.Key(0x11D, true));
        for (var i = 0; i < 500; i++) Assert.True(pair.Local.MouseMove(park + new Vector(0, 1)));
        Assert.True(pair.Local.Key(0x11D, false));
        Assert.True(pair.Local.Button(1, true, park));
        Assert.True(pair.Local.Button(1, false, park));
        await pair.Until(() => pair.Second.Output.Count == 4);
        var messages = pair.Received.Where(p => p.Kind is InputKind.Move or InputKind.Key or InputKind.Button).ToArray();
        Assert.Equal(new[] { InputKind.Move, InputKind.Key, InputKind.Move, InputKind.Key, InputKind.Button, InputKind.Button },
            messages.Select(p => p.Kind));
        Assert.Equal(8000, messages[0].A);
        Assert.Equal(8000, messages[2].B);
        Assert.Equal(new[] { 1, 0, 1, 0 }, pair.Second.Output.Select(p => p.B));
    }

    [Fact]
    public async Task ManySmallWheelStepsTravelTogetherAndKeepTheirSum()
    {
        using var pair = new Pair();
        await pair.Connect();
        await pair.Enable();
        await pair.Cross();
        for (var i = 0; i < 1000; i++) Assert.True(pair.Local.Wheel(-3, false));
        for (var i = 0; i < 1000; i++) Assert.True(pair.Local.Wheel(40, true));
        Assert.True(pair.Local.Key(0x1E, true));
        await pair.Until(() => pair.Second.Output.Any(p => p.Kind == InputKind.Key));
        var output = pair.Second.Output.ToArray();
        Assert.Equal(-3000, output.Where(p => p is { Kind: InputKind.Wheel, B: 0 }).Sum(p => p.A));
        Assert.Equal(40000, output.Where(p => p is { Kind: InputKind.Wheel, B: 1 }).Sum(p => p.A));
        Assert.InRange(output.Length, 3, 6);
        Assert.Equal(InputKind.Key, output[^1].Kind);
    }

    [Fact]
    public async Task InputIsDeliveredPromptlyWhileSixtyMegabytesUseTheSameConnection()
    {
        using var pair = new Pair();
        await pair.Connect();
        await pair.Enable();
        Assert.True(pair.A.Allow(pair.B.Fingerprint, "clipboard", true));
        Assert.True(pair.B.Allow(pair.A.Fingerprint, "clipboard", true));
        await pair.Until(() => pair.A.Devices.Single().Active.Contains("clipboard"));
        await pair.Cross();
        const int size = 60 * 1024 * 1024;
        var receivedLength = 0;
        pair.B.Received += (_, feature, bytes) =>
        {
            if (feature == "clipboard") Volatile.Write(ref receivedLength, bytes.Length);
        };
        var data = new byte[size];
        var bulk = pair.A.SendAsync(pair.B.Fingerprint, "clipboard", data);
        Assert.False(bulk.IsCompleted);
        var start = Stopwatch.GetTimestamp();
        Assert.True(pair.Local.Key(0x20, true));
        await pair.Until(() => pair.Second.Output.Any(p => p is { A: 0x20, B: 1 }));
        Assert.True(Stopwatch.GetElapsedTime(start) < TimeSpan.FromMilliseconds(750));
        Assert.True(await bulk);
        await pair.Until(() => Volatile.Read(ref receivedLength) == size);
    }

    [Fact]
    public async Task BrokenPacketsAndReplayDoNotInjectOrDisruptTheNextValidKey()
    {
        using var pair = new Pair();
        await pair.Connect();
        await pair.Enable();
        Assert.True(pair.A.TrySendInput(pair.B.Fingerprint, [2, 1, 1, 0, 0, 0]));
        await pair.Cross();
        var enter = pair.Received.Single(p => p.Kind == InputKind.Enter);
        Assert.True(pair.A.TrySendInput(pair.B.Fingerprint, new InputPacket(InputKind.Key, enter.Lease, 0x16, 1).Encode(1)));
        Assert.True(pair.Local.Key(0x17, true));
        await pair.Until(() => pair.Second.Output.Count != 0);
        Assert.Equal(0x17, Assert.Single(pair.Second.Output).A);
        Assert.Equal(InputRole.Sending, pair.Local.Status.Role);
    }

    [Fact]
    public async Task RefusedInjectionReturnsWithNoticeAndReleasesPreviouslyHeldKeys()
    {
        using var pair = new Pair();
        await pair.Connect();
        await pair.Enable();
        await pair.Cross();
        Assert.True(pair.Local.Key(0x1D, true));
        await pair.Until(() => pair.Second.Output.Count == 1);
        pair.Second.RefusePress = true;
        Assert.True(pair.Local.Key(0x17, true));
        await pair.Until(() => pair.Local.Status.Message == "input.blocked");
        Assert.DoesNotContain(pair.Second.Output, p => p is { A: 0x17, B: 1 });
        Assert.Contains(pair.Second.Output, p => p is { A: 0x1D, B: 0 });
        Assert.Equal(InputRole.Local, pair.Local.Status.Role);
    }

    [Theory]
    [InlineData(true)]
    [InlineData(false)]
    public async Task LockOrSleepOnEitherComputerReleasesInputAndResumeRestartsSharing(bool sourceSuspends)
    {
        using var pair = new Pair();
        await pair.Connect();
        await pair.Enable();
        await pair.Cross();
        Assert.True(pair.Local.Button(1, true, pair.First.Cursor));
        await pair.Until(() => pair.Second.Output.Any(p => p is { Kind: InputKind.Button, B: 1 }));
        var suspended = sourceSuspends ? pair.Local : pair.Remote;
        suspended.Suspend(true);
        await pair.Until(() => pair.Local.Status.Role == InputRole.Local && pair.Remote.Status.Role == InputRole.Local);
        Assert.False(sourceSuspends ? pair.First.Running : pair.Second.Running);
        Assert.Contains(pair.Second.Output, p => p is { Kind: InputKind.Button, B: 0 });
        suspended.Suspend(false);
        await pair.Until(() => pair.First.Running && pair.Second.Running);
        if (!sourceSuspends) pair.Local.Button(1, false, pair.First.Cursor);
        await pair.Cross();
    }
}
