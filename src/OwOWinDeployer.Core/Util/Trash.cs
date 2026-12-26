using System.Runtime.InteropServices;

namespace OwOWinDeployer.Core.Util;

/// <summary>Moves files and folders to the Recycle Bin, so that a deletion the user regrets can be undone.</summary>
public static class Trash
{
    /// <summary>True when everything is gone from its place. Nothing is deleted for good without the shell asking:
    /// it does so itself for a drive that has no Recycle Bin or for something too big for it.</summary>
    public static bool Send(IReadOnlyCollection<string> paths)
    {
        var there = paths.Where(Exists).Select(Path.GetFullPath).ToList();
        if (there.Count == 0) return true;
        const ushort silent = 0x4, noConfirmation = 0x10, allowUndo = 0x40, noErrorUi = 0x400, warnBeforeDestroying = 0x4000;
        var op = new FileOperation
        {
            Function = 3,   // FO_DELETE
            From = string.Join('\0', there) + "\0\0",
            Flags = silent | noConfirmation | allowUndo | noErrorUi | warnBeforeDestroying,
        };
        try { return SHFileOperation(ref op) == 0 && !op.Aborted && !there.Any(Exists); }
        catch (Exception e) when (e is DllNotFoundException or EntryPointNotFoundException) { return false; }
    }

    private static bool Exists(string path) => File.Exists(path) || Directory.Exists(path);

    [StructLayout(LayoutKind.Sequential, CharSet = CharSet.Unicode)]
    private struct FileOperation
    {
        public IntPtr Window;
        public uint Function;
        [MarshalAs(UnmanagedType.LPWStr)] public string From;
        [MarshalAs(UnmanagedType.LPWStr)] public string? To;
        public ushort Flags;
        [MarshalAs(UnmanagedType.Bool)] public bool Aborted;
        public IntPtr NameMappings;
        [MarshalAs(UnmanagedType.LPWStr)] public string? ProgressTitle;
    }

    [DllImport("shell32.dll", CharSet = CharSet.Unicode)]
    private static extern int SHFileOperation(ref FileOperation operation);
}
