using System.Collections.Concurrent;
using System.Net;
using OwOWinDeployer.App.Services.Clip;
using OwOWinDeployer.App.Services.Fleet;
using OwOWinDeployer.App.Services.Infra;
using OwOWinDeployer.App.Services.Link;
using Xunit;

namespace OwOWinDeployer.App.Tests;

public sealed class LinkTests : IDisposable
{
    private readonly string _root = Directory.CreateTempSubdirectory("owo-link-").FullName;
    private readonly LoopbackDiscovery _discovery = new();
    private readonly List<DeviceHub> _hubs = [];
    private readonly CancellationTokenSource _stop = new(TimeSpan.FromSeconds(60));

    private sealed class LoopbackDiscovery : ILinkDiscovery
    {
        private readonly ConcurrentDictionary<string, LinkPeer> _listeners = new();
        public Func<LinkPeer, LinkPeer, bool> Visible = (_, _) => true;

        public async Task RunAsync(LinkPeer self, Action<LinkPeer> seen, CancellationToken ct)
        {
            _listeners[self.Fingerprint] = self;
            try
            {
                while (!ct.IsCancellationRequested)
                {
                    foreach (var peer in _listeners.Values)
                        if (peer != self && Visible(self, peer)) seen(peer);
                    await Task.Delay(25, ct);
                }
            }
            finally { _listeners.TryRemove(new KeyValuePair<string, LinkPeer>(self.Fingerprint, self)); }
        }
    }

    private sealed class Clock : TimeProvider
    {
        private long _offset;
        public override long GetTimestamp() => base.GetTimestamp() + Interlocked.Read(ref _offset);
        public void Advance(TimeSpan amount) => Interlocked.Add(ref _offset, (long)(amount.TotalSeconds * TimestampFrequency));
    }

    private string Dir(string name) => Path.Combine(_root, name);

    private DeviceHub Hub(string name, Clock? clock = null)
    {
        var hub = new DeviceHub(Dir(name), name, _discovery, clock ?? TimeProvider.System);
        _hubs.Add(hub);
        hub.Start(0, IPAddress.Loopback);
        return hub;
    }

    private static LinkPeer Peer(DeviceHub hub) => new(hub.Fingerprint, "", IPAddress.Loopback, hub.Port);
    private static bool Online(DeviceHub hub) => hub.Devices is [{ Online: true }];

    private async Task Until(Func<bool> ready)
    {
        using var limit = CancellationTokenSource.CreateLinkedTokenSource(_stop.Token);
        limit.CancelAfter(TimeSpan.FromSeconds(10));
        while (!ready()) await Task.Delay(20, limit.Token);
    }

    private async Task Pair(DeviceHub a, DeviceHub b)
    {
        Assert.True(await a.PairAsync(Peer(b), b.OpenPairing(), _stop.Token));
        await Until(() => Online(a) && Online(b));
    }

    private static async Task Rejected(Task operation)
    {
        var error = await Record.ExceptionAsync(() => operation);
        Assert.NotNull(error);
        Assert.True(LinkWire.IsLinkError(error) && error is not OperationCanceledException, error.GetType().Name);
    }

    [Fact]
    public async Task IdentityTrustAndPortsAreSeparateFromFleetAndBackups()
    {
        var a = Hub("a");
        var b = Hub("b");
        using var fleet = FleetIdentity.LoadOrCreate(Path.Combine(Dir("a"), "identity.bin"));
        Assert.NotEqual(fleet.Fingerprint, a.Fingerprint);
        Assert.NotEqual(FleetWire.DefaultPort, LinkEdition.TcpPort);
        Assert.NotEqual(FleetWire.DiscoveryPort, LinkEdition.DiscoveryPort);
        await Pair(a, b);
        Assert.False(FleetState.Load(Path.Combine(Dir("a"), "fleet.json")).Trusts(b.Fingerprint));
        Assert.NotEmpty(File.ReadAllBytes(Path.Combine(Dir("a"), "devices.dat")));
        Assert.NotEmpty(File.ReadAllBytes(Path.Combine(Dir("a"), "devices.json")));
        Assert.Null(AppData.GroupOf("devices.dat"));
        Assert.Null(AppData.GroupOf("devices.json"));
    }

