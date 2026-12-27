using System.Diagnostics;
using System.IO;

namespace OwOWinDeployer.App.Services.Net;

/// <summary>Starts an installed open-source VNC viewer. The viewer asks for the password itself.</summary>
public static class VncClient
{
    public static string? Find() => Find(
        [
            Environment.GetFolderPath(Environment.SpecialFolder.ProgramFiles),
            Environment.GetFolderPath(Environment.SpecialFolder.ProgramFilesX86),
        ],
        (Environment.GetEnvironmentVariable("PATH") ?? "").Split(';', StringSplitOptions.RemoveEmptyEntries | StringSplitOptions.TrimEntries),
        File.Exists);

    /// <summary>TigerVNC first, then TightVNC, then a <c>vncviewer.exe</c> on the PATH (not RealVNC's, which is not open source).</summary>
    internal static string? Find(IEnumerable<string> programFolders, IEnumerable<string> path, Func<string, bool> exists)
    {
        var folders = programFolders.Where(f => f.Length > 0).ToList();
        return folders.Select(f => Path.Combine(f, "TigerVNC", "vncviewer.exe"))
            .Concat(folders.Select(f => Path.Combine(f, "TightVNC", "tvnviewer.exe")))
            .Concat(path.Where(d => !d.Contains("RealVNC", StringComparison.OrdinalIgnoreCase)).Select(d => Path.Combine(d, "vncviewer.exe")))
            .FirstOrDefault(exists);
    }

    /// <summary><c>host::port</c> is a TCP port; a single colon would be a display number.</summary>
    public static ProcessStartInfo StartInfo(string executable, GnomeRemoteProfile profile)
    {
        if (profile.Type != RemoteType.Vnc || !GnomeRemoteDesktop.IsHost(profile.Host, profile.Type) || profile.Port is < 1 or > 65535)
            throw new ArgumentException("Invalid VNC profile.", nameof(profile));
        var host = profile.Host.Trim().Trim('[', ']');
        var info = new ProcessStartInfo(executable) { UseShellExecute = false };
        info.ArgumentList.Add($"{(host.Contains(':') ? $"[{host}]" : host)}::{profile.Port}");
        return info;
    }
}
