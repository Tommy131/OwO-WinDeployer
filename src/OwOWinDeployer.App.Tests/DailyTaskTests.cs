using System.IO;
using System.Text.Json;
using System.Text.RegularExpressions;
using OwOWinDeployer.App.Services.Infra;
using OwOWinDeployer.App.Services.Pets;
using Xunit;

namespace OwOWinDeployer.App.Tests;

// The reports go through one static event.
[CollectionDefinition("DailyTasks", DisableParallelization = true)]
public sealed class DailyTasksCollection;

[Collection("DailyTasks")]
public sealed class DailyTaskTests : IDisposable
{
    private static readonly DateTime Noon = new(2026, 3, 10, 12, 0, 0, DateTimeKind.Local);
    private readonly string _folder = Path.Combine(Path.GetTempPath(), "owo-tasks-" + Guid.NewGuid().ToString("N"));
    private readonly List<DailyTasks> _made = new();
    private DateTime _now = Noon;
    private bool _petThere = true;
    private TaskFacts _facts = new(_ => true, 0, 0, 1, true);

    public void Dispose()
    {
        _made.ForEach(t => t.Dispose());
        if (Directory.Exists(_folder)) Directory.Delete(_folder, true);
    }

    private static PetDesign Cat => PetLibrary.Get("cat");
    private string Save => Path.Combine(_folder, "pet-care.json");

    private (PetCare Care, DailyTasks Tasks, List<string> Said) Start(string? file = null, int seed = 1)
    {
        var care = new PetCare(file, new Random(1));
        var tasks = new DailyTasks(care, () => _petThere ? Cat : null, () => _facts, () => _now, new Random(seed));
        var said = new List<string>();
        tasks.Cheered += said.Add;
        _made.Add(tasks);
        return (care, tasks, said);
    }

    private static int Snacks_(PetCare care) => Cat.Menu.Sum(s => care.Left("cat", s));
    private static List<AppEvent> Events(DailyTasks tasks) => tasks.Today().Select(t => t.Task.Event).ToList();

    private static DailyTask Of(AppEvent e) => DailyTask.All.Single(t => t.Event == e);

    [Fact]
    public void ThreeDifferentTasks_ThatStayForTheDay()
    {
        var (_, tasks, _) = Start();
        var first = Events(tasks);
        Assert.Equal(3, first.Distinct().Count());
        _now = Noon.Date.AddHours(23.99);
        Assert.Equal(first, Events(tasks));
    }

    [Fact]
    public void OnlyWhatCanBeDone()
    {
        var all = new TaskFacts(_ => true, 0, 0, 2, true);
        Assert.All(DailyTask.All, t => Assert.True(all.CanDo(t)));
        Assert.All(DailyTask.All, t => Assert.False((all with { PageShown = _ => false }).CanDo(t)));
        Assert.False((all with { QuickEntries = 1 }).CanDo(Of(AppEvent.QuickEntryAdded)));
        Assert.False((all with { QuotaAccounts = 1 }).CanDo(Of(AppEvent.QuotaSetUp)));
        Assert.False((all with { Updatable = 0 }).CanDo(Of(AppEvent.ProgramUpdated)));
        Assert.Null((all with { Updatable = 0, UpdatesChecked = false }).CanDo(Of(AppEvent.ProgramUpdated)));
    }

    [Fact]
    public void HiddenPages_AreNotOffered_AndFewerThanThreeShowFewer()
    {
        var (_, tasks, _) = Start();
        _facts = _facts with { PageShown = key => key is "nav.about" or "nav.backup" };
        Assert.Equal(new[] { AppEvent.AboutOpened, AppEvent.BackupMade }, Events(tasks).Order());
        _facts = _facts with { PageShown = _ => false };
        Assert.Empty(Events(tasks));
    }

    [Fact]
    public void ATaskThatBecomesImpossible_IsReplaced_ButNotWhileUnknown()
    {
        _facts = _facts with { PageShown = key => key is "nav.installCenter" or "nav.about" };
        var (care, tasks, _) = Start();
        Assert.Contains(AppEvent.ProgramUpdated, Events(tasks));

        _facts = new(_ => true, 0, 0, 0, false);   // after a restart, before the update check
        Assert.Contains(AppEvent.ProgramUpdated, Events(tasks));

        _facts = _facts with { UpdatesChecked = true };
        var after = Events(tasks);
        Assert.DoesNotContain(AppEvent.ProgramUpdated, after);
        Assert.Equal(3, after.Count);
        Assert.Empty(care.Household.Tasks!.Done);
    }

    [Fact]
    public void TheActionItself_CompletesTheTask_AlthoughItIsNoLongerPossible()
    {
        _facts = _facts with { PageShown = key => key is "nav.launcher" };
        var (care, tasks, said) = Start();
        tasks.Today();
        var before = Snacks_(care);

        _facts = _facts with { QuickEntries = 1 };
        AppEvents.Report(AppEvent.QuickEntryAdded);

        Assert.True(Assert.Single(tasks.Today()).IsDone);
        Assert.Equal(before + 1, Snacks_(care));
        Assert.Equal(new[] { "pets.task.reward" }, said);
    }

