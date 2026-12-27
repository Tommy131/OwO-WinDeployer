using System.ComponentModel;
using System.IO;
using System.IO.Compression;
using System.Runtime.InteropServices;
using System.Text;

namespace OwOWinDeployer.App.Services.Pets;

internal static class PetBundleStorage
{
    internal const int MaxBackups = 7;
    private const string Journal = "pet-bundle.pending", Scratch = "pet-bundle.tmp", Discard = "pet-bundle.done";
    private const string Staged = "pet-bundle-staged.zip", Before = "before/", Missing = "missing/";
    private const string Backups = "pet-bundle-backups";

    internal static string DailyFolder => "pet-backups";
    internal static string DailyFile => $"pet-care-{DateTime.Now:yyyy-MM-dd}.json";

    internal static Dictionary<string, byte[]?> Capture(string careFile, out IReadOnlyList<string> skippedDesigns)
    {
        var root = Root(careFile);
        var files = new Dictionary<string, byte[]?>(StringComparer.OrdinalIgnoreCase);
        var skipped = new List<string>();
        var ids = new HashSet<string>(PetLibrary.BuiltInIds, StringComparer.Ordinal);
        long total = 0;
        foreach (var name in SavePaths(root).Order(StringComparer.OrdinalIgnoreCase))
        {
            if (name.Equals(PetBundle.Care, StringComparison.OrdinalIgnoreCase)) continue;
            var design = name.EndsWith(PetLibrary.Extension, StringComparison.OrdinalIgnoreCase);
            byte[]? bytes;
            try
            {
                bytes = Read(Target(root, name), PetBundle.FileLimit(name));
                if (bytes == null) continue;
                if (design)
                {
                    var id = PetBundle.ReadDesign(bytes).Id;
                    if (!PetBundle.IsPetId(id) || name.Count(c => c == '\\') == 1 && !ids.Add(id)) throw PetBundle.Invalid();
                }
            }
            catch (Exception e) when (design && (e is IOException or UnauthorizedAccessException or PetDesignException or DecoderFallbackException))
            {
                skipped.Add(name);
                continue;
            }
            total += bytes.Length;
            if (files.Count >= PetBundle.MaxFiles || total > PetBundle.MaxBytes) throw PetBundle.TooLarge();
            if (!files.TryAdd(name, bytes)) throw PetBundle.Invalid();
        }
        skippedDesigns = skipped;
        return files;
    }

    private static IEnumerable<string> SavePaths(string root)
    {
        yield return PetBundle.Care;
        yield return PetBundle.Moods;
        foreach (var name in Walk("pets", "replaced").Concat(Walk("pet-diary", null))) yield return name;

        IEnumerable<string> Walk(string name, string? history)
        {
            var folder = Target(root, name);
            if (!Directory.Exists(folder)) yield break;
            foreach (var file in Scan(folder)) yield return file;
            foreach (var child in Directory.EnumerateDirectories(folder))
                if (history == null ? PetBundle.IsPetId(Path.GetFileName(child).ToLowerInvariant()) : Path.GetFileName(child).Equals(history, StringComparison.OrdinalIgnoreCase))
                    foreach (var file in Scan(child)) yield return file;
        }

        IEnumerable<string> Scan(string folder)
        {
            Safe(folder);
            foreach (var path in Directory.EnumerateFiles(folder, "*.json"))
            {
                var name = Path.GetRelativePath(root, path);
                if (PetBundle.IsPath(name)) yield return name;
            }
        }
    }

