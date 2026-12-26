using OwOWinDeployer.Core.Engine.Installers;
using OwOWinDeployer.Core.I18n;
using OwOWinDeployer.Core.Models;
using OwOWinDeployer.Core.Util;

namespace OwOWinDeployer.Core.Engine;

/// <summary>Removes an installed item. <paramref name="purgeData"/> also deletes its own configuration
/// (<see cref="OwnFolder.ExistingConfig"/>). What this app deletes itself goes to the Recycle Bin.</summary>
public static class Uninstaller
{
    public static async Task<StepOutcome> UninstallAsync(CatalogItem item, PathResolver pr, bool purgeData,
        CancellationToken ct = default, Action<string>? report = null)
    {
        var ins = item.Install;
        // The program's own uninstaller also handles its data, so there is nothing to delete here.
        if (ins.Method == GithubSetupInstaller.Name)
            return await new GithubSetupInstaller().UninstallAsync(item, pr, purgeData, ct, report);

        switch (ins.Method)
        {
            case "winget" when ins.Id != null:
                report?.Invoke(Localizer.Format("engine.uninstall.wingetUninstall", ins.Id));
                var r = await Proc.RunAsync("winget", new[]
                {
                    "uninstall", "--id", ins.Id, "-e", "--disable-interactivity", "--accept-source-agreements",
                }, ct: ct);
                if (!r.Ok) return StepOutcome.Fail(Localizer.Format("engine.uninstall.wingetExit", r.ExitCode));
                break;

            case "winget-bundle" when ins.Ids is { Count: > 0 } ids:
                foreach (var id in ids)
                {
                    report?.Invoke(Localizer.Format("engine.uninstall.wingetUninstall", id));
                    await Proc.RunAsync("winget", new[] { "uninstall", "--id", id, "-e", "--disable-interactivity" }, ct: ct);
                }
                break;

            case "portable" when ins.ExtractTo != null:
                report?.Invoke(Localizer.T("engine.uninstall.deleteDir"));
                if (await RemoveFolderAsync(item, item.InstallPathOverride ?? ins.ExtractTo, pr) is { Status: StepStatus.Failed } kept) return kept;
                break;

            case "git" when ins.Dest != null:
                report?.Invoke(Localizer.T("engine.uninstall.deleteCloneDir"));
                if (await RemoveFolderAsync(item, item.InstallPathOverride ?? ins.Dest, pr) is { Status: StepStatus.Failed } left) return left;
                break;

            default:
                return StepOutcome.Fail(Localizer.T("engine.uninstall.unsupported"));
        }

        if (purgeData && OwnFolder.ExistingConfig(item, pr) is { Count: > 0 } config)
        {
            report?.Invoke(Localizer.T("engine.uninstall.purgeData"));
            if (!await Task.Run(() => Trash.Send(config), CancellationToken.None)) return StepOutcome.Done(Localizer.T("engine.uninstall.configKept"));
        }

        return StepOutcome.Done(purgeData ? Localizer.T("engine.uninstall.donePurged") : Localizer.T("engine.uninstall.done"));
    }

    private static Task<StepOutcome> RemoveFolderAsync(CatalogItem item, string folder, PathResolver pr)
        => Task.Run(() => OwnFolder.Remove(item, pr.Resolve(folder), pr));
}
