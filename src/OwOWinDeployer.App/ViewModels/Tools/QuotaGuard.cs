using OwOWinDeployer.App.Services.Infra;

namespace OwOWinDeployer.App.ViewModels.Tools;

/// <summary>Has the quotas read again now and then, as long as the user is there and wants it, and passes on what
/// <see cref="QuotaWatch"/> finds. To be called every few seconds on the UI thread.</summary>
public sealed class QuotaGuard(QuotaViewModel quota, Func<AppSettings> settings)
{
    /// <summary>Longer without any input means that nobody is there to be told.</summary>
    private static readonly TimeSpan Away = TimeSpan.FromMinutes(10);

    private readonly QuotaWatch _watch = new();
    private readonly Queue<QuotaAlert> _waiting = new();
    private DateTime _next;
    private int _line;
    private bool _busy;

    /// <summary>Lets the pet tell it. Null: it is still telling something else, so ask again. False: it cannot.</summary>
    public Func<QuotaAlert, bool?> Speak { get; set; } = _ => false;
    public Action<QuotaAlert> Notify { get; set; } = _ => { };

    public async Task TickAsync(DateTime now, TimeSpan idle, bool mayDisturb)
    {
        var s = settings();
        if (!s.QuotaWatch || quota.Accounts.Count == 0) { _waiting.Clear(); _next = default; return; }
        if (_busy || idle > Away) return;
        if (_line != s.QuotaWatchLine) { _line = s.QuotaWatchLine; _watch.Forget(); _waiting.Clear(); }
        if (now >= _next)
        {
            _busy = true;
            _next = now + QuotaWatch.WhenClose;
            try { await quota.RefreshAsync(QuotaWatch.WhenClose - TimeSpan.FromSeconds(30)); }
            finally { _busy = false; }
            _next = QuotaWatch.NextLook(quota.Accounts.SelectMany(a => a.Meters), _line, now);
        }
        // Also what the page or the panel has read in the meantime.
        foreach (var alert in _watch.Look(quota.Known, _line, now)) _waiting.Enqueue(alert);
        if (!mayDisturb) return;
        while (_waiting.TryPeek(out var next))
        {
            if (!QuotaWatch.IsCurrent(next, now)) { _waiting.Dequeue(); continue; }
            if (Tell(next, s)) _waiting.Dequeue();
            return;   // one at a time
        }
    }

    private bool Tell(QuotaAlert alert, AppSettings s)
    {
        if (Speak(alert) is not { } spoken) return false;
        if (!spoken || s.QuotaWatchNotify) Notify(alert);
        return true;
    }

    /// <summary>The user wants to hear it now. False when nothing is known.</summary>
    public async Task<bool> TellNowAsync()
    {
        await quota.RefreshAsync(force: false);
        var s = settings();
        if (QuotaWatch.Now(quota.Known, s.QuotaWatchLine) is not { } alert) return false;
        Tell(alert, s);
        return true;
    }
}
