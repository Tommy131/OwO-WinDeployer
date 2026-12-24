using System.Diagnostics;
using System.IO;
using System.Security.Principal;
using OwOWinDeployer.Core;
using OwOWinDeployer.Core.Util;

namespace OwOWinDeployer.App.Services.Fleet;

/// <summary>Turns managed mode on and off. The agent runs elevated, so it must not run from the portable
/// folder: any ordinary program could swap a file there and be run as administrator. Enabling copies the app
/// under Program Files and starts it from there with a logon task.</summary>
public static class FleetSetup
{
    public const string AgentSwitch = "--agent";
    public const string EnableSwitch = "--fleet-enable";
    public const string AgentMutex = "OwOWinDeployer.FleetAgent";
    private const string TaskName = "OwOWinDeployer-FleetAgent";
    private const int MaxFiles = 3000;
    private const long MaxBytes = 1024L * 1024 * 1024;

    public enum Result { Ok = 0, NotAdmin = 1, OtherAccount = 2, NoCatalog = 3, Failed = 4, Declined = 5 }

    public static string InstallDir => Path.Combine(
        Environment.GetFolderPath(Environment.SpecialFolder.ProgramFiles), "OwOWinDeployer", "Agent");

    public static bool IsProtectedInstall() => AppInfo.IsAdministrator
        && FleetPolicy.Within(AppContext.BaseDirectory, Environment.GetFolderPath(Environment.SpecialFolder.ProgramFiles));

    /// <summary>From the ordinary app: ask for administrator rights once and wait for the outcome.</summary>
    public static async Task<Result> RequestEnableAsync()
    {
        using var me = WindowsIdentity.GetCurrent();
        try
        {
            using var p = Process.Start(new ProcessStartInfo(Environment.ProcessPath!, $"{EnableSwitch} {me.User!.Value}")
            {
                UseShellExecute = true,
                Verb = "runas",
            });
            if (p == null) return Result.Failed;
            await p.WaitForExitAsync();
            return (Result)p.ExitCode;
        }
        catch (System.ComponentModel.Win32Exception) { return Result.Declined; }   // the UAC prompt was refused
    }

