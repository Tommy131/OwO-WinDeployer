using System.ComponentModel;
using System.IO;
using System.IO.Compression;
using System.Runtime.InteropServices;
using System.Text;

namespace OwOWinDeployer.App.Services.Pets;

internal static partial class PetBundleStorage
{
    internal const int MaxBackups = 7;
    private const string Journal = "pet-bundle.pending", Scratch = "pet-bundle.tmp", Discard = "pet-bundle.done";
    private const string Staged = "pet-bundle-staged.zip", Before = "before/", Missing = "missing/";
    private const string Backups = "pet-bundle-backups";

    internal static string DailyFolder => "pet-backups";
    internal static string DailyFile => $"pet-care-{DateTime.Now:yyyy-MM-dd}.json";

    internal static Dictionary<string, byte[]?> Capture(string careFile, out IReadOnlyList<string> skippedDesigns, bool skipUnreadableDesigns = false)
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
                bytes = ReadForPack(root, name);
                if (bytes == null) continue;
                if (design)
                {
                    var id = PetBundle.ReadDesign(bytes).Id;
                    if (!PetBundle.IsPetId(id) || name.Count(c => c == '\\') == 1 && !ids.Add(id)) throw PetBundle.Invalid();
                }
            }
            catch (Exception e) when (design && (e is PetBundleException { Reason: PetBundleProblem.Invalid or PetBundleProblem.TooLarge }
                or PetDesignException or DecoderFallbackException
                || skipUnreadableDesigns && e is PetBundleException { Reason: PetBundleProblem.ReadFailed }))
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

    private static byte[]? ReadForPack(string root, string name)
    {
        for (var attempt = 0; ; attempt++)
            try { return Read(Target(root, name), PetBundle.FileLimit(name)); }
            catch (Exception e) when (e is not PetBundleException && (e is IOException or UnauthorizedAccessException))
            {
                if (attempt == 2) throw new PetBundleException(PetBundleProblem.ReadFailed);
                Thread.Sleep(40 * (attempt + 1));
            }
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
        string selected, string localSelected, Action<int>? checkpoint, PetHome? home = null, bool keepBackup = false,
        bool copy = false, bool skipBackup = false)
    {
        var root = Root(careFile);
        var daily = $@"{DailyFolder}\{DailyFile}";
        var dailyFolder = Target(root, DailyFolder);
        var dailyPaths = Directory.Exists(dailyFolder) ? Directory.EnumerateFiles(dailyFolder, "pet-care-*.json")
            .Select(f => Path.GetRelativePath(root, f)) : Enumerable.Empty<string>();
        var local = SavePaths(root).ToArray();
        var keep = copy ? new HashSet<string>() : KeepLocalDesigns(root, local, incoming);
        var metadata = home == null ? new[] { PetBundle.Selection } : new[] { PetBundle.Selection, PetHome.FileName };
        var paths = local.Concat(incoming.Keys).Concat(metadata).Concat(copy ? [] : dailyPaths.Append(daily))
            .Distinct(StringComparer.OrdinalIgnoreCase).ToArray();
        var folder = Target(root, Backups);
        Directory.CreateDirectory(folder);
        var backup = BackupPath(folder, keepBackup ? "kept" : "handoff");
        var journal = Target(root, Journal);
        if (copy && skipBackup)
            paths = paths.Where(path => path.Equals(PetBundle.Care, StringComparison.OrdinalIgnoreCase)
                || !SameCopyFile(root, path, Content(path))).ToArray();
        WriteJournal(root, paths, household, localSelected, journal);
        try
        {
            var written = 0;
            foreach (var path in paths)
            {
                if (keep.Contains(path)) continue;
                var content = Content(path);
                Put(root, Target(root, path), content);
                checkpoint?.Invoke(++written);
            }
            // Publishing the rollback data as a backup commits all the changes together.
            if (skipBackup || !keepBackup && MatchesNewest(folder, journal)) Finish(root);
            else Move(journal, backup);
        }
        catch (Exception e) when (e is IOException or UnauthorizedAccessException)
        {
            TryRecover(careFile);
            throw;
        }
        TrimBackups(folder);

        byte[]? Content(string path) => path == PetBundle.Selection ? Encoding.UTF8.GetBytes(selected)
            : path == PetHome.FileName ? System.Text.Json.JsonSerializer.SerializeToUtf8Bytes(home)
            : path.Equals(daily, StringComparison.OrdinalIgnoreCase) ? incoming[PetBundle.Care]
            : incoming.GetValueOrDefault(path);
    }

    private static HashSet<string> KeepLocalDesigns(string root, string[] local, Dictionary<string, byte[]?> incoming)
    {
        var designs = incoming.Where(p => IsActiveDesign(p.Key))
            .Select(p => PetBundle.ReadDesign(p.Value!).Id).ToHashSet(StringComparer.Ordinal);
        var names = local.Concat(incoming.Keys).ToHashSet(StringComparer.OrdinalIgnoreCase);
        var keep = new HashSet<string>(StringComparer.OrdinalIgnoreCase);
        foreach (var path in local.Where(p => p.EndsWith(PetLibrary.Extension, StringComparison.OrdinalIgnoreCase)))
        {
            byte[]? old = null;
            string? id = null;
            try
            {
                old = Read(Target(root, path), PetDesign.MaxFileBytes);
                if (old != null && IsActiveDesign(path)) id = PetBundle.ReadDesign(old).Id;
            }
            catch (Exception e) when (e is PetBundleException { Reason: PetBundleProblem.TooLarge } or PetDesignException or DecoderFallbackException) { }
            if (id != null && designs.Contains(id)) continue;
            keep.Add(path);
            if (!incoming.TryGetValue(path, out var replacement)) continue;
            incoming.Remove(path);
            if (old != null && old.AsSpan().SequenceEqual(replacement)) continue;
            var folder = Path.GetDirectoryName(path)!;
            string next;
            do { next = Path.Combine(folder, $"handoff-{Guid.NewGuid():N}{PetLibrary.Extension}"); }
            while (!names.Add(next));
            incoming.Add(next, replacement);
        }
        return keep;
    }

    internal static bool IsActiveDesign(string path) => path.EndsWith(PetLibrary.Extension, StringComparison.OrdinalIgnoreCase)
        && path.Count(c => c == '\\') == 1;

    internal static bool IsPending(string careFile)
    {
        try { return Exists(Target(Root(careFile), Journal)); }
        catch (Exception e) when (e is IOException or UnauthorizedAccessException) { return true; }
    }

    internal static bool TryRecover(string careFile)
    {
        try
        {
            try { Recover(careFile); }
            catch (Exception e) when (e is InvalidDataException or EndOfStreamException)
            {
                var root = Root(careFile);
                var journal = Target(root, Journal);
                Move(journal, Target(root, $"pet-bundle-damaged-{Guid.NewGuid():N}.notice"));
            }
            return true;
        }
        catch (Exception e) when (e is IOException or UnauthorizedAccessException or InvalidDataException) { return false; }
    }

    internal static string? JournalTrouble(string careFile)
    {
        try { return Directory.EnumerateFiles(Root(careFile), "pet-bundle-damaged-*.notice").FirstOrDefault(); }
        catch (Exception e) when (e is IOException or UnauthorizedAccessException) { return null; }
    }

    internal static void AcknowledgeJournalTrouble(string careFile)
    {
        while (JournalTrouble(careFile) is { } file) Move(file, Path.ChangeExtension(file, ".pending"));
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
                    if (!(PetBundle.IsPath(path) || path is PetBundle.Selection or PetHome.FileName || IsDaily(path))
                        || !plan.TryAdd(path, missing ? null : entry)) throw new InvalidDataException("Invalid pet rollback path.");
                }
                if (!plan.ContainsKey(PetBundle.Care)) throw new InvalidDataException("Missing pet rollback save.");
                foreach (var entry in plan.Values.OfType<ZipArchiveEntry>())
                {
                    using var data = entry.Open();
                    var buffer = new byte[8192];
                    long length = 0;
                    int count;
                    while ((count = data.Read(buffer)) != 0) length += count;
                    if (length != entry.Length) throw new InvalidDataException("Incomplete pet rollback file.");
                }
                foreach (var (path, entry) in plan) RestoreFile(root, path, entry == null ? null : entry.Open);
            }
            else
            {
                Dictionary<string, byte[]?> files;
                try { (files, _) = PetBundle.Decode(Read(journal, PetBundle.MaxJournalBytes)!, journal: true); }
                catch (PetBundleException e) { throw new InvalidDataException("Invalid pet rollback data.", e); }
                if (!files.ContainsKey(PetBundle.Care)) throw new InvalidDataException("Missing pet rollback save.");
                foreach (var (path, bytes) in files)
                    RestoreFile(root, path, bytes == null ? null : () => new MemoryStream(bytes, writable: false));
            }
        }
        PromoteWaiting(careFile, File.GetLastWriteTimeUtc(journal));
        Finish(root);
    }

    private static void PromoteWaiting(string careFile, DateTime since)
    {
        var root = Root(careFile);
        foreach (var copy in new DirectoryInfo(root).EnumerateFiles("pet-care.waiting-*.json")
            .Where(f => f.LastWriteTimeUtc >= since).OrderByDescending(f => f.LastWriteTimeUtc).ThenByDescending(f => f.Name))
        {
            var bytes = Read(copy.FullName, int.MaxValue);
            if (bytes == null) continue;
            try { PetCare.ParseBundleHousehold(PetBundle.DecodeText(bytes)); }
            catch (Exception e) when (e is PetBundleException or System.Text.Json.JsonException or ArgumentException) { continue; }
            var backup = Target(root, copy.Name + ".rollback");
            if (!Exists(backup) && Exists(careFile))
                PutFile(root, backup, stream => { using var previous = File.OpenRead(careFile); previous.CopyTo(stream); });
            Put(root, careFile, bytes);
            return;
        }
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

    internal static void WriteHome(string root, byte[] content) => Put(root, Target(root, PetHome.FileName), content, "pet-home.tmp");

    private const string FollowStage = "pet-follow.stage", FollowChoice = "pet-follow.choice";

    internal static bool HasFollowState(string root)
    {
        try { return Exists(Target(root, PetHome.FileName)) || Exists(Target(root, FollowStage)); }
        catch (Exception e) when (e is IOException or UnauthorizedAccessException) { return true; }
    }

    internal static void WriteFollowStage(string root, byte[] content) =>
        Put(root, Target(root, FollowStage), content, "pet-follow.tmp");

    internal static byte[]? ReadFollowStage(string root) =>
        Read(Target(root, FollowStage), PetBundle.MaxBytes + 256);

    internal static void ClearFollowStage(string root) => Put(root, Target(root, FollowStage), null);
    internal static void ClearFollowChoice(string root) => Put(root, Target(root, FollowChoice), null);

    internal static void ArchiveFollowMetadata(string root)
    {
        foreach (var name in new[] { PetHome.FileName, FollowStage, FollowChoice })
        {
            var file = Target(root, name);
            if (Exists(file)) Move(file, Target(root, $"{name}.damaged-{Guid.NewGuid():N}"));
        }
    }

    internal static void ArchiveFollowStage(string root) =>
        Move(Target(root, FollowStage), Target(root, $"pet-follow-abandoned-{Guid.NewGuid():N}.stage"));

    internal static void WriteFollowChoice(string root, byte[] content) =>
        Put(root, Target(root, FollowChoice), content, "pet-choice.tmp");

    internal static byte[]? ReadFollowChoice(string root) => Read(Target(root, FollowChoice), 2048);

    internal static void WriteFollowCare(string file, byte[] content)
    {
        var root = Root(file);
        Put(root, Target(root, PetBundle.Care), content);
    }

    private static string BackupPath(string folder, string prefix) =>
        Path.Combine(folder, $"{prefix}-{DateTime.UtcNow:yyyyMMdd-HHmmss-fffffff}-{Guid.NewGuid():N}.zip");

    internal static void KeepFollowConflict(string careFile, byte[] household, string selected, PetHome home)
    {
        var root = Root(careFile);
        var folder = Target(root, Backups);
        var backup = Target(root, $@"{Backups}\kept-{home.Number}-{home.Ticket:N}.zip");
        Directory.CreateDirectory(folder);
        if (!Exists(backup)) WriteJournal(root, SavePaths(root).ToArray(), household, selected, backup);
    }

    internal static void KeepPeerSave(string root, Guid ticket, byte[] bytes)
    {
        var directory = Target(root, Backups);
        Directory.CreateDirectory(directory);
        var path = Target(root, $@"{Backups}\kept-merge-{ticket:N}.petbundle");
        if (!Exists(path)) Put(root, path, bytes);
    }

    internal static IReadOnlyList<(string File, string Id)> KeptPets(string root)
    {
        var folder = Target(root, Backups);
        var result = new List<(string, string)>();
        if (!Directory.Exists(folder)) return result;
        foreach (var path in KeptBackups(folder))
            try
            {
                var (files, _) = ReadBackup(root, path, detailsOnly: true);
                var save = PetCare.ParseBundleHousehold(PetBundle.DecodeText(files[PetBundle.Care]!));
                result.AddRange(save.Pets.Keys.Select(id => (path, id)));
            }
            catch (Exception e) when (e is IOException or UnauthorizedAccessException or InvalidDataException
                or System.Text.Json.JsonException or ArgumentException) { }
        return result;
    }

    private static IEnumerable<string> KeptBackups(string folder) => Directory.EnumerateFiles(folder, "kept-*")
        .Where(f => f.EndsWith(".zip", StringComparison.OrdinalIgnoreCase) || f.EndsWith(".petbundle", StringComparison.OrdinalIgnoreCase))
        .OrderByDescending(f => f, StringComparer.Ordinal);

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
                    if (!(PetBundle.IsPath(path) || path is PetBundle.Selection or PetHome.FileName || IsDaily(path))) throw PetBundle.Invalid();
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

    internal static IReadOnlyList<PetBundleBackup> ListBackups(string root)
    {
        root = Path.GetFullPath(root);
        var folder = Target(root, Backups);
        var result = new List<PetBundleBackup>();
        if (!Directory.Exists(folder)) return result;
        foreach (var file in HandoffBackups(folder).Concat(KeptBackups(folder)))
            try
            {
                var (files, selected) = ReadBackup(root, file, detailsOnly: true);
                var save = PetCare.ParseBundleHousehold(PetBundle.DecodeText(files[PetBundle.Care]!));
                var names = save.Pets.Keys.Append(selected).Select(id => save.Names.GetValueOrDefault(id)
                    ?? PetLibrary.FindBuiltIn(id)?.Name ?? id).Distinct().ToArray();
                result.Add(new(file, File.GetLastWriteTimeUtc(file), names));
            }
            catch (Exception e) when (e is IOException or UnauthorizedAccessException or InvalidDataException
                or System.Text.Json.JsonException or ArgumentException) { }
        return result;
    }

    internal static (Dictionary<string, byte[]?> Files, string Selected) ReadBackup(string root, string file, bool detailsOnly)
    {
        var folder = Target(root, Backups);
        var full = Path.GetFullPath(file, Path.GetFullPath(folder));
        if (!string.Equals(Path.GetDirectoryName(full), Path.GetFullPath(folder), StringComparison.OrdinalIgnoreCase)
            || !(Path.GetFileName(full).StartsWith("handoff-", StringComparison.Ordinal)
                || Path.GetFileName(full).StartsWith("kept-", StringComparison.Ordinal))) throw PetBundle.Invalid();
        Safe(full);
        if (full.EndsWith(".petbundle", StringComparison.OrdinalIgnoreCase))
            return PetBundle.Decode(Read(full, PetBundle.MaxBytes) ?? throw PetBundle.Invalid());
        if (!full.EndsWith(".zip", StringComparison.OrdinalIgnoreCase)) throw PetBundle.Invalid();
        using var zip = ZipFile.OpenRead(full);
        var files = new Dictionary<string, byte[]?>(StringComparer.OrdinalIgnoreCase)
        {
            [PetBundle.Care] = ReadEntry(zip.GetEntry(PetBundle.Care), PetBundle.MaxSaveBytes),
        };
        var selected = PetBundle.DecodeText(ReadEntry(zip.GetEntry("selection"), 32));
        if (!PetBundle.IsPetId(selected)) throw PetBundle.Invalid();
        if (detailsOnly) return (files, selected);

        var ids = new HashSet<string>(PetLibrary.BuiltInIds, StringComparer.Ordinal);
        long total = files[PetBundle.Care]!.Length;
        foreach (var entry in zip.Entries.Where(e => e.FullName.StartsWith(Before, StringComparison.Ordinal)))
        {
            var path = entry.FullName[Before.Length..].Replace('/', '\\');
            if (IsDaily(path) || path is PetBundle.Care or PetBundle.Selection or PetHome.FileName) continue;
            if (!PetBundle.IsPath(path)) throw PetBundle.Invalid();
            var design = path.EndsWith(PetLibrary.Extension, StringComparison.OrdinalIgnoreCase);
            byte[] content;
            try
            {
                content = ReadEntry(entry, PetBundle.FileLimit(path));
                if (design)
                {
                    var id = PetBundle.ReadDesign(content).Id;
                    if (!PetBundle.IsPetId(id) || IsActiveDesign(path) && !ids.Add(id)) continue;
                }
            }
            catch (Exception e) when (design && (e is PetBundleException { Reason: PetBundleProblem.TooLarge }
                or PetDesignException or DecoderFallbackException)) { continue; }
            total += content.Length;
            if (total > PetBundle.MaxBytes || files.Count >= PetBundle.MaxFiles) throw PetBundle.TooLarge();
            if (!files.TryAdd(path, content)) throw PetBundle.Invalid();
        }
        return (files, selected);
    }

    private static byte[] ReadEntry(ZipArchiveEntry? entry, int limit)
    {
        if (entry == null) throw PetBundle.Invalid();
        if (entry.Length > limit) throw PetBundle.TooLarge();
        using var stream = entry.Open();
        var content = new byte[(int)entry.Length];
        stream.ReadExactly(content);
        if (stream.ReadByte() != -1) throw PetBundle.Invalid();
        return content;
    }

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
