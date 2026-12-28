using System.IO;
using System.Text.Json;

namespace OwOWinDeployer.App.Services.Pets;

internal sealed record PetChoiceEntry(string Id, string Name, PetRecord Record, int DiaryDays, bool HasDesign, bool HasDiaryProgress)
{
    internal int Level => PetCare.LevelOf(Record.Bond);
    internal bool CaredFor => Record.Bond > 0 || HasDiaryProgress || Record.Bonds.Count > 0 || Record.BondDaySums.Count > 0;
    internal (int Level, int Diary, double Bond, int TimeTogether) Progress =>
        (Level, DiaryDays, Record.Bond, -(Record.MetOn?.DayNumber ?? int.MaxValue));
}

internal sealed class PetChoiceSave
{
    internal Dictionary<string, byte[]?> Files { get; }
    internal PetHousehold Household { get; }
    internal string Selected { get; }
    internal IReadOnlyDictionary<string, PetChoiceEntry> Entries { get; }
    private readonly Dictionary<string, byte[]> _designs;
    private readonly ILookup<string, KeyValuePair<string, byte[]?>> _diary;

    internal static PetChoiceSave Read(byte[] bundle)
    {
        var (files, selected) = PetBundle.Decode(bundle);
        return new(files, selected);
    }

    internal PetChoiceSave(Dictionary<string, byte[]?> files, string selected)
    {
        Files = files;
        Selected = selected;
        Household = PetBundle.Validate(files, selected).Household;
        var designs = files.Where(f => f.Key.StartsWith("pets\\", StringComparison.OrdinalIgnoreCase) && f.Key.Count(c => c == '\\') == 1)
            .Select(f => (Design: PetBundle.ReadDesign(f.Value!), Bytes: f.Value!)).ToDictionary(d => d.Design.Id);
        _designs = designs.ToDictionary(d => d.Key, d => d.Value.Bytes);
        _diary = files.Where(f => f.Key.StartsWith("pet-diary\\", StringComparison.OrdinalIgnoreCase))
            .ToLookup(f => f.Key.Split('\\')[1], StringComparer.OrdinalIgnoreCase);
        bool HasDesign(string id) => PetLibrary.IsBuiltInId(id) || designs.ContainsKey(id);
        if (!HasDesign(selected) || Household.Current is { } current && !HasDesign(current)) throw PetBundle.Invalid();

        Entries = Household.Pets.Keys.Append(selected).Distinct(StringComparer.Ordinal).ToDictionary(id => id, id =>
        {
            var record = Household.Pets.GetValueOrDefault(id) ?? new();
            var days = new HashSet<DateOnly>(record.Diary.Select(d => d.Day));
            // The first meeting is recorded even if the user has done nothing yet.
            var diaryProgress = record.Diary.Any(d => d.Kind != DiaryKind.Met);
            foreach (var file in _diary[id])
                foreach (var entry in JsonSerializer.Deserialize<List<DiaryEntry>>(PetBundle.DecodeText(file.Value!), PetCare.BundleJson)!)
                {
                    days.Add(entry.Day);
                    diaryProgress |= entry.Kind != DiaryKind.Met;
                }
            var name = Household.Names.GetValueOrDefault(id) ?? designs.GetValueOrDefault(id).Design?.Name
                ?? PetLibrary.FindBuiltIn(id)?.Name ?? id;
            return new PetChoiceEntry(id, name, record, days.Count, HasDesign(id), diaryProgress);
        });
    }

    internal static bool NeedsMultipleChoice(PetChoiceSave here, PetChoiceSave there)
        => here.Entries.Values.Concat(there.Entries.Values).Where(p => p.CaredFor).Select(p => p.Id)
            .Distinct(StringComparer.Ordinal).Take(2).Count() == 2;

    internal static PetChoiceSave Ahead(PetChoiceSave here, PetChoiceSave there)
        => there.Progress().CompareTo(here.Progress()) > 0 ? there : here;

    private (int Days, int Levels, int DiaryDays, double Bond) Progress()
        => (Household.DaysTogether, Entries.Values.Sum(p => p.Level - 1), Entries.Values.Sum(p => p.DiaryDays),
            Entries.Values.Sum(p => p.Record.Bond));

