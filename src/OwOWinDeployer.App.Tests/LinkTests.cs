using System.Collections.Concurrent;
using System.Buffers.Binary;
using System.Net;
using System.Net.Sockets;
using OwOWinDeployer.App.Services.Clip;
using OwOWinDeployer.App.Services.Fleet;
using OwOWinDeployer.App.Services.Infra;
using OwOWinDeployer.App.Services.Link;
using Xunit;

namespace OwOWinDeployer.App.Tests;

public sealed partial class LinkTests : IDisposable
{
    private readonly string _root = Directory.CreateTempSubdirectory("owo-link-").FullName;
    private readonly LoopbackDiscovery _discovery = new();
    private readonly List<DeviceHub> _hubs = [];
    private readonly CancellationTokenSource _stop = new(TimeSpan.FromSeconds(60));

    private sealed class LoopbackDiscovery : ILinkDiscovery
    {
        private readonly ConcurrentDictionary<string, LinkPeer> _listeners = new();
        public Func<LinkPeer, LinkPeer, bool> Visible = (_, _) => true;
        public Func<LinkPeer, IEnumerable<LinkPeer>> Extra = _ => [];

        public async Task RunAsync(LinkPeer self, Action<LinkPeer> seen, CancellationToken ct)
        {
            _listeners[self.Fingerprint] = self;
            try
            {
                while (!ct.IsCancellationRequested)
                {
                    foreach (var peer in _listeners.Values)
                        if (peer != self && Visible(self, peer)) seen(peer);
                    foreach (var peer in Extra(self)) seen(peer);
                    await Task.Delay(25, ct);
                }
            }
            finally { _listeners.TryRemove(new KeyValuePair<string, LinkPeer>(self.Fingerprint, self)); }
        }
    }

    private sealed class Clock(bool frozen = false) : TimeProvider
    {
        private long _offset;
        public override long GetTimestamp() => (frozen ? 0 : base.GetTimestamp()) + Interlocked.Read(ref _offset);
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
        Assert.Equal(PairingStatus.Expired, b.PairingState);
        await Pair(a, b);
        Assert.Equal(PairingStatus.Done, b.PairingState);
    }

