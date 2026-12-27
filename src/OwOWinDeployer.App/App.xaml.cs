using System.Diagnostics;
using System.Globalization;
using System.IO;
using System.Threading;
using System.Windows;
using System.Windows.Threading;
using OwOWinDeployer.App.Services;
using OwOWinDeployer.Core;
using OwOWinDeployer.Core.Backup;
using OwOWinDeployer.Core.Config;
using OwOWinDeployer.Core.Engine;
using OwOWinDeployer.Core.Engine.Installers;
using OwOWinDeployer.Core.I18n;

namespace OwOWinDeployer.App;

public partial class App : Application
{
    // Single-instance guard. Names live in the per-session (Local) namespace, so the app is limited to one
    // instance per logged-in user. The mutex detects a running instance; the event lets a second launch ask
    // the first one to surface its window (important since it can be minimized to the tray).
    private const string InstanceMutexName = @"Local\OwO.WinDeployer.SingleInstance.{8F3A6C21-4D7E-4B9A-9C2F-1E5A7D0B3F44}";
    private const string ActivateEventName = @"Local\OwO.WinDeployer.Activate.{8F3A6C21-4D7E-4B9A-9C2F-1E5A7D0B3F44}";
    /// <summary>Passed to the elevated process so it waits for this instance to drop the single-instance mutex.</summary>
    public const string ElevatedRestartSwitch = "--elevated-restart";
    private Mutex? _instanceMutex;
    private EventWaitHandle? _activateEvent;
    private bool _isPrimary;

