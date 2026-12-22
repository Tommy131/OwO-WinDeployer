using System.Text.RegularExpressions;
using OwOWinDeployer.Core.Models;

namespace OwOWinDeployer.Core.Engine;

/// <summary>One row of <c>winget upgrade</c>: an installed package winget has a newer version of.</summary>
public sealed record WingetUpgrade(string Name, string Id, string Version, string Available, string Source);

/// <summary>Matches catalog items to the packages winget actually sees on this machine. The installed id is often not
/// the catalog id: "Google.Chrome.EXE", "OpenJS.NodeJS.24", or a Store id for an app installed from the Store.</summary>
public static partial class WingetPackages
{
    [GeneratedRegex(@"^(\d+|EXE|MSI)$", RegexOptions.IgnoreCase)]
    private static partial Regex VariantRx();

    /// <summary>The same product: the id itself, or its version- or installer-specific package.</summary>
    public static bool IsSamePackage(string wanted, string installed)
        => installed.Equals(wanted, StringComparison.OrdinalIgnoreCase)
           || installed.Length > wanted.Length + 1
              && installed.StartsWith(wanted + ".", StringComparison.OrdinalIgnoreCase)
              && VariantRx().IsMatch(installed[(wanted.Length + 1)..]);

    /// <summary>The rows of <c>winget upgrade</c> output. Headings are localized and the column widths vary, so rows
    /// are read from the right: source, available, installed, id, and what is left is the name.</summary>
    public static IReadOnlyList<WingetUpgrade> ParseUpgrades(string output)
    {
        var rows = new List<WingetUpgrade>();
        var inTable = false;
        foreach (var raw in output.Split('\n', '\r'))
        {
            var line = raw.Trim();
            if (line.Length == 0) continue;
            if (line.Length > 8 && line.All(c => c == '-')) { inTable = true; continue; }
            if (!inTable) continue;

            var t = line.Split((char[]?)null, StringSplitOptions.RemoveEmptyEntries).ToList();
            var source = "";
            if (t.Count > 0 && t[^1] is "winget" or "msstore") { source = t[^1]; t.RemoveAt(t.Count - 1); }
            if (t.Count < 4) continue;
            var available = t[^1];
            var version = t[^2];
            var used = 2;
            // An installed version winget only knows roughly reads "< 3.2" or "> 5.0".
            if (t[^3] is "<" or ">") { version = t[^3] + " " + version; used = 3; }
            if (t.Count < used + 2) continue;
            var id = t[^(used + 1)];
            var name = string.Join(' ', t.Take(t.Count - used - 1));
            // Summaries and hints under a table are sentences: they have no id and no version numbers.
            if (!available.Any(char.IsDigit) || !(version.Any(char.IsDigit) || version == "Unknown")) continue;
            if (!(id.Contains('.') || source == "msstore")) continue;
            rows.Add(new WingetUpgrade(name, id, version, available, source));
        }
        return rows;
    }

    /// <summary>The upgrades that belong to <paramref name="item"/>. Ids decide; an app name is trusted only for Store
    /// packages and for items that are not installed through winget at all.</summary>
    public static IReadOnlyList<WingetUpgrade> Match(CatalogItem item, IReadOnlyList<WingetUpgrade> upgrades)
    {
        var method = item.Install.Method;
        var ids = method switch
        {
            "winget" when item.Install.Id is { } id => new[] { id },
            "winget-bundle" when item.Install.Ids is { } all => all.ToArray(),
            _ => Array.Empty<string>(),
        };
        if (item.Detect?.WingetId is { } known) ids = ids.Append(known).ToArray();

        var matched = new List<WingetUpgrade>();
        foreach (var id in ids)
        {
            var hit = upgrades.FirstOrDefault(u => u.Id.Equals(id, StringComparison.OrdinalIgnoreCase))
                      ?? upgrades.FirstOrDefault(u => IsSamePackage(id, u.Id));
            if (hit != null && !matched.Contains(hit)) matched.Add(hit);
        }
        if (matched.Count > 0 || method is not ("winget" or "manual" or "github-release" or "exe" or "local")) return matched;

        var byName = upgrades.FirstOrDefault(u =>
            (method != "winget" || u.Source == "msstore") && (IsNamed(u.Name, item.Name) || IsNamed(u.Name, item.Detect?.Arp)));
        return byName == null ? matched : new[] { byName };
    }

    // "Typora", "Typora 1.9" or "Typora (x64)", but not "Typora Helper".
    private static bool IsNamed(string name, string? wanted)
        => !string.IsNullOrWhiteSpace(wanted)
           && Regex.IsMatch(name, "^" + Regex.Escape(wanted) + @"(\s+v?\d[\w.\-]*)?(\s+\(.*\))?$", RegexOptions.IgnoreCase);
}