    internal static void Replace(string careFile, Dictionary<string, byte[]?> incoming, byte[] household,
        string selected, string localSelected, Action<int>? checkpoint)
    {
        var root = Root(careFile);
        var daily = $@"{DailyFolder}\{DailyFile}";
        var dailyFolder = Target(root, DailyFolder);
        var dailyPaths = Directory.Exists(dailyFolder) ? Directory.EnumerateFiles(dailyFolder, "pet-care-*.json")
            .Select(f => Path.GetRelativePath(root, f)) : Enumerable.Empty<string>();
        var paths = SavePaths(root).Concat(incoming.Keys).Append(PetBundle.Selection).Concat(dailyPaths).Append(daily)
            .Distinct(StringComparer.OrdinalIgnoreCase).ToArray();
        var folder = Target(root, Backups);
        Directory.CreateDirectory(folder);
        var backup = Path.Combine(folder, $"handoff-{DateTime.UtcNow:yyyyMMdd-HHmmss-fffffff}-{Guid.NewGuid():N}.zip");
        var journal = Target(root, Journal);
        WriteJournal(root, paths, household, localSelected, journal);
        try
        {
            var written = 0;
            foreach (var path in paths)
            {
                var content = path == PetBundle.Selection ? Encoding.UTF8.GetBytes(selected)
                    : path.Equals(daily, StringComparison.OrdinalIgnoreCase) ? incoming[PetBundle.Care]
                    : incoming.GetValueOrDefault(path);
                Put(root, Target(root, path), content);
                checkpoint?.Invoke(++written);
            }
            // Publishing the rollback data as a backup commits all the changes together.
            if (MatchesNewest(folder, journal)) Finish(root);
            else Move(journal, backup);
        }
        catch (Exception e) when (e is IOException or UnauthorizedAccessException)
        {
            TryRecover(careFile);
            throw;
        }
        TrimBackups(folder);
    }

    internal static bool IsPending(string careFile)
    {
        try { return Exists(Target(Root(careFile), Journal)); }
        catch (Exception e) when (e is IOException or UnauthorizedAccessException) { return true; }
    }

    internal static bool TryRecover(string careFile)
    {
        try { Recover(careFile); return true; }
        catch (Exception e) when (e is IOException or UnauthorizedAccessException or InvalidDataException) { return false; }
    }

    private static void Recover(string careFile)
    {
        var root = Root(careFile);
        var journal = Target(root, Journal);
        if (!Exists(journal)) return;
        using (var stream = File.OpenRead(journal))
        {
            // Read journals left by versions that used the transfer envelope for rollback.
            if (stream.ReadByte() == 'P')
            {
                stream.Position = 0;
                using var archive = new ZipArchive(stream, ZipArchiveMode.Read);
                var plan = new Dictionary<string, ZipArchiveEntry?>(StringComparer.OrdinalIgnoreCase);
                foreach (var entry in archive.Entries)
                {
                    var missing = entry.FullName.StartsWith(Missing, StringComparison.Ordinal);
                    var prefix = missing ? Missing : Before;
                    if (!entry.FullName.StartsWith(prefix, StringComparison.Ordinal)) continue;
                    var path = entry.FullName[prefix.Length..].Replace('/', '\\');
                    if (!(PetBundle.IsPath(path) || path == PetBundle.Selection || IsDaily(path))
                        || !plan.TryAdd(path, missing ? null : entry)) throw PetBundle.Invalid();
                }
                if (!plan.ContainsKey(PetBundle.Care)) throw PetBundle.Invalid();
                foreach (var (path, entry) in plan) RestoreFile(root, path, entry == null ? null : entry.Open);
            }
            else
            {
                var (files, _) = PetBundle.Decode(Read(journal, PetBundle.MaxJournalBytes)!, journal: true);
                foreach (var (path, bytes) in files)
                    RestoreFile(root, path, bytes == null ? null : () => new MemoryStream(bytes, writable: false));
            }
        }
        Finish(root);
    }

    private static void RestoreFile(string root, string path, Func<Stream>? open)
    {
        var target = Target(root, path);
        if (open == null) { Put(root, target, null); return; }
        if (Exists(target))
        {
            using var existing = new FileStream(target, FileMode.Open, FileAccess.Read, FileShare.ReadWrite | FileShare.Delete);
            using var before = open();
            if (Same(existing, before)) return;
        }
        using var content = open();
        PutFile(root, target, stream => content.CopyTo(stream));
    }

