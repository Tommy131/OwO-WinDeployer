using System.Diagnostics;
using System.IO.Compression;
using System.Text;
using System.Text.Json;
using System.Text.RegularExpressions;
using OwOWinDeployer.Core.Config;

namespace OwOWinDeployer.Core.Backup;

public enum RestoreStatus
{
    New, Changed, Same,
    /// <summary>One of the user's own entries whose place does not exist here.</summary>
    NeedsLocation,
    /// <summary>A link whose target does not exist, or whose place is taken by a real folder.</summary>
    Unavailable,
    /// <summary>Not a place this program writes to on the word of a backup file.</summary>
    Blocked,
}

public sealed class RestoreItem
{
    public required string Source { get; init; }
    public required string StoredPath { get; init; }
    public BackupFile? File { get; init; }
    public BackupLink? Link { get; init; }
    public string? Target { get; init; }
    public string? LinkTarget { get; init; }
    public RestoreStatus Status { get; set; }
    /// <summary>Masked values this machine has nothing to fill in with.</summary>
    public int MissingSecrets { get; set; }
    /// <summary>Runs on its own if written here (the Startup folder): shown, and off by default.</summary>
    public bool Autorun { get; set; }
    public bool Selected { get; set; }
    /// <summary>When the backup's copy was last changed, else when the backup was made (UTC).</summary>
    public DateTime? BackupTime { get; set; }
    public DateTime? LocalTime { get; set; }
    public bool LocalIsNewer => Status == RestoreStatus.Changed && LocalTime > BackupTime;
    internal byte[]? Content { get; set; }
    public bool CanRestore => Status is RestoreStatus.New or RestoreStatus.Changed;
}

public sealed record RestoreReport(int Written, int Links, List<(string Path, string Reason)> Failed, List<string> NeedSecrets, string? UndoFile);

public static class Restore
{
    private sealed class UndoLog
    {
        public Dictionary<string, string> Overwritten { get; set; } = new();   // entry name → target
        public List<string> Created { get; set; } = new();
        public List<string> CreatedLinks { get; set; } = new();
    }

    private const string UndoName = "undo.json";

    /// <summary>What restoring would do. <paramref name="relocations"/> maps a custom entry's id to the place
    /// the user chose for it on this machine.</summary>
    public static List<RestoreItem> Plan(string zipFile, IReadOnlyList<Recipe> recipes, PathTokens tokens,
        IReadOnlyDictionary<string, string>? relocations = null)
    {
        var manifest = BackupWriter.ReadManifest(zipFile);
        var items = new List<RestoreItem>();
        using var zip = ZipFile.OpenRead(zipFile);

        foreach (var file in manifest.Files)
        {
            var (target, status) = Locate(file.Path, file.Source, manifest, recipes, tokens, relocations, file.Keys);
            var item = new RestoreItem { Source = file.Source, StoredPath = file.Path, File = file, Target = target, Status = status };
            items.Add(item);
            item.BackupTime = file.Modified ?? manifest.CreatedAt.ToUniversalTime();
            if (status == RestoreStatus.New && tokens.InAppData(target!)) item.Status = RestoreStatus.Blocked;
            if (item.Status != RestoreStatus.New) continue;

            var entry = zip.GetEntry(file.Entry);
            if (entry is null || entry.Length > BackupWriter.MaxFileSize) { item.Status = RestoreStatus.Blocked; continue; }
            using var stream = entry.Open();
            using var memory = new MemoryStream();
            stream.CopyTo(memory);
            Prepare(item, memory.ToArray());
            item.Autorun = target!.Contains("\\Start Menu\\Programs\\Startup\\", StringComparison.OrdinalIgnoreCase);
            item.Selected = item.CanRestore && !item.Autorun;
        }

        var arriving = items.Where(i => i.CanRestore).Select(i => i.Target!).ToList();
        foreach (var link in manifest.Links)
        {
            var (path, status) = Locate(link.Path, link.Source, manifest, recipes, tokens, relocations, null, isLink: true);
            var target = tokens.Expand(link.Target);
            var item = new RestoreItem { Source = link.Source, StoredPath = link.Path, Link = link, Target = path, LinkTarget = target, Status = status };
            items.Add(item);
            if (status == RestoreStatus.New && tokens.InAppData(path!)) item.Status = RestoreStatus.Blocked;
            if (item.Status != RestoreStatus.New) continue;

            var existing = new DirectoryInfo(path!);
            if (target is null || target.Contains('"') || target.Contains('%')) item.Status = RestoreStatus.Blocked;
            else if (existing.LinkTarget is { } now && Path.GetFullPath(now, existing.Parent!.FullName).TrimEnd('\\').Equals(target.TrimEnd('\\'), StringComparison.OrdinalIgnoreCase))
                item.Status = RestoreStatus.Same;
            else if (existing.Exists || System.IO.File.Exists(path)) item.Status = RestoreStatus.Unavailable;
            else if (!Directory.Exists(target) && !arriving.Any(a => a.StartsWith(target + "\\", StringComparison.OrdinalIgnoreCase)))
                item.Status = RestoreStatus.Unavailable;
            item.Selected = item.CanRestore;
        }
        return items;
    }

