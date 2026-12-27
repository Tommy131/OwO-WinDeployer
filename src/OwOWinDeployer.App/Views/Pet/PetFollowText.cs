using System.Windows;
using OwOWinDeployer.Core.I18n;

namespace OwOWinDeployer.App.Views.Pet;

internal static class PetFollowText
{
    private static bool _choosing;
    internal static string Status(PetFollow? follow)
    {
        if (follow == null) return "";
        var peer = follow.PeerName ?? Localizer.T("pets.follow.other");
        if (follow.IsAway) return Localizer.Format("pets.follow.away", peer);
        if (follow.CanChoose) return Localizer.T("pets.follow.setup");
        if (follow.ChoiceOnPeer) return Localizer.Format("pets.follow.chooseThere", peer);
        if (follow.AwaitingNewPartner && !follow.Busy) return Localizer.T("pets.follow.pairAgain");
        return follow.Busy ? Localizer.T("pets.follow.wait") : "";
    }

    internal static void Choose(PetFollow? follow, string? localPet)
    {
        if (follow?.CanChoose != true || _choosing) return;
        _choosing = true;
        try
        {
            var picked = Dialogs.Choose(Localizer.T("pets.follow.chooseAsk"), Localizer.T("pets.follow.choose"), MessageBoxImage.Question,
            new DialogChoice(Localizer.Format("pets.follow.keepHere", localPet ?? Localizer.T("pet.name"))),
            new DialogChoice(Localizer.Format("pets.follow.keepThere", follow.PeerName ?? Localizer.T("pets.follow.other"))),
            new DialogChoice(Localizer.T("common.cancel"), IsDefault: true, IsCancel: true));
            if (picked is 0 or 1) follow.Choose(picked == 0);
        }
        finally { _choosing = false; }
    }

    internal static void Recover(PetFollow? follow)
    {
        if (follow?.CanRecover != true) return;
        var action = Localizer.T("pets.follow.recover");
        if (Dialogs.ConfirmDanger(Localizer.T("pets.follow.recoverAsk"), action, action)) follow.Recover();
    }

    internal static void Reset(PetFollow? follow)
    {
        if (follow?.CanReset != true) return;
        var action = Localizer.T("pets.follow.useLocal");
        if (Dialogs.ConfirmDanger(Localizer.T("pets.follow.useLocalAsk"), action, action)) follow.ResetDamaged();
    }
}
