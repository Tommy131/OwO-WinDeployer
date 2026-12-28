using System.Text.Json;
using System.Text.Json.Serialization;
using OwOWinDeployer.App.Views.Pet;

namespace OwOWinDeployer.App.Services.Pets;

/// <summary>The bedtime that is running, with what has been seen of the user in it.</summary>
public sealed class Night
{
    /// <summary>The day on which it began.</summary>
    public DateOnly Date { get; set; }
    public DateTime StartUtc { get; set; }
    public DateTime EndUtc { get; set; }
    /// <summary>When the user last did something, within the night; its start until then.</summary>
    public DateTime LastInputUtc { get; set; }
    public TimeSpan Used { get; set; }
    /// <summary>Use since the last break, and there has been one.</summary>
    public TimeSpan Unbroken { get; set; }
    public bool Broken { get; set; }
    public bool Present { get; set; }
    // ── the reminders of this night ──
    public int Nags { get; set; }
    /// <summary>The <see cref="Unbroken"/> use at which the next one is due, after the first.</summary>
    public TimeSpan NagAt { get; set; }
    public bool Muted { get; set; }
    [JsonExtensionData] public Dictionary<string, JsonElement>? More { get; set; }
}

/// <summary>The late nights of the user. It stays on this computer.</summary>
public sealed class NightLog
{
    public int Late { get; set; }
    public int AllNighters { get; set; }
    /// <summary>The last night that counted.</summary>
    public DateOnly? LastOn { get; set; }
    /// <summary>The last night that is over, so that none counts twice.</summary>
    public DateOnly? Closed { get; set; }
    public Night? Open { get; set; }
    public Dictionary<DateOnly, bool>? Counted { get; set; }
    [JsonExtensionData] public Dictionary<string, JsonElement>? More { get; set; }
}

/// <summary>Tells from the time, the idle time and the bedtime which nights were late ones, and when it is time to say so.
/// Only whether the computer is used matters. Sleep and shutdown are absence, like a program that does not run.</summary>
public sealed class NightWatch
{
    /// <summary>Away this long is a break: the night is not stayed up through, and the reminders start over.</summary>
    public static readonly TimeSpan Break = TimeSpan.FromHours(2), LateAfter = TimeSpan.FromMinutes(30);
    /// <summary>Use before the first reminder, then between one and the next; the last one repeats.</summary>
    public static readonly TimeSpan[] NagAfter = { TimeSpan.FromMinutes(30), TimeSpan.FromMinutes(20), TimeSpan.FromMinutes(15), TimeSpan.FromMinutes(10) };
    private static readonly TimeSpan Using = TimeSpan.FromMinutes(3), LongestStep = TimeSpan.FromMinutes(1);

    private DateTime? _seen;

    /// <returns>Whether a night began or ended.</returns>
    public bool Step(NightLog log, DateTimeOffset now, TimeSpan idle, int from, int to)
    {
        var utc = now.UtcDateTime;
        var step = utc - _seen;
        _seen = utc;
        var changed = false;
        // A night far ahead comes from a clock that was wrong.
        if (log.Open is { } old && (utc >= old.EndUtc || utc < old.StartUtc.AddDays(-1)))
        {
            if (utc >= old.EndUtc) Close(log, old);
            log.Open = null;
            changed = true;
        }
        if (log.Open == null && Begin(log, now, from, to) is { } begun) (log.Open, changed) = (begun, true);
        if (log.Open is not { } night || utc < night.StartUtc) return changed;

        if (idle < TimeSpan.Zero) idle = TimeSpan.Zero;
        var input = utc - idle;
        if (input > night.LastInputUtc)
        {
            if (input - night.LastInputUtc >= Break) (night.Broken, night.Unbroken, night.Nags, night.NagAt) = (true, default, 0, default);
            (night.LastInputUtc, night.Present) = (input, true);
        }
        // Only time that was watched counts, so a clock that jumps adds nothing.
        if (step > TimeSpan.Zero && step <= LongestStep && idle <= Using && night.Present)
        {
            night.Used += step.Value;
            night.Unbroken += step.Value;
        }
        return changed;
    }

    private static Night? Begin(NightLog log, DateTimeOffset now, int from, int to)
    {
        if (!Bedtime.IsIt(now.DateTime, from, to)) return null;
        var day = now.Date;
        if (now.Hour * 60 + now.Minute < from) day = day.AddDays(-1);
        var date = DateOnly.FromDateTime(day);
        if (log.Closed is { } closed && closed.DayNumber - date.DayNumber is >= 0 and <= 7) return null;
        var start = new DateTimeOffset(day.AddMinutes(from), now.Offset).UtcDateTime;
        return new Night { Date = date, StartUtc = start, EndUtc = start.AddMinutes((to - from + 24 * 60) % (24 * 60)), LastInputUtc = start };
    }

    private static void Close(NightLog log, Night night)
    {
        log.Closed = night.Date;
        if (!night.Present) return;
        var allNight = !night.Broken && night.EndUtc - night.LastInputUtc < Break && night.EndUtc - night.StartUtc >= Break;
        if (allNight) log.AllNighters++;
        else if (night.Used >= LateAfter) log.Late++;
        else return;
        log.LastOn = night.Date;
        var counted = log.Counted ??= new();
        if (counted.Count >= PetMergeFacts.MostFacts) counted.Remove(counted.Keys.Min());
        counted[night.Date] = allNight;
    }

    private static Night? Running(NightLog log, DateTime utc) => log.Open is { } night && utc < night.EndUtc ? night : null;

    public static bool NagDue(NightLog log, DateTime utc)
        => Running(log, utc) is { Muted: false } night && night.Unbroken >= (night.Nags == 0 ? NagAfter[0] : night.NagAt);

    /// <summary>The reminder was given.</summary>
    public static void Nagged(NightLog log)
    {
        if (log.Open is { } night) night.NagAt = night.Unbroken + NagAfter[Math.Min(++night.Nags, NagAfter.Length - 1)];
    }

    public static bool CanMute(NightLog log, DateTime utc) => Running(log, utc) is { Muted: false };
    /// <summary>No more reminders tonight.</summary>
    public static void Mute(NightLog log) { if (log.Open is { } night) night.Muted = true; }
}