    protected override void OnStartup(StartupEventArgs e)
    {
        Behaviors.TouchInput.Register();

        // Headless capture (used by the scheduled-export Task Scheduler job): capture configs and exit, WITHOUT
        // the single-instance guard (it must run even while the GUI is open) and without showing a window.
        if (e.Args.Length >= 1 && e.Args[0] == "--capture")
        {
            RunHeadlessCapture(e.Args.Length >= 2 ? e.Args[1] : null);
            Shutdown();
            return;
        }

        // One elevated hosts write on behalf of the running app (see HostsElevatedWriter). No window, and it must
        // skip the single-instance guard because the app that asked for it is still open.
        if (e.Args.Length >= 1 && e.Args[0] == HostsElevatedWriter.Switch)
        {
            Shutdown(HostsElevatedWriter.RunElevated(e.Args));
            return;
        }

        // Managed mode: set it up (one elevated run), or run as the agent. Neither shares the app's instance.
        if (e.Args.Length >= 2 && e.Args[0] == FleetSetup.EnableSwitch)
        {
            Shutdown(FleetSetup.Enable(e.Args[1]));
            return;
        }
        if (e.Args.Length >= 1 && e.Args[0] == FleetSetup.AgentSwitch)
        {
            StartFleetAgent(e);
            return;
        }

        // Only the first instance proceeds. A duplicate launch signals the running instance to come to the
        // foreground, then shuts itself down before creating any window.
        var elevatedHandoff = e.Args.Any(a => string.Equals(a, ElevatedRestartSwitch, StringComparison.OrdinalIgnoreCase));
        if (!AcquireInstanceMutex(elevatedHandoff))
        {
            if (!elevatedHandoff)
                try { EventWaitHandle.OpenExisting(ActivateEventName).Set(); }
                catch { /* primary may be exiting; nothing to surface */ }
            Shutdown();
            return;
        }

        // Catch unhandled exceptions so a single page/feature fault logs an error and keeps the app alive,
        // instead of crashing the whole window to the desktop. The full stack is written to crash.log.
        DispatcherUnhandledException += OnDispatcherUnhandledException;
        AppDomain.CurrentDomain.UnhandledException += (_, ex) => LogCrash("AppDomain", ex.ExceptionObject as Exception);
        System.Threading.Tasks.TaskScheduler.UnobservedTaskException += (_, ex) => { LogCrash("Task", ex.Exception); ex.SetObserved(); };

        // One-time data-location migration: legacy %LOCALAPPDATA%\OwOWinDeployer → portable <exe>\data. MUST run
        // before AppUserModel.Configure() / SettingsStore.Load() below write into the portable folder (which
        // would make the "data is empty" check false), and before any log opens the legacy files. Prompt the
        // user, migrate while nothing has the old files open, then close so they reopen against the new path.
        if (AppPaths.HasLegacyToMigrate() && !TryMigrateDataLocation()) { Shutdown(); return; }

        // A restore of the app's own data waits for this moment: nothing has read the files yet.
        var restored = PetBundle.RecoverAtStart(AppPaths.DataRoot) ? PendingRestore.ApplyAtStart(AppPaths.DataRoot) : null;

        // Set a stable AppUserModelID first, so tray balloons (shown as toasts on Win10/11) are attributed to
        // "OwO! Win Deployer" rather than an auto-generated "NotifyIconGeneratedAumid_…" id.
        AppUserModel.Configure();
        var settings = SettingsStore.Load();
        if (UsageLevels.FromEarlierVersion(settings) is { } level) { settings.UsageLevel = UsageLevels.Key(level); SettingsStore.Save(settings); }

        // Language: saved choice wins; on first run follow the Windows UI language (de/zh, else en),
        // then persist it. Seed the S.* string resources BEFORE base.OnStartup creates MainWindow,
        // so every {DynamicResource S.*} resolves on first layout.
        var lang = settings.Language ?? Lang.FromCulture(CultureInfo.CurrentUICulture);
        if (settings.Language is null) { settings.Language = lang; SettingsStore.Save(settings); }
        Localizer.SetLanguage(lang);
        DisplayCulture.Follow();
        LocalizationManager.Apply();

        ThemeManager.Apply(ThemeManager.Parse(settings.Theme), Skin.Parse(settings.UiStyle));

        // Route downloads through the saved proxy (no-op / system default when disabled).
        OwOWinDeployer.Core.Net.HttpProxy.Apply(settings.ProxyEnabled, settings.ProxyUrl);

        // Start the background hardware-temperature watchdog (no-op unless enabled in settings).
        TempMonitor.Configure(TempMonitorConfig.From(settings));

        AuditLog.App($"应用启动 · 语言 {lang} · 主题 {settings.Theme ?? "system"} · 界面 {Skin.Key(ThemeManager.Style)}");
        base.OnStartup(e);

        // Listen for later launches asking us to surface, then create the main window ourselves
        // (App.xaml has no StartupUri — see the comment there).
        _activateEvent = new EventWaitHandle(false, EventResetMode.AutoReset, ActivateEventName);
        StartActivationListener();
        MainWindow = new MainWindow();
        MainWindow.Show();
        if (restored is { Ok: false })
            Dialogs.Show(Localizer.Format("backup.pending.failed", restored.Problem), Localizer.T("backup.title"), MessageBoxButton.OK, MessageBoxImage.Warning);
    }

    private TrayIcon? _agentTray;

    /// <summary>The managed computer's resident process: a tray icon and a small status window, nothing else.</summary>
    private void StartFleetAgent(StartupEventArgs e)
    {
        var settings = SettingsStore.Load();
        Localizer.SetLanguage(settings.Language ?? Lang.FromCulture(CultureInfo.CurrentUICulture));
        DisplayCulture.Follow();
        LocalizationManager.Apply();
        ThemeManager.Apply(ThemeManager.Parse(settings.Theme), Skin.Parse(settings.UiStyle));

        // Never run elevated from a folder that ordinary programs can write to.
        if (!FleetSetup.IsProtectedInstall())
        {
            MessageBox.Show(Localizer.T("fleet.agent.notProtected"), Localizer.T("fleet.agent.title"),
                MessageBoxButton.OK, MessageBoxImage.Warning);
            Shutdown(1);
            return;
        }
        _instanceMutex = new Mutex(initiallyOwned: true, FleetSetup.AgentMutex, out var first);
        if (!first) { Shutdown(); return; }
        _isPrimary = true;

        DispatcherUnhandledException += OnDispatcherUnhandledException;
        FleetSetup.HardenEnvironment();
        ShutdownMode = ShutdownMode.OnExplicitShutdown;
        base.OnStartup(e);

        var window = new FleetAgentWindow();
        MainWindow = window;
        void Show() { window.Show(); window.WindowState = WindowState.Normal; window.Activate(); }
        _agentTray = new TrayIcon(Localizer.T("fleet.agent.title"), Show, () => { _agentTray?.Dispose(); Shutdown(); });
        _agentTray.Show(hint: false);
        if (!window.Model.IsPaired) Show();
    }

