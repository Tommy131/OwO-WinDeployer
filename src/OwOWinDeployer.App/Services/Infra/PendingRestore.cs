using System.IO;
using System.Text.Json;
using OwOWinDeployer.Core.Backup;

namespace OwOWinDeployer.App.Services.Infra;

/// <summary>One file to put into the data folder at the next start. No content: remove it.</summary>
/// <param name="Exact">As it is (an undo); otherwise merged with what this computer has.</param>
/// <param name="Other">The backup is from another computer.</param>
public sealed record PendingFile(string Path, byte[]? Content, bool Exact = false, bool Other = false);

public sealed record StartRestoreResult(bool Ok, int Files, string Problem = "");

/// <summary>The app keeps its files in memory and writes them back, so a restore only takes effect at the next start,
/// before anything is read: the files wait in <c>restore-pending</c>. Its <c>pending.json</c> is written last and removed
/// first, so a crash anywhere leaves either nothing to do or the same thing to do again.</summary>
public static class PendingRestore
{
    private const string FolderName = "restore-pending", ManifestName = "pending.json", OriginalsName = "originals";
    private const int MostAttempts = 3;

    private sealed class Manifest
    {
        public int Version { get; set; } = 1;
        /// <summary>Undo files of the same restore, to be carried on into the one made at the start.</summary>
        public List<string> Links { get; set; } = new();
        /// <summary>Undo files being carried out; removed once that worked.</summary>
        public List<string> Consumes { get; set; } = new();
        public List<Item> Files { get; set; } = new();
    }

    private sealed class Item
    {
        public string Path { get; set; } = "";
        public string? Entry { get; set; }
        public bool Exact { get; set; }
        public bool Other { get; set; }
    }

    private static string Folder(string root) => Path.Combine(root, FolderName);
    public static string UndoFolder(string root) => Path.Combine(root, "restore-undo");

    private static Manifest? ReadManifest(string root)
    {
        var file = Path.Combine(Folder(root), ManifestName);
        try { return File.Exists(file) ? JsonSerializer.Deserialize<Manifest>(File.ReadAllText(file)) : null; }
        catch (Exception e) when (e is IOException or UnauthorizedAccessException or JsonException) { return null; }
    }

    public static bool Exists(string root) => File.Exists(Path.Combine(Folder(root), ManifestName));

    /// <summary>What waits: its undo files, and whether it restores anything (rather than only undoing).</summary>
    public static (List<string> Links, List<string> Consumes, bool Restores) Info(string root)
        => ReadManifest(root) is { } m ? (m.Links, m.Consumes, m.Files.Any(f => !f.Exact)) : (new(), new(), false);

    /// <summary>Adds to what already waits; for the same file the later choice wins.</summary>
    public static void Stage(string root, IEnumerable<PendingFile> files, string? link = null, string? consume = null)
    {
        var all = new Dictionary<string, PendingFile>(StringComparer.OrdinalIgnoreCase);
        var manifest = new Manifest();
        if (ReadManifest(root) is { } old)
        {
            manifest.Links = old.Links;
            manifest.Consumes = old.Consumes;
            foreach (var item in old.Files)
                all[item.Path] = new(item.Path, item.Entry is null ? null : File.ReadAllBytes(Path.Combine(Folder(root), item.Entry)), item.Exact, item.Other);
        }
        foreach (var file in files)
        {
            if (AppData.GroupOf(file.Path) is null) throw new InvalidDataException(file.Path);
            all[file.Path] = file;
        }
        if (link is not null) manifest.Links.Add(link);
        if (consume is not null) manifest.Consumes.Add(consume);

        var next = Folder(root) + ".new";
        if (Directory.Exists(next)) Directory.Delete(next, true);
        Directory.CreateDirectory(next);
        foreach (var file in all.Values)
        {
            var entry = file.Content is null ? null : $"{manifest.Files.Count + 1:D5}";
            if (entry is not null) File.WriteAllBytes(Path.Combine(next, entry), file.Content!);
            manifest.Files.Add(new Item { Path = file.Path, Entry = entry, Exact = file.Exact, Other = file.Other });
        }
        File.WriteAllText(Path.Combine(next, ManifestName), JsonSerializer.Serialize(manifest));
        Discard(root);
        Directory.Move(next, Folder(root));
    }

    public static void Discard(string root)
    {
        var folder = Folder(root);
        if (!Directory.Exists(folder)) return;
        File.Delete(Path.Combine(folder, ManifestName));
        Directory.Delete(folder, true);
    }

    /// <summary>Called at start, before any of the app's files is read. Never throws; null when nothing waited.</summary>
    /// <param name="write">For tests: how a file is written.</param>
    public static StartRestoreResult? ApplyAtStart(string root, Action<string, byte[]?>? write = null)
    {
        try
        {
            if (!Directory.Exists(Folder(root))) return null;
            // Without the manifest the files were never all there, or have all been applied.
            if (!Exists(root)) { Directory.Delete(Folder(root), true); return null; }
            return Apply(root, write ?? Put);
        }
        catch (Exception e)
        {
            SetAside(root);
            AuditLog.App($"套用待恢复的数据失败，已搁置：{e.Message}");
            return new(false, 0, e.Message);
        }
    }