    [Fact]
    public async Task WrongCodesAreLimitedAndAnExpiredCodeRequiresANewWindow()
    {
        var clock = new Clock();
        var a = Hub("a");
        var b = Hub("b", clock);
        var code = b.OpenPairing();
        Assert.Matches("^[0-9]{6}$", code);
        var wrong = code == "000000" ? "999999" : "000000";
        for (var i = 0; i < LinkEdition.PairLimit; i++)
            Assert.False(await a.PairAsync(Peer(b), wrong, _stop.Token));
        Assert.False(b.PairingOpen);
        Assert.False(await a.PairAsync(Peer(b), code, _stop.Token));
        Assert.Empty(a.Devices);
        Assert.Empty(b.Devices);
        var expired = b.OpenPairing();
        clock.Advance(LinkEdition.PairLifetime);
        Assert.False(await a.PairAsync(Peer(b), expired, _stop.Token));
        await Pair(a, b);
    }

    [Theory]
    [InlineData(false)]
    [InlineData(true)]
    public async Task FailedProofSendsNoConfirmationOrTrust(bool wrongCertificateBinding)
    {
        var receiver = Hub("receiver");
        using var self = LinkIdentity.Open(Dir("raw"));
        using var wire = await LinkWire.DialAsync(Peer(receiver), self, _stop.Token);
        var code = receiver.OpenPairing();
        var pake = new ClipPake(true, wrongCertificateBinding ? new string('A', 64) : self.Fingerprint,
            wrongCertificateBinding ? code : code == "000000" ? "999999" : "000000");
        await wire.WriteHelloAsync(new(LinkKind.PairStart, Round1: pake.Round1()), _stop.Token);
        if (wrongCertificateBinding)
            await Rejected(wire.ExpectAsync(LinkKind.PairReply, _stop.Token));
        else
        {
            var reply = await wire.ExpectAsync(LinkKind.PairReply, _stop.Token);
            Assert.Null(reply.Name);
            Assert.Null(reply.Proof);
            pake.AcceptRound1(reply.Round1, receiver.Fingerprint);
            var round2 = pake.Round2();
            pake.AcceptRound2(reply.Round2, receiver.Fingerprint);
            await wire.WriteHelloAsync(new(LinkKind.PairProof, Round2: round2, Proof: pake.Confirm()), _stop.Token);
            await Rejected(wire.ExpectAsync(LinkKind.PairConfirm, _stop.Token));
        }
        Assert.Empty(receiver.Devices);
    }

    [Theory]
    [InlineData("null")]
    [InlineData("{\"Fingerprint\":\"invalid\",\"Name\":\"peer\",\"Allowed\":0}")]
    [InlineData("{\"Fingerprint\":\"__PEER__\",\"Name\":\"peer\",\"Allowed\":8}")]
    [InlineData("{\"Fingerprint\":\"__PEER__\",\"Name\":\"peer\"}")]
    [InlineData("{\"Fingerprint\":\"__PEER__\",\"Name\":\"peer\",\"Allowed\":\"0\"}")]
    [InlineData("{\"Fingerprint\":\"__PEER__\",\"Name\":\"peer\",\"Allowed\":0,\"Allowed\":0}")]
    public async Task ACorruptTrustRecordFailsClosed(string record)
    {
        var a = Hub("a");
        var b = Hub("b");
        await Pair(a, b);
        a.Dispose();
        var path = Path.Combine(Dir("a"), "devices.json");
        await File.WriteAllTextAsync(path, $$"""{"Owner":"{{a.Fingerprint}}","Peers":[{{record.Replace("__PEER__", b.Fingerprint)}}]}""");
        var restarted = Hub("a");
        Assert.Empty(restarted.Devices);
        using var identity = LinkIdentity.Open(Dir("b"));
        using var wire = await LinkWire.DialAsync(Peer(restarted), identity, _stop.Token);
        await wire.WriteHelloAsync(new(LinkKind.Connect), _stop.Token);
        await Rejected(wire.ExpectAsync(LinkKind.Ready, _stop.Token));
    }

