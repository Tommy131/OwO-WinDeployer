namespace OwOWinDeployer.Core.Backup;

public sealed record FoundFile(string Path, bool Sensitive, long Size);

/// <summary>What one source (a recipe, or one of the user's own entries) has on this machine.</summary>
public sealed class Collected
{
    public required string Source { get; init; }
    public required string Name { get; init; }
    public Recipe? Recipe { get; init; }
    public CustomEntry? Custom { get; init; }
    /// <summary>For the app's own data: turns a file into what goes into the backup (path, bytes, include secrets).
    /// Null means it cannot be made safe and is left out.</summary>
    public Func<string, byte[], bool, byte[]?>? Transform { get; init; }
    public List<FoundFile> Files { get; } = new();
    public List<FoundLink> Links { get; } = new();
    /// <summary>JSON files that have at least one of the recipe's keys.</summary>
    public List<JsonSection> Sections { get; } = new();

    public bool Any(bool includeSecrets)
        => Links.Count > 0 || Sections.Count > 0 || Files.Any(f => includeSecrets || !f.Sensitive);
    public long Size(bool includeSecrets) => Files.Where(f => includeSecrets || !f.Sensitive).Sum(f => f.Size);
}

public static class BackupScanner
{
    public const string CustomPrefix = "custom:";

    public static Collected Scan(Recipe recipe, PathTokens tokens)
    {
        var found = new Collected { Source = recipe.Id, Name = recipe.Name, Recipe = recipe };
        var exclude = recipe.Exclude.Select(FileWalker.Wildcard).ToList();
        var seen = new HashSet<string>(StringComparer.OrdinalIgnoreCase);

        void Collect(IEnumerable<string> patterns, bool sensitive)
        {
            foreach (var pattern in patterns)
            {
                if (tokens.Expand(pattern) is not { } expanded) continue;
                var (files, links) = FileWalker.Find(expanded, exclude);
                foreach (var file in files)
                    if (!Protected.IsAgentLogin(file) && seen.Add(file))
                        found.Files.Add(new FoundFile(file, sensitive, SizeOf(file)));
                found.Links.AddRange(links.Where(l => seen.Add(l.Path)));
            }
        }

        Collect(recipe.Files, false);
        Collect(recipe.Sensitive, true);
        foreach (var section in recipe.Sections)
            if (tokens.Expand(section.File) is { } file && JsonSections.Extract(file, section.Keys) is not null)
                found.Sections.Add(new JsonSection { File = file, Keys = section.Keys });
        return found;
    }

    public static Collected Scan(CustomEntry entry, PathTokens tokens)
    {
        var found = new Collected { Source = CustomPrefix + entry.Id, Name = entry.Name, Custom = entry };
        if (tokens.Expand(entry.Path) is not { } path) return found;

        var exclude = entry.Exclude.Select(FileWalker.Wildcard).ToList();
        var files = new List<string>();
        if (entry.IsFolder)
        {
            // The folder the user picked is followed even if it is itself a link; links inside it are not.
            var root = new DirectoryInfo(path);
            if (root.LinkTarget is { } target) path = Path.GetFullPath(target, root.Parent!.FullName);
            var (inside, links) = FileWalker.Find(path.TrimEnd('\\') + "\\**", exclude);
            files.AddRange(root.LinkTarget is null ? inside : inside.Select(f => root.FullName + f[path.TrimEnd('\\').Length..]));
            found.Links.AddRange(links);
        }
        else if (File.Exists(path)) files.Add(path);

        found.Files.AddRange(files.Where(f => !Protected.IsAgentLogin(f)).Select(f => new FoundFile(f, false, SizeOf(f))));
        return found;
    }

    private static long SizeOf(string file)
    {
        try { return new FileInfo(file).Length; }
        catch (Exception e) when (e is IOException or UnauthorizedAccessException) { return 0; }
    }
}
