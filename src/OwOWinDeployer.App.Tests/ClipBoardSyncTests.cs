using System.Net;
using System.Net.Sockets;
using System.Text.Json;
using OwOWinDeployer.App.Services.Clip;
using OwOWinDeployer.Core.I18n;
using Xunit;

namespace OwOWinDeployer.App.Tests;

[Collection("Language")]
public sealed class ClipBoardSyncTests : IDisposable
{
    private readonly string _root = Path.Combine(Path.GetTempPath(), "owo-clip-" + Guid.NewGuid().ToString("N"));
    private readonly CancellationTokenSource _cts = new(TimeSpan.FromSeconds(60));
    private string A => Path.Combine(_root, "a");
    private string B => Path.Combine(_root, "b");

    public ClipBoardSyncTests() => Directory.CreateDirectory(_root);
    public void Dispose() { _cts.Dispose(); Directory.Delete(_root, true); }

    private static ClipBoardSync Open(string root, bool persist = false, int limit = 100, TimeProvider? clock = null)
    {
        var board = new ClipBoardSync(root, clock);
        board.Load(new ClipSyncConfig { PersistHistory = persist, HistoryLimit = limit, AutoApplyToLocal = true });
        return board;
    }

    private static ClipEntry Entry(string id, long time) => new() { Id = id, Text = $"test content {id}", CreatedAtUnix = time };
    private static IEnumerable<string> Ids(ClipBoardSync board) => board.Snapshot().Select(e => e.Id);

    [Theory]
    [InlineData(false)]
    [InlineData(true)]
    public void Delete_and_clear_survive_reconnect_and_restart(bool persist)
    {
        var a = Open(A, persist);
        var b = Open(B);
        b.AddLocal(Entry("deleted", 1));
        b.AddLocal(Entry("cleared", 2));
        foreach (var wire in b.CatchUp()) a.Receive(wire);

        Assert.True(a.Delete("deleted"));
        a.ClearLocal();
        foreach (var wire in b.CatchUp()) Assert.Equal((false, null), a.Receive(wire));
        Assert.Equal(new[] { "cleared", "deleted" }, Ids(b));
        var deletions = Assert.Single(a.CatchUp());
        Assert.Equal(new[] { "deleted" }, deletions.DeletedIds);

        a = Open(A, persist);
        foreach (var wire in a.CatchUp()) b.Receive(wire);
        Assert.Equal(new[] { "cleared" }, Ids(b));
        foreach (var wire in b.CatchUp()) Assert.Equal((false, null), a.Receive(wire));
        Assert.Empty(a.Snapshot());
        Assert.False(File.Exists(Path.Combine(A, "clipsync-history.json")));
        Assert.Equal(new[] { "deleted" }, ClipConfigStore.LoadBoardState(A).DeletedIds);
    }

    [Fact]
    public void Tombstones_are_bounded_and_filter_stale_disk_history()
    {
        var ids = Enumerable.Range(0, ClipBoardSync.MaxRemovedIds + 1).Select(i => $"id-{i}").ToArray();
        var board = Open(A, persist: true);
        var oversized = new ClipWire { Kind = ClipWireKind.DeleteBatch, DeletedIds = ids };
        Assert.False(board.Receive(oversized).Changed);
        Assert.Empty(board.CatchUp());
        Assert.Throws<JsonException>(() => ClipProtocol.FromJson<ClipWire>(ClipProtocol.ToJson(oversized)));
        foreach (var batch in ids.Chunk(ClipBoardSync.DeleteBatchSize))
            board.Receive(new ClipWire { Kind = ClipWireKind.DeleteBatch, DeletedIds = batch });

        var tombstones = ClipConfigStore.LoadBoardState(A).DeletedIds;
        Assert.Equal(ClipBoardSync.MaxRemovedIds, tombstones.Length);
        Assert.DoesNotContain(ids[0], tombstones);
        Assert.Equal(ids[^1], tombstones[^1]);
        ClipConfigStore.SaveHistory(A, [Entry(ids[0], 1), Entry(ids[^1], 2)]);
        board = Open(A, persist: true);
        Assert.Equal(new[] { ids[0] }, Ids(board));
        Assert.All(board.CatchUp().Where(w => w.Kind == ClipWireKind.DeleteBatch),
            w => Assert.InRange(w.DeletedIds!.Length, 1, ClipBoardSync.DeleteBatchSize));
    }

