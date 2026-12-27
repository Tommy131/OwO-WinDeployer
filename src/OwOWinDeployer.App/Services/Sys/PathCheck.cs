using System.IO;
using System.Runtime.InteropServices;
using Microsoft.Win32.SafeHandles;
using OwOWinDeployer.Core.I18n;

namespace OwOWinDeployer.App.Services.Sys;

public enum PathProblem { None, NotAbsolute, Invalid, NoDrive, IsFile, NotWritable, Unreachable }

/// <summary>Whether a folder can be used to put things in, found out without creating anything.</summary>
public static class PathCheck
{
    private static readonly TimeSpan Patience = TimeSpan.FromSeconds(3);

    /// <summary>Surrounding blanks and quotes off, as Explorer's "Copy as path" adds them.</summary>
    public static string Clean(string? path) => (path ?? "").Trim().Trim('"').Trim();

    public static PathProblem Folder(string path)
    {
        path = Clean(path);
        if (!Path.IsPathFullyQualified(path)) return PathProblem.NotAbsolute;
        var root = Path.GetPathRoot(path)!;
        if (path[root.Length..].IndexOfAny(['<', '>', ':', '"', '|', '?', '*']) >= 0) return PathProblem.Invalid;
        if (!Directory.Exists(root)) return path.StartsWith(@"\\", StringComparison.Ordinal) ? PathProblem.Unreachable : PathProblem.NoDrive;

        // The folder itself, or else the nearest one above it that is there.
        var existing = Path.TrimEndingDirectorySeparator(path);
        var missing = false;
        while (!Directory.Exists(existing))
        {
            if (File.Exists(existing)) return PathProblem.IsFile;
            missing = true;
            if (Path.GetDirectoryName(existing) is not { } parent) break;
            existing = parent;
        }
        // Asking for the right to add something checks the permissions and writes nothing.
        using var handle = CreateFile(existing, missing ? FileAddSubdirectory : FileAddFile,
            FileShare.ReadWrite | FileShare.Delete, IntPtr.Zero, FileMode.Open, BackupSemantics, IntPtr.Zero);
        return handle.IsInvalid ? PathProblem.NotWritable : PathProblem.None;
    }

    /// <summary>Off the UI thread: a network path that does not answer takes very long to say so.</summary>
    public static async Task<PathProblem> FolderAsync(string path)
        => await Within(() => Folder(path), PathProblem.Unreachable);

    public static async Task<T> Within<T>(Func<T> ask, T otherwise)
    {
        // Its own thread: on a busy computer the time would run out before the pool has one to spare.
        try { return await Task.Factory.StartNew(ask, CancellationToken.None, TaskCreationOptions.LongRunning, TaskScheduler.Default).WaitAsync(Patience); }
        catch (TimeoutException) { return otherwise; }
    }

    public static string Describe(PathProblem problem) => Localizer.T(problem switch
    {
        PathProblem.NotAbsolute => "path.notAbsolute",
        PathProblem.Invalid => "path.invalid",
        PathProblem.NoDrive => "path.noDrive",
        PathProblem.IsFile => "path.isFile",
        PathProblem.NotWritable => "path.notWritable",
        _ => "path.unreachable",
    });

    private const uint FileAddFile = 0x2, FileAddSubdirectory = 0x4;
    private const uint BackupSemantics = 0x02000000;   // needed to open a folder

    [DllImport("kernel32.dll", CharSet = CharSet.Unicode, SetLastError = true)]
    private static extern SafeFileHandle CreateFile(string name, uint access, FileShare share, IntPtr security,
        FileMode mode, uint flags, IntPtr template);
}