    private static (string? Target, RestoreStatus Status) Locate(string stored, string source, BackupManifest manifest,
        IReadOnlyList<Recipe> recipes, PathTokens tokens, IReadOnlyDictionary<string, string>? relocations,
        List<string>? keys, bool isLink = false)
    {
        var target = tokens.Expand(stored);

        if (source.StartsWith(BackupScanner.CustomPrefix, StringComparison.Ordinal))
        {
            var id = source[BackupScanner.CustomPrefix.Length..];
            if (manifest.Custom.FirstOrDefault(c => c.Id == id) is not { } custom || keys is not null) return (target, RestoreStatus.Blocked);
            if (tokens.Expand(custom.Path) is not { } root) return (null, RestoreStatus.Blocked);
            if (target is null || !Within(target, root, custom.IsFolder)) return (target, RestoreStatus.Blocked);
            if (relocations is not null && relocations.TryGetValue(id, out var chosen))
                target = chosen.TrimEnd('\\') + target[root.TrimEnd('\\').Length..];
            else if (Path.IsPathFullyQualified(custom.Path) && !Directory.Exists(Path.GetDirectoryName(root)))
                return (target, RestoreStatus.NeedsLocation);   // a fixed path such as E:\work that is not here
            return Protected.IsAgentLogin(target) ? (target, RestoreStatus.Blocked) : (target, RestoreStatus.New);
        }

        if (target is null || recipes.FirstOrDefault(r => r.Id == source) is not { } recipe) return (target, RestoreStatus.Blocked);
        if (keys is not null)
        {
            var allowed = recipe.Sections.Any(s => string.Equals(tokens.Expand(s.File), target, StringComparison.OrdinalIgnoreCase)
                && keys.All(s.Keys.Contains));
            return (target, allowed ? RestoreStatus.New : RestoreStatus.Blocked);
        }
        var ok = !Protected.IsAgentLogin(target)
            && recipe.Files.Concat(recipe.Sensitive).Any(p => tokens.Expand(p) is { } pattern && Matches(target, pattern, isLink));
        return (target, ok ? RestoreStatus.New : RestoreStatus.Blocked);
    }

    private static bool Within(string path, string root, bool isFolder)
        => isFolder ? path.StartsWith(root.TrimEnd('\\') + "\\", StringComparison.OrdinalIgnoreCase)
                    : path.Equals(root, StringComparison.OrdinalIgnoreCase);

    private static bool Matches(string path, string pattern, bool isLink)
    {
        var regex = Regex.Escape(pattern).Replace("\\*\\*", ".*").Replace("\\*", "[^\\\\]*").Replace("\\?", "[^\\\\]");
        if (Regex.IsMatch(path, "^" + regex + "$", RegexOptions.IgnoreCase)) return true;
        // A link may also be the folder a "**" pattern starts from.
        return isLink && pattern.EndsWith("\\**", StringComparison.Ordinal) && Matches(path, pattern[..^3], false);
    }

