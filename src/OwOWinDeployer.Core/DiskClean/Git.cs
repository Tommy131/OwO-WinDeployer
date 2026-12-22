using System.Diagnostics;

namespace OwOWinDeployer.Core.DiskClean;

/// <summary>Read-mostly git calls made inside folders the user merely asked to scan, so anything a repository's
/// own config could make git run (fsmonitor, hooks) is switched off.</summary>
internal static class Git
{
    /// <summary>Standard output, or null when git is missing, fails or does not answer in time.</summary>
    public static string? Run(string workDir, params string[] args)
    {
        var psi = new ProcessStartInfo("git")
        {
            WorkingDirectory = workDir,
            UseShellExecute = false,
            CreateNoWindow = true,
            RedirectStandardOutput = true,
            RedirectStandardError = true,
        };
        foreach (var a in new[] { "-c", "core.fsmonitor=false", "-c", "core.hooksPath=NUL", "-c", "core.quotepath=false" }.Concat(args))
            psi.ArgumentList.Add(a);
        psi.Environment["GIT_OPTIONAL_LOCKS"] = "0";
        try
        {
            using var process = Process.Start(psi);
            if (process == null) return null;
            var output = process.StandardOutput.ReadToEndAsync();
            var error = process.StandardError.ReadToEndAsync();
            if (!process.WaitForExit(60_000))
            {
                process.Kill(entireProcessTree: true);
                return null;
            }
            Task.WaitAll(output, error);
            return process.ExitCode == 0 ? output.Result : null;
        }
        catch (Exception e) when (e is System.ComponentModel.Win32Exception or IOException or InvalidOperationException) { return null; }
    }

    public static bool IsInRepository(string dir)
    {
        for (var at = new DirectoryInfo(dir); at != null; at = at.Parent)
        {
            var git = Path.Combine(at.FullName, ".git");
            if (Directory.Exists(git) || File.Exists(git)) return true;
        }
        return false;
    }
}
