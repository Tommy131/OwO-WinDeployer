using OwOWinDeployer.Core.Models;
using OwOWinDeployer.Core.Util;

namespace OwOWinDeployer.Core.Engine;

/// <summary>Idempotency: decides whether an item is already present. Returns true on ANY positive
/// signal (command on PATH, file/dir, winget id, or ARP display-name) — so an app installed outside
/// winget still detects correctly.</summary>
public static class Detection
{
    // A `winget list` invocation contacts winget's sources and costs ~13s cold / ~2s warm — and offline it
    // stalls until its timeout. So we run it EXACTLY ONCE per detection pass (shared task, lock-guarded so
    // 8 concurrent detections don't each spawn one) and answer every per-item winget query from that single
    // output in-memory. The previous design spawned one `winget list --id X` per catalog item (~150), which
    // offline turned the install-center "detecting" state into a multi-minute (effectively stuck) wait.
    private static readonly object _listLock = new();
    private static Task<string>? _listTask;
    private static Task<HashSet<string>>? _idsTask;

    /// <summary>False after a `winget list` load times out or fails (offline / winget missing / error) — lets
    /// callers show "status temporarily unavailable" and skip further winget round-trips this pass.</summary>
    public static bool WingetReachable { get; private set; } = true;
    /// <summary>Human-readable reason when <see cref="WingetReachable"/> is false.</summary>
    public static string? WingetError { get; private set; }

    /// <summary>Drop the cached `winget list` so detection re-reads after an install/uninstall.</summary>
    public static void ResetCache()
    {
        lock (_listLock) { _listTask = null; _idsTask = null; WingetReachable = true; WingetError = null; }
    }

    public static async Task<bool> IsInstalledAsync(CatalogItem item, PathResolver pr)
    {
        var d = item.Detect;
        if (d?.Cmd != null && CommandFinder.Exists(d.Cmd)) return true;
        if (d?.EnvVar != null && EnvVarDir(d.EnvVar) != null) return true;
        if (d?.Path != null)
        {
            var rp = pr.Resolve(d.Path);
            if (File.Exists(rp) || Directory.Exists(rp)) return true;
        }
        if (d?.WingetId != null && await WingetHasAsync(d.WingetId)) return true;
        if (d?.Arp != null && await ArpHasAsync(d.Arp)) return true;

        switch (item.Install.Method)
        {
            case "winget" when item.Install.Id != null:
                if (await WingetHasAsync(item.Install.Id)) return true;
                break;
            case "winget-bundle" when item.Install.Ids is { Count: > 0 } ids:
                if (await AllWingetHaveAsync(ids)) return true;
                break;
            case "portable" when (item.InstallPathOverride ?? item.Install.ExtractTo) != null:
                if (Directory.Exists(pr.Resolve(item.InstallPathOverride ?? item.Install.ExtractTo!))) return true;
                break;
            case "git" when (item.InstallPathOverride ?? item.Install.Dest) != null:
                if (Directory.Exists(pr.Resolve(item.InstallPathOverride ?? item.Install.Dest!))) return true;
                break;
            case "github-release" when item.InstallPathOverride != null:
                if (Directory.Exists(pr.Resolve(item.InstallPathOverride))) return true;
                break;
        }
        return false;
    }

    /// <summary>If the env var (User or Machine) is set to an existing directory, return that resolved
    /// directory; else null. Used both for detection and to backfill the install path.</summary>
    public static string? EnvVarDir(string name)
    {
        foreach (var target in new[] { EnvironmentVariableTarget.User, EnvironmentVariableTarget.Machine, EnvironmentVariableTarget.Process })
        {
            var v = Environment.GetEnvironmentVariable(name, target);
            if (string.IsNullOrWhiteSpace(v)) continue;
            try { var p = Environment.ExpandEnvironmentVariables(v.Trim()); if (Directory.Exists(p)) return p.TrimEnd('\\', '/'); }
            catch { /* bad value */ }
        }
        return null;
    }

    /// <summary>Cap on the single `winget list` — must exceed its real cost (~13s cold when winget
    /// auto-refreshes its sources) so it isn't killed mid-flight online, while still bounding the wait
    /// offline (where the source refresh stalls) so detection can't hang forever.</summary>
    private const int WingetListTimeoutSeconds = 25;

    /// <summary>Is the winget package installed? Answered from the single cached `winget list` — winget
    /// correlates ARP entries to their package id, so apps installed outside winget still match.</summary>
    private static async Task<bool> WingetHasAsync(string id)
        => await InstalledIdAsync(id) != null;