    /// <summary>Works out the bytes to write and whether they differ from what is there.</summary>
    private static void Prepare(RestoreItem item, byte[] stored)
    {
        var target = item.Target!;
        try
        {
            var exists = System.IO.File.Exists(target);
            var local = exists ? Content.ReadAll(target) : null;
            if (exists) item.LocalTime = System.IO.File.GetLastWriteTimeUtc(target);
            var content = stored;

            if (item.File!.Keys is { } keys)
            {
                var root = exists ? JsonSections.Parse(target) : new();
                if (root is null) { item.Status = RestoreStatus.Blocked; return; }
                var current = JsonSections.Extract(target, keys);
                var (text, missing) = Secrets.Unredact(Encoding.UTF8.GetString(stored), current is null ? null : JsonSections.Text(current));
                if (JsonNode_Parse(text) is not { } part) { item.Status = RestoreStatus.Blocked; return; }
                var before = JsonSections.Text(root);
                JsonSections.Merge(root, part);
                var after = JsonSections.Text(root);
                item.MissingSecrets = missing;
                item.Content = Encoding.UTF8.GetBytes(after);
                item.Status = !exists ? RestoreStatus.New : before == after ? RestoreStatus.Same : RestoreStatus.Changed;
                return;
            }

            if (item.File.Redacted && Content.Decode(stored) is { } masked)
            {
                var (text, missing) = Secrets.Unredact(masked.Text, local is null ? null : Content.Decode(local)?.Text);
                item.MissingSecrets = missing;
                content = Content.Encode(text, masked.Encoding);
            }
            item.Content = content;
            item.Status = local is null ? RestoreStatus.New : local.AsSpan().SequenceEqual(content) ? RestoreStatus.Same : RestoreStatus.Changed;
        }
        catch (Exception e) when (e is IOException or UnauthorizedAccessException or JsonException) { item.Status = RestoreStatus.Blocked; }
    }

    private static System.Text.Json.Nodes.JsonObject? JsonNode_Parse(string text)
    {
        try { return System.Text.Json.Nodes.JsonNode.Parse(text) as System.Text.Json.Nodes.JsonObject; }
        catch (JsonException) { return null; }
    }

    /// <summary>Writes the selected items. Everything about to be overwritten is saved to
    /// <paramref name="undoDir"/> first; if that fails nothing is changed.</summary>
    public static RestoreReport Apply(IReadOnlyList<RestoreItem> plan, string undoDir)
    {
        var chosen = plan.Where(i => i.Selected && i.CanRestore).ToList();
        var failed = new List<(string, string)>();
        if (chosen.Count == 0) return new RestoreReport(0, 0, failed, new(), null);

        var undoFile = NewUndoFile(undoDir);
        WriteUndo(undoFile, null, chosen.Where(i => i.File is not null).Select(i => i.Target!), chosen.Where(i => i.Link is not null).Select(i => i.Target!));

        var written = 0;
        var needSecrets = new List<string>();
        foreach (var item in chosen.Where(i => i.File is not null))
        {
            try
            {
                Write(item.Target!, item.Content!);
                if (Protected.LooksSecret(item.Target!)) EnvCapture.HardenAcl(item.Target!);
                if (item.MissingSecrets > 0) needSecrets.Add(item.Target!);
                written++;
            }
            catch (Exception e) when (e is IOException or UnauthorizedAccessException) { failed.Add((item.Target!, e.Message)); }
        }

        var links = 0;
        foreach (var item in chosen.Where(i => i.Link is not null))
        {
            if (CreateJunction(item.Target!, item.LinkTarget!)) links++;
            else failed.Add((item.Target!, "link"));
        }

        BackupWriter.Prune(undoDir, "undo-*.zip", 5);
        return new RestoreReport(written, links, failed, needSecrets, undoFile);
    }

    public static string NewUndoFile(string undoDir) => Path.Combine(undoDir, $"undo-{DateTime.Now:yyyyMMdd-HHmmss-fff}.zip");

