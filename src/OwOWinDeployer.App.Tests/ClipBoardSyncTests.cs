using System.Text.Json;
using OwOWinDeployer.App.Services.Clip;
using Xunit;

namespace OwOWinDeployer.App.Tests;

[Collection("Language")]
public sealed class ClipBoardSyncTests : IDisposable
{
    private readonly string _root = Path.Combine(Path.GetTempPath(), "owo-clip-" + Guid.NewGuid().ToString("N"));
    private string A => Path.Combine(_root, "a");
    private string B => Path.Combine(_root, "b");

    public ClipBoardSyncTests() => Directory.CreateDirectory(_root);
    public void Dispose() { Directory.Delete(_root, true); }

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
        var deletions = Assert.Single(a.CatchUp().Skip(1));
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
        Assert.Empty(board.CatchUp().Skip(1));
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
        foreach (var wire in sendB.Take(1).Concat(sendB.Skip(1).Reverse())) Assert.Null(a.Receive(wire).Apply);
        Assert.Equal(new[] { "first", "a", "b" }, Ids(a));
        Assert.Equal(Ids(a), Ids(b));

        var entry = Entry("live", 15);
        entry.OrderStamp = 15;
        var live = new ClipWire { Kind = ClipWireKind.Entry, Entry = entry };
        Assert.Equal((true, entry), a.Receive(live));
        Assert.Equal((false, null), a.Receive(live));
        Assert.Equal((false, null), a.Receive(new ClipWire { Kind = ClipWireKind.Unknown, Entry = Entry("ignored", 16) }));
    }

    [Theory]
    [InlineData(1)]
    [InlineData(24 * 30)]
    [InlineData(24 * 365)]
    [InlineData(-24 * 30)]
    public void Skewed_clocks_recover_after_offline_copy_delete_restart_and_reconnect(int hours)
    {
        var timeA = new TestClock();
        var timeB = new TestClock(TimeSpan.FromHours(hours));
        var a = Open(A, persist: true, clock: timeA);
        var b = Open(B, persist: true, clock: timeB);
        var offline = Entry("offline", timeB.GetUtcNow().ToUnixTimeMilliseconds());
        Assert.True(b.AddLocal(offline));
        Exchange(a, b);
        Assert.Equal(new[] { "offline" }, Ids(a));
        var keep = Entry("keep", timeA.GetUtcNow().ToUnixTimeMilliseconds());
        Assert.True(a.AddLocal(keep));
        Assert.Equal((true, keep), b.Receive(new ClipWire { Kind = ClipWireKind.Entry, Entry = keep }));
        Assert.Equal(new[] { "keep", "offline" }, Ids(b));
        Assert.True(a.Delete("offline"));

        a = Open(A, persist: true, clock: timeA);
        b = Open(B, persist: true, clock: timeA);  // correct the skewed wall clock
        Exchange(a, b);
        Assert.Equal(new[] { "keep" }, Ids(a));
        Assert.Equal(Ids(a), Ids(b));
        Assert.InRange(ClipConfigStore.LoadBoardState(B).Clock, 0,
            timeA.GetUtcNow().AddDays(7).ToUnixTimeMilliseconds());
        Assert.True(b.AddLocal(Entry("after-correction", timeA.GetUtcNow().ToUnixTimeMilliseconds())));
        Exchange(a, b);
        Assert.Equal(new[] { "after-correction", "keep" }, Ids(a));
        Assert.Equal(Ids(a), Ids(b));
    }

    [Fact]
    public void Far_future_legacy_history_survives_load_and_save()
    {
        var clock = new TestClock();
        var farFuture = clock.GetUtcNow().AddYears(1).ToUnixTimeMilliseconds();
        ClipConfigStore.SaveHistory(A, [Entry("legacy", farFuture)]);
        var a = Open(A, persist: true, clock: clock);
        var b = Open(B, persist: true, clock: clock);
        Exchange(a, b);
        Assert.True(b.AddLocal(Entry("new", clock.GetUtcNow().ToUnixTimeMilliseconds())));
        Exchange(a, b);
        a = Open(A, persist: true, clock: clock);
        Assert.Equal(new[] { "new", "legacy" }, Ids(a));
        Assert.Equal(Ids(a), Ids(b));
        Assert.Equal(farFuture, a.Snapshot()[1].CreatedAtUnix);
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
        foreach (var wire in b.CatchUp().Take(1).Concat(b.CatchUp().Skip(1).Take(sawOlder ? 2 : 1).Reverse())) a.Receive(wire);
        Assert.Equal(new[] { "newer" }, Ids(a));
        Assert.True(a.ClearLocal());
        a = Open(A, limit: 1);
        Exchange(a, b);
        Assert.Empty(a.Snapshot());
        Assert.Empty(a.CatchUp().Skip(1));
        var copy = Entry("fresh", 0);
        Assert.True(b.AddLocal(copy));
        Assert.Equal((true, copy), a.Receive(new ClipWire { Kind = ClipWireKind.Entry, Entry = copy }));
        Assert.Equal(new[] { "fresh" }, Ids(a));
    }

    [Theory]
    [InlineData(0)]
    [InlineData(-1)]
    [InlineData(-24 * 30)]
    public void Clear_blocks_unseen_offline_history_and_clock_exchange_admits_new_copies(int hours)
    {
        var timeA = new TestClock();
        var timeB = new TestClock(TimeSpan.FromHours(hours));
        var a = Open(A, persist: true, clock: timeA);
        var b = Open(B, persist: true, clock: timeB);
        Assert.True(a.AddLocal(Entry("shared", 1)));
        Exchange(a, b);
        timeA.Advance(TimeSpan.FromMinutes(1));
        timeB.Advance(TimeSpan.FromMinutes(1));
        Assert.True(b.AddLocal(Entry("offline-before-clear", 2)));
        timeA.Advance(TimeSpan.FromMinutes(1));
        Assert.True(a.ClearLocal());
        a = Open(A, persist: true, clock: timeA);
        b = Open(B, persist: true, clock: timeB);
        Exchange(a, b);
        Assert.Empty(a.Snapshot());
        Assert.Equal(new[] { "offline-before-clear", "shared" }, Ids(b));

        var fresh = Entry("fresh", 3);
        Assert.True(b.AddLocal(fresh));
        Assert.Equal((true, fresh), a.Receive(new ClipWire { Kind = ClipWireKind.Entry, Entry = fresh }));
        Assert.Equal(new[] { "fresh" }, Ids(a));
        Assert.Equal(new[] { "fresh", "offline-before-clear", "shared" }, Ids(b));
    }

    private static void Exchange(ClipBoardSync a, ClipBoardSync b)
    {
        var sendA = a.CatchUp().ToArray();
        var sendB = b.CatchUp().ToArray();
        Assert.Equal(ClipWireKind.Clock, sendA[0].Kind);
        Assert.Equal(ClipWireKind.Clock, sendB[0].Kind);
        foreach (var wire in sendA) b.Receive(ClipProtocol.FromJson<ClipWire>(ClipProtocol.ToJson(wire))!);
        foreach (var wire in sendB) a.Receive(ClipProtocol.FromJson<ClipWire>(ClipProtocol.ToJson(wire))!);
    }

    [Theory]
    [InlineData(true, """{"PersistHistory":true}""")]
    [InlineData(false, """{"PersistHistory":""")]
    [InlineData(false, """{"PersistHistory":"invalid"}""")]
    [InlineData(false, """{"Port":47655}""")]
    public void Unread_or_defaulted_policy_keeps_history_and_recovery_files(bool locked, string settings)
    {
        Directory.CreateDirectory(A);
        var config = Path.Combine(A, "clipsync.json");
        File.WriteAllText(config, settings);
        var files = new[] { "clipsync-history.json", "clipsync-history.json.tmp", "clipsync-history.json.broken-1" };
        foreach (var file in files) File.WriteAllText(Path.Combine(A, file), "sample");
        using var hold = locked ? File.Open(config, FileMode.Open, FileAccess.Read, FileShare.None) : null;
        using var manager = new ClipSyncManager(A);
        manager.UpdateConfig(manager.Config.Clone());
        Assert.All(files, file => Assert.Equal("sample", File.ReadAllText(Path.Combine(A, file))));
        Assert.False(manager.HistoryCleanupFailed);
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
    public void NewGrantCannotDeleteOrResendHistoryFromAnOlderGrant()
    {
        var board = Open(A, persist: true);
        var previous = Guid.NewGuid();
        var next = Guid.NewGuid();
        var item = Entry("previous", 1);
        item.ShareGrant = previous;
        Assert.True(board.AddLocal(item));
        Assert.False(board.Receive(new ClipWire { Kind = ClipWireKind.Delete, EntryId = item.Id }, next).Changed);
        Assert.Single(board.Snapshot());
        Assert.Empty(board.CatchUp(next).Skip(1));
        Assert.Single(board.CatchUp(previous).Skip(1));
        var packet = new ClipWire { Kind = ClipWireKind.Entry, Entry = item };
        Assert.Equal(Guid.Empty, ClipProtocol.FromJson<ClipWire>(ClipProtocol.ToJson(packet))!.Entry!.ShareGrant);
    }

    [Fact]
    public void OversizeEntriesAreRejectedAndHistoryEvictsOldestByBytes()
    {
        var board = Open(A, persist: true);
        ClipEntry Image(string id, int size) => new()
        {
            Id = id, Kind = ClipKind.Image, Image = new byte[size], ImageW = 1, ImageH = 1, CreatedAtUnix = 1,
        };
        bool Receive(ClipEntry item) => board.Receive(new ClipWire { Kind = ClipWireKind.Entry, Entry = item }).Changed;
        Assert.False(Receive(Image("too-big", 4 * 1024 * 1024 + 1)));
        var text = Entry("long-text", 1);
        text.Text = new string('x', ClipBoardSync.MaxTextLength + 1);
        Assert.False(Receive(text));
        for (var i = 0; i < 7; i++)
            Assert.True(board.AddLocal(Image($"image-{i}", 4 * 1024 * 1024)));
        Assert.DoesNotContain(board.Snapshot(), e => e.Id == "image-0");
        Assert.Equal("image-6", board.Snapshot()[0].Id);
        Assert.InRange(new FileInfo(Path.Combine(A, "clipsync-history.json")).Length, 1, ClipBoardSync.MaxBoardBytes);
        Assert.Equal(board.Snapshot().Select(e => e.Id), Open(A, persist: true).Snapshot().Select(e => e.Id));
    }

    [Fact]
    public void LockedHistoryIsMergedBeforeTheNextSuccessfulSave()
    {
        ClipConfigStore.SaveHistory(A, [Entry("on-disk", 1)]);
        var file = Path.Combine(A, "clipsync-history.json");
        var original = File.ReadAllBytes(file);
        ClipBoardSync board;
        using (File.Open(file, FileMode.Open, FileAccess.Read, FileShare.None))
        {
            board = Open(A, persist: true);
            Assert.True(board.AddLocal(Entry("while-locked", 2)));
        }
        Assert.Equal(original, File.ReadAllBytes(file));
        Assert.True(board.AddLocal(Entry("after-unlock", 3)));
        Assert.Equal(new[] { "after-unlock", "while-locked", "on-disk" },
            Open(A, persist: true).Snapshot().Select(e => e.Id));
    }

    [Fact]
    public void CorruptHistoryIsBackedUpAndReadableRecordsAfterABadRecordSurvive()
    {
        Directory.CreateDirectory(A);
        var file = Path.Combine(A, "clipsync-history.json");
        var first = JsonSerializer.Serialize(Entry("first", 1));
        var last = JsonSerializer.Serialize(Entry("last", 2));
        var original = $"[{first},{{\"Text\":42}},{last}]";
        File.WriteAllText(file, original);
        var board = Open(A, persist: true);
        Assert.True(board.HistoryRecovered);
        Assert.Equal(original, File.ReadAllText(Assert.Single(Directory.GetFiles(A, "*.broken-*"))));
        Assert.True(board.AddLocal(Entry("new", 3)));
        Assert.Equal(new[] { "new", "last", "first" }, Open(A, persist: true).Snapshot().Select(e => e.Id));
    }

    [Fact]
    public void TruncatedHistoryKeepsReadablePrefixAndTheOriginalBytes()
    {
        Directory.CreateDirectory(A);
        var file = Path.Combine(A, "clipsync-history.json");
        var original = "[" + JsonSerializer.Serialize(Entry("complete", 1)) + ",{";
        File.WriteAllText(file, original);
        var board = Open(A, persist: true);
        Assert.True(board.HistoryRecovered);
        Assert.Equal("complete", Assert.Single(board.Snapshot()).Id);
        Assert.Equal(original, File.ReadAllText(Assert.Single(Directory.GetFiles(A, "*.broken-*"))));
    }

    [Fact]
    public void OversizeTextReportsRejectionForLocalAndReceivedEntries()
    {
        var board = Open(A);
        var reports = 0;
        board.OversizeText += () => reports++;
        var entry = Entry("large", 1);
        entry.Text = new string('x', ClipBoardSync.MaxTextLength + 1);
        Assert.False(board.AddLocal(entry));
        Assert.False(board.Receive(new ClipWire { Kind = ClipWireKind.Entry, Entry = entry }).Changed);
        Assert.Equal(2, reports);
        Assert.Empty(board.Snapshot());
    }

    [Fact]
    public void OldEntriesAndDeletesStayWithTheirOriginalPeerAcrossGrants()
    {
        var originalPeer = new string('A', 64);
        var otherPeer = new string('B', 64);
        var firstGrant = Guid.NewGuid();
        var laterGrant = Guid.NewGuid();
        var a = Open(A, persist: true);
        var b = Open(B, persist: true);
        var item = Entry("secret", 1);
        item.ShareGrant = firstGrant;
        item.SharePeer = originalPeer;
        Assert.True(a.AddLocal(item));
        var copy = Entry("secret", 1);
        copy.ShareGrant = firstGrant;
        Assert.True(b.Receive(new ClipWire { Kind = ClipWireKind.Entry, Entry = copy }, firstGrant, originalPeer).Changed);

        var delete = new ClipWire { Kind = ClipWireKind.Delete, EntryId = "secret" };
        Assert.False(a.Receive(delete, laterGrant, otherPeer).Changed);
        Assert.Single(a.Snapshot());
        Assert.True(a.Delete("secret"));
        a = Open(A, persist: true);
        Assert.Empty(a.CatchUp(laterGrant, new string('C', 64)).Skip(1));
        Assert.DoesNotContain(a.CatchUp(laterGrant, otherPeer), wire => wire.DeletedIds?.Contains("secret") == true);
        var pending = Assert.Single(a.CatchUp(laterGrant, originalPeer).Skip(1));
        Assert.Equal(new[] { "secret" }, pending.DeletedIds);
        Assert.True(b.Receive(pending, laterGrant, originalPeer).Changed);
        Assert.Empty(Open(B, persist: true).Snapshot());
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

}
