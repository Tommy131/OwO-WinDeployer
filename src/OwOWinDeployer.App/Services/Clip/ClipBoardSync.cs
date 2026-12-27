namespace OwOWinDeployer.App.Services.Clip;

/// <summary>Board rules for a clipboard feature channel. The caller serializes access.</summary>
internal sealed class ClipBoardSync(string root)
{
    internal const int MaxRemovedIds = 5000;
    private readonly List<ClipEntry> _board = new();
    private readonly HashSet<string> _removed = new(StringComparer.Ordinal);
    private readonly Queue<string> _removalOrder = new();
    private ClipSyncConfig _config = new();

    public ClipEntry[] Snapshot() => _board.ToArray();
    public bool Contains(ClipEntry entry) => _board.Contains(entry);

    public void Load(ClipSyncConfig config)
    {
        _config = config;
        _board.Clear();
        _removed.Clear();
        _removalOrder.Clear();
        foreach (var id in ClipConfigStore.LoadRemovedIds(root)) RememberRemoval(id);
        if (config.PersistHistory)
            foreach (var entry in ClipConfigStore.LoadHistory(root)) Insert(entry);
    }

    public void UpdateConfig(ClipSyncConfig config)
    {
        _config = config;
        Trim();
        if (config.PersistHistory) Persist();
        else ClipConfigStore.ClearHistory(root);
    }

    public void Stop()
    {
        if (!_config.PersistHistory) _board.Clear();
    }

    public IEnumerable<ClipWire> CatchUp()
        => Snapshot().Select(entry => new ClipWire { Kind = ClipWireKind.HistoryEntry, Entry = entry });

    public bool AddLocal(ClipEntry entry)
    {
        if (!Insert(entry)) return false;
        Persist();
        return true;
    }

    public (bool Changed, ClipEntry? Apply) Receive(ClipWire wire)
    {
        if (wire.Kind == ClipWireKind.Delete) return (Delete(wire.EntryId), null);
        if (wire.Kind is not (ClipWireKind.Entry or ClipWireKind.HistoryEntry) || wire.Entry is not { } entry || !AddLocal(entry))
            return (false, null);
        return (true, wire.Kind == ClipWireKind.Entry && _config.AutoApplyToLocal ? entry : null);
    }

    public bool Delete(string? id)
    {
        if (RememberRemoval(id)) SaveRemovals();
        if (_board.RemoveAll(e => e.Id == id) == 0) return false;
        Persist();
        return true;
    }

    public void ClearLocal()
    {
        foreach (var entry in _board) RememberRemoval(entry.Id);
        SaveRemovals();
        _board.Clear();
        ClipConfigStore.ClearHistory(root);
    }

    private bool RememberRemoval(string? id)
    {
        if (!ValidId(id) || !_removed.Add(id!)) return false;
        _removalOrder.Enqueue(id!);
        if (_removalOrder.Count > MaxRemovedIds) _removed.Remove(_removalOrder.Dequeue());
        return true;
    }

    private bool Insert(ClipEntry entry)
    {
        if (!ValidId(entry.Id) || _removed.Contains(entry.Id) || _board.Any(e => e.Id == entry.Id)) return false;
        var index = _board.BinarySearch(entry, NewestFirst);
        index = ~index;
        if (index >= Limit) return false;
        _board.Insert(index, entry);
        Trim();
        return true;
    }

    private static bool ValidId(string? id) => id is { Length: > 0 and <= 128 };
    private int Limit => Math.Clamp(_config.HistoryLimit, 1, MaxRemovedIds);

    private void Trim()
    {
        if (_board.Count > Limit) _board.RemoveRange(Limit, _board.Count - Limit);
    }

    // Break timestamp ties the same way on every device.
    private static readonly Comparer<ClipEntry> NewestFirst = Comparer<ClipEntry>.Create((a, b) =>
    {
        var time = b.CreatedAtUnix.CompareTo(a.CreatedAtUnix);
        return time != 0 ? time : StringComparer.Ordinal.Compare(a.Id, b.Id);
    });

    // Write IDs first so a crash before rewriting history still hides removed entries on load.
    private void SaveRemovals() => ClipConfigStore.SaveRemovedIds(root, _removalOrder);

    private void Persist()
    {
        if (_config.PersistHistory) ClipConfigStore.SaveHistory(root, _board);
    }
}
