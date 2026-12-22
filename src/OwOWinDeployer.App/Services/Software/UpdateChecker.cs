using OwOWinDeployer.Core.Engine;
using OwOWinDeployer.Core.Models;
using OwOWinDeployer.Core.Util;

namespace OwOWinDeployer.App.Services.Software;

/// <summary>One cached `winget upgrade` run per check; <see cref="WingetPackages"/> reads and matches its rows.
/// Also compares GitHub release tags for the items winget does not know.</summary>
public static class UpdateChecker
{
    private static string? _cache;

    public static async Task<string> WingetUpgradeOutputAsync(bool force = false)
    {
        if (_cache != null && !force) return _cache;
        // Detection already probed winget via its single `winget list`; if that timed out (offline), skip
        // the upgrade check rather than eat another full timeout — there are no upgrades to find offline.
        if (!Detection.WingetReachable) return _cache = "";
        try
        {
            // Offline, `winget upgrade` can hang reaching for its sources instead of failing fast — cap it
            // so a disconnected machine doesn't leave the install center stuck in its loading state.
            var r = await Proc.RunAsync("winget", new[]
            {
                "upgrade", "--include-unknown", "--disable-interactivity", "--accept-source-agreements",
            }, timeoutSeconds: 20);
            _cache = r.StdOut;
        }
        catch { _cache = ""; }
        return _cache!;
    }

    public static void Reset() => _cache = null;

    /// <summary>Compare two dotted version strings (e.g. "1.2.0" vs "1.10"). &gt;0 if <paramref name="a"/>
    /// is newer, &lt;0 if older, 0 if equal. Non-numeric trailing parts are ignored.</summary>
    public static int CompareSemver(string a, string b)
    {
        static int[] Parse(string s)
        {
            var core = new string(s.Trim().TakeWhile(c => char.IsDigit(c) || c == '.').ToArray());
            return core.Split('.', StringSplitOptions.RemoveEmptyEntries)
                       .Select(p => int.TryParse(p, out var n) ? n : 0).ToArray();
        }
        var pa = Parse(a); var pb = Parse(b);
        for (var i = 0; i < Math.Max(pa.Length, pb.Length); i++)
        {
            var x = i < pa.Length ? pa[i] : 0;
            var y = i < pb.Length ? pb[i] : 0;
            if (x != y) return x.CompareTo(y);
        }
        return 0;
    }

    /// <summary>Whether a release tag ("v2.1.0", "release-2.1") is newer than an installed version. False when
    /// either side carries no version number, so an unreadable tag never claims an update.</summary>
    public static bool IsNewerRelease(string tag, string installed)
    {
        static string Number(string s) => new(s.SkipWhile(c => !char.IsDigit(c)).ToArray());
        var latest = Number(tag);
        var current = Number(installed);
        return latest.Length > 0 && current.Length > 0 && CompareSemver(latest, current) > 0;
    }
}
