using System.Windows;
using OwOWinDeployer.Core.I18n;

namespace OwOWinDeployer.App.Views.Pet;

internal static class PetFollowText
{
    private static bool _choosing;
    internal static string Move(PetFollow? follow) => follow?.MovePeerName is not { } peer ? ""
        : follow.IsAway ? Localizer.T("pets.follow.callBack") : Localizer.Format("pets.follow.goTo", peer);

    internal static string? MoveTip(PetFollow? follow) => follow?.MoveProblem is { } key ? MoveTip(key, follow.MovePeerName) : null;

    internal static string MoveTip(string key, string? peer) => key == "pets.follow.moveRemoteOff"
            ? Localizer.Format(key, peer ?? Localizer.T("pets.follow.other"))
            : Localizer.T(key);

    internal static string Status(PetFollow? follow)
    {
        if (follow == null) return "";
        var peer = follow.PeerName ?? Localizer.T("pets.follow.other");
        if (follow.OfflineNotice) return Localizer.Format("pets.follow.offline", peer);
        if (follow.IsAway) return Localizer.Format("pets.follow.namedAway", follow.SelectedPetName, peer);
        if (follow.CanChoose) return Localizer.T("pets.follow.setup");
        if (follow.ChoiceOnPeer) return Localizer.Format("pets.follow.chooseThere", peer);
        return follow.Busy ? Localizer.T("pets.follow.wait") : "";
    }

    internal static void Choose(PetFollow? follow, string? localPet)
    {
        if (follow?.CanChoose != true || _choosing) return;
        _choosing = true;
        try
        {
            if (follow.MultipleChoice is { } saves)
            {
                var entries = saves.Here.Entries.Keys.Select(id => new PetChoiceWindow.Option(saves.Here, id, Localizer.T("pets.follow.thisPc")))
                    .Concat(saves.There.Entries.Keys.Select(id => new PetChoiceWindow.Option(saves.There, id, follow.PeerName ?? Localizer.T("pets.follow.other"))));
                var window = new PetChoiceWindow(entries, saves.Here.Selected, together: follow.CanChooseTogether);
                if (ModalWindow.Show(window) == true && window.Selected is { } selected)
                    follow.ChooseMultiple(saves.There, window.Picked.ToDictionary(p => p.Id, p => p.Save == saves.Here), selected,
                        window.Picked.Where(p => p.Together).Select(p => p.Id).ToHashSet());
                return;
            }
            var local = follow.LocalChoicePreview;
            var remote = follow.PeerChoicePreview;
            var peer = follow.PeerName ?? Localizer.T("pets.follow.other");
            var preferred = ChoiceDefault(local, remote);
            var together = follow.CanChooseTogether;
            DialogChoice[] choices = [
                new DialogChoice(Localizer.Format("pets.follow.keepHere", localPet ?? Localizer.T("pet.name")), IsDefault: preferred == 0),
                new DialogChoice(Localizer.Format("pets.follow.keepThere", peer), IsDefault: preferred == 1),
                new DialogChoice(Localizer.T("common.cancel"), IsDefault: preferred == 2, IsCancel: true)];
            if (together) choices = [new(Localizer.T("pets.follow.together"), IsDefault: true),
                .. choices.Select(c => c with { IsDefault = false })];
            var picked = Dialogs.Choose(ChoiceBody(local, remote, peer), Localizer.T("pets.follow.choose"), MessageBoxImage.Question, choices);
            if (together && picked == 0) { follow.ChooseTogether(); return; }
            if (together) picked--;
            if (picked is 0 or 1) follow.Choose(picked == 0);
        }
        finally { _choosing = false; }
    }

    internal static int ChoiceDefault(PetChoicePreview? local, PetChoicePreview? remote)
    {
        if (local == null || remote == null) return 2;
        if (local.IsAheadOf(remote)) return 0;
        return remote.IsAheadOf(local) ? 1 : 2;
    }

    internal static string ChoiceBody(PetChoicePreview? local, PetChoicePreview? remote, string peer)
    {
        var ask = Localizer.T("pets.follow.chooseAsk");
        if (remote == null) return ask;
        var here = local == null ? "" : Localizer.Format("pets.follow.previewHere", local.Name, local.Level, local.DiaryDays) + "\n";
        return ask + "\n\n" + here + Localizer.Format("pets.follow.previewThere", peer, remote.Name, remote.Level, remote.DiaryDays);
    }

    internal static void Recover(PetFollow? follow)
    {
        if (follow?.CanRecover != true) return;
        var action = Localizer.T("pets.follow.recover");
        if (Dialogs.Choose(Localizer.T("pets.follow.recoverAsk"), action, MessageBoxImage.Question, new DialogChoice(action, IsDefault: true),
            new DialogChoice(Localizer.T("common.cancel"), IsCancel: true)) == 0) follow.Recover();
    }

    internal static void BringBack(PetCare care, string selected, Action<string> select)
    {
        if (care.BringBackChoices() is not { Count: > 0 } options) return;
        var title = Localizer.T("pets.follow.bringBack");
        var window = new PetChoiceWindow(options.Select(p => new PetChoiceWindow.Option(p.Save, p.Id, "")), first: null, restore: true);
        if (ModalWindow.Show(window) != true) return;
        try
        {
            if (care.BringBack(selected, window.Picked.Select(p => (p.Save, p.Id)).ToArray()) is { } restored)
            {
                select(restored);
                care.AcknowledgeKeyWidgetPet(restored);
            }
        }
        catch (Exception e) when (PetCare.KeptSaveError(e))
        {
            Dialogs.Show(Localizer.T((e as PetBundleException)?.MessageKey ?? "pets.follow.failed"), title, icon: MessageBoxImage.Error);
        }
    }

    internal static void Reset(PetFollow? follow)
    {
        if (follow?.CanReset != true) return;
        var action = Localizer.T("pets.follow.useLocal");
        if (Dialogs.ConfirmDanger(Localizer.T("pets.follow.useLocalAsk"), action, action)) follow.ResetDamaged();
    }
}
