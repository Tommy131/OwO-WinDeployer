using System.Linq;
using System.Windows;
using OwOWinDeployer.Core;
using OwOWinDeployer.Core.Engine;
using OwOWinDeployer.Core.I18n;
using OwOWinDeployer.Core.Models;

namespace OwOWinDeployer.App.Views.Deploy;

/// <summary>Asks before an uninstall and shows what goes. The second button is only there when the program has
/// configuration that can be deleted without touching anything else.</summary>
public static class UninstallPrompt
{
    /// <summary>Null: do nothing. True: delete the configuration as well.</summary>
    public static bool? Ask(CatalogItem item, PathResolver resolver)
    {
        var config = OwnFolder.ExistingConfig(item, resolver);
        var ownPurge = item.Install.Method == "github-setup" && item.Install.PurgeArgs != null;

        var body = Localizer.Format("ops.uninstall.body", item.Name);
        if (item.Install is { Method: "portable", ExtractTo: { } } or { Method: "git", Dest: { } })
            body += "\n\n" + Localizer.Format("ops.uninstall.folder",
                resolver.Resolve(item.InstallPathOverride ?? (item.Install.Method == "git" ? item.Install.Dest! : item.Install.ExtractTo!)));
        if (config.Count > 0)
            body += "\n\n" + Localizer.Format("ops.uninstall.config", string.Join("\n", config.Select(p => "· " + p)));
        else if (ownPurge)
            body += "\n\n" + Localizer.T("ops.uninstall.ownPurge");

        var only = new DialogChoice(Localizer.T("ops.uninstall.only"), IsPrimary: true);
        // Enter must not start an uninstall.
        var cancel = new DialogChoice(Localizer.T("common.cancel"), IsDefault: true, IsCancel: true);
        var title = Localizer.T("verb.uninstall");
        if (config.Count == 0 && !ownPurge)
            return Dialogs.Choose(body, title, MessageBoxImage.Warning, only, cancel) == 0 ? false : null;
        return Dialogs.Choose(body, title, MessageBoxImage.Warning,
            new DialogChoice(Localizer.T("ops.uninstall.withConfig"), IsDanger: true), only, cancel) switch
        {
            0 => true,
            1 => false,
            _ => null,
        };
    }
}
