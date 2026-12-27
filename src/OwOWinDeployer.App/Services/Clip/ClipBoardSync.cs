namespace OwOWinDeployer.App.Services.Clip;

/// <summary>Board rules for a clipboard feature channel. The caller serializes access.</summary>
internal sealed class ClipBoardSync(string root, TimeProvider? timeProvider = null)
{
    internal const int MaxTextLength = 256 * 1024, MaxBoardBytes = 32 * 1024 * 1024;
    internal const int MaxRemovedIds = 5000, DeleteBatchSize = 128;
    private static readonly long MaxClockLead = (long)TimeSpan.FromDays(7).TotalMilliseconds;
    private readonly List<ClipEntry> _board = new();
    private readonly HashSet<string> _deleted = new(StringComparer.Ordinal);
    private readonly Dictionary<string, Guid> _deletionGrants = new(StringComparer.Ordinal);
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
        _deletionGrants.Clear();
        _deletionOrder.Clear();
        _legacyLocalRemovals.Clear();
        var state = ClipConfigStore.LoadBoardState(root);
        _clock = ClampClock(state.Clock);
        _clearedThrough = Math.Clamp(state.ClearedThrough, 0, MaxStamp);
        _wireClock = Math.Max(_clock, _clearedThrough);
        _sequence = Math.Clamp(state.Sequence, 0, MaxSequence);
        foreach (var id in state.DeletedIds.TakeLast(MaxRemovedIds)) RememberDeletion(id, state.DeletionGrants?.GetValueOrDefault(id) ?? Guid.Empty);
        // Old records mixed local clears and deletes, so they must stay private.
        foreach (var id in ClipConfigStore.LoadRemovedIds(root).Where(ValidId).TakeLast(MaxRemovedIds))
            _legacyLocalRemovals.Add(id);
        if (!config.PersistHistory)
        {
            if (state.Clock != _clock) SaveState();
            return RetryHistoryCleanup();
        }
        if (ClipConfigStore.ReadHistory(root, entry =>
        {
            entry.OrderStamp = Math.Clamp(entry.OrderStamp == 0 ? entry.CreatedAtUnix : entry.OrderStamp, 1, MaxStamp);
            if (Fits(entry) && Observe(entry)) Insert(entry);
        }, () => _board.Count, out var trimmed) && trimmed) Persist();
        SaveState();
        return true;
    }

    public bool UpdateConfig(ClipSyncConfig config, bool policyChanged, bool settingsTrusted)
    {
        _config = config;
        _settingsTrusted = settingsTrusted;
        if (policyChanged) _cleanupAllowed = !config.PersistHistory;
        _board.RemoveAll(entry => !Fits(entry));
        Trim();
        Persist();
        return RetryHistoryCleanup();
    }

    public bool RetryHistoryCleanup() => !_cleanupAllowed || _config.PersistHistory || ClipConfigStore.ClearHistory(root);

    public void Stop()
    {
        if (!_config.PersistHistory) _board.Clear();
    }

    public IEnumerable<ClipWire> CatchUp(Guid grant = default)
    {
        var deletions = _deletionOrder.Where(id => _deletionGrants.GetValueOrDefault(id) == grant).ToArray();
        var entries = _board.Where(entry => entry.ShareGrant == grant).ToArray();
        return new[] { ClockMessage() }.Concat(deletions.Chunk(DeleteBatchSize).Select(ids => new ClipWire { Kind = ClipWireKind.DeleteBatch, DeletedIds = ids }))
            .Concat(entries.Select(entry => new ClipWire { Kind = ClipWireKind.HistoryEntry, Entry = entry }));
    }

    public ClipWire ClockMessage()
        => new() { Kind = ClipWireKind.Clock, ClockStamp = Math.Max(Now, _wireClock), ClockSequence = _sequence };

    public static bool IsClockMessage(ClipWire wire)
        => wire.Kind == ClipWireKind.Clock && wire is { ClockStamp: >= 0, ClockSequence: >= 0 and <= MaxSequence };

    public bool AddLocal(ClipEntry entry)
    {
        if (!Fits(entry) || !CanInsert(entry.Id)) return false;
        entry.OrderStamp = _wireClock = Math.Min(MaxStamp, Math.Max(Now, Math.Max(ClampClock(_clock), _wireClock) + 1));
        _clock = ClampClock(entry.OrderStamp);
        entry.OrderSequence = _sequence = Math.Min(MaxSequence, _sequence + 1);
        SaveState();
        if (!Insert(entry)) return false;
        Persist();
        return true;
    }

    public (bool Changed, ClipEntry? Apply) Receive(ClipWire wire, Guid grant = default)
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
        if (wire.Kind == ClipWireKind.Delete) return (DeleteMany([wire.EntryId], grant, scoped: true), null);
        if (wire.Kind == ClipWireKind.DeleteBatch)
            return (wire.DeletedIds is { Length: > 0 and <= DeleteBatchSize } ids && DeleteMany(ids, grant, scoped: true), null);
        if (wire.Kind is not (ClipWireKind.Entry or ClipWireKind.HistoryEntry) || wire.Entry is not { } entry)
            return (false, null);

        var before = (_clock, _sequence);
        if (!Fits(entry) || !Observe(entry)) return (false, null);
        if (before != (_clock, _sequence)) SaveState();
        if (!Insert(entry)) return (false, null);
        Persist();
        return (true, wire.Kind == ClipWireKind.Entry && _config.AutoApplyToLocal ? entry : null);
    }

    public bool Delete(string? id, Guid grant = default) => DeleteMany([id], grant);

    private bool DeleteMany(IEnumerable<string?> ids, Guid grant, bool scoped = false)
    {
        var recorded = false;
        var changed = false;
        foreach (var id in ids)
        {
            if (scoped && _board.Any(e => e.Id == id && e.ShareGrant != grant)) continue;
            recorded |= RememberDeletion(id, grant);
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

    private bool RememberDeletion(string? id, Guid grant)
    {
        if (!ValidId(id) || !_deleted.Add(id!)) return false;
        _deletionOrder.Enqueue(id!);
        if (grant != Guid.Empty) _deletionGrants[id!] = grant;
        if (_deletionOrder.Count > MaxRemovedIds)
        {
            var oldest = _deletionOrder.Dequeue();
            _deleted.Remove(oldest);
            _deletionGrants.Remove(oldest);
        }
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
        if (index >= Limit || 2 + StoredBytes(entry) + _board.Take(index).Sum(StoredBytes) > MaxBoardBytes) return false;
        _board.Insert(index, entry);
        Trim();
        return index < _board.Count;
    }

    private bool CanInsert(string? id) => ValidId(id) && !_deleted.Contains(id!)
        && !_legacyLocalRemovals.Contains(id!) && !_board.Any(e => e.Id == id);
    private static bool ValidId(string? id) => id is { Length: > 0 and <= 128 };
    private long Now => (timeProvider ?? TimeProvider.System).GetUtcNow().ToUnixTimeMilliseconds();
    private long ClampClock(long stamp) => Math.Clamp(stamp, 0, Math.Min(MaxStamp, Now + MaxClockLead));
    private int Limit => Math.Clamp(_config.HistoryLimit, 1, MaxRemovedIds);

    private void Trim()
    {
        long bytes = 2;
        var keep = 0;
        while (keep < _board.Count && keep < Limit && (bytes += StoredBytes(_board[keep])) <= MaxBoardBytes) keep++;
        if (keep < _board.Count) _board.RemoveRange(keep, _board.Count - keep);
    }

    private bool Fits(ClipEntry entry)
        => entry.OriginId is { Length: <= 128 } && entry.OriginName is { Length: <= 256 }
            && entry.CreatedAtUnix >= DateTimeOffset.MinValue.ToUnixTimeMilliseconds()
            && entry.CreatedAtUnix <= MaxStamp
            && entry.Kind switch
            {
                ClipKind.Text => entry.Text is { Length: > 0 and <= MaxTextLength } && entry.Image == null,
                ClipKind.Image => entry.Image is { Length: > 0 } bytes && bytes.Length <= Math.Clamp(_config.MaxImageBytes, 1, 16 * 1024 * 1024)
                    && entry.Text == null,
                _ => false,
            };

    // Budget for escaped UTF-16, base64, and the fixed JSON fields, including indentation.
    private static long StoredBytes(ClipEntry entry)
        => 512 + 6L * (entry.Id.Length + entry.OriginId.Length + entry.OriginName.Length + (entry.Text?.Length ?? 0))
            + 4L * (((entry.Image?.Length ?? 0) + 2) / 3);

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
        Clock = ClampClock(_clock), Sequence = _sequence, ClearedThrough = _clearedThrough, DeletedIds = _deletionOrder.ToArray(), DeletionGrants = _deletionGrants,
    });

    private void Persist()
    {
        if (_settingsTrusted && _config.PersistHistory) ClipConfigStore.SaveHistory(root, _board);
    }
}
