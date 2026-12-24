using System.Text.RegularExpressions;

namespace OwOWinDeployer.Core.Backup;

/// <summary>A junction or directory link met while collecting: recorded as a link, never followed, so a
/// shared skills folder is not copied once per program that points at it.</summary>
public sealed record FoundLink(string Path, string Target);

public static class FileWalker
{
    public static Regex Wildcard(string pattern)
        => new("^" + Regex.Escape(pattern).Replace("\\*", ".*").Replace("\\?", ".") + "$", RegexOptions.IgnoreCase);

    /// <summary>Every existing file matching <paramref name="pattern"/> (an absolute path with wildcards).</summary>
    public static (List<string> Files, List<FoundLink> Links) Find(string pattern, IReadOnlyList<Regex> exclude)
    {
        var files = new List<string>();
        var links = new List<FoundLink>();
        var parts = pattern.Replace('/', '\\').Split('\\');
        var fixedCount = Array.FindIndex(parts, p => p.Contains('*') || p.Contains('?'));
        if (fixedCount < 0)
        {
            if (File.Exists(pattern)) files.Add(Path.GetFullPath(pattern));
            return (files, links);
        }
        Walk(string.Join('\\', parts[..fixedCount]) + "\\", parts[fixedCount..], exclude, files, links);
        return (files, links);
    }

    private static void Walk(string dir, string[] rest, IReadOnlyList<Regex> exclude, List<string> files, List<FoundLink> links)
    {
        if (!Directory.Exists(dir)) return;
        try
        {
            if (rest[0] == "**")
            {
                Everything(new DirectoryInfo(dir), exclude, files, links);
                return;
            }
            var match = Wildcard(rest[0]);
            if (rest.Length == 1)
            {
                files.AddRange(Directory.EnumerateFiles(dir)
                    .Where(f => match.IsMatch(Path.GetFileName(f)) && !Excluded(Path.GetFileName(f), exclude)));
                return;
            }
            foreach (var sub in Directory.EnumerateDirectories(dir))
                if (match.IsMatch(Path.GetFileName(sub)) && !Excluded(Path.GetFileName(sub), exclude))
                    Walk(sub, rest[1..], exclude, files, links);
        }
        catch (Exception e) when (e is IOException or UnauthorizedAccessException) { }
    }

    private static void Everything(DirectoryInfo dir, IReadOnlyList<Regex> exclude, List<string> files, List<FoundLink> links)
    {
        if (dir.LinkTarget is { } target)
        {
            links.Add(new FoundLink(dir.FullName.TrimEnd('\\'), Path.GetFullPath(target, dir.Parent!.FullName)));
            return;
        }
        files.AddRange(dir.EnumerateFiles().Where(f => !Excluded(f.Name, exclude)).Select(f => f.FullName));
        foreach (var sub in dir.EnumerateDirectories())
        {
            if (Excluded(sub.Name, exclude)) continue;
            try { Everything(sub, exclude, files, links); }
            catch (Exception e) when (e is IOException or UnauthorizedAccessException) { }
        }
    }

    private static bool Excluded(string name, IReadOnlyList<Regex> exclude) => exclude.Any(r => r.IsMatch(name));
}
