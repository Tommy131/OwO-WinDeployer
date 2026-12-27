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

    private static ClipBoardSync Open(string root, bool persist = false, int limit = 100)
    {
        var board = new ClipBoardSync(root);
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
        Assert.Empty(a.CatchUp());

        a = Open(A, persist);
        foreach (var wire in b.CatchUp()) Assert.Equal((false, null), a.Receive(wire));
        Assert.Empty(a.Snapshot());
        Assert.False(File.Exists(Path.Combine(A, "clipsync-history.json")));
        var removals = File.ReadAllText(Path.Combine(A, "clipsync-removed.json"));
        Assert.Equal(new[] { "deleted", "cleared" }, JsonSerializer.Deserialize<string[]>(removals));
    }

    [Fact]
    public void Tombstones_are_bounded_and_filter_stale_disk_history()
    {
        var entries = Enumerable.Range(0, ClipBoardSync.MaxRemovedIds).Select(i => Entry($"id-{i}", i)).ToArray();
        ClipConfigStore.SaveHistory(A, entries);
        var board = Open(A, persist: true, limit: entries.Length);
        board.ClearLocal();
        board.Receive(new ClipWire { Kind = ClipWireKind.Delete, EntryId = "pending-delete" });

        var tombstones = JsonSerializer.Deserialize<string[]>(File.ReadAllText(Path.Combine(A, "clipsync-removed.json")))!;
        Assert.Equal(ClipBoardSync.MaxRemovedIds, tombstones.Length);
        Assert.DoesNotContain("id-4999", tombstones);  // oldest remembered during the clear
        Assert.Equal("pending-delete", tombstones[^1]);
        ClipConfigStore.SaveHistory(A, [entries[0], Entry("pending-delete", 1)]);
        Assert.Empty(Open(A, persist: true).Snapshot());
    }

    [Fact]
    public void Catchup_converges_by_time_and_id_and_only_new_live_entries_auto_apply()
    {
        var a = Open(A, limit: 3);
        var b = Open(B, limit: 3);
        a.AddLocal(Entry("a", 9));
        a.AddLocal(Entry("tail", 3));
        b.AddLocal(Entry("b", 9));
        b.AddLocal(Entry("first", 12));
        var sendA = a.CatchUp();
        var sendB = b.CatchUp();

        foreach (var wire in sendA) Assert.Null(b.Receive(wire).Apply);
        foreach (var wire in sendB.Reverse()) Assert.Null(a.Receive(wire).Apply);
        Assert.Equal(new[] { "first", "a", "b" }, Ids(a));
        Assert.Equal(Ids(a), Ids(b));

        var entry = Entry("live", 15);
        var live = new ClipWire { Kind = ClipWireKind.Entry, Entry = entry };
        Assert.Equal((true, entry), a.Receive(live));
        Assert.Equal((false, null), a.Receive(live));
        Assert.Equal((false, null), a.Receive(new ClipWire { Kind = ClipWireKind.Unknown, Entry = Entry("ignored", 16) }));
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
        var go = new TaskCompletionSource(TaskCreationOptions.RunContinuationsAsynchronously);
        var attempts = new[] { first, second }.Select(async link =>
        {
            await go.Task;
            return Record.Exception(() => manager.AdoptLink(link, _cts.Token));
        }).ToArray();
        go.SetResult();
        var results = await Task.WhenAll(attempts);
        var connected = Assert.Single(manager.Links);
        try
        {
            Assert.Single(results, e => e == null);
            var failure = Assert.IsType<InvalidOperationException>(Assert.Single(results, e => e != null));
            Assert.Equal(duplicate ? Localizer.T("clip.err.alreadyLinked")
                : Localizer.Format("clip.log.capacity", 2, 1, 1), failure.Message);
        }
        finally { manager.Disconnect(connected); }
    }

    [Fact]
    public void Cloned_identity_rotates_on_one_side_and_survives_reload()
    {
        const string lower = "aaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaa";
        const string higher = "bbbbbbbbbbbbbbbbbbbbbbbbbbbbbbbb";
        const string cloned = "cloned";
        var config = new ClipSyncConfig { InstanceId = cloned, DeviceName = "My device", AutoApplyToLocal = true };
        Assert.True(ClipConfigStore.Save(A, config));
        Assert.True(ClipConfigStore.Save(B, config));

        var beacon = new ClipBeacon { Id = cloned, SessionId = lower };
        Assert.False(PeerDiscovery.ShouldRenewIdentity(beacon, lower, () => true));
        Assert.False(PeerDiscovery.ShouldRenewIdentity(new ClipBeacon { Id = cloned, SessionId = higher }, lower, () => false));
        Assert.True(PeerDiscovery.ShouldRenewIdentity(beacon, higher, () => false));
        Assert.NotNull(ClipConfigStore.RenewIdentity(B, ClipConfigStore.Load(B)));
        Assert.Equal(cloned, ClipConfigStore.Load(A).InstanceId);
        var recovered = ClipConfigStore.Load(B);
        Assert.True(Guid.TryParseExact(recovered.InstanceId, "N", out _));
        Assert.Equal(config.DeviceName, recovered.DeviceName);
        Assert.True(recovered.AutoApplyToLocal);

        var old = new ClipBeacon { Id = cloned, Proto = 2 };
        Assert.True(PeerDiscovery.ShouldRenewIdentity(old, lower, () => false));
        Assert.False(PeerDiscovery.ShouldRenewIdentity(old, lower, () => true));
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
