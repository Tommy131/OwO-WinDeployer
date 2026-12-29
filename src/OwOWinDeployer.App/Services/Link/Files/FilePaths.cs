using System.IO;
using System.Runtime.InteropServices;
using Microsoft.Win32.SafeHandles;
using OwOWinDeployer.Core.I18n;

namespace OwOWinDeployer.App.Services.Link.Files;

internal static class FilePaths
{
    internal const int Limit = 100_000;
    internal const int EntryLimit = 2 * Limit;
    private const int MaxPath = 32_760;
    private const FileAttributes Link = FileAttributes.ReparsePoint;
    private const uint ReadAccess = 0x80000000, WriteAccess = 0x40000000;
    private const uint OpenReparsePoint = 0x00200000, BackupSemantics = 0x02000000;
    private const uint Overlapped = 0x40000000, SequentialScan = 0x08000000;

    public static bool ValidName(string? name)
    {
        if (name is not { Length: > 0 and <= 255 } || name[^1] is '.' or ' '
            || name.Any(c => char.IsControl(c) || "<>:\"/\\|?*".Contains(c))) return false;
        var stem = name.Split('.', 2)[0].TrimEnd(' ').ToUpperInvariant();
        return stem is not ("CON" or "PRN" or "AUX" or "NUL" or "CONIN$" or "CONOUT$" or "CLOCK$")
            && !(stem.Length == 4 && (stem.StartsWith("COM", StringComparison.Ordinal) || stem.StartsWith("LPT", StringComparison.Ordinal))
                && "0123456789¹²³".Contains(stem[3]));
    }

    public static string Target(string root, string? relative)
    {
        if (relative is not { Length: > 0 and <= MaxPath } || relative.Count(c => c == '/') > 64
            || !relative.Split('/').All(ValidName)
            || root.Length + 1 + relative.Length > MaxPath)
            throw new FileTransferException(FileResult.Unsafe);
        return Path.Combine(root, relative.Replace('/', Path.DirectorySeparatorChar));
    }

    public static string CleanIncoming(string value) => new(value.Where(c => c is not
        ('\u061c' or '\u200e' or '\u200f' or >= '\u202a' and <= '\u202e' or >= '\u2066' and <= '\u2069')).ToArray());

    public static string Numbered(string name, int number)
    {
        if (number == 1) return name;
        var ext = Path.GetExtension(name);
        if (ext.Length == name.Length) ext = "";
        var suffix = $" ({number})";
        if (ext.Length > 255 - suffix.Length - 1) ext = "";
        var stem = name[..(name.Length - ext.Length)];
        var length = Math.Min(stem.Length, 255 - suffix.Length - ext.Length);
        if (length > 0 && char.IsHighSurrogate(stem[length - 1])) length--;
        return stem[..length] + suffix + ext;
    }

    public static FilePlan Scan(IReadOnlyList<string> paths, CancellationToken token = default)
    {
        if (paths.Count > EntryLimit) throw new FileTransferException(FileResult.Limit);
        var entries = new List<FileSource>();
        var roots = new HashSet<string>(StringComparer.OrdinalIgnoreCase);
        var numbering = new Dictionary<string, int>(StringComparer.OrdinalIgnoreCase);
        var skipped = 0;
        var pending = new Stack<(string Path, string Name)>();
        foreach (var raw in paths)
        {
            token.ThrowIfCancellationRequested();
            try
            {
                var path = Path.TrimEndingDirectorySeparator(Path.GetFullPath(raw));
                var name = Path.GetFileName(path);
                if (!ValidName(name)) { skipped++; continue; }
                var unique = name;
                if (!roots.Add(unique))
                {
                    var number = numbering.GetValueOrDefault(name, 2);
                    do { unique = Numbered(name, number++); } while (!roots.Add(unique));
                    numbering[name] = number;
                }
                pending.Push((path, unique));
            }
            catch (Exception ex) when (IsPathError(ex)) { skipped++; }
        }

        var files = 0;
        var hidden = 0;
        var directories = 0;
        while (pending.TryPop(out var item))
        {
            token.ThrowIfCancellationRequested();
            if (entries.Count + skipped >= EntryLimit) throw new FileTransferException(FileResult.Limit);
            try
            {
                Target("C:\\", item.Name);
                using var parents = new DirectoryGuard(Path.GetDirectoryName(item.Path)!, create: false);
                var attributes = File.GetAttributes(item.Path);
                if ((attributes & Link) != 0) { skipped++; continue; }
                var directory = (attributes & FileAttributes.Directory) != 0;
                if (directory)
                {
                    if (item.Name.Count(c => c == '/') >= 64) throw new FileTransferException(FileResult.Limit);
                    if (++directories > Limit) throw new FileTransferException(FileResult.Limit);
                    using var guard = new DirectoryGuard(item.Path, create: false);
                    entries.Add(new(item.Path, item.Name, true));
                    foreach (var child in Directory.EnumerateFileSystemEntries(item.Path))
                    {
                        if (pending.Count + entries.Count + skipped >= EntryLimit) throw new FileTransferException(FileResult.Limit);
                        pending.Push((child, item.Name + "/" + Path.GetFileName(child)));
                    }
                }
                else
                {
                    if (++files > Limit) throw new FileTransferException(FileResult.Limit);
                    using var probe = OpenSource(item.Path);
                    entries.Add(new(item.Path, item.Name, false));
                    if ((attributes & (FileAttributes.Hidden | FileAttributes.System)) != 0) hidden++;
                }
            }
            catch (FileTransferException ex) when (ex.Result == FileResult.Limit) { throw; }
            catch (Exception ex) when (IsPathError(ex)) { skipped++; }
        }
        return new(entries.ToArray(), skipped, hidden);
    }