    /// <summary>Saves what <paramref name="targets"/> hold now, so that <see cref="Undo"/> can put it back; a target that
    /// does not exist will be removed by it. <paramref name="mergeFrom"/> is an earlier undo file to carry on: what it
    /// has of a target is older and wins.</summary>
    public static void WriteUndo(string undoFile, string? mergeFrom, IEnumerable<string> targets, IEnumerable<string>? links = null)
    {
        var log = new UndoLog();
        var seen = new HashSet<string>(StringComparer.OrdinalIgnoreCase);
        var partial = undoFile + ".partial";
        Directory.CreateDirectory(Path.GetDirectoryName(Path.GetFullPath(undoFile))!);
        using (var zip = new ZipArchive(System.IO.File.Create(partial), ZipArchiveMode.Create))
        {
            void Keep(string target, byte[] content)
            {
                var name = $"files/{log.Overwritten.Count + 1:D5}";
                using var stream = zip.CreateEntry(name).Open();
                stream.Write(content);
                log.Overwritten[name] = target;
            }

            if (mergeFrom is not null && System.IO.File.Exists(mergeFrom))
            {
                using var earlier = ZipFile.OpenRead(mergeFrom);
                var old = ReadLog(earlier);
                foreach (var (name, target) in old.Overwritten)
                    if (seen.Add(target)) Keep(target, ReadEntry(earlier, name));
                log.Created.AddRange(old.Created.Where(seen.Add));
                log.CreatedLinks.AddRange(old.CreatedLinks);
            }

            foreach (var target in targets.Where(seen.Add))
            {
                if (!System.IO.File.Exists(target)) log.Created.Add(target);
                else Keep(target, Content.ReadAll(target));
            }
            if (links is not null) log.CreatedLinks.AddRange(links);
            using var entry = zip.CreateEntry(UndoName).Open();
            JsonSerializer.Serialize(entry, log, BackupWriter.Json);
        }
        System.IO.File.Move(partial, undoFile, true);
    }

    private static UndoLog ReadLog(ZipArchive zip)
    {
        using var stream = (zip.GetEntry(UndoName) ?? throw new InvalidDataException("not an undo file")).Open();
        return JsonSerializer.Deserialize<UndoLog>(stream, BackupWriter.Json) ?? throw new InvalidDataException("empty undo file");
    }

    private static byte[] ReadEntry(ZipArchive zip, string name)
    {
        using var stream = (zip.GetEntry(name) ?? throw new InvalidDataException("incomplete undo file")).Open();
        using var memory = new MemoryStream();
        stream.CopyTo(memory);
        return memory.ToArray();
    }

    /// <summary>Puts back what <see cref="Apply"/> overwrote and removes what it created.</summary>
    /// <param name="defer">Gets each file first (content null: to be removed) and returns true to take it over.</param>
    public static List<(string Path, string Reason)> Undo(string undoFile, Func<string, byte[]?, bool>? defer = null)
    {
        var failed = new List<(string, string)>();
        using var zip = ZipFile.OpenRead(undoFile);
        var log = ReadLog(zip);

        void Try(string path, Action action)
        {
            try { action(); }
            catch (Exception e) when (e is IOException or UnauthorizedAccessException) { failed.Add((path, e.Message)); }
        }

        foreach (var link in log.CreatedLinks)
            Try(link, () => { if (new DirectoryInfo(link).LinkTarget is not null) Directory.Delete(link); });
        foreach (var path in log.Created)
            Try(path, () => { if (defer?.Invoke(path, null) != true) System.IO.File.Delete(path); });
        foreach (var (name, target) in log.Overwritten)
            Try(target, () =>
            {
                var content = ReadEntry(zip, name);
                if (defer?.Invoke(target, content) != true) Write(target, content);
            });
        return failed;
    }

    /// <summary>Writes through the existing file, so a hidden file stays hidden and a linked dotfile stays a link.</summary>
    private static void Write(string target, byte[] content)
    {
        Directory.CreateDirectory(Path.GetDirectoryName(target)!);
        using var stream = new FileStream(target, FileMode.OpenOrCreate, FileAccess.Write, FileShare.Read);
        stream.SetLength(0);
        stream.Write(content);
    }

    /// <summary>A junction needs no administrator rights, unlike a symbolic link.</summary>
    private static bool CreateJunction(string link, string target)
    {
        if (link.Contains('"') || link.Contains('%') || !Directory.Exists(target)) return false;
        try
        {
            Directory.CreateDirectory(Path.GetDirectoryName(link)!);
            using var process = Process.Start(new ProcessStartInfo("cmd.exe", $"/d /c mklink /J \"{link}\" \"{target}\"")
                { CreateNoWindow = true, UseShellExecute = false, RedirectStandardOutput = true, RedirectStandardError = true });
            process!.WaitForExit(10_000);
            return process.HasExited && process.ExitCode == 0;
        }
        catch (Exception e) when (e is IOException or System.ComponentModel.Win32Exception or InvalidOperationException) { return false; }
    }
}
