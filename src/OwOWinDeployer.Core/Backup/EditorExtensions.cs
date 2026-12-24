using System.Text.RegularExpressions;
using OwOWinDeployer.Core.Util;

namespace OwOWinDeployer.Core.Backup;

/// <summary>The extension list of VS Code and editors built on it. Only these commands can be run from a backup,
/// and only with names that look like extension ids.</summary>
public static partial class EditorExtensions
{
    [GeneratedRegex(@"^[\w-]+\.[\w.-]+(@[\w.+-]+)?$")]
    private static partial Regex Id();

    private static readonly string[] Editors = { "code", "cursor" };

    public static async Task<List<string>> ListAsync(string editor, CancellationToken ct = default)
    {
        if (!Editors.Contains(editor) || CommandFinder.Find(editor) is not { } command) return new();
        var run = await Proc.RunAsync(command, new[] { "--list-extensions" }, ct: ct, timeoutSeconds: 60);
        return run.Ok ? run.StdOut.Split('\n', StringSplitOptions.RemoveEmptyEntries | StringSplitOptions.TrimEntries).Where(l => Id().IsMatch(l)).ToList() : new();
    }

    /// <summary>Installs what is not installed yet; returns how many were added and which failed.</summary>
    public static async Task<(int Installed, List<string> Failed)> InstallAsync(string editor, IEnumerable<string> ids, CancellationToken ct = default)
    {
        var failed = new List<string>();
        var installed = 0;
        if (!Editors.Contains(editor) || CommandFinder.Find(editor) is not { } command) return (0, ids.ToList());
        var have = (await ListAsync(editor, ct)).ToHashSet(StringComparer.OrdinalIgnoreCase);
        foreach (var id in ids.Where(i => Id().IsMatch(i) && !have.Contains(i)))
        {
            var run = await Proc.RunAsync(command, new[] { "--install-extension", id }, ct: ct, timeoutSeconds: 180);
            if (run.Ok) installed++; else failed.Add(id);
        }
        return (installed, failed);
    }
}
