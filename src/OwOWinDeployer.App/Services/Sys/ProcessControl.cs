using System.Diagnostics;
using System.IO;
using OwOWinDeployer.Core;
using OwOWinDeployer.Core.I18n;
using OwOWinDeployer.Core.Models;

namespace OwOWinDeployer.App.Services.Sys;

/// <summary>One running process belonging to a catalog item.</summary>
public sealed record ProcItem(int Pid, string Name, long MemBytes, string? Path, TimeSpan CpuTime, int SessionId = -1);

/// <summary>What ending a process may do to Windows: nothing special; sign-out, restart or lost work; or a crash.</summary>
public enum ProcLevel { Normal, System, Critical }

/// <summary>How an attempt to end a process went.</summary>
public enum KillResult { Ended, Gone, AccessDenied, Protected, StillRunning, Failed }

/// <summary>Finds and controls the processes of a catalog item. Resolving the target exe (process name +
/// install dir) is split out so the live process page can resolve once and sample cheaply each tick.</summary>
public static class ProcessControl
{
    /// <summary>The interactive (foreground) Windows session this app runs in. Processes in this session are
    /// "user-level"; everything else (session 0 services / SYSTEM) is "system-level" — the Task-Manager split.</summary>
    public static readonly int CurrentSessionId = SafeCurrentSession();

    private static int SafeCurrentSession()
    {
        try { return Process.GetCurrentProcess().SessionId; } catch { return -1; }
    }

    private static int SafeSessionId(Process p)
    {
        try { return p.SessionId; } catch { return -1; }
    }

    /// <summary>The item's process name + install dir (for verification), or null if unresolved.</summary>
    public static (string Proc, string? Dir)? ResolveTarget(CatalogItem item, PathResolver pr)
        => Launcher.ProcessTarget(item, pr);

    /// <summary>Running processes named <paramref name="procName"/> (verified under <paramref name="baseDir"/> when readable).</summary>
    public static List<ProcItem> FindByName(string procName, string? baseDir)
    {
        var result = new List<ProcItem>();
        Process[] procs;
        try { procs = Process.GetProcessesByName(procName); } catch { return result; }
        foreach (var p in procs)
        {
            try
            {
                string? path = null;
                try { path = p.MainModule?.FileName; } catch { /* access denied / bitness mismatch */ }
                if (path != null && !string.IsNullOrEmpty(baseDir)
                    && !path.StartsWith(baseDir, StringComparison.OrdinalIgnoreCase))
                    continue;

                TimeSpan cpu;
                try { cpu = p.TotalProcessorTime; } catch { cpu = TimeSpan.Zero; }
                long mem;
                try { mem = p.WorkingSet64; } catch { mem = 0; }

                result.Add(new ProcItem(p.Id, p.ProcessName, mem, path, cpu, SafeSessionId(p)));
            }
            catch { /* skip */ }
            finally { try { p.Dispose(); } catch { /* ignore */ } }
        }
        return result;
    }

    public static List<ProcItem> Find(CatalogItem item, PathResolver pr)
    {
        var t = ResolveTarget(item, pr);
        if (t == null) return new List<ProcItem>();
        // Use the same dir+name matching as the live process page so detail/card agree
        // (FindByName alone misses dir-only targets like MSIX/Steam).
        var cache = new Dictionary<int, string?>();
        return ScanAll(new List<(string, string, string?)> { (item.Id, t.Value.Proc, t.Value.Dir) }, cache)
            .Select(x => x.Proc).ToList();
    }

    /// <summary>One full process enumeration matched against many targets at once — by install-dir
    /// prefix (catches multi-process apps like Claude / 火绒) and by process name. <paramref name="pathCache"/>
    /// (pid → module path) is reused across ticks so MainModule is queried at most once per process.</summary>
    public static List<(string Id, ProcItem Proc)> ScanAll(
        IReadOnlyList<(string Id, string Proc, string? Dir)> targets,
        Dictionary<int, string?> pathCache)
    {
        var result = new List<(string, ProcItem)>();

        var dirs = targets
            .Where(t => !string.IsNullOrEmpty(t.Dir))
            .Select(t => (t.Id, Dir: t.Dir!.TrimEnd('\\', '/').ToLowerInvariant() + "\\"))
            .ToList();
        var nameTargets = targets
            .Where(t => !string.IsNullOrEmpty(t.Proc))
            .Select(t => (Proc: t.Proc, t.Id))
            .ToList();

        Process[] all;
        try { all = Process.GetProcesses(); } catch { return result; }
        var alive = new HashSet<int>();

        foreach (var p in all)
        {
            try
            {
                alive.Add(p.Id);
                if (!pathCache.TryGetValue(p.Id, out var path))
                {
                    try { path = p.MainModule?.FileName; } catch { path = null; }
                    pathCache[p.Id] = path;
                }

                string? matchId = null;
                if (path != null)
                {
                    var lp = path.ToLowerInvariant();
                    var bestLen = -1;
                    foreach (var d in dirs)
                        if (lp.StartsWith(d.Dir, StringComparison.Ordinal) && d.Dir.Length > bestLen)
                        { matchId = d.Id; bestLen = d.Dir.Length; }
                }
                if (matchId == null)
                {
                    var pn = p.ProcessName;
                    foreach (var nt in nameTargets)
                        // exact, or a sub-process like "WhatsApp.Root" / "Claude.Helper"
                        if (pn.Equals(nt.Proc, StringComparison.OrdinalIgnoreCase) ||
                            pn.StartsWith(nt.Proc + ".", StringComparison.OrdinalIgnoreCase))
                        { matchId = nt.Id; break; }
                }
                if (matchId == null) continue;

                TimeSpan cpu;
                try { cpu = p.TotalProcessorTime; } catch { cpu = TimeSpan.Zero; }
                long mem;
                try { mem = p.WorkingSet64; } catch { mem = 0; }

                result.Add((matchId, new ProcItem(p.Id, p.ProcessName, mem, path, cpu, SafeSessionId(p))));
            }
            catch { /* skip */ }
            finally { try { p.Dispose(); } catch { /* ignore */ } }
        }

        foreach (var pid in pathCache.Keys.ToList())
            if (!alive.Contains(pid)) pathCache.Remove(pid);

        return result;
    }