    private static StartRestoreResult Apply(string root, Action<string, byte[]?> write)
    {
        var folder = Folder(root);
        var manifest = ReadManifest(root) ?? throw new InvalidDataException(ManifestName);
        if (manifest.Version != 1) throw new InvalidDataException("version");

        // Something that brings the app down in here must not do so at every start.
        var counter = Path.Combine(folder, "attempts");
        var attempts = File.Exists(counter) && int.TryParse(File.ReadAllText(counter), out var n) ? n : 0;
        if (attempts >= MostAttempts) throw new InvalidDataException("attempts");
        File.WriteAllText(counter, (attempts + 1).ToString());

        var undo = UndoFolder(root);
        var links = manifest.Links.Where(IsUndoName).Select(l => Path.Combine(undo, l)).Where(File.Exists).ToList();
        var plan = new List<(string Target, byte[]? Content, byte[]? Before, bool Exact)>();
        foreach (var item in manifest.Files)
        {
            if (AppData.GroupOf(item.Path) is null || (item.Entry is not null && item.Entry != Path.GetFileName(item.Entry)))
                throw new InvalidDataException(item.Path);
            var target = Path.Combine(root, item.Path);
            if (ThroughLink(root, target)) throw new InvalidDataException(item.Path);
            var before = File.Exists(target) ? File.ReadAllBytes(target) : null;
            var content = item.Entry is null ? null : File.ReadAllBytes(Path.Combine(folder, item.Entry));
            if (content is not null && !item.Exact) content = AppRestore.Merge(item.Path, content, before, item.Other);
            plan.Add((target, content, before, item.Exact));
        }

        var marker = Path.Combine(folder, OriginalsName);
        var targets = plan.Where(p => !p.Exact).Select(p => p.Target).ToList();
        if (targets.Count > 0 && !File.Exists(marker))
        {
            var file = Restore.NewUndoFile(undo);
            Restore.WriteUndo(file, links.FirstOrDefault(), targets);
            File.WriteAllText(marker, Path.GetFileName(file));
            foreach (var link in links.Take(1)) File.Delete(link);
            BackupWriter.Prune(undo, "undo-*.zip", 5);
        }

        var done = 0;
        try
        {
            foreach (var (target, content, _, _) in plan) { write(target, content); done++; }
        }
        catch (Exception e) when (e is IOException or UnauthorizedAccessException)
        {
            // All or nothing: a half restored set of files could mean something nobody chose.
            foreach (var (target, _, before, _) in plan.Take(done))
                try { Put(target, before); }
                catch (Exception again) when (again is IOException or UnauthorizedAccessException) { }
            SetAside(root);
            AuditLog.App($"恢复应用数据没有完成，已改回原样：{e.Message}");
            return new(false, 0, e.Message);
        }

        foreach (var name in manifest.Consumes.Where(IsUndoName))
            try { File.Delete(Path.Combine(undo, name)); }
            catch (Exception e) when (e is IOException or UnauthorizedAccessException) { }
        Discard(root);
        AuditLog.Action($"启动时恢复了应用数据：{done} 个文件");
        return new(true, done);
    }

    private static bool IsUndoName(string name) => name == Path.GetFileName(name) && name.StartsWith("undo-", StringComparison.Ordinal);

    private static bool ThroughLink(string root, string target)
    {
        var stop = Path.GetFullPath(root).TrimEnd('\\');
        for (var at = Path.GetFullPath(target); at.Length > stop.Length; at = Path.GetDirectoryName(at)!)
            if ((File.Exists(at) || Directory.Exists(at)) && File.GetAttributes(at).HasFlag(FileAttributes.ReparsePoint)) return true;
        return false;
    }

    private static void Put(string target, byte[]? content)
    {
        for (var attempt = 1; ; attempt++)
            try
            {
                if (content is null) { if (File.Exists(target)) File.Delete(target); return; }
                Directory.CreateDirectory(Path.GetDirectoryName(target)!);
                File.WriteAllBytes(target + ".tmp", content);
                File.Move(target + ".tmp", target, true);
                return;
            }
            catch (Exception e) when (attempt < 5 && e is IOException or UnauthorizedAccessException) { Thread.Sleep(150); }
    }

    /// <summary>Keeps what could not be applied out of the way; only the latest such folder is kept.</summary>
    private static void SetAside(string root)
    {
        try
        {
            foreach (var old in Directory.GetDirectories(root, "restore-failed*")) Directory.Delete(old, true);
            Directory.Move(Folder(root), Path.Combine(root, "restore-failed"));
        }
        catch (Exception e) when (e is IOException or UnauthorizedAccessException)
        {
            try { File.Delete(Path.Combine(Folder(root), ManifestName)); }
            catch (Exception again) when (again is IOException or UnauthorizedAccessException) { }
        }
    }
}