    private static bool Same(Stream first, Stream second)
    {
        Span<byte> a = stackalloc byte[8192], b = stackalloc byte[8192];
        while (true)
        {
            var count = first.ReadAtLeast(a, a.Length, throwOnEndOfStream: false);
            if (count != second.ReadAtLeast(b, b.Length, throwOnEndOfStream: false) || !a[..count].SequenceEqual(b[..count])) return false;
            if (count < a.Length) return true;
        }
    }

    private static bool Exists(string path)
    {
        try { File.GetAttributes(path); return true; }
        catch (Exception e) when (e is FileNotFoundException or DirectoryNotFoundException) { return false; }
    }

    internal static string? ReadSelection(string careFile) => Read(Target(Root(careFile), PetBundle.Selection), 32) is { } bytes
        ? PetBundle.DecodeText(bytes) : null;

    internal static void ClearSelection(string careFile)
    {
        var root = Root(careFile);
        Put(root, Target(root, PetBundle.Selection), null);
    }

    internal static void WriteHome(string root, byte[] content) => Put(root, Target(root, "pet-home.json"), content, "pet-home.tmp");

    internal static void KeepWaitingEdits(string careFile, string name, byte[] content)
    {
        var root = Root(careFile);
        Put(root, Target(root, name), content, name + ".tmp");
    }

    private static void WriteJournal(string root, string[] paths, byte[] household, string selected, string journal)
    {
        var staged = Target(root, Staged);
        File.Delete(staged);
        using (var stream = new FileStream(staged, FileMode.CreateNew, FileAccess.Write, FileShare.None))
        {
            using (var zip = new ZipArchive(stream, ZipArchiveMode.Create, leaveOpen: true))
            {
                foreach (var path in paths)
                {
                    if (!(PetBundle.IsPath(path) || path == PetBundle.Selection || IsDaily(path))) throw PetBundle.Invalid();
                    var target = Target(root, path);
                    var entry = path.Replace('\\', '/');
                    if (Directory.Exists(target)) throw PetBundle.Invalid();
                    if (!Exists(target)) { zip.CreateEntry(Missing + entry); continue; }
                    using var source = File.OpenRead(target);
                    using var copy = zip.CreateEntry(Before + entry).Open();
                    source.CopyTo(copy);
                }
                using (var state = zip.CreateEntry("pet-care.json").Open()) state.Write(household);
                using (var selection = zip.CreateEntry("selection").Open()) selection.Write(Encoding.UTF8.GetBytes(selected));
            }
            stream.Flush(flushToDisk: true);
        }
        Move(staged, journal);
    }

    private static IEnumerable<string> HandoffBackups(string folder) => Directory.EnumerateFiles(folder, "handoff-*")
        .Where(f => f.EndsWith(".zip", StringComparison.OrdinalIgnoreCase) || f.EndsWith(".petbundle", StringComparison.OrdinalIgnoreCase))
        .OrderByDescending(f => f, StringComparer.Ordinal);

    private static bool MatchesNewest(string folder, string journal)
    {
        try { return HandoffBackups(folder).FirstOrDefault() is { } newest && SameBackup(journal, newest); }
        catch (Exception e) when (e is IOException or UnauthorizedAccessException or InvalidDataException) { return false; }
    }

    private static void TrimBackups(string folder)
    {
        try
        {
            foreach (var file in HandoffBackups(folder).Skip(MaxBackups).ToArray()) { Safe(file); File.Delete(file); }
        }
        catch (Exception e) when (e is IOException or UnauthorizedAccessException or InvalidDataException) { }
    }