    [Fact]
    public async Task ReconnectsAfterRestartAndPermissionsPersist()
    {
        var a = Hub("a");
        var b = Hub("b");
        await Pair(a, b);
        Assert.True(a.Allow(b.Fingerprint, "pets", true));
        Assert.True(b.Allow(a.Fingerprint, "pets", true));
        a.Dispose();
        b.Dispose();
        var restartedA = Hub("a");
        var restartedB = Hub("b");
        Assert.Equal(a.Fingerprint, restartedA.Fingerprint);
        Assert.Equal(b.Fingerprint, restartedB.Fingerprint);
        await Until(() => restartedA.Devices.Single().Active.Contains("pets")
            && restartedB.Devices.Single().Active.Contains("pets"));
        restartedB.Stop();
        await Until(() => !Online(restartedA));
        restartedB.Start(0, IPAddress.Loopback);
        await Until(() => Online(restartedA) && Online(restartedB));
    }

    [Fact]
    public void ReconnectBackoffRisesToThirtySeconds()
        => Assert.Equal(new double[] { 1, 2, 4, 8, 16, 30, 30, 30 },
            Enumerable.Range(1, 8).Select(failure => DeviceHub.RetryDelay(failure).TotalSeconds));

    [Fact]
    public async Task BothDialDirectionsConvergeOnOneWorkingSocket()
    {
        _discovery.Visible = (_, _) => false;
        var a = Hub("a");
        var b = Hub("b");
        var lower = StringComparer.Ordinal.Compare(a.Fingerprint, b.Fingerprint) < 0 ? a : b;
        var higher = lower == a ? b : a;
        _discovery.Visible = (self, _) => self.Fingerprint == higher.Fingerprint;
        await Pair(higher, lower);
        Assert.True(a.Allow(b.Fingerprint, "pets", true));
        Assert.True(b.Allow(a.Fingerprint, "pets", true));
        await Until(() => a.Devices.Single().Active.Contains("pets") && b.Devices.Single().Active.Contains("pets"));
        var closedA = new TaskCompletionSource(TaskCreationOptions.RunContinuationsAsynchronously);
        var closedB = new TaskCompletionSource(TaskCreationOptions.RunContinuationsAsynchronously);
        a.Closed += (_, _) => closedA.TrySetResult();
        b.Closed += (_, _) => closedB.TrySetResult();
        // The non-preferred connection is live when the other direction becomes reachable.
        _discovery.Visible = (_, _) => true;
        await Task.WhenAll(closedA.Task, closedB.Task).WaitAsync(_stop.Token);
        await Until(() => a.Devices.Single().Active.Contains("pets") && b.Devices.Single().Active.Contains("pets"));
        var receivedA = new TaskCompletionSource<byte[]>(TaskCreationOptions.RunContinuationsAsynchronously);
        var receivedB = new TaskCompletionSource<byte[]>(TaskCreationOptions.RunContinuationsAsynchronously);
        a.Received += (_, _, data) => receivedA.TrySetResult(data);
        b.Received += (_, _, data) => receivedB.TrySetResult(data);
        Assert.True(await a.SendAsync(b.Fingerprint, "pets", new byte[] { 1 }));
        Assert.True(await b.SendAsync(a.Fingerprint, "pets", new byte[] { 2 }));
        Assert.Equal(new byte[] { 2 }, await receivedA.Task.WaitAsync(_stop.Token));
        Assert.Equal(new byte[] { 1 }, await receivedB.Task.WaitAsync(_stop.Token));
    }

