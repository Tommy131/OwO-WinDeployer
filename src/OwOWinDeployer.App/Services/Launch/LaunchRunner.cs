using System.Diagnostics;
using System.IO;
using OwOWinDeployer.Core.I18n;

namespace OwOWinDeployer.App.Services.Launch;

/// <summary>Opens a <see cref="LaunchItem"/> via ShellExecute so applications, files, shortcuts (.lnk),
/// URLs and shell commands all work uniformly (and elevation via the "runas" verb is available).</summary>
public static class LaunchRunner
{
    /// <summary>Launch the item. Returns (ok, detail) — detail carries the failure reason on error
    /// (e.g. the UAC prompt was cancelled), and is empty on success.</summary>
    public static (bool Ok, string Detail) Run(LaunchItem item)
    {
        try
        {
            var psi = Build(item);
            if (psi == null) return (false, "empty target");
            Process.Start(psi);
            return (true, "");
        }
        catch (Exception ex)
        {
            return (false, ex.Message);
        }
    }

    internal static ProcessStartInfo? Build(LaunchItem item)
    {
        var target = Expand(item.Target);
        if (string.IsNullOrWhiteSpace(target)) return null;

        var psi = new ProcessStartInfo { UseShellExecute = true };
        var workDir = Expand(item.WorkingDir);
        if (!string.IsNullOrWhiteSpace(workDir)) psi.WorkingDirectory = workDir;
        if (item.RunAsAdmin) psi.Verb = "runas";   // triggers UAC

        switch (item.Kind)
        {
            case LaunchKind.Url:
                psi.FileName = NormalizeUrl(target);
                break;

            case LaunchKind.Command:
                // Run through the shell so PATH lookup, built-ins and redirection behave as typed.
                psi.FileName = "cmd.exe";
                var tail = string.IsNullOrWhiteSpace(item.Args) ? "" : " " + item.Args;
                // cd /d into the working directory first — reliable across drives (plain `cd` won't switch
                // drive), and it survives elevation, where ShellExecute drops psi.WorkingDirectory.
                var cd = string.IsNullOrWhiteSpace(workDir) ? "" : $"cd /d \"{workDir}\" & ";
                // /k keeps the console open (dev servers, interactive commands); /c closes it when done.
                // No outer quotes around the whole line, so cmd doesn't strip the inner quotes.
                psi.Arguments = $"{(item.KeepOpen ? "/k" : "/c")} {cd}{target}{tail}";
                break;

            default: // App / file / shortcut / folder
                target = PathCheck.Clean(target);
                if (item.IsFolder)
                {
                    if (!Directory.Exists(target)) throw new DirectoryNotFoundException(Localizer.T("launcher.missing"));
                    // The closing backslash keeps ShellExecute from picking a "name.exe" beside the folder "name".
                    psi.FileName = Path.TrimEndingDirectorySeparator(target) + Path.DirectorySeparatorChar;
                    psi.Verb = "";
                    break;
                }
                psi.FileName = target;
                if (!string.IsNullOrWhiteSpace(item.Args)) psi.Arguments = item.Args;
                break;
        }
        return psi;
    }

    /// <summary>True when the item points at a file or folder that is not there. Addresses, commands, and names that
    /// Windows looks up by itself ("notepad", "shell:…") cannot be told and count as there.</summary>
    public static bool IsMissing(LaunchItem item)
    {
        if (item.Kind != LaunchKind.App) return false;
        var target = PathCheck.Clean(Expand(item.Target));
        if (!Path.IsPathFullyQualified(target)) return false;
        return !Directory.Exists(target) && (item.IsFolder || !File.Exists(target));
    }

    /// <summary>Off the UI thread; an unanswering network path counts as "cannot tell".</summary>
    public static Task<bool> IsMissingAsync(LaunchItem item) => PathCheck.Within(() => IsMissing(item), false);

    /// <summary>Prepend https:// when the user typed a bare host (no scheme), so the browser opens it.</summary>
    private static string NormalizeUrl(string url)
        => url.Contains("://", StringComparison.Ordinal) || url.StartsWith("mailto:", StringComparison.OrdinalIgnoreCase)
            ? url
            : "https://" + url;

    private static string Expand(string? s)
        => string.IsNullOrWhiteSpace(s) ? "" : Environment.ExpandEnvironmentVariables(s).Trim();
}
