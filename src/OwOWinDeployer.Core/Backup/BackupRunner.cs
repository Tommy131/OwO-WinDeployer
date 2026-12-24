using OwOWinDeployer.Core.Engine;
using OwOWinDeployer.Core.Models;

namespace OwOWinDeployer.Core.Backup;

/// <summary>One backup from start to finish, for the page and the scheduled task alike.</summary>
public static class BackupRunner
{
    /// <summary>Everything found on this machine: recipes that have something, then the user's own entries.</summary>
    public static List<Collected> Scan(IReadOnlyList<Recipe> recipes, IEnumerable<CustomEntry> custom, PathTokens tokens)
        => recipes.Select(r => BackupScanner.Scan(r, tokens))
            .Where(c => c.Files.Count > 0 || c.Links.Count > 0 || c.Sections.Count > 0)
            .Concat(custom.Select(c => BackupScanner.Scan(c, tokens)))
            .ToList();

    /// <summary>Backs up <paramref name="sources"/> less what the settings skip, into the settings' folder.</summary>
    public static async Task<BackupReport> RunAsync(BackupSettings settings, IReadOnlyList<Collected> sources, PathTokens tokens,
        Catalog? catalog, PathResolver resolver, bool includeSecrets, bool automatic, CancellationToken ct = default)
    {
        var chosen = sources.Where(s => !settings.Skipped.Contains(s.Source) && s.Any(includeSecrets)).ToList();

        var extensions = new List<ExtensionList>();
        foreach (var source in chosen.Where(s => s.Recipe?.Extensions is not null))
        {
            var ids = await EditorExtensions.ListAsync(source.Recipe!.Extensions!, ct);
            if (ids.Count > 0) extensions.Add(new ExtensionList { Source = source.Source, Ids = ids });
        }

        var software = settings.IncludeSoftware && catalog is not null ? await InstalledAsync(catalog, resolver) : new();

        var file = Path.Combine(settings.Destination, BackupWriter.FileName(automatic));
        var report = await Task.Run(() => BackupWriter.Create(file, new BackupRequest
        {
            Sources = chosen,
            IncludeSecrets = includeSecrets,
            Custom = settings.Custom.Where(c => chosen.Any(s => s.Custom?.Id == c.Id)).ToList(),
            Extensions = extensions,
            Software = software,
        }, tokens), ct);

        if (automatic) BackupWriter.Prune(settings.Destination, "OwO-auto-*.zip", 10);
        return report;
    }

    private static async Task<List<string>> InstalledAsync(Catalog catalog, PathResolver resolver)
    {
        using var gate = new SemaphoreSlim(8);
        var checks = catalog.Items.Select(async item =>
        {
            await gate.WaitAsync();
            try { return await Detection.IsInstalledAsync(item, resolver) ? item.Id : null; }
            catch { return null; }
            finally { gate.Release(); }
        });
        return (await Task.WhenAll(checks)).OfType<string>().ToList();
    }
}