    /// <summary>The id the package is installed under, which may be a variant of <paramref name="id"/>; null if absent.</summary>
    public static async Task<string?> InstalledIdAsync(string id)
    {
        if (string.IsNullOrEmpty(id)) return null;
        var have = await WingetIdsAsync();
        return have.Contains(id) ? id : have.FirstOrDefault(other => WingetPackages.IsSamePackage(id, other));
    }

    private static async Task<bool> AllWingetHaveAsync(IEnumerable<string> ids)
    {
        foreach (var id in ids)
            if (!await WingetHasAsync(id)) return false;
        return true;
    }

    /// <summary>Matches a display-name prefix against the full `winget list` (which enumerates ARP,
    /// so it includes apps installed outside winget like 火绒 / 微信). Loaded once per process.</summary>
    private static async Task<bool> ArpHasAsync(string hint)
    {
        if (string.IsNullOrWhiteSpace(hint)) return false;
        var list = await WingetListAsync();
        if (!WingetReachable) return RegistryHasDisplayName(hint);
        foreach (var line in list.Split('\n'))
        {
            var trimmed = line.TrimStart();
            if (!trimmed.StartsWith(hint, StringComparison.OrdinalIgnoreCase)) continue;
            // Require the hint to match the full display-name token: the next char must be whitespace
            // or end-of-string.  This prevents "哔哩哔哩直播姬" from matching the hint "哔哩哔哩".
            if (trimmed.Length == hint.Length || char.IsWhiteSpace(trimmed[hint.Length])) return true;
        }
        return RegistryHasDisplayName(hint);
    }

    /// <summary>Lightweight registry fallback used when winget is missing/unavailable.</summary>
    private static bool RegistryHasDisplayName(string hint)
    {
        if (!OperatingSystem.IsWindows()) return false;
        var roots = new (Microsoft.Win32.RegistryKey Root, string Path)[]
        {
            (Microsoft.Win32.Registry.LocalMachine, @"SOFTWARE\Microsoft\Windows\CurrentVersion\Uninstall"),
            (Microsoft.Win32.Registry.LocalMachine, @"SOFTWARE\WOW6432Node\Microsoft\Windows\CurrentVersion\Uninstall"),
            (Microsoft.Win32.Registry.CurrentUser, @"SOFTWARE\Microsoft\Windows\CurrentVersion\Uninstall"),
        };
        foreach (var (root, path) in roots)
        {
            try
            {
                using var key = root.OpenSubKey(path);
                if (key == null) continue;
                foreach (var sub in key.GetSubKeyNames())
                {
                    try
                    {
                        using var sk = key.OpenSubKey(sub);
                        var name = sk?.GetValue("DisplayName") as string;
                        if (string.IsNullOrWhiteSpace(name)) continue;
                        var t = name.TrimStart();
                        if (t.StartsWith(hint, StringComparison.OrdinalIgnoreCase) &&
                            (t.Length == hint.Length || char.IsWhiteSpace(t[hint.Length])))
                            return true;
                    }
                    catch { /* skip unreadable key */ }
                }
            }
            catch { /* skip inaccessible root */ }
        }
        return false;
    }

    /// <summary>The set of every whitespace-delimited token in `winget list` — winget package ids never
    /// contain spaces, so id membership is an exact token lookup (no substring false-positives, and the
    /// redirected output isn't column-truncated, so long ids match). Built once from the shared list.</summary>
    private static Task<HashSet<string>> WingetIdsAsync()
    {
        lock (_listLock) return _idsTask ??= BuildWingetIdsAsync();
    }

    private static async Task<HashSet<string>> BuildWingetIdsAsync()
    {
        var text = await WingetListAsync();
        var set = new HashSet<string>(StringComparer.OrdinalIgnoreCase);
        foreach (var line in text.Split('\n'))
            foreach (var tok in line.Split((char[]?)null, StringSplitOptions.RemoveEmptyEntries))
                set.Add(tok);
        return set;
    }

    /// <summary>The single, shared `winget list` for this detection pass (see the field comment).</summary>
    private static Task<string> WingetListAsync()
    {
        lock (_listLock) return _listTask ??= LoadWingetListAsync();
    }

    private static async Task<string> LoadWingetListAsync()
    {
        try
        {
            var r = await Proc.RunAsync("winget", new[] { "list", "--disable-interactivity", "--accept-source-agreements" },
                timeoutSeconds: WingetListTimeoutSeconds);
            if (r.ExitCode != 0 && string.IsNullOrWhiteSpace(r.StdOut))
            {
                WingetReachable = false;
                WingetError = $"winget exited with code {r.ExitCode}";
                return "";
            }
            WingetReachable = true;
            WingetError = null;
            return r.StdOut;
        }
        catch (TimeoutException ex) { WingetReachable = false; WingetError = ex.Message; return ""; }
        catch (Exception ex) { WingetReachable = false; WingetError = ex.Message; return ""; }
    }
}