    [Fact]
    public async Task ConcurrentPairingCannotExceedTheDeviceLimit()
    {
        var b = Hub("b");
        var candidates = Enumerable.Range(0, 4).Select(i => Hub($"candidate-{i}")).ToArray();
        var code = b.OpenPairing();
        var result = await Task.WhenAll(candidates.Select(a => a.PairAsync(Peer(b), code, _stop.Token)));
        Assert.Single(result.Where(paired => paired));
        Assert.Single(b.Devices);
        Assert.Equal(LinkEdition.MaxDevices, b.Devices.Count + 1);
        Assert.Single(candidates.Where(a => a.Devices.Count != 0));
        Assert.False(await candidates.Last().PairAsync(Peer(b), code, _stop.Token));
    }

    [Fact]
    public async Task OnlyOnePairingExchangeCanBeInProgress()
    {
        var a = Hub("a");
        var b = Hub("b");
        using var identity = LinkIdentity.Open(Dir("raw"));
        using var wire = await LinkWire.DialAsync(Peer(b), identity, _stop.Token);
        var code = b.OpenPairing();
        var pake = new ClipPake(true, identity.Fingerprint, code);
        await wire.WriteHelloAsync(new(LinkKind.PairStart, Round1: pake.Round1()), _stop.Token);
        await wire.ExpectAsync(LinkKind.PairReply, _stop.Token);
        Assert.False(await a.PairAsync(Peer(b), code, _stop.Token));
        await wire.WriteHelloAsync(new(LinkKind.PairProof), _stop.Token);
        await Rejected(wire.ExpectAsync(LinkKind.PairConfirm, _stop.Token));
        await Pair(a, b);
    }

    [Theory]
    [InlineData(true)]
    [InlineData(false)]
    public async Task UnpairDisconnectsAndRejectsTheOldCertificateEvenAfterRestart(bool online)
    {
        var a = Hub("a");
        var b = Hub("b");
        await Pair(a, b);
        if (!online) b.Dispose();
        Assert.True(a.Unpair(b.Fingerprint));
        Assert.Empty(a.Devices);
        if (online) await Until(() => !Online(b));
        a.Dispose();
        var restarted = Hub("a");
        using var identity = LinkIdentity.Open(Dir("b"));
        using var wire = await LinkWire.DialAsync(Peer(restarted), identity, _stop.Token);
        await wire.WriteHelloAsync(new(LinkKind.Connect), _stop.Token);
        await Rejected(wire.ExpectAsync(LinkKind.Ready, _stop.Token));
        Assert.Empty(restarted.Devices);
    }

    [Fact]
    public async Task UnpairedTrafficHasATypeSizeAndTimeLimit()
    {
        var receiver = Hub("receiver");
        receiver.OpenPairing();
        using var identity = LinkIdentity.Open(Dir("raw"));
        using var idle = await LinkWire.DialAsync(Peer(receiver), identity, _stop.Token);
        using var limit = new CancellationTokenSource(LinkWire.HandshakeTimeout + TimeSpan.FromSeconds(5));
        var timedOut = Rejected(idle.ExpectAsync(LinkKind.Ready, limit.Token));
        using var app = await LinkWire.DialAsync(Peer(receiver), identity, _stop.Token);
        await app.WriteHelloAsync(new(LinkKind.Permissions), _stop.Token);
        await Rejected(app.ExpectAsync(LinkKind.Ready, _stop.Token));
        using var oversized = await LinkWire.DialAsync(Peer(receiver), identity, _stop.Token);
        await Rejected(Task.Run(async () =>
        {
            await oversized.WriteHelloAsync(new(LinkKind.PairStart, Name: new string('x', LinkWire.MaxHandshake)), _stop.Token);
            await oversized.ExpectAsync(LinkKind.PairReply, _stop.Token);
        }));
        await timedOut;
        Assert.Empty(receiver.Devices);
    }

