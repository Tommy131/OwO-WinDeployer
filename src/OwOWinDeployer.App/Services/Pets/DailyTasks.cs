using System.Text.Json;
using System.Text.Json.Serialization;

namespace OwOWinDeployer.App.Services.Pets;

/// <summary>A thing to do: the event that completes it, the page it leads to and its symbol.</summary>
public sealed record DailyTask(AppEvent Event, string PageKey, string Glyph)
{
    public string TextKey => "pets.task." + char.ToLowerInvariant(Event.ToString()[0]) + Event.ToString()[1..];

    public static readonly IReadOnlyList<DailyTask> All = new DailyTask[]
    {
        new(AppEvent.QuickEntryAdded, "nav.launcher", "\uE710"),
        new(AppEvent.ProgramUpdated, "nav.installCenter", "\uE895"),
        new(AppEvent.TypingTestFinished, "nav.typingTest", "\uE765"),
        new(AppEvent.QuotaSetUp, "nav.quota", "\uEC4A"),
        new(AppEvent.OverviewOpened, "nav.systemOverview", "\uE7F4"),
        new(AppEvent.AboutOpened, "nav.about", "\uE946"),
        new(AppEvent.BackupMade, "nav.backup", "\uE777"),
        new(AppEvent.DiskCleaned, "nav.diskClean", "\uE74D"),
    };
}

/// <summary>What the app knows about what can be done right now.</summary>
/// <param name="PageShown">Whether the usage level and the system show this page.</param>
/// <param name="UpdatesChecked">Until the check has run, nothing is known about updates.</param>
public sealed record TaskFacts(Func<string, bool> PageShown, int QuickEntries, int QuotaAccounts, int Updatable, bool UpdatesChecked)
{
    /// <returns>Null while it is not known yet.</returns>
    public bool? CanDo(DailyTask task) => !PageShown(task.PageKey) ? false : task.Event switch
    {
        AppEvent.QuickEntryAdded => QuickEntries == 0,
        AppEvent.QuotaSetUp => QuotaAccounts == 0,
        AppEvent.ProgramUpdated => Updatable > 0 ? true : UpdatesChecked ? false : null,
        _ => true,
    };
}

/// <summary>The tasks of one day, as saved with the pets. The names are those of <see cref="AppEvent"/>.</summary>
public sealed class DailyTaskState
{
    public DateOnly Day { get; set; }
    public List<string> Offered { get; set; } = new();
    public List<string> Done { get; set; } = new();
    /// <inheritdoc cref="PetRecord.More" />
    [JsonExtensionData] public Dictionary<string, JsonElement>? More { get; set; }
}

/// <summary>Three things to do a day, each worth a snack for the pet on the desktop. Nothing is lost by leaving them.</summary>
public sealed class DailyTasks : IDisposable
{
    public const int ADay = 3;

    private readonly PetCare _care;
    private readonly Func<PetDesign?> _pet;
    private readonly Func<TaskFacts> _facts;
    private readonly Func<DateTime> _now;
    private readonly Random _random;

    /// <param name="pet">The pet on the desktop, null when there is none or pets are switched off.</param>
    /// <param name="now">Local time.</param>
    public DailyTasks(PetCare care, Func<PetDesign?> pet, Func<TaskFacts> facts, Func<DateTime>? now = null, Random? random = null)
    {
        (_care, _pet, _facts, _now, _random) = (care, pet, facts, now ?? (() => DateTime.Now), random ?? new Random());
        AppEvents.Reported += Complete;
    }

    public void Dispose() => AppEvents.Reported -= Complete;

    /// <summary>The key of the line the pet says about a task that was just done.</summary>
    public event Action<string>? Cheered;

    public bool IsActive => _pet() != null && !_care.IsWaiting && _care.CanCare;

    /// <summary>Today's tasks, chosen or put right on the way; empty without a pet.</summary>
    public IReadOnlyList<(DailyTask Task, bool IsDone)> Today()
    {
        if (!IsActive) return Array.Empty<(DailyTask, bool)>();
        var state = State;
        if (Arrange(state)) _care.Keep(_now().ToUniversalTime());
        return state.Offered.Select(name => DailyTask.All.FirstOrDefault(t => t.Event.ToString() == name)).OfType<DailyTask>()
            .Select(t => (t, state.Done.Contains(t.Event.ToString()))).ToList();
    }

    private DailyTaskState State => _care.Household.Tasks ??= new();

    internal static IReadOnlyList<(DailyTask Task, bool IsDone)> SavedToday(DailyTaskState? state) =>
        state == null ? [] : state.Offered.Select(name => DailyTask.All.FirstOrDefault(t => t.Event.ToString() == name))
            .OfType<DailyTask>().Select(task => (task, state.Done.Contains(task.Event.ToString()))).ToList();

    private void Complete(AppEvent what)
    {
        if (_pet() is not { } pet || _care.IsWaiting || !_care.CanCare) return;
        var state = State;
        // The set of today stays as it is until the task is marked: what was just set up is no longer possible.
        if (DateOnly.FromDateTime(_now()) > state.Day) Arrange(state);
        var name = what.ToString();
        if (!state.Offered.Contains(name) || state.Done.Contains(name)) return;
        state.Done.Add(name);
        Arrange(state);
        var snack = _care.EarnTask(pet, _now().ToUniversalTime(), state.Day, name);
        Cheered?.Invoke(snack == null ? "pets.task.rewardFull" : "pets.task.reward");
    }

    /// <returns>Whether anything changed.</returns>
    private bool Arrange(DailyTaskState state)
    {
        var changed = false;
        var today = DateOnly.FromDateTime(_now());
        // Only forwards: a clock that was set back brings no second set for a day.
        if (today > state.Day)
        {
            state.Day = today;
            state.Offered.Clear();
            state.Done.Clear();
            changed = true;
        }
        var facts = _facts();
        changed |= state.Offered.RemoveAll(name => !state.Done.Contains(name)
            && DailyTask.All.FirstOrDefault(t => t.Event.ToString() == name) is { } task && facts.CanDo(task) == false) > 0;
        while (state.Offered.Count < ADay)
        {
            var open = DailyTask.All.Where(t => !state.Offered.Contains(t.Event.ToString()) && facts.CanDo(t) == true).ToList();
            if (open.Count == 0) break;
            state.Offered.Add(open[_random.Next(open.Count)].Event.ToString());
            changed = true;
        }
        return changed;
    }
}
