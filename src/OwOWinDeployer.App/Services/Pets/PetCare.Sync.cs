using System.Text.Json;
using System.Text.Json.Nodes;

namespace OwOWinDeployer.App.Services.Pets;

public sealed partial class PetCare
{
    internal event Action? SyncCopyChanged;
    internal void SyncSelectionChanged() => SyncCopyChanged?.Invoke();
    internal void SyncDesignRemoved(string id)
    {
        if (Household.Current == id) Household.Current = null;
        if (_pet?.Id == id) _pet = null;
    }
    internal long SaveGeneration { get; private set; }

    internal void PublishSyncCopy(PetHousehold household, PetDesign? active, bool designsChanged)
    {
        household.Trouble = Household.Trouble;
        Household = household;
        _pet = active;
        _archiveCache.Clear();
        if (_usesAppServices)
        {
            SongMoods.Use(System.IO.Path.Combine(System.IO.Path.GetDirectoryName(BundleFile)!, PetBundle.Moods));
            if (designsChanged) PetLibrary.RefreshForCopy();
        }
        SyncCopyChanged?.Invoke();
        Changed?.Invoke();
    }

    internal static byte[] SyncActivity(byte[] snapshot)
    {
        var root = JsonNode.Parse(snapshot)!.AsObject();
        (root[nameof(PetHousehold.MergeFacts)] as JsonObject)?.Remove(nameof(PetMergeFacts.Use));
        foreach (var pet in root[nameof(PetHousehold.Pets)]!.AsObject().Select(p => p.Value!.AsObject()))
        {
            pet.Remove(nameof(PetRecord.Fed));
            pet.Remove(nameof(PetRecord.Watered));
            pet.Remove(nameof(PetRecord.Mood));
        }
        return JsonSerializer.SerializeToUtf8Bytes(root);
    }

    internal void RefreshSyncedSongMoods()
    {
        if (_usesAppServices) SongMoods.Use(System.IO.Path.Combine(System.IO.Path.GetDirectoryName(BundleFile)!, PetBundle.Moods));
    }

    internal const int MostHomeCount = 100_000;
    private const int MostHomeKeys = 256;

    private static bool IsSound(PetHomeState home) => home.Days.Count <= PetMergeFacts.MostFacts && home.EmptyTrips is >= 0 and <= MostHomeCount
        && home.Found.Count <= MostHomeKeys && home.Had.Count <= MostHomeKeys && home.Counts.Count <= MostHomeKeys
        && home.HabitDays.Count <= MostHomeKeys && home.Friends.Count <= PetBundle.MaxFiles
        && home.Counts.Values.All(n => n is >= 0 and <= MostHomeCount)
        && home.HabitDays.Concat(home.Friends).All(p => p.Value is { Count: <= PetMergeFacts.MostFacts })
        && home.Found.Concat(home.Had.Keys).Concat(home.Counts.Keys).Concat(home.HabitDays.Keys).Concat(home.Friends.Keys).All(k => k is { Length: <= 128 });

    internal static void ValidateSyncState(PetHousehold house)
    {
        if (house.DaysTogether < 0 || house.KeysTowardsSnack < 0 || house.FastestTyping is < 0 or > 1e9
            || house.Nights.Late < 0 || house.Nights.AllNighters < 0 || house.Nights.Counted?.Count > PetMergeFacts.MostFacts
            || house.Nights.Open is { } night && (night.StartUtc < DateTime.MinValue.AddDays(1) || night.EndUtc <= night.StartUtc)
            || house.LastSupplyUtc is { } supply && supply < DateTime.MinValue.AddMinutes(5)
            || house.Names.Count > PetBundle.MaxFiles || house.Pets.Count > PetBundle.MaxFiles
            || house.UserName?.Length > PetWords.MostLetters
            || house.Names.Any(pair => !PetBundle.IsPetId(pair.Key) || pair.Value == null || pair.Value.Length > 24)
            || house.Tasks is { } tasks && (tasks.Offered.Count > 64 || tasks.Done.Count > 64
                || tasks.Offered.Concat(tasks.Done).Any(s => s.Length > 128)))
            throw PetBundle.Invalid();
        if (house.MergeFacts is { } facts && (facts.Use < 0 || facts.Edits.Count > PetMergeFacts.MostFacts
            || facts.Days.Count > PetMergeFacts.MostFacts || facts.Rewards.Count > PetMergeFacts.MostFacts
            || facts.Edits.Any(pair => pair.Key.Length > 64 || pair.Value < 0)
            || facts.Rewards.Any(pair => pair.Key.Length > 64 || pair.Value == null || pair.Value.Count > DailySnacks
                || pair.Value.Any(item => item == null || !PetBundle.IsPetId(item.Pet)))))
            throw PetBundle.Invalid();
        if (house.Pets.Values.Any(p => p.Bond > 1e12 || p.BondToday is < 0 or > 1e12 || p.LostToday is < 0 or > 1e12
            || p.Bonds.Count > 2048 || p.BondDaySums.Count > PetMergeFacts.MostFacts || p.Pantry.Values.Any(n => n > 1_000_000)
            || p.Bonds.Any(change => Math.Abs(change.By) > 1e12 || change.Detail.Length > 4096)
            || p.BondDaySums.Values.Any(sum => Math.Abs(sum) > 1e12) || p.Diary.Any(d => d.Detail.Length > 4096)
            || p.Home is { } home && !IsSound(home)
            || p.Songs.Count > 4096 || p.Songs.Any(song => song.Length > MostSongLetters)))
            throw PetBundle.Invalid();
    }

    internal string InstallSyncDesign(PetDesign design, bool beside)
    {
        if (!_usesAppServices) return PetBundleStorage.InstallCopyDesign(BundleFile, design, beside);
        if (beside && PetLibrary.Clashes(design)) return PetLibrary.InstallBeside(design).Id;
        PetLibrary.Install(design);
        return design.Id;
    }

    internal bool RemoveSyncDesign(string id)
    {
        if (!_usesAppServices) return PetBundleStorage.RemoveCopyDesign(BundleFile, id);
        if (PetLibrary.Pets.FirstOrDefault(p => p.Design.Id == id && !p.IsBuiltIn) is not { } entry) return false;
        PetLibrary.Remove(entry);
        return true;
    }
}