    [Fact]
    public void Catchup_converges_by_time_and_id_and_only_new_live_entries_auto_apply()
    {
        ClipConfigStore.SaveHistory(A, [Entry("a", 9), Entry("tail", 3)]);
        ClipConfigStore.SaveHistory(B, [Entry("b", 9), Entry("first", 12)]);
        var a = Open(A, persist: true, limit: 3);
        var b = Open(B, persist: true, limit: 3);
        var sendA = a.CatchUp();
        var sendB = b.CatchUp();

        foreach (var wire in sendA) Assert.Null(b.Receive(wire).Apply);
        foreach (var wire in sendB.Reverse()) Assert.Null(a.Receive(wire).Apply);
        Assert.Equal(new[] { "first", "a", "b" }, Ids(a));
        Assert.Equal(Ids(a), Ids(b));

        var entry = Entry("live", 15);
        entry.OrderStamp = 15;
        var live = new ClipWire { Kind = ClipWireKind.Entry, Entry = entry };
        Assert.Equal((true, entry), a.Receive(live));
        Assert.Equal((false, null), a.Receive(live));
        Assert.Equal((false, null), a.Receive(new ClipWire { Kind = ClipWireKind.Unknown, Entry = Entry("ignored", 16) }));
    }

    [Fact]
    public void Skewed_clocks_keep_new_local_and_live_copies_on_top()
    {
        var slow = Open(A, limit: 1, clock: new TestClock());
        var fast = Open(B, limit: 1, clock: new TestClock(TimeSpan.FromDays(2)));
        var future = Entry("ahead", ClipEntry.NowUnix() + 172800000);
        Assert.True(fast.AddLocal(future));
        slow.Receive(Assert.Single(fast.CatchUp()));
        var absurd = new ClipEntry { Id = "absurd", OrderStamp = long.MaxValue };
        Assert.False(slow.Receive(new ClipWire { Kind = ClipWireKind.Entry, Entry = absurd }).Changed);

        var copy = Entry("copy", ClipEntry.NowUnix());
        var displayed = copy.CreatedAtUnix;
        Assert.True(slow.AddLocal(copy));
        Assert.Equal(future.OrderStamp + 1, copy.OrderStamp);
        Assert.Equal(displayed, copy.CreatedAtUnix);
        Assert.Equal((true, copy), fast.Receive(new ClipWire { Kind = ClipWireKind.Entry, Entry = copy }));
        Assert.Equal(new[] { "copy" }, Ids(slow));
        Assert.Equal(Ids(slow), Ids(fast));
    }

    [Theory]
    [InlineData(true)]
    [InlineData(false)]
    public void Clear_watermark_rejects_pruned_history_after_restart_and_admits_new_copies(bool sawOlder)
    {
        var a = Open(A, limit: 1);
        var b = Open(B, limit: 3, clock: new TestClock(TimeSpan.FromDays(1)));
        b.AddLocal(Entry("older", 1));
        b.AddLocal(Entry("newer", 2));
        foreach (var wire in b.CatchUp().Take(sawOlder ? 2 : 1).Reverse()) a.Receive(wire);
        Assert.Equal(new[] { "newer" }, Ids(a));
        Assert.True(a.ClearLocal());
        a = Open(A, limit: 1);
        foreach (var wire in b.CatchUp()) a.Receive(wire);
        Assert.Empty(a.Snapshot());
        Assert.Empty(a.CatchUp());
        var copy = Entry("fresh", 0);
        Assert.True(b.AddLocal(copy));
        Assert.Equal((true, copy), a.Receive(new ClipWire { Kind = ClipWireKind.Entry, Entry = copy }));
        Assert.Equal(new[] { "fresh" }, Ids(a));
    }