    [Fact]
    public async Task FifthCodeFromTheSameAddressCanSucceed()
    {
        var a = Hub("a");
        var b = Hub("b");
        var code = b.OpenPairing();
        var wrong = code == "000000" ? "999999" : "000000";
        for (var i = 1; i < LinkEdition.PairLimit; i++)
        {
            Assert.False(await a.PairAsync(Peer(b), wrong, _stop.Token));
            Assert.True(b.PairingOpen);
        }
        Assert.True(await a.PairAsync(Peer(b), code, _stop.Token));
        Assert.Equal(PairingStatus.Done, b.PairingState);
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
    [InlineData("{\"Fingerprint\":\"__PEER__\",\"Name\":\"peer\",\"Allowed\":1073741824}")]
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
        var paired = candidates[Array.IndexOf(result, true)];
        var spare = candidates.First(c => c != paired);
        Assert.Throws<InvalidOperationException>(() => b.OpenPairing());
        var fresh = spare.OpenPairing();
        Assert.False(await b.PairAsync(Peer(spare), fresh, _stop.Token));
        Assert.True(spare.PairingOpen);
        Assert.Equal(paired.Fingerprint, Assert.Single(b.Devices).Fingerprint);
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

    [Fact]
    public async Task AbandonedPairRepliesCountAcrossAddressesAndReleaseTheSlot()
    {
        var b = Hub("b");
        var code = b.OpenPairing();
        using var identity = LinkIdentity.Open(Dir("raw"));
        for (var i = 0; i < LinkEdition.PairLimit; i++)
        {
            var source = IPAddress.Parse($"127.0.0.{1 + i % 2}");
            using var wire = await LinkWire.DialAsync(Peer(b), identity, _stop.Token, source);
            var pake = new ClipPake(true, identity.Fingerprint, code);
            await wire.WriteHelloAsync(new(LinkKind.PairStart, Round1: pake.Round1()), _stop.Token);
            await wire.ExpectAsync(LinkKind.PairReply, _stop.Token);
            if (i == 0)
            {
                using var limit = new CancellationTokenSource(LinkEdition.PairExchangeTimeout + TimeSpan.FromSeconds(3));
                await Rejected(wire.ExpectAsync(LinkKind.PairConfirm, limit.Token));
            }
        }
        await Until(() => b.PairingState == PairingStatus.TooManyAttempts);
        Assert.False(b.PairingOpen);
        b.OpenPairing();
        b.ClosePairing();
        Assert.Equal(PairingStatus.ClosedByUser, b.PairingState);
    }

    [Fact]
    public async Task FullPeerCanRepairOneSidedTrustAfterOfflineUnpair()
    {
        var a = Hub("a");
        var b = Hub("b");
        await Pair(a, b);
        Assert.True(b.Allow(a.Fingerprint, "pets", true));
        b.Stop();
        Assert.True(a.Unpair(b.Fingerprint));
        b.Start(0, IPAddress.Loopback);
        Assert.True(await a.PairAsync(Peer(b), b.OpenPairing(a.Fingerprint), _stop.Token));
        Assert.Empty(Assert.Single(b.Devices).Allowed);
        await Until(() => Online(a) && Online(b));
        var code = a.OpenPairing(b.Fingerprint);
        Assert.True(await b.PairAsync(Peer(a), code, _stop.Token));
        Assert.Equal(a.Fingerprint, Assert.Single(b.Devices).Fingerprint);
    }

    [Fact]
    public async Task CorrectCodeForTargetedRepairDoesNotAdmitAThirdDevice()
    {
        var a = Hub("a");
        var b = Hub("b");
        var third = Hub("third");
        await Pair(a, b);
        var code = b.OpenPairing(a.Fingerprint);
        Assert.False(await third.PairAsync(Peer(b), code, _stop.Token));
        Assert.Empty(third.Devices);
        Assert.Equal(a.Fingerprint, Assert.Single(b.Devices).Fingerprint);
        Assert.True(b.PairingOpen);
        Assert.True(await a.PairAsync(Peer(b), code, _stop.Token));
    }

    [Fact]
    public async Task PairingCanBeRetriedAfterOneSideFailsToSave()
    {
        var a = Hub("a");
        var b = Hub("b");
        var blocked = Path.Combine(Dir("a"), "devices.json");
        Directory.CreateDirectory(blocked);
        Assert.False(await a.PairAsync(Peer(b), b.OpenPairing(), _stop.Token));
        Assert.Empty(a.Devices);
        Assert.Equal(a.Fingerprint, Assert.Single(b.Devices).Fingerprint);
        Directory.Delete(blocked);
        Assert.True(await a.PairAsync(Peer(b), b.OpenPairing(a.Fingerprint), _stop.Token));
        await Until(() => Online(a) && Online(b));
    }

    private async Task<LinkWire> RawConnect(DeviceHub hub, LinkIdentity identity)
    {
        var wire = await LinkWire.DialAsync(Peer(hub), identity, _stop.Token);
        try
        {
            await wire.WriteHelloAsync(new(LinkKind.Connect), _stop.Token);
            await wire.ExpectAsync(LinkKind.Ready, _stop.Token);
            return wire;
        }
        catch { wire.Dispose(); throw; }
    }

    private DeviceHub TrustRaw(string name, LinkIdentity identity, Clock? clock = null)
    {
        using var self = LinkIdentity.Open(Dir(name));
        LinkState.Save(Path.Combine(Dir(name), "devices.json"), self.Fingerprint, [new(identity.Fingerprint, "raw", LinkFeatures.All) { TypingConsent = true }]);
        return Hub(name, clock);
    }

    [Fact]
    public async Task SilentSocketsDoNotLockOutTheTrustedPeer()
    {
        using var identity = LinkIdentity.Open(Dir("raw"));
        var receiver = TrustRaw("receiver", identity);
        var idle = new List<TcpClient>();
        try
        {
            for (var i = 0; i < 16; i++)
            {
                var client = new TcpClient();
                idle.Add(client);
                await client.ConnectAsync(IPAddress.Loopback, receiver.Port, _stop.Token);
            }
            using var trusted = await RawConnect(receiver, identity);
            Assert.True(Online(receiver));
            Assert.Equal(0, await idle[0].GetStream().ReadAsync(new byte[1], _stop.Token));
        }
        finally { foreach (var client in idle) client.Dispose(); }
    }

    [Fact]
    public async Task FullSocketPoolEvictsFromItsBusiestSource()
    {
        using var identity = LinkIdentity.Open(Dir("raw"));
        var receiver = TrustRaw("receiver", identity);
        var sockets = new List<TcpClient>();
        async Task<TcpClient> Idle(int address)
        {
            var socket = new TcpClient(new IPEndPoint(IPAddress.Parse($"127.0.0.{address}"), 0));
            sockets.Add(socket);
            await socket.ConnectAsync(IPAddress.Loopback, receiver.Port, _stop.Token);
            return socket;
        }
        try
        {
            var oldest = await Idle(2);
            var busiest = await Idle(3);
            for (var i = 0; i < 3; i++) await Idle(3);
            for (var i = 4; i <= 14; i++) await Idle(i);
            using var newcomer = await RawConnect(receiver, identity);
            using var limit = new CancellationTokenSource(TimeSpan.FromSeconds(4));
            Assert.Equal(0, await busiest.GetStream().ReadAsync(new byte[1], limit.Token));
            Assert.False(oldest.Client.Poll(0, SelectMode.SelectRead));
        }
        finally { foreach (var socket in sockets) socket.Dispose(); }
    }

    [Theory]
    [InlineData(false, 10.5)]
    [InlineData(true, 3.5)]
    public async Task KeepAliveDropsASilentPeerWithNoGoodbye(bool checkOnResume, double deadlineSeconds)
    {
        using var identity = LinkIdentity.Open(Dir("raw"));
        var receiver = TrustRaw("receiver", identity);
        using var silent = await RawConnect(receiver, identity);
        await Until(() => receiver.Connection.State == DeviceConnectionState.Connected);
        var start = TimeProvider.System.GetTimestamp();
        if (checkOnResume) receiver.ReconnectNow(checkConnection: true);
        using var limit = CancellationTokenSource.CreateLinkedTokenSource(_stop.Token);
        limit.CancelAfter(TimeSpan.FromSeconds(deadlineSeconds));
        while (receiver.Connection.State == DeviceConnectionState.Connected) await Task.Delay(20, limit.Token);
        Assert.InRange(TimeProvider.System.GetElapsedTime(start).TotalSeconds, 0, deadlineSeconds);
        Assert.Equal(DeviceConnectionState.Reconnecting, receiver.Connection.State);
    }

    [Theory]
    [InlineData(false)]
    [InlineData(true)]
    public async Task TryNowAndNetworkChangeDialWithoutWaitingForBackoff(bool checkConnection)
    {
        using var remote = LinkIdentity.Open(Dir("raw"));
        using var listener = new TcpListener(IPAddress.Loopback, 0);
        listener.Start();
        var port = ((IPEndPoint)listener.LocalEndpoint).Port;
        var hub = TrustRaw("receiver", remote, new Clock(frozen: true));
        hub.RememberTrustedAddress(remote.Fingerprint, IPAddress.Loopback, port);
        using var limit = CancellationTokenSource.CreateLinkedTokenSource(_stop.Token);
        limit.CancelAfter(TimeSpan.FromSeconds(6));

        using (var first = await listener.AcceptTcpClientAsync(limit.Token))
        using (var wire = await LinkWire.AcceptAsync(first, remote, limit.Token))
            await wire.ExpectAsync(LinkKind.Connect, limit.Token);

        hub.ReconnectNow(checkConnection);
        using var second = await listener.AcceptTcpClientAsync(limit.Token);
        using var ready = await LinkWire.AcceptAsync(second, remote, limit.Token);
        await ready.ExpectAsync(LinkKind.Connect, limit.Token);
        await ready.WriteHelloAsync(new(LinkKind.Ready), limit.Token);
        await Until(() => hub.Connection.State == DeviceConnectionState.Connected);
    }

    [Fact]
    public async Task SilentTrustedSessionIsProbedBeforeReplacement()
    {
        using var identity = LinkIdentity.Open(Dir("raw"));
        var receiver = TrustRaw("receiver", identity);
        using var old = await RawConnect(receiver, identity);
        var replacement = RawConnect(receiver, identity);
        using var limit = CancellationTokenSource.CreateLinkedTokenSource(_stop.Token);
        limit.CancelAfter(TimeSpan.FromSeconds(8));
        byte[]? packet;
        do { packet = await old.ReadPacketAsync(limit.Token); }
        while (packet != null && packet[0] != (byte)LinkKind.Ping);
        Assert.NotNull(packet);
        Assert.False(replacement.IsCompleted);
        using var ready = await replacement.WaitAsync(limit.Token);
        Assert.True(Online(receiver));
        try { Assert.Null(await old.ReadPacketAsync(limit.Token)); }
        catch (IOException) { /* A closed TLS socket can report EOF or a reset. */ }
    }

    [Fact]
    public async Task ForgedCandidatesAreBoundedAndTheLastWorkingEndpointSurvives()
    {
        var clock = new Clock();
        var a = Hub("a", clock);
        var b = Hub("b");
        // Pair in the direction that gives a an authenticated outbound address to remember.
        await Pair(a, b);
        var real = Peer(b);
        using var marker = LinkIdentity.Open(Dir("marker"));
        var advertised = new LinkPeer(marker.Fingerprint, "marker", IPAddress.Loopback, 61234);
        _discovery.Visible = (_, _) => false;
        var sent = 0;
        _discovery.Extra = self => self.Fingerprint != a.Fingerprint ? []
            : Interlocked.Exchange(ref sent, 1) != 0 ? [advertised]
            : Enumerable.Range(61000, 70).Select(port => real with { Port = port }).Append(advertised);
        clock.Advance(TimeSpan.FromSeconds(11));
        await Until(() => a.Discovered.Any(p => p == advertised));
        Assert.Equal(61069, a.Discovered.Single(p => p.Fingerprint == b.Fingerprint).Port);
        a.Stop();
        a.Start(0, IPAddress.Loopback);
        await Until(() => Online(a) && Online(b));
    }

    [Fact]
    public async Task DialRejectsDiscoveryEndpointWithTheWrongCertificate()
    {
        using var trusted = LinkIdentity.Open(Dir("trusted"));
        using var other = LinkIdentity.Open(Dir("other"));
        using var listener = new TcpListener(IPAddress.Loopback, 0);
        listener.Start();
        var endpoint = new LinkPeer(trusted.Fingerprint, "claimed", IPAddress.Loopback, ((IPEndPoint)listener.LocalEndpoint).Port);
        _discovery.Extra = _ => [endpoint];
        var a = TrustRaw("a", trusted);
        var deliveries = 0;
        a.Received += (_, _, _) => Interlocked.Increment(ref deliveries);
        using var tcp = await listener.AcceptTcpClientAsync(_stop.Token);
        await Rejected(Task.Run(async () =>
        {
            using var wire = await LinkWire.AcceptAsync(tcp, other, _stop.Token);
            await wire.ExpectAsync(LinkKind.Connect, _stop.Token);
        }));
        Assert.False(Online(a));
        Assert.Equal(0, Volatile.Read(ref deliveries));
        Assert.Equal(trusted.Fingerprint, Assert.Single(a.Devices).Fingerprint);
    }

    [Fact]
    public async Task PairingTriesOtherAddressesAfterTheSelectedAddressFails()
    {
        var a = Hub("a");
        var b = Hub("b");
        var real = Peer(b);
        await Until(() => a.Discovered.Any(p => p.Fingerprint == b.Fingerprint));
        using var wrong = new TcpListener(IPAddress.Loopback, 0);
        wrong.Start();
        var selected = real with { Port = ((IPEndPoint)wrong.LocalEndpoint).Port };
        var reject = Task.Run(async () =>
        {
            using var tcp = await wrong.AcceptTcpClientAsync(_stop.Token);
        });
        Assert.True(await a.PairAsync(selected, b.OpenPairing(), _stop.Token));
        await reject.WaitAsync(_stop.Token);
        await Until(() => Online(a) && Online(b));
    }

    [Fact]
    public async Task OneDiscoverySourceCannotEvictTheRealAddressOrTheOldestQuietSource()
    {
        _discovery.Visible = (_, _) => false;
        var a = Hub("a");
        var b = Hub("b");
        var real = Peer(b);
        var quiet = new LinkPeer((900).ToString("X64"), "quiet", IPAddress.Parse("127.0.0.90"), 62000);
        var marker = quiet with { Fingerprint = (901).ToString("X64"), Address = IPAddress.Parse("127.0.0.91") };
        var advertised = 0;
        _discovery.Extra = self =>
        {
            if (self.Fingerprint != a.Fingerprint || Interlocked.Exchange(ref advertised, 1) != 0) return [];
            var crowded = IPAddress.Parse("127.0.0.2");
            return new[] { quiet, real }
                .Concat(Enumerable.Range(1, 4).Select(i => real with { Address = crowded, Port = 61000 + i }))
                .Concat(Enumerable.Range(1, 80).Select(i => new LinkPeer(i.ToString("X64"), "", crowded, 62000)))
                .Concat(Enumerable.Range(3, 60).Select(i =>
                    new LinkPeer((i + 100).ToString("X64"), "", IPAddress.Parse($"127.0.0.{i}"), 62000)))
                .Append(marker);
        };
        await Until(() => a.Discovered.Contains(marker));
        Assert.Contains(quiet, a.Discovered);
        Assert.Contains(a.Discovered, p => p.Fingerprint == b.Fingerprint && p.Address.Equals(real.Address));
        Assert.True(await a.PairAsync(a.Discovered.Single(p => p.Fingerprint == b.Fingerprint), b.OpenPairing(), _stop.Token));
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
        await timedOut;
        Assert.Empty(receiver.Devices);
    }

    [Fact]
    public async Task OtherwiseValidOversizedFirstHandshakeIsRejected()
    {
        using var identity = LinkIdentity.Open(Dir("raw"));
        var receiver = TrustRaw("receiver", identity);
        using var oversized = await LinkWire.DialAsync(Peer(receiver), identity, _stop.Token);
        await Rejected(Task.Run(async () =>
        {
            await oversized.WriteHelloAsync(new(LinkKind.Connect, Name: new string('x', LinkWire.MaxHandshake)), _stop.Token);
            await oversized.ExpectAsync(LinkKind.Ready, _stop.Token);
        }));
        Assert.False(Online(receiver));
        using var normal = await RawConnect(receiver, identity);
        Assert.True(Online(receiver));
    }

    [Fact]
    public async Task PayloadsRequireMutualConsentAndAreDeliveredOnceReassembled()
    {
        var a = Hub("a");
        var b = Hub("b");
        // The side with the lower fingerprint keeps its connection. The other side's may come first and is then replaced.
        if (StringComparer.Ordinal.Compare(a.Fingerprint, b.Fingerprint) > 0) (a, b) = (b, a);
        await Pair(a, b);
        await Until(() => a.Settled(b.Fingerprint) && b.Settled(a.Fingerprint));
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
    }

    [Fact]
    public async Task ValidButOversizedFirstDataHeaderIsRejectedBeforeAnyChunk()
    {
        using var identity = LinkIdentity.Open(Dir("raw"));
        var a = TrustRaw("a", identity);
        using var wire = await RawConnect(a, identity);
        await wire.WritePermissionsAsync(LinkFeatures.All, _stop.Token);
        await Until(() => a.Devices.Single().Active.Contains("pets"));
        await wire.BeginDataAsync("pets", LinkEdition.MaxMessage + 1, _stop.Token);
        await Until(() => !Online(a));
    }

    [Fact]
    public async Task BeatPassesAnInProgressSixtyMegabyteClipboardTransfer()
    {
        using var identity = LinkIdentity.Open(Dir("raw"));
        var a = TrustRaw("a", identity);
        using var wire = await RawConnect(a, identity);
        await wire.WritePermissionsAsync(LinkFeatures.All, _stop.Token);
        await Until(() => a.Devices.Single().Active.Count == LinkFeatures.Names.Length - 1); // all but clipboard-files, off by default
        var clipboard = a.SendAsync(identity.Fingerprint, "clipboard", new byte[60 * 1024 * 1024]);
        byte[]? packet;
        do { packet = await wire.ReadPacketAsync(_stop.Token); }
        while (packet != null && packet[0] != (byte)LinkKind.Chunk);
        Assert.NotNull(packet);
        var large = BinaryPrimitives.ReadInt32BigEndian(packet.AsSpan(1));
        var beat = a.SendAsync(identity.Fingerprint, "music", new byte[37]);
        using var limit = new CancellationTokenSource(TimeSpan.FromSeconds(4));
        var largeBytes = packet.Length - 5;
        do
        {
            packet = await wire.ReadPacketAsync(limit.Token);
            Assert.NotNull(packet);
            if (packet[0] != (byte)LinkKind.Chunk) continue;
            if (BinaryPrimitives.ReadInt32BigEndian(packet.AsSpan(1)) == large) largeBytes += packet.Length - 5;
            else break;
        } while (true);
        Assert.Equal(42, packet.Length);
        Assert.True(largeBytes < 60 * 1024 * 1024);
        Assert.True(await beat.WaitAsync(limit.Token));
        while (largeBytes < 60 * 1024 * 1024)
        {
            packet = await wire.ReadPacketAsync(_stop.Token);
            Assert.NotNull(packet);
            largeBytes += packet.Length - 5;
        }
        Assert.True(await clipboard.WaitAsync(_stop.Token));
    }

    [Fact]
    public async Task RevokingClipboardAbortsItsStreamAndPendingSendWhileMusicContinues()
    {
        using var identity = LinkIdentity.Open(Dir("raw"));
        var a = TrustRaw("a", identity);
        using var wire = await RawConnect(a, identity);
        await wire.WritePermissionsAsync(LinkFeatures.All, _stop.Token);
        await Until(() => a.Devices.Single().Active.Count == LinkFeatures.Names.Length - 1); // all but clipboard-files, off by default
        var transfer = a.SendAsync(identity.Fingerprint, "clipboard", new byte[LinkEdition.MaxMessage]);
        byte[]? packet;
        do { packet = await wire.ReadPacketAsync(_stop.Token); }
        while (packet != null && packet[0] != (byte)LinkKind.Chunk);
        Assert.NotNull(packet);
        var stream = BinaryPrimitives.ReadInt32BigEndian(packet.AsSpan(1));
        var pending = a.SendAsync(identity.Fingerprint, "clipboard", new byte[1]);
        Assert.True(a.Allow(identity.Fingerprint, "clipboard", false));
        var music = a.SendAsync(identity.Fingerprint, "music", new byte[3]);
        var aborted = false;
        var heard = false;
        var bytes = packet.Length - 5;
        while (!aborted || !heard)
        {
            packet = await wire.ReadPacketAsync(_stop.Token);
            Assert.NotNull(packet);
            if (packet[0] == (byte)LinkKind.Abort)
                aborted = BinaryPrimitives.ReadInt32BigEndian(packet.AsSpan(1)) == stream;
            if (packet[0] != (byte)LinkKind.Chunk) continue;
            if (BinaryPrimitives.ReadInt32BigEndian(packet.AsSpan(1)) == stream) bytes += packet.Length - 5;
            else heard = true;
        }
        Assert.True(bytes < LinkEdition.MaxMessage);
        Assert.False(await transfer.WaitAsync(_stop.Token));
        Assert.False(await pending.WaitAsync(_stop.Token));
        Assert.True(await music.WaitAsync(_stop.Token));
        Assert.True(Online(a));
    }

    [Fact]
    public async Task ReceiveDeadlineTracksChunkProgressInsteadOfTotalDuration()
    {
        using var identity = LinkIdentity.Open(Dir("raw"));
        using var self = LinkIdentity.Open(Dir("a"));
        LinkState.Save(Path.Combine(Dir("a"), "devices.json"), self.Fingerprint, [new(identity.Fingerprint, "raw", LinkFeatures.All) { TypingConsent = true }]);
        var clock = new Clock();
        var a = Hub("a", clock);
        using var wire = await RawConnect(a, identity);
        await wire.WritePermissionsAsync(LinkFeatures.All, _stop.Token);
        await Until(() => a.Devices.Single().Active.Count == LinkFeatures.Names.Length - 1); // all but clipboard-files, off by default
        await wire.BeginDataAsync("clipboard", 3, _stop.Token, 1);
        var notifications = new SemaphoreSlim(0);
        a.Received += (_, _, _) => notifications.Release();
        // A separate stream acts as a barrier so the prior chunk has been consumed.
        for (var i = 0; i < 3; i++)
        {
            await wire.WriteChunkAsync(1, new byte[1], _stop.Token);
            await wire.WriteDataAsync("music", new byte[37], _stop.Token, stream: 2);
            await notifications.WaitAsync(_stop.Token);
            if (i < 2) clock.Advance(TimeSpan.FromSeconds(20));
        }
        await notifications.WaitAsync(_stop.Token);
        Assert.True(Online(a));
    }

    [Fact]
    public async Task IncompleteStreamsAreBoundedEvenForUnknownFeatures()
    {
        using var identity = LinkIdentity.Open(Dir("raw"));
        var a = TrustRaw("a", identity);
        using var wire = await RawConnect(a, identity);
        for (var i = 1; i <= LinkFeatures.Names.Length + 2; i++)
            await wire.BeginDataAsync("future", 1, _stop.Token, i);
        await Until(() => !Online(a));
    }

    [Fact]
    public async Task SlowChangedHandlerDoesNotBlockPayloadDelivery()
    {
        using var identity = LinkIdentity.Open(Dir("raw"));
        var a = TrustRaw("a", identity);
        using var wire = await RawConnect(a, identity);
        using var release = new ManualResetEventSlim();
        var entered = new TaskCompletionSource(TaskCreationOptions.RunContinuationsAsynchronously);
        var delivered = new TaskCompletionSource(TaskCreationOptions.RunContinuationsAsynchronously);
        var calls = 0;
        a.Changed += () => { Interlocked.Increment(ref calls); entered.TrySetResult(); release.Wait(_stop.Token); };
        a.Received += (_, _, _) => delivered.TrySetResult();
        try
        {
            await wire.WritePermissionsAsync(LinkFeatures.All, _stop.Token);
            await entered.Task.WaitAsync(_stop.Token);
            for (var i = 0; i < 6; i++) Assert.True(a.Allow(identity.Fingerprint, "pets", i % 2 == 0));
            await wire.WriteDataAsync("music", new byte[37], _stop.Token);
            await delivered.Task.WaitAsync(_stop.Token);
            Assert.Equal(1, Volatile.Read(ref calls));
        }
        finally { release.Set(); }
        await Until(() => Volatile.Read(ref calls) == 2);
    }

    [Fact]
    public async Task FeatureEventsStayOrderedWhileBeatsAndPongBypassBlockedClipboard()
    {
        using var identity = LinkIdentity.Open(Dir("raw"));
        var a = TrustRaw("a", identity);
        using var wire = await RawConnect(a, identity);
        using var releaseOpen = new ManualResetEventSlim();
        using var releaseData = new ManualResetEventSlim();
        using var beats = new SemaphoreSlim(0);
        var opened = new TaskCompletionSource(TaskCreationOptions.RunContinuationsAsynchronously);
        var data = new TaskCompletionSource(TaskCreationOptions.RunContinuationsAsynchronously);
        var closed = new TaskCompletionSource(TaskCreationOptions.RunContinuationsAsynchronously);
        var order = new ConcurrentQueue<string>();
        a.Opened += (_, feature) =>
        {
            if (feature != "clipboard") return;
            opened.TrySetResult();
            releaseOpen.Wait(_stop.Token);
            order.Enqueue("opened");
        };
        a.Received += (_, feature, _) =>
        {
            if (feature == "music") { beats.Release(); return; }
            if (feature != "clipboard") return;
            order.Enqueue("received");
            data.TrySetResult();
            releaseData.Wait(_stop.Token);
        };
        a.Closed += (_, feature) =>
        {
            if (feature != "clipboard") return;
            order.Enqueue("closed");
            closed.TrySetResult();
        };
        try
        {
            await wire.WritePermissionsAsync(LinkFeatures.All, _stop.Token);
            await opened.Task.WaitAsync(_stop.Token);
            await wire.WriteDataAsync("clipboard", new byte[1], _stop.Token);
            await wire.WriteDataAsync("music", new byte[37], _stop.Token);
            await beats.WaitAsync(_stop.Token);
            Assert.Empty(order);
            releaseOpen.Set();
            await data.Task.WaitAsync(_stop.Token);
            await wire.WriteDataAsync("music", new byte[37], _stop.Token);
            await beats.WaitAsync(_stop.Token);
            await wire.WriteControlAsync(LinkKind.Ping, 47, _stop.Token);
            byte[]? packet;
            do { packet = await wire.ReadPacketAsync(_stop.Token); }
            while (packet != null && packet[0] != (byte)LinkKind.Pong);
            Assert.NotNull(packet);
            Assert.Equal(47, BinaryPrimitives.ReadInt32BigEndian(packet.AsSpan(1)));
            Assert.True(a.Allow(identity.Fingerprint, "clipboard", false));
            await wire.WriteDataAsync("clipboard", new byte[1], _stop.Token);
            await wire.WriteDataAsync("music", new byte[37], _stop.Token);
            await beats.WaitAsync(_stop.Token);
            Assert.False(closed.Task.IsCompleted);
            releaseData.Set();
            await closed.Task.WaitAsync(_stop.Token);
            Assert.Equal(new[] { "opened", "received", "closed" }, order);
        }
        finally { releaseOpen.Set(); releaseData.Set(); }
    }

    [Fact]
    public async Task SlowReceiverBackpressuresOnlyItsOwnFeature()
    {
        var a = Hub("a");
        var b = Hub("b");
        await Pair(a, b);
        await Until(() => Online(a) && Online(b));
        using var release = new ManualResetEventSlim();
        var entered = new TaskCompletionSource(TaskCreationOptions.RunContinuationsAsynchronously);
        var beat = new TaskCompletionSource(TaskCreationOptions.RunContinuationsAsynchronously);
        b.Received += (_, feature, _) =>
        {
            if (feature == "music") beat.TrySetResult();
            if (feature == "clipboard") { entered.TrySetResult(); release.Wait(_stop.Token); }
        };
        foreach (var feature in new[] { "clipboard", "music" })
        {
            Assert.True(a.Allow(b.Fingerprint, feature, true));
            Assert.True(b.Allow(a.Fingerprint, feature, true));
        }
        await Until(() => a.Devices.Single().Active.Count == 2 && b.Devices.Single().Active.Count == 2);
        try
        {
            Assert.True(await a.SendAsync(b.Fingerprint, "clipboard", new byte[1]));
            await entered.Task.WaitAsync(_stop.Token);
            var next = a.SendAsync(b.Fingerprint, "clipboard", new byte[1]);
            Assert.True(await a.SendAsync(b.Fingerprint, "music", new byte[37]));
            await beat.Task.WaitAsync(_stop.Token);
            Assert.False(next.IsCompleted);
            release.Set();
            Assert.True(await next.WaitAsync(_stop.Token));
        }
        finally { release.Set(); }
    }

    public void Dispose()
    {
        _stop.Cancel();
        foreach (var hub in _hubs) hub.Dispose();
        _stop.Dispose();
        Directory.Delete(_root, recursive: true);
    }
}
