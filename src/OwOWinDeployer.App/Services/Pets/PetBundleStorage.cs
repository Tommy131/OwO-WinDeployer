using System.ComponentModel;
using System.IO;
using System.Runtime.InteropServices;
using System.Text;

namespace OwOWinDeployer.App.Services.Pets;

internal static class PetBundleStorage
{
    internal const int MaxBackups = 7;
    private const string Journal = "pet-bundle.pending", Scratch = "pet-bundle.tmp", Discard = "pet-bundle.done";
    private const string Backups = "pet-bundle-backups";

    internal static Dictionary<string, byte[]?> Capture(string careFile)
    {
        var root = Root(careFile);
        var files = new Dictionary<string, byte[]?>(StringComparer.OrdinalIgnoreCase);
        long total = 0;
        Add(PetBundle.Care, careFile);
        Add(PetBundle.Moods, Path.Combine(root, PetBundle.Moods));
        Walk("pets", "replaced");
        Walk("pet-diary", null);
        return files;

        void Walk(string name, string? history)
        {
            var folder = Target(root, name);
            if (!Directory.Exists(folder)) return;
            Scan(folder);
            foreach (var child in Directory.EnumerateDirectories(folder))
                if (history == null ? PetBundle.IsPetId(Path.GetFileName(child).ToLowerInvariant()) : Path.GetFileName(child).Equals(history, StringComparison.OrdinalIgnoreCase))
                    Scan(child);
        }

        void Scan(string folder)
        {
            Safe(folder);
            foreach (var path in Directory.EnumerateFiles(folder, "*.json"))
            {
                var name = Path.GetRelativePath(root, path);
                if (PetBundle.IsPath(name)) Add(name, path);
            }
        }

        void Add(string name, string path)
        {
            if (Read(path, PetBundle.FileLimit(name)) is not { } bytes) return;
            total += bytes.Length;
            if (files.Count >= PetBundle.MaxFiles || total > PetBundle.MaxBytes) throw PetBundle.TooLarge();
            if (!files.TryAdd(name, bytes)) throw PetBundle.Invalid();
        }
    }

    internal static void Replace(string careFile, Dictionary<string, byte[]?> incoming, byte[] household,
        string selected, string localSelected, Action<int>? checkpoint)
    {
        var root = Root(careFile);
        var old = Capture(careFile);
        var before = new Dictionary<string, byte[]?>(old, StringComparer.OrdinalIgnoreCase);
        foreach (var path in incoming.Keys)
        {
            var target = Target(root, path);
            if (Directory.Exists(target) || !before.ContainsKey(path) && File.Exists(target)) throw PetBundle.Invalid();
            before.TryAdd(path, null);
        }
        before.Add(PetBundle.Selection, Read(Target(root, PetBundle.Selection), 32));
        var journal = PetBundle.Encode(before, "", journal: true);
        old[PetBundle.Care] = household;
        if (household.Length > PetBundle.MaxSaveBytes) throw PetBundle.TooLarge();
        KeepBackup(root, PetBundle.Encode(old, localSelected));

        // The journal contains the exact old files and the paths that did not exist.
        Put(root, Target(root, Journal), journal);
        try
        {
            var written = 0;
            foreach (var path in before.Keys)
            {
                var content = path == PetBundle.Selection ? Encoding.UTF8.GetBytes(selected) : incoming.GetValueOrDefault(path);
                Put(root, Target(root, path), content);
                checkpoint?.Invoke(++written);
            }
            Finish(root);
        }
        catch (Exception e) when (e is IOException or UnauthorizedAccessException)
        {
            Recover(careFile);
            throw;
        }
    }

    internal static bool IsPending(string careFile) => File.Exists(Target(Root(careFile), Journal));

    internal static void Recover(string careFile)
    {
        var root = Root(careFile);
        if (Read(Target(root, Journal), PetBundle.MaxJournalBytes) is not { } journal) return;
        var (files, _) = PetBundle.Decode(journal, journal: true);
        foreach (var (path, content) in files) Put(root, Target(root, path), content);
        Finish(root);
    }

    internal static string? ReadSelection(string careFile) => Read(Target(Root(careFile), PetBundle.Selection), 32) is { } bytes
        ? PetBundle.DecodeText(bytes) : null;

    internal static void ClearSelection(string careFile)
    {
        var root = Root(careFile);
        Put(root, Target(root, PetBundle.Selection), null);
    }

    internal static void WriteHome(string root, byte[] content) => Put(root, Target(root, "pet-home.json"), content, "pet-home.tmp");

    private static void KeepBackup(string root, byte[] content)
    {
        var folder = Target(root, Backups);
        Directory.CreateDirectory(folder);
        var old = Directory.EnumerateFiles(folder, "handoff-*.petbundle").OrderByDescending(f => f, StringComparer.Ordinal);
        foreach (var file in old.Skip(MaxBackups - 1).ToList()) { Safe(file); File.Delete(file); }
        Put(root, Path.Combine(folder, $"handoff-{DateTime.UtcNow:yyyyMMdd-HHmmss-fffffff}-{Guid.NewGuid():N}.petbundle"), content);
    }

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
            if (!File.Exists(target)) return;
            var discard = Target(root, Discard);
            Move(target, discard);
            Clean(discard);
            return;
        }
        Directory.CreateDirectory(Path.GetDirectoryName(target)!);
        var scratch = Target(root, tempName);
        File.Delete(scratch);
        using (var stream = new FileStream(scratch, FileMode.CreateNew, FileAccess.Write, FileShare.None))
        {
            stream.Write(content);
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