    // Background thread that wakes whenever another instance signals the activation event, then asks the
    // main window to come to the foreground on the UI thread.
    private void StartActivationListener()
    {
        var thread = new Thread(() =>
        {
            var handle = _activateEvent;
            while (handle is not null)
            {
                try { handle.WaitOne(); }
                catch { break; }
                try { Dispatcher.BeginInvoke(() => (MainWindow as MainWindow)?.SurfaceFromOtherInstance()); }
                catch { /* shutting down */ }
            }
        })
        { IsBackground = true, Name = "SingleInstanceActivate" };
        thread.Start();
    }

    /// <summary>The scheduled backup: the choices saved by the backup page, never with secrets. No UI.</summary>
    private static void RunHeadlessCapture(string? repoRootArg)
    {
        var log = Path.Combine(SettingsStore.Folder, "capture.log");
        void W(string m) { try { Directory.CreateDirectory(SettingsStore.Folder); File.AppendAllText(log, $"{DateTime.Now:O} {m}\n"); } catch { } }
        try
        {
            var catalogDir = repoRootArg is { Length: > 0 } && File.Exists(Path.Combine(repoRootArg, "catalog", "catalog.json"))
                ? Path.Combine(repoRootArg, "catalog")
                : CatalogLoader.FindCatalogDir(AppContext.BaseDirectory)
                  ?? CatalogLoader.FindCatalogDir(Directory.GetCurrentDirectory());
            if (catalogDir is null) { W("backup skipped: catalog not found"); return; }

            var cat = CatalogLoader.Load(Path.Combine(catalogDir, "catalog.json"));
            var vars = new Dictionary<string, string>(cat.PathVars, StringComparer.OrdinalIgnoreCase);
            if (SettingsStore.Load().DevRoot is { Length: > 0 } devRoot) vars["DevRoot"] = devRoot;
            var pr = new PathResolver(vars);
            var tokens = PathTokens.ForMachine(pr, AppPaths.DataRoot);
            var settings = BackupSettings.Load(BackupViewModel.SettingsFile);
            var sources = BackupRunner.Scan(RecipeList.Load(catalogDir), settings.Custom, tokens);
            sources.InsertRange(0, AppData.Scan(AppPaths.DataRoot));
            var report = BackupRunner.RunAsync(settings, sources, tokens, cat, pr, includeSecrets: false, automatic: true)
                .GetAwaiter().GetResult();
            W($"backup done: {report.Manifest.Files.Count} files, {report.Skipped.Count} skipped, {report.File}");
        }
        catch (Exception ex) { W("backup error: " + ex.Message); }
    }

    /// <summary>Prompt for and perform the one-time data-location migration (legacy %LOCALAPPDATA%\OwOWinDeployer →
    /// portable &lt;exe&gt;\data). Returns false ONLY when the app should shut down afterward — a successful
    /// migration, so the user reopens against the new location. Returns true to keep starting normally (the
    /// user cancelled, or the copy failed and we proceed with the new folder).</summary>
    private static bool TryMigrateDataLocation()
    {
        // The saved language lives in the not-yet-migrated legacy settings, so prompt in the system UI language.
        Localizer.SetLanguage(Lang.FromCulture(CultureInfo.CurrentUICulture));
        LocalizationManager.Apply();

        if (MessageBox.Show(
                Localizer.Format("migrate.body", AppPaths.LegacyDir, AppPaths.DataRoot),
                Localizer.T("migrate.title"), MessageBoxButton.OKCancel, MessageBoxImage.Information)
            != MessageBoxResult.OK)
            return true;   // user declined — start fresh in the new folder; ask again next launch

        var (ok, warning) = AppPaths.MigrateFromLegacy();
        if (!ok)
        {
            MessageBox.Show(Localizer.Format("migrate.fail", warning ?? ""),
                Localizer.T("migrate.title"), MessageBoxButton.OK, MessageBoxImage.Warning);
            return true;   // copy failed — proceed with whatever made it over
        }

        var doneMsg = warning is null
            ? Localizer.Format("migrate.ok", AppPaths.DataRoot)
            : Localizer.Format("migrate.okLeftover", AppPaths.DataRoot, warning);
        MessageBox.Show(doneMsg, Localizer.T("migrate.title"), MessageBoxButton.OK, MessageBoxImage.Information);
        return false;   // migrated — shut down so the user reopens against the new location
    }

