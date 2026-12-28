using System.IO;
using System.Text.Json;

namespace OwOWinDeployer.App.Services.Pets;

public sealed partial class PetCare
{
    private IReadOnlyList<(string File, string Id)>? _keptPets;

    internal void InvalidateKeptPets() => _keptPets = null;

    internal bool HasKeptPets
    {
        get
        {
            if (!UsesBundleFile) return false;
            try { _keptPets ??= PetBundleStorage.KeptPets(Path.GetDirectoryName(BundleFile)!); }
            catch (Exception e) when (KeptSaveError(e)) { return false; }
            return _keptPets.Any(p => !Household.Pets.ContainsKey(p.Id));
        }
    }

    internal IReadOnlyList<(PetChoiceSave Save, string Id)> BringBackChoices()
    {
        var items = new Dictionary<string, (PetChoiceSave Save, string Id)>(StringComparer.Ordinal);
        if (!HasKeptPets || _keptPets == null) return [];
        foreach (var group in _keptPets.Where(p => !Household.Pets.ContainsKey(p.Id)).GroupBy(p => p.File))
            try
            {
                var (files, selected) = PetBundleStorage.ReadBackup(Path.GetDirectoryName(BundleFile)!, group.Key, detailsOnly: false);
                var save = new PetChoiceSave(files, selected);
                foreach (var (_, id) in group)
                {
                    if (!save.Entries.TryGetValue(id, out var entry)) continue;
                    if (!items.TryGetValue(id, out var old) || entry.Progress.CompareTo(old.Save.Entries[id].Progress) > 0)
                        items[id] = (save, id);
                }
            }
            catch (Exception e) when (KeptSaveError(e)) { }
        return items.Values.ToArray();
    }

    internal string? BringBack(string selected, IReadOnlyList<(PetChoiceSave Save, string Id)> picked)
    {
        if (!CanCare || IsWaiting || Following?.CanRestoreKept == false || picked.Count == 0) return null;
        var bundle = PetBundle.Pack(this, selected, out _);
        var merged = PetChoiceSave.BringBack(PetChoiceSave.Read(bundle), picked);
        return ReplaceBundle(merged, selected);
    }

    internal static bool KeptSaveError(Exception e) => e is IOException or UnauthorizedAccessException or InvalidDataException
        or JsonException or ArgumentException or FormatException or OverflowException or PetDesignException;
}