    [Fact]
    public void History_off_reports_locked_files_and_retries_cleanup_on_load()
    {
        Directory.CreateDirectory(A);
        using var manager = new ClipSyncManager(A);
        manager.UpdateConfig(new ClipSyncConfig { PersistHistory = true });
        var main = Path.Combine(A, "clipsync-history.json");
        File.WriteAllText(main + ".tmp", "sample");
        File.WriteAllText(main + ".broken-1", "sample");
        File.WriteAllText(main + ".unrelated", "sample");
        using (File.Open(main, FileMode.Open, FileAccess.Read, FileShare.Read))
        {
            manager.UpdateConfig(new ClipSyncConfig(), out var historyRemoved);
            Assert.False(historyRemoved);
            Assert.True(manager.HistoryCleanupFailed);
            Assert.True(File.Exists(main));
            Assert.False(File.Exists(main + ".tmp"));
            Assert.False(File.Exists(main + ".broken-1"));
        }
        using var reopened = new ClipSyncManager(A);
        Assert.False(reopened.HistoryCleanupFailed);
        Assert.False(File.Exists(main));
        Assert.True(File.Exists(main + ".unrelated"));
    }

    [Fact]
    public async Task Catchup_sends_large_images_as_separate_frames()
    {
        ClipConfigStore.Save(A, new ClipSyncConfig { PersistHistory = true });
        var images = new[]
        {
            new ClipEntry { Id = "one", Kind = ClipKind.Image, Image = new byte[13 * 1024 * 1024], CreatedAtUnix = 1 },
            new ClipEntry { Id = "two", Kind = ClipKind.Image, Image = new byte[13 * 1024 * 1024], CreatedAtUnix = 2 },
        };
        Assert.True((long)images.Sum(e => e.Image!.Length) * 4 / 3 > ClipProtocol.MaxFrame);
        ClipConfigStore.SaveHistory(A, images);
        using var manager = new ClipSyncManager(A);
        var (sender, receiver) = await Pair("receiver");
        using var send = sender;
        using var receive = receiver;
        var received = new List<string>();
        var done = new TaskCompletionSource(TaskCreationOptions.RunContinuationsAsynchronously);
        receiver.MessageReceived += (_, wire) =>
        {
            if (wire is { Kind: ClipWireKind.HistoryEntry, Entry.Image.Length: 13 * 1024 * 1024 })
                received.Add(wire.Entry.Id);
            if (received.Count == 2) done.TrySetResult();
        };
        receiver.StartPump();
        manager.AdoptLink(sender, _cts.Token);
        try
        {
            await done.Task.WaitAsync(_cts.Token);
            Assert.Equal(new[] { "two", "one" }, received);
        }
        finally { manager.Disconnect(sender); }
    }

    [Theory]
    [InlineData(true)]
    [InlineData(false)]
    public async Task Concurrent_admission_accepts_one_link_and_rejects_duplicate_or_capacity(bool duplicate)
    {
        Assert.Equal(2, ClipEdition.MaxPeers);
        using var manager = new ClipSyncManager(A);
        var (first, remoteA) = await Pair("peer");
        using var localA = first;
        using var peerA = remoteA;
        var (second, remoteB) = await Pair(duplicate ? "peer" : "another-peer");
        using var localB = second;
        using var peerB = remoteB;
        using var firstValidated = new ManualResetEventSlim();
        using var contenderArrived = new ManualResetEventSlim();
        var arrivals = 0;
        manager.BeforeAdmission = () =>
        {
            if (Interlocked.Increment(ref arrivals) != 2) return;
            firstValidated.Wait(_cts.Token);
            contenderArrived.Set();
        };
        var checks = new List<bool>();
        manager.BeforeLinkAdded = underLock =>
        {
            checks.Add(underLock);
            firstValidated.Set();
            contenderArrived.Wait(_cts.Token);
        };
        var attempts = new[] { first, second }.Select(link => Task.Run(() =>
        {
            return Record.Exception(() => manager.AdoptLink(link, _cts.Token));
        })).ToArray();
        var results = await Task.WhenAll(attempts);
        var connected = Assert.Single(manager.Links);
        try
        {
            Assert.Equal(new[] { true }, checks);
            Assert.Single(results, e => e == null);
            var failure = Assert.IsType<InvalidOperationException>(Assert.Single(results, e => e != null));
            Assert.Equal(duplicate ? Localizer.T("clip.err.alreadyLinked")
                : Localizer.Format("clip.log.capacity", 2, 1, 1), failure.Message);
        }
        finally { manager.Disconnect(connected); }
    }

