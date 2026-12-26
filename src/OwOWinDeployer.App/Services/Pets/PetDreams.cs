namespace OwOWinDeployer.App.Services.Pets;

/// <summary>What a pet has dreamt in one night and not yet written down, or may still dream.</summary>
public sealed class PetDreamNight
{
    /// <summary>The day on which this night ends.</summary>
    public DateOnly Morning { get; set; }
    public DateTime DueUtc { get; set; }
    public int Left { get; set; }
    /// <summary>Dreams shown, as <c>kind.variant[:snack or speed]</c>.</summary>
    public List<string> Had { get; set; } = new();
}

/// <summary>Which dream comes, and when. The texts are <c>pets.dream.&lt;kind&gt;.&lt;variant&gt;</c>.</summary>
public static class PetDreams
{
    public const int Most = 2, Variants = 3;
    public static readonly string[] Common = { "computer", "warehouse", "bedtime" };
    /// <summary>The longest wait for a dream; a later due time means that the clock was set back.</summary>
    public static readonly TimeSpan LongestWait = TimeSpan.FromMinutes(120);

    public static TimeSpan FirstAfter(Random random) => TimeSpan.FromMinutes(random.Next(2, 16));
    public static TimeSpan NextAfter(Random random) => TimeSpan.FromMinutes(random.Next(40, (int)LongestWait.TotalMinutes));

    /// <summary>The day on which the bedtime that <paramref name="local"/> is in ends. Minutes since midnight.</summary>
    public static DateOnly MorningOf(DateTime local, int from, int to)
    {
        var day = DateOnly.FromDateTime(local);
        return from > to && local.Hour * 60 + local.Minute >= from ? day.AddDays(1) : day;
    }

    /// <summary>About the day before this morning if something happened then, otherwise one of the common dreams; never
    /// the same kind twice in a night.</summary>
    public static string Choose(PetRecord pet, DateOnly morning, IReadOnlyList<string> had, Random random)
    {
        var from = morning.AddDays(-1);
        bool Then(DateOnly day) => day >= from && day <= morning;
        var events = new List<(string Kind, string Detail)>();
        if (pet.LastSnack is { } snack && pet.LastSnackDay is { } eaten && Then(eaten)) events.Add(("ate", snack.ToString()));
        foreach (var (kind, entry) in new[] { ("shaken", DiaryKind.Dizzy), ("typing", DiaryKind.Typing), ("trip", DiaryKind.Outing) })
            if (pet.Diary.LastOrDefault(d => d.Kind == entry && Then(d.Day)) is { } found) events.Add((kind, entry == DiaryKind.Typing ? found.Detail : ""));

        bool Fresh(string kind) => !had.Any(h => h.StartsWith(kind + ".", StringComparison.Ordinal));
        events.RemoveAll(e => !Fresh(e.Kind));
        if (events.Count == 0) events = Common.Where(Fresh).Select(k => (k, "")).ToList();
        var (chosen, detail) = events[random.Next(events.Count)];
        return $"{chosen}.{1 + random.Next(Variants)}" + (detail.Length > 0 ? ":" + detail : "");
    }
}