    public static bool IsPathError(Exception ex) => ex is IOException or UnauthorizedAccessException or ArgumentException or NotSupportedException;

    public static bool Exists(string path)
    {
        try { File.GetAttributes(path); return true; }
        catch (Exception ex) when (ex is FileNotFoundException or DirectoryNotFoundException) { return false; }
    }

    public static bool CreateNewDirectory(string path)
    {
        if (CreateDirectory(Extended(path), IntPtr.Zero)) return true;
        var error = Marshal.GetHRForLastWin32Error();
        if ((error & 0xFFFF) is 80 or 183) return false;
        throw new IOException("Cannot create receive folder", error);
    }

    public static string Identity(FileStream file)
    {
        return Identity(Info(file.SafeFileHandle));
    }

    internal static (long Size, long Written, long Changed, string Identity) Snapshot(FileStream file)
    {
        var handle = file.SafeFileHandle;
        var info = Info(handle);
        if (!GetFileInformationByHandleEx(handle, 0, out var basic, Marshal.SizeOf<BasicInfo>()))
            throw new IOException("Cannot inspect source metadata", Marshal.GetHRForLastWin32Error());
        return (file.Length, basic.Written, basic.Changed, Identity(info));
    }

    [StructLayout(LayoutKind.Sequential)]
    private struct BasicInfo
    {
        public long Created, Accessed, Written, Changed;
        public uint Attributes;
    }

    [DllImport("kernel32.dll", SetLastError = true)]
    private static extern bool GetFileInformationByHandleEx(SafeFileHandle file, int infoClass,
        out BasicInfo info, int size);

    private static string Identity(HandleInfo info)
    {
        return $"{info.Volume:X8}{info.IndexHigh:X8}{info.IndexLow:X8}";
    }

    public static void DeleteIfOwned(string path, string? identity)
    {
        if (identity == null || !Exists(path)) return;
        const uint delete = 0x00010000;
        using var handle = Open(path, ReadAccess | delete, FileShare.Read, FileMode.Open, OpenReparsePoint);
        var info = Info(handle);
        if ((info.Attributes & (Link | FileAttributes.Directory)) != 0 || info.Links != 1 || Identity(info) != identity) return;
        int disposition = 1;
        if (!SetFileInformationByHandle(handle, 4, ref disposition, sizeof(int)))
            throw new IOException("Cannot remove partial file", Marshal.GetHRForLastWin32Error());
    }

    // Keep parent directories in place while using a checked path. Open the link itself if one is present.
    internal sealed class DirectoryGuard : IDisposable
    {
        private readonly List<SafeFileHandle> _handles = [];

        public DirectoryGuard(string path, bool create)
        {
            try
            {
                var root = Path.GetPathRoot(path) ?? throw new FileTransferException(FileResult.Unsafe);
                var current = root;
                Hold(current);
                foreach (var name in path[root.Length..].Split(Path.DirectorySeparatorChar, StringSplitOptions.RemoveEmptyEntries))
                {
                    current = Path.Combine(current, name);
                    if (create && !Exists(current)) Directory.CreateDirectory(current);
                    Hold(current);
                }
            }
            catch { Dispose(); throw; }
        }

        private void Hold(string path)
        {
            var handle = Open(path, 0, FileShare.Read, FileMode.Open, OpenReparsePoint | BackupSemantics);
            _handles.Add(handle);
            if ((Info(handle).Attributes & (Link | FileAttributes.Directory)) != FileAttributes.Directory)
                throw new FileTransferException(FileResult.Unsafe);
        }

