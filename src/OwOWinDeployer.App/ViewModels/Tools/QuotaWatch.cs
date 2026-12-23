using OwOWinDeployer.App.Services.Net;
using OwOWinDeployer.Core.I18n;

namespace OwOWinDeployer.App.ViewModels.Tools;

/// <summary>What there is to tell about a quota, by weight. Except for <see cref="Fine"/>, which is no news and only told to
/// a user who asks, the names are also the occasions of the pet's lines (<c>quota…</c>).</summary>
public enum QuotaNews { Fine, Back, Low, Gone }

/// <summary>Something to tell about an account.</summary>
/// <param name="Meter">The limit it is about; the account may have others.</param>
public sealed record QuotaAlert(QuotaNews News, string Account, QuotaMeterViewModel Meter, IReadOnlyList<QuotaMeterViewModel> All)
{
    /// <summary>The group of the pet's lines that goes with it; none for <see cref="QuotaNews.Fine"/>.</summary>
    public string Occasion => News == QuotaNews.Fine ? "" : "quota" + Key;
    private string Key => News.ToString().ToLowerInvariant();
    public string Title => Localizer.Format("quota.notify." + Key, Account);

    /// <summary>Short enough to be said, one bubble each: account, limit, how much is left and when it starts anew, a line
    /// each; then the other limits of the account.</summary>
    public IReadOnlyList<string> Spoken(DateTime now)
    {
        static string Amount(QuotaMeterViewModel m) => m.IsBalance ? $"{m.ShortLabel} ({m.PercentText})" : m.PercentText;
        string Reset(QuotaMeterViewModel m) => m.ResetsAt is { } at && at > now ? Localizer.Format("quota.tell.resets", QuotaMeterViewModel.TimeLeft(at - now)) : "";
        var first = Localizer.Format("quota.tell." + Key, Account, Meter.Label, Amount(Meter)) + (News == QuotaNews.Back ? "" : Reset(Meter));
        return All.Where(m => m != Meter && m.Level != QuotaLevel.Unknown).OrderBy(m => m.Left).Take(MostOthers)
            .Select(m => Localizer.Format("quota.tell.other", m.Label, Amount(m)) + Reset(m)).Prepend(first).ToList();
    }
    private const int MostOthers = 2;

    /// <summary>A line for each limit of the account, for a notification.</summary>
    public string Written(DateTime now) => string.Join("\n", All.Where(m => m.Level != QuotaLevel.Unknown).Select(m =>
        (m.IsBalance ? $"{m.Label}: {m.ShortLabel} ({m.PercentText})" : $"{m.Label}: {m.LeftText}") + (m.ResetText(now) is { } reset ? " · " + Localizer.Format("quota.resets", reset) : "")));
}

/// <summary>Watches the quotas for the pet. Each limit is mentioned when it falls to the line the user drew, once more when
/// next to nothing is left, and when it is used up; and once when it is back. Never the same thing twice.</summary>
public sealed class QuotaWatch
{
    /// <summary>The last call before the end.</summary>
    public const int NearlyGone = 5;
    /// <summary>What a limit must recover above the line before it counts as back, so that a value on the line does not chatter.</summary>
    private const int Recovery = 10;
    public static readonly TimeSpan Usually = TimeSpan.FromMinutes(15), WhenClose = TimeSpan.FromMinutes(5);
    /// <summary>What the user can choose from, in percent left.</summary>
    public static readonly int[] Lines = { 10, 15, 20, 25, 30, 40, 50 };

    // The lowest step that was told, by account and place of the limit: 3 the line, 2 nearly gone, 1 gone.
    private readonly Dictionary<(string Account, int Meter), int> _told = new();

    /// <summary>One piece of news for each account at most: the worst.</summary>
    public IReadOnlyList<QuotaAlert> Look(IEnumerable<(string Id, string Name, IReadOnlyList<QuotaMeterViewModel> Meters)> accounts, int line, DateTime now)
    {
        var alerts = new List<QuotaAlert>();
        foreach (var (id, name, meters) in accounts)
        {
            QuotaAlert? worst = null;
            for (var i = 0; i < meters.Count; i++)
            {
                var meter = meters[i];
                // Nothing known, or started anew since it was read: the next answer will tell.
                if (meter.Level == QuotaLevel.Unknown || meter.ResetsAt <= now) continue;
                // By the whole percent that is shown, like the colours.
                var left = (int)Math.Round(meter.Left, MidpointRounding.AwayFromZero);
                var step = meter.Left <= 0 ? 1 : left <= Math.Min(NearlyGone, line - 1) ? 2 : left <= line ? 3 : 0;
                var told = _told.GetValueOrDefault((id, i));
                QuotaNews? news = null;
                if (step > 0) { if (told == 0 || step < told) { _told[(id, i)] = step; news = step == 1 ? QuotaNews.Gone : QuotaNews.Low; } }
                else if (told > 0 && left >= Math.Min(100, line + Recovery)) { _told.Remove((id, i)); news = QuotaNews.Back; }
                if (news is { } n && (worst == null || n > worst.News || n == worst.News && meter.Left < worst.Meter.Left)) worst = new QuotaAlert(n, name, meter, meters);
            }
            if (worst != null) alerts.Add(worst);
        }
        return alerts;
    }

    /// <summary>When to ask again: sooner when a limit comes close to the line, and right after one has started anew.</summary>
    public static DateTime NextLook(IEnumerable<QuotaMeterViewModel> meters, int line, DateTime now)
    {
        var known = meters.Where(m => m.Level != QuotaLevel.Unknown).ToList();
        var next = now + (known.Any(m => m.Left > 0 && m.Left <= line + 15) ? WhenClose : Usually);
        var reset = known.Where(m => m.ResetsAt > now).Select(m => m.ResetsAt!.Value.AddMinutes(1)).DefaultIfEmpty(next).Min();
        return reset < next ? reset : next;
    }

    /// <summary>What to tell a user who asks: the tightest limit of all, whether it is news or not.</summary>
    public static QuotaAlert? Now(IEnumerable<(string Id, string Name, IReadOnlyList<QuotaMeterViewModel> Meters)> accounts, int line)
        => accounts.SelectMany(a => a.Meters.Where(m => m.Level != QuotaLevel.Unknown).Select(m =>
            new QuotaAlert(m.Left <= 0 ? QuotaNews.Gone : m.Left <= line ? QuotaNews.Low : QuotaNews.Fine, a.Name, m, a.Meters))).MinBy(a => a.Meter.Left);

    /// <summary>Whether it is still true: what was held back may have started anew since.</summary>
    public static bool IsCurrent(QuotaAlert alert, DateTime now) => alert.News is QuotaNews.Fine or QuotaNews.Back || alert.Meter.ResetsAt is not { } at || at > now;

    /// <summary>The user drew another line: everything counts afresh.</summary>
    public void Forget() => _told.Clear();
}
