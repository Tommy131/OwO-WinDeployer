using System.Runtime.InteropServices;
using System.Text;
using Microsoft.Win32.SafeHandles;

namespace OwOWinDeployer.Core.Util;

/// <summary>Locates a command on PATH (honouring PATHEXT) without spawning a process.</summary>
public static class CommandFinder
{
    public static string? Find(string cmd)
    {
        if (Path.IsPathRooted(cmd))
            return File.Exists(cmd) ? cmd : null;

        var pathEnv = Environment.GetEnvironmentVariable("PATH") ?? "";
        var dirs = pathEnv.Split(Path.PathSeparator,
            StringSplitOptions.RemoveEmptyEntries | StringSplitOptions.TrimEntries);
        var exts = (Environment.GetEnvironmentVariable("PATHEXT") ?? ".EXE;.CMD;.BAT")
            .Split(';', StringSplitOptions.RemoveEmptyEntries | StringSplitOptions.TrimEntries);

        var hasExt = !string.IsNullOrEmpty(Path.GetExtension(cmd));
        foreach (var d in dirs)
        {
            if (hasExt)
            {
                var p = Path.Combine(d, cmd);
                if (File.Exists(p) && !IsPlaceholder(p)) return p;
                continue;
            }
            // No extension given: only accept a PATHEXT match (an .exe/.cmd/.bat),
            // never a bare extensionless file (e.g. VS Code ships a 'code' shell script that
            // is not a valid Windows executable — we want 'code.cmd').
            foreach (var e in exts)
            {
                var f = Path.Combine(d, cmd + e);
                if (File.Exists(f) && !IsPlaceholder(f)) return f;
            }
        }
        return null;
    }

    public static bool Exists(string cmd) => Find(cmd) != null;

    /// <summary>A new Windows has a <c>python.exe</c> and a <c>python3.exe</c> on the PATH that only open the Store.
    /// A Python from the Store is an empty file with a link as well, but its link leads to Python.</summary>
    private static bool IsPlaceholder(string path)
    {
        try
        {
            var file = new FileInfo(path);
            if (file.Length > 0 || !file.Attributes.HasFlag(FileAttributes.ReparsePoint)) return false;
            const uint shareAll = 7, openExisting = 3, openLinkItself = 0x02200000, getReparsePoint = 0x000900A8;
            using var handle = CreateFile(path, 0, shareAll, IntPtr.Zero, openExisting, openLinkItself, IntPtr.Zero);
            var data = new byte[16 * 1024];
            return !handle.IsInvalid && DeviceIoControl(handle, getReparsePoint, IntPtr.Zero, 0, data, data.Length, out var size, IntPtr.Zero)
                && LeadsToStore(data.AsSpan(0, size));
        }
        catch (Exception e) when (e is IOException or UnauthorizedAccessException or DllNotFoundException) { return false; }
    }

    public static bool LeadsToStore(ReadOnlySpan<byte> link)
        => link.IndexOf(Encoding.Unicode.GetBytes("AppInstallerPythonRedirector")) >= 0;

    [DllImport("kernel32.dll", CharSet = CharSet.Unicode, SetLastError = true)]
    private static extern SafeFileHandle CreateFile(string name, uint access, uint share, IntPtr security, uint creation, uint flags, IntPtr template);

    [DllImport("kernel32.dll", SetLastError = true)]
    private static extern bool DeviceIoControl(SafeFileHandle device, uint code, IntPtr input, int inputSize, byte[] output, int outputSize, out int returned, IntPtr overlapped);
}