        public void Dispose()
        {
            for (var i = _handles.Count - 1; i >= 0; i--) _handles[i].Dispose();
        }
    }

    internal static FileStream OpenSource(string path) => OpenFile(path, part: false, create: false);
    internal static FileStream OpenPart(string path, bool create) => OpenFile(path, part: true, create);

    private static FileStream OpenFile(string path, bool part, bool create)
    {
        var handle = Open(path, part ? ReadAccess | WriteAccess : ReadAccess, part ? FileShare.None : FileShare.Read,
            create ? FileMode.CreateNew : FileMode.Open, Overlapped | SequentialScan | OpenReparsePoint);
        try
        {
            var info = Info(handle);
            if ((info.Attributes & (Link | FileAttributes.Directory)) != 0 || info.Links != 1)
                throw new FileTransferException(FileResult.Unsafe);
            return new FileStream(handle, part ? FileAccess.ReadWrite : FileAccess.Read, 1, isAsync: true);
        }
        catch { handle.Dispose(); throw; }
    }

    private static string Extended(string path) => path.StartsWith(@"\\?\", StringComparison.Ordinal) ? path
        : path.StartsWith(@"\\", StringComparison.Ordinal)
        ? @"\\?\UNC\" + path[2..] : @"\\?\" + path;

    private static SafeFileHandle Open(string path, uint access, FileShare share, FileMode disposition, uint flags)
    {
        var handle = CreateFile(Extended(path), access, (uint)share, IntPtr.Zero, (uint)disposition, flags, IntPtr.Zero);
        if (!handle.IsInvalid) return handle;
        var error = Marshal.GetHRForLastWin32Error();
        handle.Dispose();
        throw new IOException("Cannot open path", error);
    }

    private static HandleInfo Info(SafeFileHandle handle) => GetFileInformationByHandle(handle, out var info)
        ? info : throw new IOException("Cannot inspect path", Marshal.GetHRForLastWin32Error());

    public static long Free(string folder)
    {
        if (!GetDiskFreeSpaceEx(folder, out var free, out var capacity, out _))
            throw new IOException("Cannot check free space", Marshal.GetHRForLastWin32Error());
        var reserve = Math.Min(1UL << 30, capacity / 50);
        return free <= reserve ? 0 : (long)Math.Min(free - reserve, (ulong)long.MaxValue);
    }

    public static string DefaultFolder()
    {
        var downloads = new Guid("374DE290-123F-4565-9164-39C4925E467B");
        var result = SHGetKnownFolderPath(ref downloads, 0x4000, IntPtr.Zero, out var ptr);
        try
        {
            var folder = result == 0 ? Marshal.PtrToStringUni(ptr) : null;
            return Path.Combine(folder ?? Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.UserProfile), "Downloads"),
                Localizer.T("deviceFiles.folderName"));
        }
        finally { Marshal.FreeCoTaskMem(ptr); }
    }

    [StructLayout(LayoutKind.Sequential)]
    private struct HandleInfo
    {
        public FileAttributes Attributes;
        public uint CreateLow, CreateHigh, AccessLow, AccessHigh, WriteLow, WriteHigh, Volume, SizeHigh, SizeLow, Links, IndexHigh, IndexLow;
    }

    [DllImport("kernel32.dll", EntryPoint = "CreateFileW", CharSet = CharSet.Unicode, SetLastError = true)]
    private static extern SafeFileHandle CreateFile(string path, uint access, uint share, IntPtr security, uint disposition,
        uint flags, IntPtr template);

    [DllImport("kernel32.dll", EntryPoint = "CreateDirectoryW", CharSet = CharSet.Unicode, SetLastError = true)]
    private static extern bool CreateDirectory(string path, IntPtr security);

    [DllImport("kernel32.dll", SetLastError = true)]
    private static extern bool GetFileInformationByHandle(SafeFileHandle file, out HandleInfo info);

    [DllImport("kernel32.dll", SetLastError = true)]
    private static extern bool SetFileInformationByHandle(SafeFileHandle file, int informationClass, ref int info, uint size);

    [DllImport("kernel32.dll", EntryPoint = "GetDiskFreeSpaceExW", CharSet = CharSet.Unicode, SetLastError = true)]
    private static extern bool GetDiskFreeSpaceEx(string folder, out ulong free, out ulong total, out ulong totalFree);

    [DllImport("shell32.dll")]
    private static extern int SHGetKnownFolderPath(ref Guid folder, uint flags, IntPtr token, out IntPtr path);
}