    /// <summary>The elevated half.</summary>
    /// <param name="requester">SID of the account that asked: software installs into the account the agent
    /// runs as, so it must be the person's own, not another administrator's.</param>
    public static int Enable(string requester)
    {
        try
        {
            if (!AppInfo.IsAdministrator) return (int)Result.NotAdmin;
            using var me = WindowsIdentity.GetCurrent();
            if (me.User!.Value != requester) return (int)Result.OtherAccount;
            var catalog = CatalogLoader.FindCatalogDir(AppContext.BaseDirectory);
            if (catalog == null) return (int)Result.NoCatalog;

            PowerShell($"Stop-ScheduledTask -TaskName '{TaskName}' -ErrorAction SilentlyContinue; Start-Sleep -Seconds 2");
            var target = InstallDir;
            if (!FleetPolicy.Within(AppContext.BaseDirectory, target))
            {
                CopyApp(AppContext.BaseDirectory, Environment.ProcessPath!, target);
                CopyTree(catalog, Path.Combine(target, "catalog"), new Budget());
            }
            var exe = Q(Path.Combine(target, Path.GetFileName(Environment.ProcessPath!)));
            var user = Q(me.Name);
            var ok = PowerShell(
                "$ErrorActionPreference='Stop'; " +
                $"$a = New-ScheduledTaskAction -Execute '{exe}' -Argument '{AgentSwitch}' -WorkingDirectory '{Q(target)}'; " +
                $"$t = New-ScheduledTaskTrigger -AtLogOn -User '{user}'; " +
                $"$p = New-ScheduledTaskPrincipal -UserId '{user}' -LogonType Interactive -RunLevel Highest; " +
                "$s = New-ScheduledTaskSettingsSet -ExecutionTimeLimit (New-TimeSpan) -AllowStartIfOnBatteries " +
                "-DontStopIfGoingOnBatteries -RestartCount 3 -RestartInterval (New-TimeSpan -Minutes 1); " +
                $"Register-ScheduledTask -TaskName '{TaskName}' -Action $a -Trigger $t -Principal $p -Settings $s -Force | Out-Null; " +
                $"Start-ScheduledTask -TaskName '{TaskName}'");
            return (int)(ok ? Result.Ok : Result.Failed);
        }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException or InvalidOperationException
                                       or System.ComponentModel.Win32Exception)
        {
            AuditLog.Error("开启受管模式失败：" + ex.Message);
            return (int)Result.Failed;
        }
    }

    /// <summary>From the agent: remove the logon task and everything it remembered. The program files stay
    /// (they can't delete themselves while running) and are only writable by administrators.</summary>
    public static void Disable(string stateDir)
    {
        PowerShell($"Unregister-ScheduledTask -TaskName '{TaskName}' -Confirm:$false -ErrorAction SilentlyContinue");
        try { Directory.Delete(stateDir, true); } catch (IOException) { } catch (UnauthorizedAccessException) { }
    }

    /// <summary>Keep the elevated agent from running programs or modules out of folders a user can write to:
    /// winget is taken from its protected package folder, not from the per-user alias on PATH.</summary>
    public static void HardenEnvironment()
    {
        Environment.SetEnvironmentVariable("PSModulePath",
            Path.Combine(Environment.SystemDirectory, "WindowsPowerShell", "v1.0", "Modules"));
        var machine = Environment.GetEnvironmentVariable("Path", EnvironmentVariableTarget.Machine) ?? Environment.SystemDirectory;
        Environment.SetEnvironmentVariable("PATH", machine);
        PowerShell("(Get-AppxPackage Microsoft.DesktopAppInstaller).InstallLocation", out var winget);
        winget = winget.Trim();
        var programFiles = Environment.GetFolderPath(Environment.SpecialFolder.ProgramFiles);
        if (FleetPolicy.Within(winget, Path.Combine(programFiles, "WindowsApps")))
            Environment.SetEnvironmentVariable("PATH", winget + ";" + machine);
    }

    /// <summary>The app's own files only: the portable folder may be a Downloads folder full of other things.</summary>
    internal static void CopyApp(string from, string exe, string to)
    {
        // Start clean so nothing older or foreign stays beside an elevated program; data/ is the agent's own.
        if (Directory.Exists(to))
        {
            foreach (var f in Directory.EnumerateFiles(to)) File.Delete(f);
            foreach (var d in Directory.EnumerateDirectories(to))
                if (!Path.GetFileName(d).Equals("data", StringComparison.OrdinalIgnoreCase)) Directory.Delete(d, true);
        }
        Directory.CreateDirectory(to);
        var budget = new Budget();
        budget.Copy(exe, Path.Combine(to, Path.GetFileName(exe)));
        // A single-file build is the exe alone; a folder build has its assembly beside the exe.
        if (!File.Exists(Path.ChangeExtension(exe, ".dll"))) return;
        foreach (var f in Directory.EnumerateFiles(from))
            if (Path.GetExtension(f).ToLowerInvariant() is ".dll" or ".json" or ".config")
                budget.Copy(f, Path.Combine(to, Path.GetFileName(f)));
        foreach (var d in Directory.EnumerateDirectories(from))
        {
            var files = Directory.EnumerateFiles(d).Take(20).ToList();
            var satellite = files.Count > 0 && files.All(f => f.EndsWith(".resources.dll", StringComparison.OrdinalIgnoreCase));
            if (satellite || Path.GetFileName(d).Equals("runtimes", StringComparison.OrdinalIgnoreCase))
                CopyTree(d, Path.Combine(to, Path.GetFileName(d)), budget);
        }
    }

    private static void CopyTree(string from, string to, Budget budget)
    {
        if ((File.GetAttributes(from) & FileAttributes.ReparsePoint) != 0) return;
        Directory.CreateDirectory(to);
        foreach (var f in Directory.EnumerateFiles(from)) budget.Copy(f, Path.Combine(to, Path.GetFileName(f)));
        foreach (var d in Directory.EnumerateDirectories(from)) CopyTree(d, Path.Combine(to, Path.GetFileName(d)), budget);
    }

    private sealed class Budget
    {
        private int _files;
        private long _bytes;

        public void Copy(string from, string to)
        {
            _bytes += new FileInfo(from).Length;
            if (++_files > MaxFiles || _bytes > MaxBytes) throw new InvalidOperationException("app folder too large to copy");
            File.Copy(from, to, overwrite: true);
        }
    }

    private static bool PowerShell(string script) => PowerShell(script, out _);

    private static bool PowerShell(string script, out string output)
    {
        var exe = Path.Combine(Environment.SystemDirectory, "WindowsPowerShell", "v1.0", "powershell.exe");
        // Off the caller's context: the agent calls this from its interface thread.
        var r = Task.Run(() => Proc.RunAsync(exe, new[] { "-NoProfile", "-NonInteractive", "-Command", script })).GetAwaiter().GetResult();
        output = r.StdOut;
        if (!r.Ok) AuditLog.Error("受管模式：" + r.StdErr.Trim());
        return r.Ok;
    }

    /// <summary>Escape a value for a single-quoted PowerShell string.</summary>
    private static string Q(string s) => s.Replace("'", "''");
}