    private void OnDispatcherUnhandledException(object sender, DispatcherUnhandledExceptionEventArgs e)
    {
        LogCrash("UI", e.Exception);
        MessageBox.Show(
            Localizer.Format("crash.dialogBody", e.Exception.Message, e.Exception.GetType().FullName),
            Localizer.T("crash.dialogTitle"), MessageBoxButton.OK, MessageBoxImage.Error);
        e.Handled = true;   // keep the app alive
    }

    private static void LogCrash(string source, Exception? ex)
    {
        if (ex == null) return;
        try { AuditLog.App($"未处理异常[{source}]：{ex.GetType().Name}: {ex.Message}"); } catch { }
        try
        {
            Directory.CreateDirectory(SettingsStore.Folder);
            File.AppendAllText(Path.Combine(SettingsStore.Folder, "crash.log"), $"==== {DateTime.Now:O} [{source}] ====\n{ex}\n\n");
        }
        catch { /* best effort */ }
    }

    /// <summary>Start an elevated copy and exit this one. The new process waits until this instance releases
        /// the single-instance mutex; shutting down first made the elevated copy see a live instance and quit.</summary>
    public static void RelaunchElevated(string? pageKey = null)
    {
        if (!string.IsNullOrEmpty(pageKey)) SettingsStore.SetLastPage(pageKey);
        var exe = Environment.ProcessPath;
        if (string.IsNullOrEmpty(exe)) return;
        var app = Current as App;
        try
        {
            var started = Process.Start(new ProcessStartInfo(exe, ElevatedRestartSwitch)
            {
                UseShellExecute = true,
                Verb = "runas",
            });
            if (started == null) return;
        }
        catch (System.ComponentModel.Win32Exception) { return; /* user declined UAC */ }
        catch { return; }
        app?.ReleaseInstanceGuard();
        Current?.Shutdown();
    }

    private bool AcquireInstanceMutex(bool waitForHandoff)
    {
        if (!waitForHandoff)
        {
            _instanceMutex = new Mutex(initiallyOwned: true, InstanceMutexName, out _isPrimary);
            return _isPrimary;
        }

        // The outgoing process releases the mutex after Process.Start returns, which is after this
        // process has already entered startup. Wait instead of treating that as a second instance.
        _instanceMutex = new Mutex(initiallyOwned: false, InstanceMutexName);
        for (var i = 0; i < 40; i++)
        {
            try
            {
                if (_instanceMutex.WaitOne(500)) { _isPrimary = true; return true; }
            }
            catch (AbandonedMutexException) { _isPrimary = true; return true; }
        }
        return false;
    }

    private void ReleaseInstanceGuard()
    {
        _isPrimary = false;
        try { _instanceMutex?.ReleaseMutex(); } catch { /* already released, or this process never owned it */ }
    }

    protected override void OnExit(ExitEventArgs e)
    {
        if (_isPrimary)
        {
            TempMonitor.Stop();
            AuditLog.App("应用退出");
            try { _instanceMutex?.ReleaseMutex(); } catch { /* not owned */ }
        }
        _activateEvent?.Dispose();
        _instanceMutex?.Dispose();
        base.OnExit(e);
    }
}
