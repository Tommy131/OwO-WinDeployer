namespace OwOWinDeployer.App.Services.Infra;

/// <summary>When to ask for a star on GitHub: first after a day or two of use, then every few days, at random, counted from
/// the day the app was last used when it asked. Never again once the star was found.</summary>
public static class StarReminder
{
    private static readonly (int From, int To) First = (1, 2), Next = (2, 5);

    public static bool IsDue(AppSettings s, DateTime now) => !s.StarSettled && s.StarAskAt is { } at && now >= at;

    /// <summary>Sets the first day, and repairs a date that a wrong clock put out of reach.</summary>
    public static bool Prepare(AppSettings s, DateTime now, Random random)
    {
        if (s.StarSettled || s.StarAskAt is { } at && at <= now.AddDays(Next.To)) return false;
        s.StarAskAt = Within(First, now, random);
        return true;
    }

    /// <summary>The user is asked now: picks the next day.</summary>
    public static void Asked(AppSettings s, DateTime now, Random random) => s.StarAskAt = Within(Next, now, random);

    private static DateTime Within((int From, int To) days, DateTime now, Random random)
        => now.AddDays(days.From + random.NextDouble() * (days.To - days.From));
}
