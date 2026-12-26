using OwOWinDeployer.Core.Models;

namespace OwOWinDeployer.Core.Engine;

/// <summary>Removes the temp files of a cancelled install. The install folder is not touched here: only the installer
/// knows what it added there, and takes it back itself (<see cref="InstallRecord.RollBack"/>).</summary>
public static class Cleanup
{
    /// <summary>Returns the freed byte count.</summary>
    public static long RemoveInstallResidue(CatalogItem item)
    {
        long freed = 0;
        var tmp = System.IO.Path.GetTempPath();

        freed += TryDeleteFile(System.IO.Path.Combine(tmp, $"owowindeployer_{item.Id}.zip"));
        freed += TryDeleteDir(System.IO.Path.Combine(tmp, $"owowindeployer_{item.Id}_x"));

        return freed;
    }

    public static long DirSize(string path)
    {
        long total = 0;
        try
        {
            foreach (var f in Directory.EnumerateFiles(path, "*", SearchOption.AllDirectories))
                try { total += new FileInfo(f).Length; } catch { /* skip */ }
        }
        catch { /* skip */ }
        return total;
    }

    private static long TryDeleteFile(string path)
    {
        try
        {
            if (!File.Exists(path)) return 0;
            var size = new FileInfo(path).Length;
            File.Delete(path);
            return size;
        }
        catch { return 0; }
    }

    private static long TryDeleteDir(string path)
    {
        try
        {
            if (!Directory.Exists(path)) return 0;
            var size = DirSize(path);
            Directory.Delete(path, true);
            return size;
        }
        catch { return 0; }
    }
}
