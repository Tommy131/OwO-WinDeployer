using OwOWinDeployer.Core.Models;

namespace OwOWinDeployer.App.ViewModels.Deploy;

/// <summary>How the host repeats each kind of operation. Uninstall, downgrade and control go through the same
/// confirmation as the first time.</summary>
public sealed record RetryActions(
    Func<IReadOnlyList<CatalogItem>, Task> Install,
    Func<IReadOnlyList<CatalogItem>, Task> Update,
    Func<CatalogItem, Task> Uninstall,
    Func<CatalogItem, string, Task> Downgrade,
    Func<CatalogItem, string, Task> Control);

/// <summary>Repeats failed rows of the progress page, each with the operation it had.</summary>
public static class RunRetry
{
    /// <summary>The rows worth repeating: only where the last thing tried on a program failed, so that "retry
    /// failed" does not bring back what was put right later. Start and stop are looked at on their own.</summary>
    public static IReadOnlyList<ProgressItemViewModel> Pick(IEnumerable<ProgressItemViewModel> rows)
        => rows.Where(r => r.Id.Length > 0)
            .GroupBy(r => (r.Id.ToLowerInvariant(), RunOps.IsControl(r.Op)))
            .Select(g => g.Last())
            .Where(r => r.CanRetry)
            .ToList();

    public static async Task RunAsync(IEnumerable<ProgressItemViewModel> rows, Func<string, CatalogItem?> find, RetryActions actions)
    {
        var todo = rows.Where(r => r.CanRetry)
            .Select(r => (Row: r, Item: find(r.Id)))
            .Where(x => x.Item != null)
            .Select(x => (x.Row, Item: x.Item!))
            .ToList();
        var install = todo.Where(x => x.Row.Op == RunOps.Install).Select(x => x.Item).ToList();
        var update = todo.Where(x => x.Row.Op == RunOps.Update).Select(x => x.Item).ToList();
        if (install.Count > 0) await actions.Install(install);
        if (update.Count > 0) await actions.Update(update);
        foreach (var (row, item) in todo)
        {
            if (row.Op == RunOps.Uninstall) await actions.Uninstall(item);
            else if (row.Op == RunOps.Downgrade) await actions.Downgrade(item, row.Version!);
            else if (RunOps.IsControl(row.Op)) await actions.Control(item, row.Op);
        }
    }
}
