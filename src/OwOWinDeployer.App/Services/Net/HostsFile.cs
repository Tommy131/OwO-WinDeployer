using System.IO;
using OwOWinDeployer.Core.Net;
using OwOWinDeployer.Core.Util;

namespace OwOWinDeployer.App.Services.Net;

/// <summary>What a write to the hosts file did.</summary>
public enum HostsWriteStatus
{
    /// <summary>The file was rewritten and a backup of the previous content was kept.</summary>
    Written,
    /// <summary>The rendered text already matched the file, so nothing was touched.</summary>
    Unchanged,
    /// <summary>The user declined the elevation prompt, so the system hosts file was left alone.</summary>
    NeedsAdmin,
    /// <summary>The write failed for another reason. <see cref="HostsWriteResult.Detail"/> says why.</summary>
    Failed,
}

/// <summary>Outcome of <see cref="HostsFile.Write"/>.</summary>
public sealed record HostsWriteResult(HostsWriteStatus Status, string? BackupPath, string? Detail);

/// <summary>One kept copy of the hosts file from before a write.</summary>
public sealed record HostsBackup(string Path, DateTime WrittenAt, long Bytes);

/// <summary>
/// Reads and writes one hosts file. The path is passed in so tests use a temp file and the page uses
/// <see cref="SystemPath"/>. A write first compares the rendered text with the file and skips the write
/// when they match, then keeps the previous file under the backup folder (newest 20) and replaces the
/// file through a temp file in the same directory.
/// </summary>
public static class HostsFile
{
    public const int MaxBackups = 20;

    public static string SystemPath { get; } =
        Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.System), "drivers", "etc", "hosts");

    /// <summary>Read <paramref name="path"/>. A missing file comes back as an empty document with
    /// <c>Created</c> set, so the page can say the file will be created on the first write.</summary>
    public static (HostsDocument Doc, bool Created, string? Error) Read(string path, string importedGroupName)
    {
        try
        {
            if (!File.Exists(path)) return (new HostsDocument(), true, null);
            var text = HostsEncoding.Decode(File.ReadAllBytes(path)).Text;
            return (HostsText.Parse(text, importedGroupName), false, null);
        }
        catch (Exception ex) { return (new HostsDocument(), false, ex.Message); }
    }

    /// <summary>Write <paramref name="doc"/> to <paramref name="path"/>. When <paramref name="requireAdmin"/>
    /// is set and the process is not elevated, only the final replace runs elevated, after a UAC prompt; the
    /// result is <see cref="HostsWriteStatus.NeedsAdmin"/> when the user declines it.</summary>
    public static HostsWriteResult Write(HostsDocument doc, string path, string backupDir, bool requireAdmin)
    {
        var elevate = requireAdmin && !AppInfo.IsAdministrator;
        try
        {
            var rendered = HostsText.Render(doc);
            var existed = File.Exists(path);
            var current = existed ? HostsEncoding.Decode(File.ReadAllBytes(path)) : new HostsEncoding.Decoded("", true);
            if (existed && HostsText.Same(current.Text, rendered))
                return new HostsWriteResult(HostsWriteStatus.Unchanged, null, null);

            string? backup = null;
            if (existed) backup = KeepBackup(path, backupDir);

            var bom = existed && current.Utf8 && StartsWithBom(path);
            var bytes = HostsEncoding.Encode(rendered, current.Utf8, bom);
            if (elevate)
            {
                if (!HostsElevatedWriter.Write(bytes))
                {
                    try { if (backup != null) File.Delete(backup); } catch { /* one spare copy does no harm */ }
                    return new HostsWriteResult(HostsWriteStatus.NeedsAdmin, null, null);
                }
            }
            else Replace(path, bytes);

            return new HostsWriteResult(HostsWriteStatus.Written, backup, null);
        }
        catch (UnauthorizedAccessException ex) { return new HostsWriteResult(HostsWriteStatus.NeedsAdmin, null, ex.Message); }
        catch (Exception ex) { return new HostsWriteResult(HostsWriteStatus.Failed, null, ex.Message); }
    }

    /// <summary>Swap in the new content through a temp file in the same folder.</summary>
    internal static void Replace(string path, byte[] bytes)
    {
        var dir = Path.GetDirectoryName(path)!;
        Directory.CreateDirectory(dir);
        var tmp = Path.Combine(dir, ".owo-hosts-" + Guid.NewGuid().ToString("N"));
        try
        {
            File.WriteAllBytes(tmp, bytes);
            if (File.Exists(path)) File.Replace(tmp, path, null);
            else File.Move(tmp, path);
        }
        finally { try { if (File.Exists(tmp)) File.Delete(tmp); } catch { /* best effort */ } }
    }

    public static IReadOnlyList<HostsBackup> ListBackups(string backupDir)
    {
        try
        {
            if (!Directory.Exists(backupDir)) return Array.Empty<HostsBackup>();
            return Directory.GetFiles(backupDir, "hosts-*.bak")
                .Select(f => { var i = new FileInfo(f); return new HostsBackup(f, i.LastWriteTime, i.Length); })
                .OrderByDescending(b => b.WrittenAt)
                .ToList();
        }
        catch { return Array.Empty<HostsBackup>(); }
    }

    public static (HostsDocument? Doc, string? Error) ReadBackup(string path, string importedGroupName)
    {
        var (doc, _, error) = Read(path, importedGroupName);
        return error == null ? (doc, null) : (null, error);
    }

    /// <summary>Drop the resolver cache so a mapping just written takes effect. Does not need elevation.</summary>
    public static async Task<bool> FlushDnsAsync()
    {
        try { return (await Proc.RunAsync("ipconfig", new[] { "/flushdns" }, timeoutSeconds: 20)).Ok; }
        catch { return false; }
    }

    private static string KeepBackup(string path, string backupDir)
    {
        Directory.CreateDirectory(backupDir);
        var dest = Path.Combine(backupDir, "hosts-" + DateTime.Now.ToString("yyyyMMdd-HHmmss") + ".bak");
        File.Copy(path, dest, overwrite: true);
        try
        {
            var old = Directory.GetFiles(backupDir, "hosts-*.bak").OrderByDescending(f => f).Skip(MaxBackups);
            foreach (var f in old) try { File.Delete(f); } catch { /* best effort */ }
        }
        catch { /* pruning is best effort */ }
        return dest;
    }

    private static bool StartsWithBom(string path)
    {
        try
        {
            using var fs = File.OpenRead(path);
            Span<byte> head = stackalloc byte[3];
            return fs.Read(head) == 3 && head[0] == 0xEF && head[1] == 0xBB && head[2] == 0xBF;
        }
        catch { return false; }
    }
}