    internal static byte[] Combine(PetChoiceSave householdSource, IEnumerable<(PetChoiceSave Save, string Id)> choices, string selected,
        PetChoiceSave? other = null)
    {
        var household = PetCare.ParseBundleHousehold(PetBundle.DecodeText(householdSource.Files[PetBundle.Care]!));
        household.Pets.Clear();
        household.Names.Clear();
        household.Current = selected;
        var files = new Dictionary<string, byte[]?>(StringComparer.OrdinalIgnoreCase);
        var selectedHasDesign = false;
        foreach (var (save, id) in choices)
        {
            if (!save.Entries.TryGetValue(id, out var entry) || !household.Pets.TryAdd(id, entry.Record)) throw PetBundle.Invalid();
            if (id == selected) selectedHasDesign = entry.HasDesign;
            if (save.Household.Names.TryGetValue(id, out var name)) household.Names.Add(id, name);
            if (save._designs.TryGetValue(id, out var design)) files.Add($"pets\\{id}{PetLibrary.Extension}", design);
            foreach (var (path, body) in save._diary[id]) files.Add(path, body);
        }
        if (!selectedHasDesign) throw PetBundle.Invalid();
        foreach (var (path, body) in householdSource.Files.Where(f => f.Key.StartsWith("pets\\replaced\\", StringComparison.OrdinalIgnoreCase)))
            files.TryAdd(path, body);
        var moods = new Dictionary<string, string>(StringComparer.Ordinal);
        AddMoods(other);
        AddMoods(householdSource);
        if (moods.Count > 0) files.Add(PetBundle.Moods, JsonSerializer.SerializeToUtf8Bytes(moods));
        files.Add(PetBundle.Care, JsonSerializer.SerializeToUtf8Bytes(household, PetCare.BundleJson));
        PetBundle.Validate(files, selected);
        return PetBundle.Encode(files, selected);

        void AddMoods(PetChoiceSave? save)
        {
            if (save?.Files.GetValueOrDefault(PetBundle.Moods) is not { } body) return;
            foreach (var (id, mood) in JsonSerializer.Deserialize<Dictionary<string, string>>(PetBundle.DecodeText(body), PetCare.BundleJson)!)
                moods[id] = mood;
        }
    }

    internal static byte[] BringBack(PetChoiceSave current, IEnumerable<(PetChoiceSave Save, string Id)> choices)
    {
        var household = PetCare.ParseBundleHousehold(PetBundle.DecodeText(current.Files[PetBundle.Care]!));
        var files = new Dictionary<string, byte[]?>(current.Files, StringComparer.OrdinalIgnoreCase);
        var picked = choices.Where(p => !current.Household.Pets.ContainsKey(p.Id)).ToArray();
        foreach (var (save, id) in picked)
        {
            if (!save.Entries.TryGetValue(id, out var entry) || !household.Pets.TryAdd(id, entry.Record)) throw PetBundle.Invalid();
            if (save.Household.Names.TryGetValue(id, out var name)) household.Names[id] = name;
            foreach (var (path, _) in current._diary[id]) files.Remove(path);
            foreach (var (path, data) in save._diary[id]) files[path] = data;
            if (!save._designs.TryGetValue(id, out var design)) continue;
            foreach (var path in files.Keys.Where(p => p.StartsWith("pets\\", StringComparison.OrdinalIgnoreCase)
                && p.Count(c => c == '\\') == 1 && PetBundle.ReadDesign(files[p]!).Id == id).ToArray()) files.Remove(path);
            var target = $"pets\\{id}{PetLibrary.Extension}";
            if (files.ContainsKey(target)) target = $"pets\\restored-{Guid.NewGuid():N}{PetLibrary.Extension}";
            files[target] = design;
        }
        var moods = new Dictionary<string, string>(StringComparer.Ordinal);
        foreach (var save in picked.Select(p => p.Save).Distinct().Append(current))
            if (save.Files.GetValueOrDefault(PetBundle.Moods) is { } body)
                foreach (var (id, mood) in JsonSerializer.Deserialize<Dictionary<string, string>>(PetBundle.DecodeText(body), PetCare.BundleJson)!)
                    moods[id] = mood;
        if (moods.Count > 0) files[PetBundle.Moods] = JsonSerializer.SerializeToUtf8Bytes(moods);
        files[PetBundle.Care] = JsonSerializer.SerializeToUtf8Bytes(household, PetCare.BundleJson);
        PetBundle.Validate(files, current.Selected);
        return PetBundle.Encode(files, current.Selected);
    }
}
