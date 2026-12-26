namespace OwOWinDeployer.App.Services.Infra;

/// <summary>Something the user did that somebody else may care about. The names are saved with the daily tasks of the pet.</summary>
public enum AppEvent { QuickEntryAdded, ProgramUpdated, TypingTestFinished, QuotaSetUp, OverviewOpened, AboutOpened, BackupMade, DiskCleaned }

/// <summary>Where pages say what happened, only after it really did. They do not know who listens.</summary>
public static class AppEvents
{
    public static event Action<AppEvent>? Reported;

    /// <summary>Call on the thread of the UI.</summary>
    public static void Report(AppEvent what) => Reported?.Invoke(what);
}
