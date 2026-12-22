namespace OwOWinDeployer.App.ViewModels.Shell;

/// <summary>Browser-style page history: visiting a page after going back drops the forward entries. Holds
/// opaque page tokens so it knows nothing about how a page is shown.</summary>
public sealed class NavigationHistory
{
    private const int Limit = 100;
    private readonly List<object> _entries = new();
    private int _at = -1;

    /// <summary>Record that <paramref name="page"/> is now on screen. Re-showing the current entry is a no-op,
    /// which is also what makes a move through the history itself not count as a visit.</summary>
    public void Visit(object page)
    {
        if (_at >= 0 && Equals(_entries[_at], page)) return;
        _entries.RemoveRange(_at + 1, _entries.Count - _at - 1);
        _entries.Add(page);
        if (_entries.Count > Limit) _entries.RemoveAt(0);
        _at = _entries.Count - 1;
    }

    /// <summary>Move one step (-1 back, +1 forward), passing over pages <paramref name="available"/> rejects,
    /// and return the page to show. Null when there is none; the position then stays.</summary>
    public object? Move(int step, Func<object, bool> available)
    {
        var target = Find(step, available);
        if (target < 0) return null;
        _at = target;
        return _entries[_at];
    }

    public bool CanMove(int step, Func<object, bool> available) => Find(step, available) >= 0;

    private int Find(int step, Func<object, bool> available)
    {
        for (var i = _at + step; i >= 0 && i < _entries.Count; i += step)
            if (!Equals(_entries[i], _at >= 0 ? _entries[_at] : null) && available(_entries[i])) return i;
        return -1;
    }
}
