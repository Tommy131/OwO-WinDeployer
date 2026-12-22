using System.Diagnostics;
using System.IO;

namespace OwOWinDeployer.App.Services.Net;

/// <summary>Launches the native FreeRDP client when available. FreeRDP supports GNOME's NLA/RDSTLS paths.</summary>
internal static class FreeRdpClient
{
    private static readonly string[] ExecutableNames =
    {
        "wfreerdp.exe",
        "wlfreerdp.exe",
    };

    public static bool TryLaunch(GnomeRemoteProfile profile, string password)
    {
        if (string.IsNullOrEmpty(password)) return false;
        var executable = FindExecutable();
        if (executable == null) return false;

        var host = profile.Host.Trim().Trim('[', ']');
        var endpoint = host.Contains(':') ? $"[{host}]:{profile.Port}" : $"{host}:{profile.Port}";
        var startInfo = new ProcessStartInfo(executable)
        {
            UseShellExecute = false,
            CreateNoWindow = false,
            WorkingDirectory = Path.GetDirectoryName(executable) ?? AppContext.BaseDirectory,
            RedirectStandardInput = true,
        };
        startInfo.ArgumentList.Add($"/v:{endpoint}");
        startInfo.ArgumentList.Add($"/u:{profile.UserName}");
        startInfo.ArgumentList.Add($"/w:{profile.DesktopWidth}");
        startInfo.ArgumentList.Add($"/h:{profile.DesktopHeight}");
        startInfo.ArgumentList.Add("/bpp:32");
        // Let FreeRDP negotiate the server's security layer. GNOME Remote Desktop
        // deployments may expose NLA/CredSSP or TLS/RDSTLS depending on how the
        // desktop-sharing service was configured.
        startInfo.ArgumentList.Add("/cert:tofu");
        startInfo.ArgumentList.Add("+clipboard");
        startInfo.ArgumentList.Add("+compression");
        foreach (var argument in GnomeRemoteDesktop.BuildFreeRdpResourceArguments(profile))
            startInfo.ArgumentList.Add(argument);
        if (profile.FullScreen) startInfo.ArgumentList.Add("/f");
        startInfo.ArgumentList.Add("/from-stdin:force");

        try
        {
            var process = Process.Start(startInfo);
            if (process == null) return false;
            _ = WritePasswordAsync(process, password);
            return true;
        }
        catch
        {
            return false;
        }
    }

    private static async Task WritePasswordAsync(Process process, string password)
    {
        try
        {
            await process.StandardInput.WriteLineAsync(password).ConfigureAwait(false);
            await process.StandardInput.FlushAsync().ConfigureAwait(false);
            process.StandardInput.Close();
        }
        catch
        {
            // The client may exit before consuming stdin; the connection process owns its own error UI.
        }
        finally
        {
            process.Dispose();
        }
    }

    private static string? FindExecutable()
    {
        var candidates = new List<string>();
        foreach (var name in ExecutableNames)
        {
            candidates.Add(Path.Combine(AppContext.BaseDirectory, "tools", "freerdp", name));
            candidates.Add(Path.Combine(AppContext.BaseDirectory, name));
            candidates.Add(Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.ProgramFiles), "FreeRDP", name));
            candidates.Add(Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.LocalApplicationData), "Programs", "FreeRDP", name));
        }

        var path = Environment.GetEnvironmentVariable("PATH") ?? "";
        foreach (var directory in path.Split(';', StringSplitOptions.RemoveEmptyEntries | StringSplitOptions.TrimEntries))
        {
            foreach (var name in ExecutableNames)
                candidates.Add(Path.Combine(directory, name));
        }

        return candidates.FirstOrDefault(File.Exists);
    }
}
