using System.IO;
using OwOWinDeployer.Core;
using OwOWinDeployer.Core.Engine;
using OwOWinDeployer.Core.Models;
using OwOWinDeployer.Core.Util;

namespace OwOWinDeployer.App.Services.Sys;

public sealed record JunkEntry(string Path, long Bytes)
{
    public string SizeText => Bytes >= 1024L * 1024 * 1024
        ? $"{Bytes / 1024.0 / 1024 / 1024:0.0} GB"
        : $"{Bytes / 1024.0 / 1024:0.0} MB";
}

/// <summary>Finds folders of an item that outlive its uninstall, so the user can reclaim the space. Only folders
/// named after the program count (<see cref="OwnFolder.IsDedicated"/>): what the registry or a found .exe points to can
/// just as well be Downloads. Its configuration is not listed, the uninstall has already asked about that.
/// Capture candidates BEFORE uninstalling (ARP disappears), then scan which still exist afterwards.</summary>
public static class LeftoverScanner
{
    /// <summary>Candidate leftover directories (resolved, de-duplicated; may not all exist yet).</summary>
    public static List<string> Candidates(CatalogItem item, PathResolver pr)
    {
        var set = new List<string>();
        var arp = Arp.Find(item.Detect?.Arp, item.Name, null);
        void Add(string? p)
        {
            p = p?.Trim().Trim('"');
            if (!string.IsNullOrWhiteSpace(p) && Path.IsPathFullyQualified(p) && OwnFolder.IsDedicated(p, item, pr, arp?.DisplayName))
                set.Add(Path.TrimEndingDirectorySeparator(p));
        }

        var t = Launcher.ProcessTarget(item, pr);
        if (t?.Dir != null) Add(t.Value.Dir);
        Add(arp?.InstallLocation);

        var ins = item.Install;
        if (ins.Method == "portable" && ins.ExtractTo != null) Add(pr.Resolve(item.InstallPathOverride ?? ins.ExtractTo));
        if (ins.Method == "git" && ins.Dest != null) Add(pr.Resolve(item.InstallPathOverride ?? ins.Dest));

        return set.Distinct(StringComparer.OrdinalIgnoreCase).ToList();
    }

    /// <summary>Of the given paths, the directories that still exist, with their sizes.</summary>
    public static List<JunkEntry> Scan(IEnumerable<string> paths)
    {
        var list = new List<JunkEntry>();
        foreach (var p in paths)
        {
            try { if (Directory.Exists(p)) list.Add(new JunkEntry(p, Cleanup.DirSize(p))); }
            catch { /* skip */ }
        }
        return list;
    }

    /// <summary>Move the given folders to the Recycle Bin. Returns (count, bytesFreed).</summary>
    public static (int Count, long Freed) Delete(IEnumerable<JunkEntry> entries)
    {
        var count = 0; long freed = 0;
        foreach (var e in entries)
        {
            // A program that is still running keeps its folder; the count then leaves it out.
            if (!Directory.Exists(e.Path) || !Trash.Send(new[] { e.Path })) continue;
            count++;
            freed += e.Bytes;
        }
        return (count, freed);
    }
}