    [Fact]
    public async Task PayloadsRequireMutualConsentAndAreDeliveredOnceReassembled()
    {
        var a = Hub("a");
        var b = Hub("b");
        await Pair(a, b);
        Assert.True(a.Allow(b.Fingerprint, "clipboard", true));
        Assert.False(await a.SendAsync(b.Fingerprint, "clipboard", new byte[1]));
        var opened = new TaskCompletionSource(TaskCreationOptions.RunContinuationsAsynchronously);
        a.Opened += (_, feature) => { if (feature == "clipboard") opened.TrySetResult(); };
        Assert.True(b.Allow(a.Fingerprint, "clipboard", true));
        await opened.Task.WaitAsync(_stop.Token);
        Assert.False(await a.SendAsync(b.Fingerprint, "unknown", new byte[1]));
        var got = new TaskCompletionSource<byte[]>(TaskCreationOptions.RunContinuationsAsynchronously);
        var deliveries = 0;
        b.Received += (_, feature, bytes) =>
        {
            if (feature != "clipboard") return;
            Interlocked.Increment(ref deliveries);
            got.TrySetResult(bytes);
        };
        var message = new byte[LinkWire.ChunkBytes * 3 + 17];
        new Random(7).NextBytes(message);
        Assert.True(await a.SendAsync(b.Fingerprint, "clipboard", message));
        Assert.Equal(message, await got.Task.WaitAsync(_stop.Token));
        Assert.Equal(1, Volatile.Read(ref deliveries));
        var closed = new TaskCompletionSource(TaskCreationOptions.RunContinuationsAsynchronously);
        a.Closed += (_, feature) => { if (feature == "clipboard") closed.TrySetResult(); };
        Assert.True(b.Allow(a.Fingerprint, "clipboard", false));
        await closed.Task.WaitAsync(_stop.Token);
        Assert.False(await a.SendAsync(b.Fingerprint, "clipboard", message));
        Assert.True(Online(a) && Online(b));
    }

    [Fact]
    public async Task UnknownAndUnauthorizedDataAreDroppedAndOversizedDataClosesTheLink()
    {
        var a = Hub("a");
        var b = Hub("b");
        await Pair(a, b);
        b.Dispose();
        await Until(() => !Online(a));
        using var identity = LinkIdentity.Open(Dir("b"));
        using var wire = await LinkWire.DialAsync(Peer(a), identity, _stop.Token);
        await wire.WriteHelloAsync(new(LinkKind.Connect), _stop.Token);
        await wire.ExpectAsync(LinkKind.Ready, _stop.Token);
        var received = new ConcurrentQueue<string>();
        var valid = new TaskCompletionSource(TaskCreationOptions.RunContinuationsAsynchronously);
        a.Received += (_, feature, _) => { received.Enqueue(feature); if (feature == "pets") valid.TrySetResult(); };
        Assert.True(a.Allow(b.Fingerprint, "pets", true));
        await wire.WritePermissionsAsync(LinkFeatures.All, _stop.Token);
        await wire.WriteDataAsync("unknown", new byte[LinkWire.ChunkBytes + 1], _stop.Token);
        await wire.WriteDataAsync("clipboard", new byte[2], _stop.Token);
        await wire.WriteDataAsync("pets", new byte[1], _stop.Token);
        await valid.Task.WaitAsync(_stop.Token);
        Assert.Equal(new[] { "pets" }, received);
        await Assert.ThrowsAsync<ArgumentOutOfRangeException>(
            () => a.SendAsync(b.Fingerprint, "pets", new byte[LinkEdition.MaxMessage + 1]));
        await wire.BeginDataAsync("pets", LinkEdition.MaxMessage + 1, _stop.Token);
        await Until(() => !Online(a));
    }

    public void Dispose()
    {
        _stop.Cancel();
        foreach (var hub in _hubs) hub.Dispose();
        _stop.Dispose();
        Directory.Delete(_root, recursive: true);
    }
}
