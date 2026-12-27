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
    private bool _cleanupAllowed, _settingsTrusted;
    private long _clock, _wireClock, _clearedThrough, _sequence;
    private const long MaxSequence = long.MaxValue / 2;
    private static readonly long MaxStamp = DateTimeOffset.MaxValue.ToUnixTimeMilliseconds();

    public ClipEntry[] Snapshot() => _board.ToArray();
    public bool Contains(ClipEntry entry) => _board.Contains(entry);

    public bool Load(ClipSyncConfig config, bool cleanupAllowed = false, bool settingsTrusted = true)
    {
        _config = config;
        _cleanupAllowed = cleanupAllowed;
        _settingsTrusted = settingsTrusted;
        _board.Clear();
        _deleted.Clear();
        _deletionOrder.Clear();
        _legacyLocalRemovals.Clear();
        var state = ClipConfigStore.LoadBoardState(root);
        _clock = ClampClock(state.Clock);
        _clearedThrough = Math.Clamp(state.ClearedThrough, 0, MaxStamp);
        _wireClock = Math.Max(_clock, _clearedThrough);
        _sequence = Math.Clamp(state.Sequence, 0, MaxSequence);
        foreach (var id in state.DeletedIds.TakeLast(MaxRemovedIds)) RememberDeletion(id);
        // Old records mixed local clears and deletes, so they must stay private.
        foreach (var id in ClipConfigStore.LoadRemovedIds(root).Where(ValidId).TakeLast(MaxRemovedIds))
            _legacyLocalRemovals.Add(id);
        if (!config.PersistHistory)
        {
            if (state.Clock != _clock) SaveState();
            return RetryHistoryCleanup();
        }
        foreach (var entry in ClipConfigStore.LoadHistory(root))
        {
            entry.OrderStamp = Math.Clamp(entry.OrderStamp == 0 ? entry.CreatedAtUnix : entry.OrderStamp, 1, MaxStamp);
            if (Observe(entry)) Insert(entry);
        }
        SaveState();
        return true;
    }

    public bool UpdateConfig(ClipSyncConfig config, bool policyChanged, bool settingsTrusted)
    {
        _config = config;
        _settingsTrusted = settingsTrusted;
        if (policyChanged) _cleanupAllowed = !config.PersistHistory;
        Trim();
        Persist();
        return RetryHistoryCleanup();
    }

    public bool RetryHistoryCleanup() => !_cleanupAllowed || _config.PersistHistory || ClipConfigStore.ClearHistory(root);

    public void Stop()
    {
        if (!_config.PersistHistory) _board.Clear();
    }

    public IEnumerable<ClipWire> CatchUp()
    {
        var deletions = _deletionOrder.ToArray();
        var entries = Snapshot();
        return new[] { ClockMessage() }.Concat(deletions.Chunk(DeleteBatchSize).Select(ids => new ClipWire { Kind = ClipWireKind.DeleteBatch, DeletedIds = ids }))
            .Concat(entries.Select(entry => new ClipWire { Kind = ClipWireKind.HistoryEntry, Entry = entry }));
    }

    public ClipWire ClockMessage()
        => new() { Kind = ClipWireKind.Clock, ClockStamp = Math.Max(Now, _wireClock), ClockSequence = _sequence };

    public static bool IsClockMessage(ClipWire wire)
        => wire.Kind == ClipWireKind.Clock && wire is { ClockStamp: >= 0, ClockSequence: >= 0 and <= MaxSequence };

    public bool AddLocal(ClipEntry entry)
    {
        if (!CanInsert(entry.Id)) return false;
        entry.OrderStamp = _wireClock = Math.Min(MaxStamp, Math.Max(Now, Math.Max(ClampClock(_clock), _wireClock) + 1));
        _clock = ClampClock(entry.OrderStamp);
        entry.OrderSequence = _sequence = Math.Min(MaxSequence, _sequence + 1);
        SaveState();
        Insert(entry);
        Persist();
        return true;
    }

    public (bool Changed, ClipEntry? Apply) Receive(ClipWire wire)
    {
        if (wire.Kind == ClipWireKind.Clock)
        {
            if (IsClockMessage(wire))
            {
                AdvanceClock(wire.ClockStamp.GetValueOrDefault(), wire.ClockSequence.GetValueOrDefault());
                SaveState();
            }
            return (false, null);
        }
        if (wire.Kind == ClipWireKind.Delete) return (Delete(wire.EntryId), null);
        if (wire.Kind == ClipWireKind.DeleteBatch)
            return (wire.DeletedIds is { Length: > 0 and <= DeleteBatchSize } ids && DeleteMany(ids), null);
        if (wire.Kind is not (ClipWireKind.Entry or ClipWireKind.HistoryEntry) || wire.Entry is not { } entry)
            return (false, null);

        var before = (_clock, _sequence);
        if (!Observe(entry)) return (false, null);
        if (before != (_clock, _sequence)) SaveState();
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
        // While disconnected, wall-clock skew can make an unseen copy look newer or older than the clear.
        _clearedThrough = Math.Max(Now, Math.Max(ClampClock(_clock), _wireClock));
        _wireClock = _clearedThrough;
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
        if (!ValidId(entry.Id) || entry.OrderSequence is < 0 or > MaxSequence) return false;
        if (entry.OrderStamp < 1 || entry.OrderStamp > MaxStamp) entry.OrderStamp = Math.Max(1, ClampClock(entry.OrderStamp));
        AdvanceClock(entry.OrderStamp, entry.OrderSequence);
        return true;
    }

    private void AdvanceClock(long stamp, long sequence)
    {
        _wireClock = Math.Max(_wireClock, stamp > MaxStamp ? ClampClock(stamp) : Math.Max(0, stamp));
        _clock = ClampClock(Math.Max(_clock, stamp));
        _sequence = Math.Max(_sequence, sequence);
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
    private long ClampClock(long stamp) => Math.Clamp(stamp, 0, Math.Min(MaxStamp, Now + MaxClockLead));
    private int Limit => Math.Clamp(_config.HistoryLimit, 1, MaxRemovedIds);

    private void Trim()
    {
        if (_board.Count > Limit) _board.RemoveRange(Limit, _board.Count - Limit);
    }

    // Modern copies use a causal sequence. Legacy entries retain timestamp order across devices.
    private static readonly Comparer<ClipEntry> NewestFirst = Comparer<ClipEntry>.Create((a, b) =>
    {
        var order = b.OrderSequence.CompareTo(a.OrderSequence);
        if (order == 0) order = b.OrderStamp.CompareTo(a.OrderStamp);
        return order != 0 ? order : StringComparer.Ordinal.Compare(a.Id, b.Id);
    });

    // Save metadata before history so a crash cannot resurrect a cleared or deleted entry.
    private void SaveState() => ClipConfigStore.SaveBoardState(root, new ClipBoardState
    {
        Clock = ClampClock(_clock), Sequence = _sequence, ClearedThrough = _clearedThrough, DeletedIds = _deletionOrder.ToArray(),
    });

    private void Persist()
    {
        if (_settingsTrusted && _config.PersistHistory) ClipConfigStore.SaveHistory(root, _board);
    }
}
