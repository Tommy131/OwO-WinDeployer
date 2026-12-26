using System.IO;

namespace OwOWinDeployer.App.Services.Ftp;

internal readonly record struct FtpResolvedPath(string RealPath, bool IsMountPoint, bool ReadOnly);

/// <summary>Pure virtual-to-real path resolver for FTP sessions: supports per-user mounted aliases outside
/// the home root while confining each root against <c>..</c>, drive-letter escapes, and directory junctions.</summary>
internal static class FtpVirtualFs
{
    private static readonly StringComparison OIC = StringComparison.OrdinalIgnoreCase;

    // Win32 drops trailing dots and spaces ("..." is the folder it is in, "a." is "a"), reads ':' as a stream and
    // opens a device for names such as NUL, so a path with such a part is not the file it says it is.
    private static readonly char[] Forbidden = Path.GetInvalidFileNameChars();
    private static readonly HashSet<string> Devices = new(
        new[] { "CON", "PRN", "AUX", "NUL", "CONIN$", "CONOUT$" }
            .Concat("0123456789\u00B9\u00B2\u00B3".SelectMany(n => new[] { "COM" + n, "LPT" + n })),
        StringComparer.OrdinalIgnoreCase);

    /// <summary>Whether Windows takes this part of a path ("." and ".." aside) as the name it spells.</summary>
    public static bool IsSafeName(string segment)
        => segment.Length > 0 && segment[^1] is not ('.' or ' ') && segment.IndexOfAny(Forbidden) < 0
            && !Devices.Contains(segment.Split('.')[0].TrimEnd(' '));

    /// <summary>A folder's full path without a trailing separator; a drive keeps it, as "E:" alone means something else.</summary>
    public static string Folder(string path) => Path.TrimEndingDirectorySeparator(Path.GetFullPath(path));

    /// <summary>Whether <paramref name="path"/> is <paramref name="folder"/> or lies inside it.</summary>
    private static bool Holds(string folder, string path)
        => path.Equals(folder, OIC)
            || path.StartsWith(Path.EndsInDirectorySeparator(folder) ? folder : folder + Path.DirectorySeparatorChar, OIC);

    /// <summary>The home, a mounted folder, or a folder one of them lives in: none of these may be changed by a client.</summary>
    public static bool IsProtected(string home, IReadOnlyDictionary<string, (string Root, bool ReadOnly)> mounts, string realPath)
    {
        var target = Folder(realPath);
        return Holds(target, Folder(home)) || mounts.Values.Any(m => Holds(target, Folder(m.Root)));
    }

    public static FtpResolvedPath? Resolve(
        string home,
        IReadOnlyDictionary<string, (string Root, bool ReadOnly)> mounts,
        string virtualPath)
    {
        if (string.IsNullOrWhiteSpace(home)) return null;
        var normHome = Folder(home);
        if (virtualPath == "/")
            return new FtpResolvedPath(normHome, IsMountPoint: false, ReadOnly: false);

        var segs = virtualPath.Trim('/').Split('/', StringSplitOptions.RemoveEmptyEntries);
        if (segs.Length == 0)
            return new FtpResolvedPath(normHome, IsMountPoint: false, ReadOnly: false);
        if (segs.Any(s => s is not ("." or "..") && !IsSafeName(s))) return null;

        string root = normHome;
        bool readOnly = false;
        bool isMountPoint = false;
        IEnumerable<string> relSegs = segs;

        if (mounts.TryGetValue(segs[0], out var m))
        {
            root = Folder(m.Root);
            readOnly = m.ReadOnly;
            isMountPoint = segs.Length == 1;
            relSegs = segs.Skip(1);
        }

        var rel = string.Join(Path.DirectorySeparatorChar, relSegs);
        var combined = rel.Length == 0 ? root : Path.Combine(root, rel);
        var full = Path.GetFullPath(combined);

        if (!Holds(root, full)) return null;

        // Guard against directory junctions / symlinks anywhere inside the root leading outside.
        var cursor = root;
        foreach (var seg in relSegs)
        {
            cursor = Path.Combine(cursor, seg);
            try
            {
                if (Path.Exists(cursor))
                {
                    var attrs = File.GetAttributes(cursor);
                    if ((attrs & FileAttributes.ReparsePoint) != 0) return null;
                }
            }
            catch { return null; }
        }

        return new FtpResolvedPath(full, isMountPoint, readOnly);
    }
}
