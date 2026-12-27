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
    private readonly HashSet<(string Id, string Peer)> _peerDeleted = new();
    private readonly Queue<ClipPeerDeletion> _peerDeletionOrder = new();
    private (Guid Grant, string? Peer) _knownGrant;
    private bool _historyReadable;
    public bool HistoryRecovered { get; private set; }
    public event Action? OversizeText;
    public event Action? RecoveredHistory;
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
        _peerDeleted.Clear();
        _peerDeletionOrder.Clear();
        _historyReadable = false;
        HistoryRecovered = false;
        _legacyLocalRemovals.Clear();
        var state = ClipConfigStore.LoadBoardState(root);
        _clock = ClampClock(state.Clock);
        _clearedThrough = Math.Clamp(state.ClearedThrough, 0, MaxStamp);
        _wireClock = Math.Max(_clock, _clearedThrough);
        _sequence = Math.Clamp(state.Sequence, 0, MaxSequence);
        foreach (var id in state.DeletedIds.TakeLast(MaxRemovedIds)) RememberDeletion(id, state.DeletionGrants?.GetValueOrDefault(id) ?? Guid.Empty);
        foreach (var deletion in (state.PeerDeletions ?? []).TakeLast(MaxRemovedIds))
            if (deletion != null && LinkIdentity.ValidFingerprint(deletion.Peer)) RememberDeletion(deletion.Id, default, deletion.Peer, deletion.Export);
        // Old records mixed local clears and deletes, so they must stay private.
        foreach (var id in ClipConfigStore.LoadRemovedIds(root).Where(ValidId).TakeLast(MaxRemovedIds))
            _legacyLocalRemovals.Add(id);
        if (!config.PersistHistory)
        {
            if (state.Clock != _clock) SaveState();
            return RetryHistoryCleanup();
        }
        var count = ReadHistory();
        if (_historyReadable && (HistoryRecovered || count > _board.Count)) Persist();
        SaveState();
        return true;
    }

    private int ReadHistory()
    {
        var count = 0;
        _historyReadable = ClipConfigStore.ReadHistory(root, entry =>
        {
            count++;
            if (!ValidId(entry.Id) || entry.OriginId == null || entry.OriginName == null
                || (entry.Kind switch
                {
                    ClipKind.Text => string.IsNullOrEmpty(entry.Text) || entry.Image != null,
                    ClipKind.Image => entry.Image is not { Length: > 0 } || entry.Text != null,
                    _ => true,
                })) return false;
            BindEntry(entry);
            entry.OrderStamp = Math.Clamp(entry.OrderStamp == 0 ? entry.CreatedAtUnix : entry.OrderStamp, 1, MaxStamp);
            if (Fits(entry) && Observe(entry))
            {
                // A copy received during a locked read cannot replace a saved ID owned by another peer.
                _board.RemoveAll(e => e.Id == entry.Id && e.SharePeer != entry.SharePeer);
                Insert(entry);
            }
            return true;
        }, out var recovered);
        if (recovered)
        {
            HistoryRecovered = true;
            RecoveredHistory?.Invoke();
        }
        return count;
    }

    internal void BindGrant(Guid grant, string peer)
    {
        if (grant == Guid.Empty || _knownGrant == (grant, peer)) return;
        _knownGrant = (grant, peer);
        var changed = false;
        foreach (var entry in _board)
            changed |= BindEntry(entry);
        var boundDeletes = false;
        foreach (var id in _deletionOrder.Where(id => _deletionGrants.GetValueOrDefault(id) == grant))
            boundDeletes |= RememberDeletion(id, grant, peer, export: true);
        if (boundDeletes) SaveState();
        if (changed) Persist();
    }

    private bool BindEntry(ClipEntry entry)
    {
        if (entry.SharePeer != null || _knownGrant.Grant == Guid.Empty || entry.ShareGrant != _knownGrant.Grant) return false;
        entry.SharePeer = _knownGrant.Peer;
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

    public IEnumerable<ClipWire> CatchUp(Guid grant = default, string? peer = null)
    {
        var deletions = _deletionOrder.Where(id => _deletionGrants.GetValueOrDefault(id) == grant)
            .Concat(_peerDeletionOrder.Where(d => d.Export && d.Peer == peer).Select(d => d.Id)).Distinct().ToArray();
        var entries = _board.Where(entry => entry.ShareGrant == grant && (entry.SharePeer == null || entry.SharePeer == peer)).ToArray();
        return new[] { ClockMessage() }.Concat(deletions.Chunk(DeleteBatchSize).Select(ids => new ClipWire { Kind = ClipWireKind.DeleteBatch, DeletedIds = ids }))
            .Concat(entries.Select(entry => new ClipWire { Kind = ClipWireKind.HistoryEntry, Entry = entry }));
    }

    public ClipWire ClockMessage()
        => new() { Kind = ClipWireKind.Clock, ClockStamp = Math.Max(Now, _wireClock), ClockSequence = _sequence };

    public static bool IsClockMessage(ClipWire wire)
        => wire.Kind == ClipWireKind.Clock && wire is { ClockStamp: >= 0, ClockSequence: >= 0 and <= MaxSequence };

    public bool AddLocal(ClipEntry entry)
    {
        if (RejectOversizeText(entry) || !Fits(entry) || !CanInsert(entry)) return false;
        entry.OrderStamp = _wireClock = Math.Min(MaxStamp, Math.Max(Now, Math.Max(ClampClock(_clock), _wireClock) + 1));
        _clock = ClampClock(entry.OrderStamp);
        entry.OrderSequence = _sequence = Math.Min(MaxSequence, _sequence + 1);
        SaveState();
        if (!Insert(entry)) return false;
        Persist();
        return true;
    }

    public (bool Changed, ClipEntry? Apply) Receive(ClipWire wire, Guid grant = default, string? peer = null)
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
        if (wire.Kind == ClipWireKind.Delete) return (DeleteMany([wire.EntryId], grant, peer, scoped: true), null);
        if (wire.Kind == ClipWireKind.DeleteBatch)
            return (wire.DeletedIds is { Length: > 0 and <= DeleteBatchSize } ids && DeleteMany(ids, grant, peer, scoped: true), null);
        if (wire.Kind is not (ClipWireKind.Entry or ClipWireKind.HistoryEntry) || wire.Entry is not { } entry)
            return (false, null);

        if (peer != null) entry.SharePeer = peer;
        var before = (_clock, _sequence);
        if (RejectOversizeText(entry) || !Fits(entry) || !Observe(entry)) return (false, null);
        if (before != (_clock, _sequence)) SaveState();
        if (!Insert(entry)) return (false, null);
        Persist();
        return (true, wire.Kind == ClipWireKind.Entry && _config.AutoApplyToLocal ? entry : null);
    }

    public bool Delete(string? id, Guid grant = default)
    {
        var entry = _board.FirstOrDefault(e => e.Id == id);
        return DeleteMany([id], entry?.ShareGrant ?? grant, entry?.SharePeer);
    }

    private bool DeleteMany(IEnumerable<string?> ids, Guid grant, string? peer, bool scoped = false)
    {
        var recorded = false;
        var changed = false;
        foreach (var id in ids)
        {
            bool Matches(ClipEntry e) => e.Id == id && (!scoped || (peer == null
                ? e.SharePeer == null && e.ShareGrant == grant
                : e.SharePeer == peer));
            if (scoped && peer == null && _board.Any(e => e.Id == id && !Matches(e))) continue;
            recorded |= RememberDeletion(id, grant, peer, export: !scoped);
            changed |= _board.RemoveAll(e => Matches(e)) != 0;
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

    private bool RememberDeletion(string? id, Guid grant, string? peer = null, bool export = false)
    {
        if (!ValidId(id)) return false;
        if (peer != null)
        {
            if (!_peerDeleted.Add((id!, peer))) return false;
            _peerDeletionOrder.Enqueue(new(id!, peer, export));
            if (_peerDeletionOrder.Count > MaxRemovedIds)
            {
                var old = _peerDeletionOrder.Dequeue();
                _peerDeleted.Remove((old.Id, old.Peer));
            }
            return true;
        }
        if (!_deleted.Add(id!)) return false;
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
        if (entry.OrderStamp <= _clearedThrough || !CanInsert(entry)) return false;
        var index = ~_board.BinarySearch(entry, NewestFirst);
        if (index >= Limit || 2 + StoredBytes(entry) + _board.Take(index).Sum(StoredBytes) > MaxBoardBytes) return false;
        _board.Insert(index, entry);
        Trim();
        return index < _board.Count;
    }

    private bool CanInsert(ClipEntry entry) => ValidId(entry.Id) && !_deleted.Contains(entry.Id)
        && (entry.SharePeer == null || !_peerDeleted.Contains((entry.Id, entry.SharePeer)))
        && !_legacyLocalRemovals.Contains(entry.Id) && !_board.Any(e => e.Id == entry.Id);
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

    private bool RejectOversizeText(ClipEntry entry)
    {
        if (entry.Kind != ClipKind.Text || entry.Text is not { Length: > MaxTextLength }) return false;
        OversizeText?.Invoke();
        return true;
    }

    private bool Fits(ClipEntry entry)
        => (entry.SharePeer == null || LinkIdentity.ValidFingerprint(entry.SharePeer)) && entry.OriginId is { Length: <= 128 } && entry.OriginName is { Length: <= 256 }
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
        => 512 + 6L * (entry.Id.Length + entry.OriginId.Length + entry.OriginName.Length + (entry.SharePeer?.Length ?? 0) + (entry.Text?.Length ?? 0))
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
        Clock = ClampClock(_clock), Sequence = _sequence, ClearedThrough = _clearedThrough, DeletedIds = _deletionOrder.ToArray(), DeletionGrants = _deletionGrants, PeerDeletions = _peerDeletionOrder.ToArray(),
    });

    private void Persist()
    {
        if (!_settingsTrusted || !_config.PersistHistory) return;
        if (!_historyReadable) ReadHistory();
        if (_historyReadable) ClipConfigStore.SaveHistory(root, _board);
    }
}