    private static bool SameBackup(string first, string second)
    {
        if (!second.EndsWith(".zip", StringComparison.OrdinalIgnoreCase)) return false;
        Safe(second);
        using var a = ZipFile.OpenRead(first);
        using var b = ZipFile.OpenRead(second);
        var saved = a.Entries.Where(e => !e.FullName.StartsWith(Missing, StringComparison.Ordinal)).ToArray();
        return saved.Length == b.Entries.Count(e => !e.FullName.StartsWith(Missing, StringComparison.Ordinal))
            && saved.All(entry =>
            {
                if (b.GetEntry(entry.FullName) is not { } other || entry.Length != other.Length) return false;
                using var left = entry.Open();
                using var right = other.Open();
                return Same(left, right);
            });
    }

    private static bool IsDaily(string path) => path.StartsWith(DailyFolder + "\\", StringComparison.OrdinalIgnoreCase)
        && Path.GetFileName(path) is { } name && path.Length == DailyFolder.Length + 1 + name.Length
        && name.StartsWith("pet-care-", StringComparison.OrdinalIgnoreCase) && name.EndsWith(".json", StringComparison.OrdinalIgnoreCase)
        && AppData.GroupOf($@"pets\{name}{PetLibrary.Extension}") == AppData.Pets;

    private static void Finish(string root)
    {
        // Renaming the journal is the commit. A leftover discard file is never replayed.
        var discard = Target(root, Discard);
        Move(Target(root, Journal), discard);
        Clean(discard);
    }

    private static string Root(string careFile) => Path.GetDirectoryName(Path.GetFullPath(careFile))!;

    private static string Target(string root, string relative)
    {
        var path = root;
        foreach (var part in relative.Split('\\'))
        {
            path = Path.Combine(path, part);
            Safe(path);
        }
        return path;
    }

    private static void Safe(string path)
    {
        try
        {
            if ((File.GetAttributes(path) & FileAttributes.ReparsePoint) != 0) throw PetBundle.Invalid();
        }
        catch (Exception e) when (e is FileNotFoundException or DirectoryNotFoundException) { }
    }

    private static byte[]? Read(string file, int max)
    {
        Safe(file);
        try
        {
            using var stream = File.OpenRead(file);
            if (stream.Length > max) throw PetBundle.TooLarge();
            var bytes = new byte[(int)stream.Length];
            stream.ReadExactly(bytes);
            if (stream.ReadByte() != -1) throw PetBundle.TooLarge();
            return bytes;
        }
        catch (Exception e) when (e is FileNotFoundException or DirectoryNotFoundException) { return null; }
    }

    private static void Put(string root, string target, byte[]? content, string tempName = Scratch)
    {
        if (content == null)
        {
            if (!Exists(target)) return;
            var discard = Target(root, Discard);
            Move(target, discard);
            Clean(discard);
            return;
        }
        PutFile(root, target, stream => stream.Write(content), tempName);
    }

    private static void PutFile(string root, string target, Action<Stream> write, string tempName = Scratch)
    {
        Directory.CreateDirectory(Path.GetDirectoryName(target)!);
        var scratch = Target(root, tempName);
        File.Delete(scratch);
        using (var stream = new FileStream(scratch, FileMode.CreateNew, FileAccess.Write, FileShare.None))
        {
            write(stream);
            stream.Flush(flushToDisk: true);
        }
        Move(scratch, target);
    }

    private static void Clean(string file)
    {
        try { File.Delete(file); }
        catch (Exception e) when (e is IOException or UnauthorizedAccessException) { }
    }

    private static void Move(string source, string target)
    {
        const uint replaceExisting = 1, writeThrough = 8;
        if (!MoveFileEx(source, target, replaceExisting | writeThrough))
            throw new IOException("Could not move a pet save file.", new Win32Exception(Marshal.GetLastWin32Error()));
    }

    [DllImport("kernel32.dll", CharSet = CharSet.Unicode, SetLastError = true)]
    [return: MarshalAs(UnmanagedType.Bool)]
    private static extern bool MoveFileEx(string existing, string target, uint flags);
}
