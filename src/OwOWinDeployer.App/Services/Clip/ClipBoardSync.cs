namespace OwOWinDeployer.App.Services.Clip;

/// <summary>Board rules for a clipboard feature channel. The caller serializes access.</summary>
internal sealed class ClipBoardSync(string root, TimeProvider? timeProvider = null)
{
    internal const int MaxRemovedIds = 5000, DeleteBatchSize = 128;
    private static readonly long MaxClockLead = (long)TimeSpan.FromDays(7).TotalMilliseconds;
    private readonly List<ClipEntry> _board = new();
    private readonly HashSet<string> _deleted = new(StringComparer.Ordinal);
    private readonly Queue<string> _deletionOrder = new();
    private readonly HashSet<string> _legacyLocalRemovals = new(StringComparer.Ordinal);
    private ClipSyncConfig _config = new();
    private long _clock, _clearedThrough;

    public ClipEntry[] Snapshot() => _board.ToArray();
    public bool Contains(ClipEntry entry) => _board.Contains(entry);

    public bool Load(ClipSyncConfig config)
    {
        _config = config;
        _board.Clear();
        _deleted.Clear();
        _deletionOrder.Clear();
        _legacyLocalRemovals.Clear();
        var state = ClipConfigStore.LoadBoardState(root);
        _clock = ValidStoredStamp(state.Clock) ? state.Clock : 0;
        _clearedThrough = ValidStoredStamp(state.ClearedThrough) ? state.ClearedThrough : 0;
        _clock = Math.Max(_clock, _clearedThrough);
        foreach (var id in state.DeletedIds.TakeLast(MaxRemovedIds)) RememberDeletion(id);
        // Old records mixed local clears and deletes, so they must stay private.
        foreach (var id in ClipConfigStore.LoadRemovedIds(root).Where(ValidId).TakeLast(MaxRemovedIds))
            _legacyLocalRemovals.Add(id);
        if (!config.PersistHistory) return RetryHistoryCleanup();
        foreach (var entry in ClipConfigStore.LoadHistory(root))
        {
            if (entry.OrderStamp == 0) entry.OrderStamp = Math.Max(1, entry.CreatedAtUnix);
            if (Observe(entry)) Insert(entry);
        }
        return true;
    }

    public bool UpdateConfig(ClipSyncConfig config)
    {
        _config = config;
        Trim();
        Persist();
        return RetryHistoryCleanup();
    }

    public bool RetryHistoryCleanup() => _config.PersistHistory || ClipConfigStore.ClearHistory(root);

    public void Stop()
    {
        if (!_config.PersistHistory) _board.Clear();
    }

    public IEnumerable<ClipWire> CatchUp()
    {
        var deletions = _deletionOrder.ToArray();
        var entries = Snapshot();
        return deletions.Chunk(DeleteBatchSize).Select(ids => new ClipWire { Kind = ClipWireKind.DeleteBatch, DeletedIds = ids })
            .Concat(entries.Select(entry => new ClipWire { Kind = ClipWireKind.HistoryEntry, Entry = entry }));
    }

    public bool AddLocal(ClipEntry entry)
    {
        if (!CanInsert(entry.Id)) return false;
        entry.OrderStamp = _clock = Math.Max(Now, _clock + 1);
        SaveState();
        Insert(entry);
        Persist();
        return true;
    }

    public (bool Changed, ClipEntry? Apply) Receive(ClipWire wire)
    {
        if (wire.Kind == ClipWireKind.Delete) return (Delete(wire.EntryId), null);
        if (wire.Kind == ClipWireKind.DeleteBatch)
            return (wire.DeletedIds is { Length: > 0 and <= DeleteBatchSize } ids && DeleteMany(ids), null);
        if (wire.Kind is not (ClipWireKind.Entry or ClipWireKind.HistoryEntry) || wire.Entry is not { } entry)
            return (false, null);

        var before = _clock;
        if (!Observe(entry)) return (false, null);
        if (before != _clock) SaveState();
        if (!Insert(entry)) return (false, null);
        Persist();
        return (true, wire.Kind == ClipWireKind.Entry && _config.AutoApplyToLocal ? entry : null);
    }

    public bool Delete(string? id) => DeleteMany([id]);

    private bool DeleteMany(IEnumerable<string?> ids)
    {
        var recorded = false;
        var changed = false;
        foreach (var id in ids)
        {
            recorded |= RememberDeletion(id);
            changed |= _board.RemoveAll(e => e.Id == id) != 0;
        }
        if (recorded) SaveState();
        if (changed) Persist();
        return changed;
    }

    public bool ClearLocal()
    {
        _clearedThrough = _clock;
        SaveState();
        _board.Clear();
        return ClipConfigStore.ClearHistory(root);
    }

    private bool RememberDeletion(string? id)
    {
        if (!ValidId(id) || !_deleted.Add(id!)) return false;
        _deletionOrder.Enqueue(id!);
        if (_deletionOrder.Count > MaxRemovedIds) _deleted.Remove(_deletionOrder.Dequeue());
        return true;
    }

    private bool Observe(ClipEntry entry)
    {
        if (!ValidId(entry.Id) || !ValidStamp(entry.OrderStamp)) return false;
        _clock = Math.Max(_clock, entry.OrderStamp);
        return true;
    }

    private bool Insert(ClipEntry entry)
    {
        if (entry.OrderStamp <= _clearedThrough || !CanInsert(entry.Id)) return false;
        var index = ~_board.BinarySearch(entry, NewestFirst);
        if (index >= Limit) return false;
        _board.Insert(index, entry);
        Trim();
        return true;
    }

    private bool CanInsert(string? id) => ValidId(id) && !_deleted.Contains(id!)
        && !_legacyLocalRemovals.Contains(id!) && !_board.Any(e => e.Id == id);
    private static bool ValidId(string? id) => id is { Length: > 0 and <= 128 };
    private long Now => (timeProvider ?? TimeProvider.System).GetUtcNow().ToUnixTimeMilliseconds();
    private static bool ValidStoredStamp(long stamp) => stamp > 0 && stamp <= DateTimeOffset.MaxValue.ToUnixTimeMilliseconds();
    private bool ValidStamp(long stamp) => ValidStoredStamp(stamp) && stamp <= Math.Max(_clock, Now + MaxClockLead);
    private int Limit => Math.Clamp(_config.HistoryLimit, 1, MaxRemovedIds);

    private void Trim()
    {
        if (_board.Count > Limit) _board.RemoveRange(Limit, _board.Count - Limit);
    }

    // Break logical-clock ties the same way on every device.
    private static readonly Comparer<ClipEntry> NewestFirst = Comparer<ClipEntry>.Create((a, b) =>
    {
        var order = b.OrderStamp.CompareTo(a.OrderStamp);
        return order != 0 ? order : StringComparer.Ordinal.Compare(a.Id, b.Id);
    });

    // Save metadata before history so a crash cannot resurrect a cleared or deleted entry.
    private void SaveState() => ClipConfigStore.SaveBoardState(root, new ClipBoardState
    {
        Clock = _clock, ClearedThrough = _clearedThrough, DeletedIds = _deletionOrder.ToArray(),
    });

    private void Persist()
    {
        if (_config.PersistHistory) ClipConfigStore.SaveHistory(root, _board);
    }
}