    [Fact]
    public void ADoubleEvent_AndAnEventThatIsNoTask_GiveNothingMore()
    {
        _facts = _facts with { PageShown = key => key is "nav.about" };
        var (care, tasks, said) = Start();
        var before = Snacks_(care);
        AppEvents.Report(AppEvent.AboutOpened);   // nobody looked at the tasks yet today
        AppEvents.Report(AppEvent.AboutOpened);
        AppEvents.Report(AppEvent.BackupMade);
        Assert.Equal(before + 1, Snacks_(care));
        Assert.Single(said);
    }

    [Fact]
    public void AFullPantry_StillDoesTheTask()
    {
        var (care, tasks, said) = Start();
        foreach (var snack in Cat.Menu) care.Of("cat").Pantry[snack] = PetCare.MostSnacks;
        var task = tasks.Today()[0].Task;
        AppEvents.Report(task.Event);
        Assert.True(tasks.Today().Single(t => t.Task == task).IsDone);
        Assert.Equal(new[] { "pets.task.rewardFull" }, said);
        Assert.All(Cat.Menu, s => Assert.Equal(PetCare.MostSnacks, care.Left("cat", s)));
    }

    [Fact]
    public void ANewDay_BringsNewTasks_WithoutPenalty()
    {
        var (care, tasks, _) = Start();
        AppEvents.Report(tasks.Today()[0].Task.Event);
        var bond = care.Of("cat").Bond;
        _now = Noon.AddDays(5);
        Assert.All(tasks.Today(), t => Assert.False(t.IsDone));
        Assert.Equal(3, tasks.Today().Count);
        Assert.Equal(bond, care.Of("cat").Bond);
    }

    [Fact]
    public void ARestart_KeepsTasksAndWhatIsDone()
    {
        var (_, tasks, _) = Start(Save);
        AppEvents.Report(tasks.Today()[1].Task.Event);
        var before = tasks.Today().ToList();
        tasks.Dispose();

        var (care, again, said) = Start(Save, seed: 99);
        Assert.Equal(before, again.Today());
        var pantry = Snacks_(care);
        AppEvents.Report(before[1].Task.Event);
        Assert.Equal(pantry, Snacks_(care));
        Assert.Empty(said);
    }

    [Theory]
    [InlineData(-3)]
    [InlineData(1)]
    public void TheClock_SetBackOrForwardAndBack_RewardsNothingTwice(int days)
    {
        var (_, tasks, said) = Start();
        var event_ = tasks.Today()[0].Task.Event;
        AppEvents.Report(event_);
        _now = Noon.AddDays(days);
        AppEvents.Report(event_);
        var set = Events(tasks);
        var rewards = said.Count;

        _now = Noon;
        Assert.Equal(set, Events(tasks));
        AppEvents.Report(event_);
        _now = Noon.AddDays(days);
        AppEvents.Report(event_);
        Assert.Equal(rewards, said.Count);
    }

    [Fact]
    public void WithoutAPet_ThereAreNoTasks_AndNothingIsSaid()
    {
        var (care, tasks, said) = Start();
        _petThere = false;
        Assert.False(tasks.IsActive);
        Assert.Empty(tasks.Today());
        AppEvents.Report(AppEvent.AboutOpened);
        Assert.Empty(said);
        Assert.Null(care.Household.Tasks);
    }

    [Fact]
    public void UnknownFieldsInTheSave_Survive()
    {
        Directory.CreateDirectory(_folder);
        File.WriteAllText(Save, """{"Format":1,"Pets":{},"Tasks":{"Day":"2026-03-10","Later":7}}""");
        var (care, tasks, _) = Start(Save);
        Assert.Equal(3, tasks.Today().Count);
        Assert.Null(care.Household.Trouble);
        using var saved = JsonDocument.Parse(File.ReadAllText(Save));
        Assert.Equal(7, saved.RootElement.GetProperty("Tasks").GetProperty("Later").GetInt32());
    }

    [Fact]
    public void EveryTask_HasItsTexts_AndItsPage()
    {
        Assert.Equal(Enum.GetValues<AppEvent>(), DailyTask.All.Select(t => t.Event));
        var shell = File.ReadAllText(Path.Combine(SourceTree.App, "ViewModels", "MainViewModel.cs"));
        Assert.All(DailyTask.All, t => Assert.Matches($"pageKey: \"{Regex.Escape(t.PageKey)}\"", shell));
        foreach (var language in new[] { "en", "zh", "de" })
        {
            using var texts = JsonDocument.Parse(File.ReadAllText(Path.Combine(SourceTree.Core, "I18n", "Resources", language, "pets.json")));
            Assert.All(DailyTask.All, t => Assert.NotEqual("", texts.RootElement.GetProperty(t.TextKey).GetString()));
        }
    }

    /// <summary>A task that nobody reports could never be done.</summary>
    [Fact]
    public void EveryTask_IsReportedSomewhere()
    {
        var sources = string.Concat(SourceTree.Files(SourceTree.App, "*.cs").Select(File.ReadAllText));
        Assert.All(Enum.GetNames<AppEvent>(), name => Assert.Contains($"AppEvents.Report(AppEvent.{name})", sources));
    }
}
