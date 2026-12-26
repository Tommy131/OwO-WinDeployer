using System.ComponentModel;
using System.Diagnostics;
using OwOWinDeployer.Core.I18n;

namespace OwOWinDeployer.App.Services.Sys;

/// <param name="Counts">Whether its exit code says if the repair worked. Stopping a service that is not running, for
/// example, fails without anything being wrong.</param>
public sealed record RepairStep(string Command, bool Counts = true);

/// <summary>One built-in Windows repair/maintenance command. Most require elevation; they run in their own
/// console window (cmd /k) so the user sees live output and the window stays open with the result.
/// <see cref="Title"/> / <see cref="Detail"/> resolve through the localizer at access time (keyed by
/// <see cref="Id"/>), so they follow the active UI language.</summary>
/// <param name="Risky">Changes something that is not easily put back, or interrupts the user.</param>
/// <param name="Check">Only looks and changes nothing.</param>
public sealed record RepairAction(string Id, bool Elevate, RepairStep[] Steps, bool Risky = false, string? Check = null)
{
    public string Title => Localizer.T($"maint.repair.item.{Id}.title");
    public string Detail => Localizer.T($"maint.repair.item.{Id}.detail");
    /// <summary>What it does, how long it takes, whether to restart, and what cannot be undone.</summary>
    public string Before => Localizer.T($"maint.repair.item.{Id}.before");
}

/// <summary>The repair technician's toolbox: SFC / DISM / chkdsk / network reset / Windows Update cache /
/// icon cache rebuild — the commands every Windows repair starts with, one click each.</summary>
public static class RepairCommands
{
    public static readonly IReadOnlyList<RepairAction> All = new[]
    {
        new RepairAction("sfc", true, new RepairStep[] { new("sfc /scannow") }, Check: "sfc /verifyonly"),
        new RepairAction("dism", true, new RepairStep[] { new("DISM /Online /Cleanup-Image /RestoreHealth") }, Check: "DISM /Online /Cleanup-Image /ScanHealth"),
        new RepairAction("dism-clean", true, new RepairStep[] { new("DISM /Online /Cleanup-Image /StartComponentCleanup") }, Risky: true, Check: "DISM /Online /Cleanup-Image /AnalyzeComponentStore"),
        // The drive is in use, so chkdsk asks whether to do it at the next start; its exit code says nothing about that.
        new RepairAction("chkdsk", true, new RepairStep[] { new("chkdsk %SystemDrive% /f", Counts: false) }, Risky: true, Check: "chkdsk %SystemDrive%"),
        new RepairAction("net-reset", true, new RepairStep[] { new("ipconfig /flushdns"), new("netsh winsock reset"), new("netsh int ip reset") }, Risky: true),
        new RepairAction("flushdns", false, new RepairStep[] { new("ipconfig /flushdns") }),
        new RepairAction("wu-cache", true, new RepairStep[]
        {
            new("net stop wuauserv", Counts: false), new("net stop bits", Counts: false), new(@"rd /s /q %windir%\SoftwareDistribution\Download"),
            new("net start wuauserv", Counts: false), new("net start bits", Counts: false),
        }),
        new RepairAction("icon-cache", true, new RepairStep[]
        {
            new("ie4uinit.exe -show", Counts: false), new("taskkill /f /im explorer.exe", Counts: false), new("del /a /q \"%localappdata%\\IconCache.db\""),
            new("del /a /q \"%localappdata%\\Microsoft\\Windows\\Explorer\\iconcache*\""), new("start explorer.exe"),
        }, Risky: true),
        new RepairAction("gpupdate", true, new RepairStep[] { new("gpupdate /force") }),
    };

    /// <summary>The arguments for cmd.exe: every step in turn, and at the end what came of it. The window stays open.</summary>
    internal static string Arguments(IReadOnlyList<RepairStep> steps)
    {
        // /v:on: "!name!" is read when a step runs, "%name%" once for the whole line.
        var line = "set \"failed=0\"";
        foreach (var step in steps)
            line += step.Counts ? $" & ({step.Command} || if !failed!==0 set \"failed=!errorlevel!\")" : $" & {step.Command}";
        line += steps.Any(s => s.Counts)
            ? $" & echo. & if !failed!==0 (echo ===== {Localizer.T("maint.repair.cmdDone")} =====) else (echo ===== {Localizer.T("maint.repair.cmdFailed")} !failed! =====)"
            : $" & echo. & echo ===== {Localizer.T("maint.repair.cmdSeeAbove")} =====";
        return $"/v:on /k \"{line}\"";
    }

    /// <summary>Launch an action in its own (optionally elevated) cmd window. Returns a friendly status.</summary>
    public static (bool Ok, string Msg) Run(RepairAction a, bool checkOnly = false)
    {
        try
        {
            // What a check finds is in its output; chkdsk, for example, uses the exit code for that.
            var steps = checkOnly && a.Check != null ? new[] { new RepairStep(a.Check, Counts: false) } : a.Steps;
            var psi = new ProcessStartInfo("cmd.exe") { Arguments = Arguments(steps), UseShellExecute = true };
            if (a.Elevate) psi.Verb = "runas";
            Process.Start(psi);
            AuditLog.Action($"系统维护{(checkOnly ? "（只检查）" : "")}：{a.Title}");
            return (true, Localizer.T("maint.repair.ran"));
        }
        catch (Win32Exception) { return (false, Localizer.T("maint.repair.cancelled")); }
        catch (Exception ex) { return (false, ex.Message); }
    }
}
