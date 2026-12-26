namespace OwOWinDeployer.Core.DiskClean;

public readonly record struct Measure(long Bytes, int Files)
{
    public static Measure operator +(Measure a, Measure b) => new(a.Bytes + b.Bytes, a.Files + b.Files);
}

public readonly record struct DeleteResult(long Freed, int Deleted, int Skipped, int Denied = 0, int InUse = 0)
{
    public DeleteResult(long Freed, int Deleted, int Skipped) : this(Freed, Deleted, Skipped, 0, 0) { }

    public static DeleteResult operator +(DeleteResult a, DeleteResult b)
        => new(a.Freed + b.Freed, a.Deleted + b.Deleted, a.Skipped + b.Skipped, a.Denied + b.Denied, a.InUse + b.InUse);
}

/// <summary>Which files of a cache folder count. <paramref name="CutoffUtc"/>: files created or written after it
/// are left alone. <paramref name="ExcludeTopLevel"/>: names directly under the root that are not touched.</summary>
public sealed record FileFilter(DateTime? CutoffUtc = null, string? Pattern = null, IReadOnlyList<string>? ExcludeTopLevel = null)
{
    public static readonly FileFilter All = new();

    public static FileFilter OlderThan(int days, DateTime nowUtc, string? pattern = null, IReadOnlyList<string>? exclude = null)
        => new(days > 0 ? nowUtc.AddDays(-days) : null, pattern, exclude);

    internal bool Matches(FileInfo file)
    {
        if (Pattern != null && !System.IO.Enumeration.FileSystemName.MatchesSimpleExpression(Pattern, file.Name)) return false;
        // An archive extracted a minute ago keeps its old write time, so the creation time counts too.
        return CutoffUtc is not { } cutoff || (file.LastWriteTimeUtc < cutoff && file.CreationTimeUtc < cutoff);
    }
}

/// <summary>Sizing and deleting that never walks through a junction or directory symlink: what a link points at
/// is somebody else's data. The root handed in may itself be a link (a cache moved to another drive).</summary>
public static class SafeFs
{
    private static readonly EnumerationOptions Flat = new() { IgnoreInaccessible = true, AttributesToSkip = 0 };

    public static bool IsLink(FileSystemInfo info) => (info.Attributes & FileAttributes.ReparsePoint) != 0;

    public static IEnumerable<FileSystemInfo> Children(string dir)
    {
        try { return new DirectoryInfo(dir).GetFileSystemInfos("*", Flat); }
        catch (Exception e) when (e is IOException or UnauthorizedAccessException) { return []; }
    }

    public static Measure Measure(string root, FileFilter? filter = null, CancellationToken ct = default)
    {
        filter ??= FileFilter.All;
        long bytes = 0;
        var files = 0;
        var pending = new Stack<(string Dir, bool Top)>();
        pending.Push((root, true));
        while (pending.TryPop(out var at))
        {
            ct.ThrowIfCancellationRequested();
            foreach (var entry in Children(at.Dir))
            {
                if (at.Top && Excluded(filter, entry.Name)) continue;
                if (entry is DirectoryInfo dir)
                {
                    if (!IsLink(dir)) pending.Push((dir.FullName, false));
                }
                else if (entry is FileInfo file && filter.Matches(file))
                {
                    bytes += file.Length;
                    files++;
                }
            }
        }
        return new(bytes, files);
    }

    /// <summary>Delete the matching files under <paramref name="root"/> and the folders that leaves empty.
    /// The root stays; links are left as they are. Files in use are counted as skipped.</summary>
    public static DeleteResult DeleteMatching(string root, FileFilter? filter = null, CancellationToken ct = default)
    {
        if (PathGuard.IsProtected(root)) return default;
        return DeleteIn(root, filter ?? FileFilter.All, top: true, ct);
    }

    private static DeleteResult DeleteIn(string dir, FileFilter filter, bool top, CancellationToken ct)
    {
        ct.ThrowIfCancellationRequested();
        var total = default(DeleteResult);
        foreach (var entry in Children(dir))
        {
            if (top && Excluded(filter, entry.Name)) continue;
            if (entry is DirectoryInfo sub)
            {
                if (IsLink(sub)) continue;
                total += DeleteIn(sub.FullName, filter, top: false, ct);
                // A folder a running program has only just made stays, even while empty.
                if (filter.Pattern == null && (filter.CutoffUtc is not { } cutoff || sub.CreationTimeUtc < cutoff))
                    try { sub.Delete(); } catch (Exception e) when (e is IOException or UnauthorizedAccessException) { }
            }
            else if (entry is FileInfo file && filter.Matches(file))
            {
                total += DeleteFile(file);
            }
        }
        return total;
    }

    /// <summary>Remove a folder and everything in it. Links inside are removed as links.</summary>
    public static DeleteResult DeleteTree(string root, CancellationToken ct = default)
    {
        if (PathGuard.IsProtected(root)) return default;
        var info = new DirectoryInfo(root);
        return info.Exists ? DeleteWhole(info, ct) : default;
    }

    private static DeleteResult DeleteWhole(DirectoryInfo dir, CancellationToken ct)
    {
        ct.ThrowIfCancellationRequested();
        var total = default(DeleteResult);
        if (!IsLink(dir))
            foreach (var entry in Children(dir.FullName))
            {
                if (entry is DirectoryInfo sub) total += DeleteWhole(sub, ct);
                else if (entry is FileInfo file) total += DeleteFile(file);
            }
        try
        {
            if ((dir.Attributes & FileAttributes.ReadOnly) != 0) dir.Attributes &= ~FileAttributes.ReadOnly;
            dir.Delete(recursive: false);
        }
        catch (UnauthorizedAccessException) { total += new DeleteResult(0, 0, 1, Denied: 1, InUse: 0); }
        catch (IOException) { total += new DeleteResult(0, 0, 1, Denied: 0, InUse: 1); }
        return total;
    }