    [Theory]
    [InlineData(true, true)]
    [InlineData(true, false)]
    [InlineData(false, true)]
    public void Cloned_identity_rotates_on_one_side_and_survives_reload(bool aHears, bool bHears)
    {
        const string lower = "aaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaa";
        const string higher = "bbbbbbbbbbbbbbbbbbbbbbbbbbbbbbbb";
        const string cloned = "cloned";
        var config = new ClipSyncConfig { InstanceId = cloned, DeviceName = "My device", AutoApplyToLocal = true };
        Assert.True(ClipConfigStore.Save(A, config));
        Assert.True(ClipConfigStore.Save(B, config));

        var clock = new TestClock();
        using var discoveryA = new PeerDiscovery(lower, clock);
        using var discoveryB = new PeerDiscovery(higher, clock);
        using var managerA = new ClipSyncManager(A, discoveryA);
        using var managerB = new ClipSyncManager(B, discoveryB);
        discoveryA.HandleBeacon(discoveryA.CreateBeacon(), IPAddress.Loopback);
        Assert.Empty(discoveryA.Peers);
        var initialB = discoveryB.CreateBeacon();
        if (aHears) discoveryA.HandleBeacon(initialB, IPAddress.Loopback);
        if (bHears) discoveryB.HandleBeacon(discoveryA.CreateBeacon(), IPAddress.Loopback);
        clock.Advance(TimeSpan.FromSeconds(15));
        if (aHears)
        {
            discoveryA.HandleBeacon(initialB, IPAddress.Loopback);
            Assert.Equal(cloned, managerA.InstanceId);  // a delayed repeat cannot elect the fallback
            discoveryA.HandleBeacon(discoveryB.CreateBeacon(), IPAddress.Loopback);
        }
        if (bHears) discoveryB.HandleBeacon(discoveryA.CreateBeacon(), IPAddress.Loopback);

        var rotated = bHears ? managerB : managerA;
        Assert.Equal(cloned, (bHears ? managerA : managerB).InstanceId);
        var recovered = ClipConfigStore.Load(bHears ? B : A);
        Assert.True(Guid.TryParseExact(recovered.InstanceId, "N", out _));
        Assert.Equal(recovered.InstanceId, rotated.InstanceId);
        Assert.Equal(config.DeviceName, recovered.DeviceName);
        Assert.True(recovered.AutoApplyToLocal);
        Assert.Contains(rotated.Peers, p => p.InstanceId == cloned);
    }

    private sealed class TestClock(TimeSpan offset = default) : TimeProvider
    {
        private readonly DateTimeOffset _now = DateTimeOffset.UtcNow + offset;
        private long _ticks;
        public override DateTimeOffset GetUtcNow() => _now.AddTicks(_ticks);
        public override long TimestampFrequency => TimeSpan.TicksPerSecond;
        public override long GetTimestamp() => _ticks;
        public void Advance(TimeSpan amount) => _ticks += amount.Ticks;
    }

    private async Task<(ClipLink Local, ClipLink Remote)> Pair(string peerId)
    {
        const string pin = "482913";
        using var listener = new TcpListener(IPAddress.Loopback, 0);
        listener.Start();
        var peer = new ClipPeer { Address = "127.0.0.1", Port = ((IPEndPoint)listener.LocalEndpoint).Port, Proto = ClipEdition.Proto };
        var outgoing = ClipLink.ConnectAsync(peer, pin, "local", "Local", _cts.Token);
        var client = await listener.AcceptTcpClientAsync(_cts.Token);
        var remote = await ClipLink.AcceptAsync(client, (_, _) => Task.FromResult<string?>(pin), peerId, "Remote", _cts.Token);
        return (await outgoing, Assert.IsType<ClipLink>(remote));
    }
}