    /// <summary>Enumerate every running process (pid, name, working set, module path, cpu time) — for the
    /// "all processes" view. <paramref name="pathCache"/> (pid → module path) is reused across ticks so
    /// MainModule is queried at most once per process.</summary>
    public static List<ProcItem> AllProcesses(Dictionary<int, string?> pathCache)
    {
        var result = new List<ProcItem>();
        Process[] all;
        try { all = Process.GetProcesses(); } catch { return result; }
        var alive = new HashSet<int>();
        foreach (var p in all)
        {
            try
            {
                alive.Add(p.Id);
                if (!pathCache.TryGetValue(p.Id, out var path))
                {
                    try { path = p.MainModule?.FileName; } catch { path = null; }
                    pathCache[p.Id] = path;
                }
                TimeSpan cpu;
                try { cpu = p.TotalProcessorTime; } catch { cpu = TimeSpan.Zero; }
                long mem;
                try { mem = p.WorkingSet64; } catch { mem = 0; }
                result.Add(new ProcItem(p.Id, p.ProcessName, mem, path, cpu, SafeSessionId(p)));
            }
            catch { /* skip */ }
            finally { try { p.Dispose(); } catch { /* ignore */ } }
        }
        foreach (var pid in pathCache.Keys.ToList())
            if (!alive.Contains(pid)) pathCache.Remove(pid);
        return result;
    }

    // Windows stops with a blue screen or restarts when one of these ends.
    private static readonly HashSet<string> CriticalNames = new(StringComparer.OrdinalIgnoreCase)
    {
        "Idle", "System", "Secure System", "Registry", "Memory Compression",
        "smss", "csrss", "wininit", "winlogon", "services", "lsass", "LsaIso", "svchost", "fontdrvhost",
    };
    // Parts of the desktop, for when their path cannot be read.
    private static readonly HashSet<string> DesktopNames = new(StringComparer.OrdinalIgnoreCase) { "explorer", "dwm", "sihost", "ctfmon" };
    // Under the Windows folder, but ordinary programs that the user starts.
    private static readonly HashSet<string> EverydayNames = new(StringComparer.OrdinalIgnoreCase) { "cmd", "powershell", "notepad" };

    private static readonly string WindowsDir = Environment.GetFolderPath(Environment.SpecialFolder.Windows);

    public static ProcLevel Level(int pid, string name, string? path, int sessionId)
    {
        var fromWindows = path != null && path.StartsWith(WindowsDir + "\\", StringComparison.OrdinalIgnoreCase);
        // A program of the same name somewhere else is not the Windows one.
        if (pid is 0 or 4 || (CriticalNames.Contains(name) && (path == null || fromWindows))) return ProcLevel.Critical;
        if (fromWindows) return EverydayNames.Contains(name) ? ProcLevel.Normal : ProcLevel.System;
        return path == null && (sessionId != CurrentSessionId || DesktopNames.Contains(name)) ? ProcLevel.System : ProcLevel.Normal;
    }

    /// <summary>Ends one process, with what it started when it is an ordinary program. A system process goes alone: ending
    /// Explorer's tree would end everything started from the desktop.</summary>
    public static KillResult Kill(int pid)
    {
        try
        {
            using var p = Process.GetProcessById(pid);
            string? path = null;
            try { path = p.MainModule?.FileName; } catch { /* access denied */ }
            var level = Level(pid, p.ProcessName, path, SafeSessionId(p));
            if (level == ProcLevel.Critical) return KillResult.Protected;
            p.Kill(entireProcessTree: level == ProcLevel.Normal);
            return p.WaitForExit(3000) ? KillResult.Ended : KillResult.StillRunning;
        }
        catch (Exception e) { return Why(e, AppInfo.IsAdministrator); }
    }

    /// <summary>Refused although the app already runs as administrator means Windows protects the process.</summary>
    internal static KillResult Why(Exception e, bool elevated) => e switch
    {
        ArgumentException => KillResult.Gone,   // GetProcessById: no such process
        System.ComponentModel.Win32Exception { NativeErrorCode: 5 } => elevated ? KillResult.Protected : KillResult.AccessDenied,
        AggregateException { InnerExceptions: [var first, ..] } => Why(first, elevated),
        _ => KillResult.Failed,
    };

    /// <summary>Not running any more, however that came about.</summary>
    public static bool IsDone(KillResult r) => r is KillResult.Ended or KillResult.Gone;

    public static string Describe(KillResult r) => Localizer.T(r switch
    {
        KillResult.Gone => "proc.why.gone",
        KillResult.AccessDenied => "proc.why.denied",
        KillResult.Protected => "proc.why.protected",
        KillResult.StillRunning => "proc.why.running",
        _ => "proc.why.failed",
    });

    /// <summary>"Access denied (2), protected by Windows (1)" for the attempts that did not work.</summary>
    public static string DescribeFailures(IEnumerable<KillResult> results)
        => string.Join(Localizer.T("proc.why.separator"), results.Where(r => !IsDone(r)).GroupBy(r => r)
            .Select(g => Localizer.Format("proc.why.counted", Describe(g.Key), g.Count())));
}