    private static DeleteResult DeleteFile(FileInfo file)
    {
        try
        {
            var size = file.Length;
            if (file.IsReadOnly) file.IsReadOnly = false;
            file.Delete();
            return new(size, 1, 0);
        }
        catch (UnauthorizedAccessException) { return new(0, 0, 1, Denied: 1, InUse: 0); }
        catch (IOException) { return new(0, 0, 1, Denied: 0, InUse: 1); }
    }

    private static bool Excluded(FileFilter filter, string name)
        => filter.ExcludeTopLevel?.Contains(name, StringComparer.OrdinalIgnoreCase) == true;
}

/// <summary>Last line of defence against a mistyped environment variable or setting: a drive root, the profile,
/// the Windows folder and anything containing them are never emptied.</summary>
public static class PathGuard
{
    private static readonly string[] Keep = new[]
    {
        Environment.SpecialFolder.UserProfile, Environment.SpecialFolder.LocalApplicationData,
        Environment.SpecialFolder.ApplicationData, Environment.SpecialFolder.MyDocuments,
        Environment.SpecialFolder.DesktopDirectory, Environment.SpecialFolder.Windows,
        Environment.SpecialFolder.System, Environment.SpecialFolder.ProgramFiles,
        Environment.SpecialFolder.ProgramFilesX86, Environment.SpecialFolder.CommonApplicationData,
    }.Select(f => Environment.GetFolderPath(f)).Where(p => p.Length > 0).Select(Normalize).ToArray();

    // Folders that hold the things of many programs or of the user. Emptying a cache below them is fine, removing them is not.
    private static readonly string[] Shared = Folders(
            Environment.SpecialFolder.MyPictures, Environment.SpecialFolder.MyMusic, Environment.SpecialFolder.MyVideos,
            Environment.SpecialFolder.CommonDocuments, Environment.SpecialFolder.CommonDesktopDirectory,
            Environment.SpecialFolder.CommonProgramFiles, Environment.SpecialFolder.CommonProgramFilesX86,
            Environment.SpecialFolder.StartMenu, Environment.SpecialFolder.CommonStartMenu)
        .Concat(Below(Environment.SpecialFolder.UserProfile, "Downloads", @"AppData\LocalLow", ".config"))
        .Concat(Below(Environment.SpecialFolder.LocalApplicationData, "Programs", "Packages", "Microsoft", "Temp"))
        .Concat(Below(Environment.SpecialFolder.ApplicationData, "Microsoft"))
        .Concat(Below(Environment.SpecialFolder.CommonApplicationData, "Microsoft"))
        .Concat(Below(Environment.SpecialFolder.ProgramFiles, "WindowsApps"))
        .Concat(new[] { DownloadsFolder(), Path.GetTempPath(), Environment.GetEnvironmentVariable("OneDrive"), Environment.GetEnvironmentVariable("PUBLIC") }
            .OfType<string>().Where(Path.IsPathFullyQualified).Select(Normalize))
        .ToArray();

    /// <summary>Stricter than <see cref="IsProtected"/>, for removing a folder as a whole: also the user's own
    /// folders, wherever they have been moved to, folders programs share, and everything in the Windows folder.</summary>
    public static bool IsShared(string path)
        => IsProtected(path)
           || Shared.Any(s => IsSameOrUnder(s, path))
           || IsSameOrUnder(path, Environment.GetFolderPath(Environment.SpecialFolder.Windows));

    private static IEnumerable<string> Folders(params Environment.SpecialFolder[] folders)
        => folders.Select(f => Environment.GetFolderPath(f)).Where(p => p.Length > 0).Select(Normalize);

    private static IEnumerable<string> Below(Environment.SpecialFolder folder, params string[] names)
        => Folders(folder).SelectMany(f => names.Select(n => Normalize(Path.Combine(f, n))));

    /// <summary>Downloads may have been moved to another drive; .NET has no name for it.</summary>
    private static string? DownloadsFolder()
    {
        try { return SHGetKnownFolderPath(new Guid("374DE290-123F-4565-9164-39C4925E467B"), 0, IntPtr.Zero, out var path) == 0 ? path : null; }
        catch (Exception e) when (e is DllNotFoundException or EntryPointNotFoundException) { return null; }
    }

    [System.Runtime.InteropServices.DllImport("shell32.dll", CharSet = System.Runtime.InteropServices.CharSet.Unicode)]
    private static extern int SHGetKnownFolderPath([System.Runtime.InteropServices.MarshalAs(System.Runtime.InteropServices.UnmanagedType.LPStruct)] Guid id,
        uint flags, IntPtr token, out string path);

    public static bool IsProtected(string path)
    {
        if (string.IsNullOrWhiteSpace(path) || !Path.IsPathFullyQualified(path)) return true;
        var full = Normalize(path);
        if (string.Equals(full, Normalize(Path.GetPathRoot(full) ?? ""), StringComparison.OrdinalIgnoreCase)) return true;
        return Keep.Any(k => IsSameOrUnder(k, full));
    }

    public static bool IsSameOrUnder(string path, string parent)
    {
        var p = Normalize(path);
        var root = Normalize(parent);
        return p.Equals(root, StringComparison.OrdinalIgnoreCase)
               || p.StartsWith(Path.TrimEndingDirectorySeparator(root) + Path.DirectorySeparatorChar, StringComparison.OrdinalIgnoreCase);
    }

    private static string Normalize(string path) => Path.TrimEndingDirectorySeparator(Path.GetFullPath(path));
}
