using System.IO;
using System.IO.Compression;
using System.Text.Json.Nodes;
using OwOWinDeployer.App.Services.Pets;
using OwOWinDeployer.Core.Backup;

namespace OwOWinDeployer.App.Services.Infra;

/// <summary>A file of a package: what would be staged, and how it compares with this computer's.</summary>
public sealed record AppFile(string Path, byte[] Content, RestoreStatus Status);

public sealed class AppGroupPlan
{
    public required string Group { get; init; }
    public List<AppFile> Files { get; } = new();
    /// <summary>Files of the package that are not restored: damaged, unexpected, or of a newer version.</summary>
    public int Refused { get; set; }
    public DateTime? BackupTime { get; set; }
    public DateTime? LocalTime { get; set; }
    public RestoreStatus Status => Files.Count == 0 ? RestoreStatus.Blocked
        : Files.All(f => f.Status == RestoreStatus.Same) ? RestoreStatus.Same
        : Files.All(f => f.Status == RestoreStatus.New) ? RestoreStatus.New : RestoreStatus.Changed;
}

/// <summary>What tells two pet saves apart.</summary>
public sealed record PetSaveSummary(int Days, IReadOnlyList<(string Name, int Level)> Pets, DateTime Saved);

/// <summary>The app's own data in a backup package: what restoring it would change, and what to stage.</summary>
public static class AppRestore
{
    private const int MostFiles = 5000;
    private const long MostBytes = 200L * 1024 * 1024;
    private const string CareFile = "pet-care.json", DiaryFolder = "pet-diary\\";

    /// <summary>Places on a screen and on a disk, which mean nothing on another computer.</summary>
    private static readonly string[] MachineSettings =
    {
        "WidgetSpot", "WidgetLeft", "WidgetTop", "AudioWidgetSpot", "AudioWidgetLeft", "AudioWidgetTop",
        "KeyWidgetSpot", "KeyWidgetLeft", "KeyWidgetTop", "InstallPaths", "DevRoot", "ToolsDir", "DownloadDir",
    };

    public static List<AppGroupPlan> Plan(string zipFile, string root, string? machine = null,
        Func<string, string>? protect = null, Func<string, string>? unprotect = null)
    {
        protect ??= Dpapi.Protect;
        unprotect ??= Dpapi.Unprotect;
        var manifest = BackupWriter.ReadManifest(zipFile);
        var other = OtherComputer(manifest, machine);
        var groups = new Dictionary<string, AppGroupPlan>();
        var seen = new HashSet<string>(StringComparer.OrdinalIgnoreCase);
        var total = 0L;
        using var zip = ZipFile.OpenRead(zipFile);
        foreach (var file in manifest.Files.Where(f => AppData.IsApp(f.Source)))
        {
            if (!AppData.Groups.Contains(file.Source)) continue;
            if (!groups.TryGetValue(file.Source, out var group)) groups[file.Source] = group = new AppGroupPlan { Group = file.Source };

            var prefix = PathTokens.AppData + "\\";
            var relative = file.Path.StartsWith(prefix, StringComparison.Ordinal) ? file.Path[prefix.Length..] : "";
            var entry = zip.GetEntry(file.Entry);
            if (manifest.AppFormat > BackupManifest.CurrentAppFormat || file.Keys is not null || AppData.GroupOf(relative) != file.Source
                || entry is null || entry.Length > BackupWriter.MaxFileSize || (total += entry.Length) > MostBytes
                || seen.Count >= MostFiles || !seen.Add(relative))
            {
                group.Refused++;
                continue;
            }

            using var memory = new MemoryStream();
            using (var stream = entry.Open()) stream.CopyTo(memory);
            if (AppDataSecrets.Parse(memory.ToArray()) is not { } node) { group.Refused++; continue; }
            if (AppData.IsClipSettings(relative))
            {
                if (node is not JsonObject clip) { group.Refused++; continue; }
                AppData.StripClipIdentity(clip);
            }
            var staged = AppDataSecrets.Bytes(AppDataSecrets.Protect(node, protect)!);

            var target = Path.Combine(root, relative);
            var status = RestoreStatus.New;
            if (File.Exists(target))
            {
                var local = File.ReadAllBytes(target);
                var merged = AppDataSecrets.Parse(Merge(relative, staged, local, other));
                status = AppDataSecrets.Parse(local) is { } mine && merged is not null && AppDataSecrets.Same(merged, mine, unprotect)
                    ? RestoreStatus.Same : RestoreStatus.Changed;
                var changed = File.GetLastWriteTimeUtc(target);
                if (group.LocalTime is not { } latest || changed > latest) group.LocalTime = changed;
            }
            var made = file.Modified ?? manifest.CreatedAt.ToUniversalTime();
            if (group.BackupTime is not { } newest || made > newest) group.BackupTime = made;
            group.Files.Add(new AppFile(relative, staged, status));
        }
        return AppData.Groups.Where(groups.ContainsKey).Select(g => groups[g]).ToList();
    }

    public static bool OtherComputer(BackupManifest manifest, string? machine = null)
        => !manifest.Machine.Equals(machine ?? Environment.MachineName, StringComparison.OrdinalIgnoreCase);

    /// <summary>What to write: the backup's file, with what belongs to this computer left as it is.</summary>
    public static byte[] Merge(string relative, byte[] incoming, byte[]? local, bool otherComputer)
    {
        if (AppDataSecrets.Parse(incoming) is not { } node) throw new InvalidDataException(relative);
        var mine = local is null ? null : AppDataSecrets.Parse(local);
        // Diaries and pets have no secrets, and their entries no identity to match.
        if (AppData.GroupOf(relative) != AppData.Pets) AppDataSecrets.KeepLocal(node, mine);

        if (AppData.IsClipSettings(relative))
        {
            if (node is not JsonObject clip) throw new InvalidDataException(relative);
            AppData.StripClipIdentity(clip);
            if (mine is JsonObject localClip)
            {
                Keep(clip, localClip, "InstanceId");
                Keep(clip, localClip, "DeviceName");
            }
        }

        if (node is JsonObject item)
        {
            var old = mine as JsonObject;
            if (Is("settings.json"))
            {
                if (otherComputer) foreach (var name in MachineSettings) Keep(item, old, name);
                PetHabits.RestoreRevision(item, old, otherComputer);
            }
            if (Is("backup.json"))
            {
                if (otherComputer) Keep(item, old, "destination");
                // What the user picked here stays on the list.
                if (old?["custom"] is JsonArray picks)
                {
                    var list = item["custom"] as JsonArray ?? new JsonArray();
                    foreach (var pick in picks.OfType<JsonObject>())
                    {
                        var there = list.OfType<JsonObject>().FirstOrDefault(o => JsonNode.DeepEquals(o["id"], pick["id"]));
                        if (there is not null) list.Remove(there);
                        list.Add(pick.DeepClone());
                    }
                    if (item["custom"] is null) item["custom"] = list;
                }
            }
            // The password itself is in Windows' own store of the computer it was saved on.
            if (Is("gnome-remote-desktop.json") && otherComputer && item["Profiles"] is JsonArray profiles)
                foreach (var profile in profiles.OfType<JsonObject>()) profile["PasswordSaved"] = false;
        }
        return AppDataSecrets.Bytes(node);

        bool Is(string name) => relative.Equals(name, StringComparison.OrdinalIgnoreCase);
        static void Keep(JsonObject into, JsonObject? from, string name)
        {
            into.Remove(name);
            if (from?[name] is { } value) into[name] = value.DeepClone();
        }
    }

    /// <summary>The files of the chosen groups to stage.</summary>
    /// <param name="keepPetSave">Keep this computer's pets: its save and diary are not touched, nor any file of the
    /// group that exists here; only what is new is added.</param>
    public static List<PendingFile> ToStage(IEnumerable<AppGroupPlan> chosen, string root, bool keepPetSave, bool otherComputer)
    {
        var result = new List<PendingFile>();
        foreach (var group in chosen)
        {
            var files = group.Files.Where(f => f.Status != RestoreStatus.Same);
            if (group.Group == AppData.Pets && keepPetSave)
                files = files.Where(f => f.Status == RestoreStatus.New && !IsSave(f.Path));
            result.AddRange(files.Select(f => new PendingFile(f.Path, f.Content, Other: otherComputer)));

            // Two diaries are not mixed: months only this computer has go with the save they belong to.
            if (group.Group == AppData.Pets && !keepPetSave && group.Files.Any(f => f.Path.Equals(CareFile, StringComparison.OrdinalIgnoreCase)))
                result.AddRange(AppData.Files(root, AppData.Pets)
                    .Where(f => f.StartsWith(DiaryFolder, StringComparison.OrdinalIgnoreCase) && !group.Files.Any(g => g.Path.Equals(f, StringComparison.OrdinalIgnoreCase)))
                    .Select(f => new PendingFile(f, null)));
        }
        return result;

        static bool IsSave(string path) => path.Equals(CareFile, StringComparison.OrdinalIgnoreCase)
            || path.StartsWith(DiaryFolder, StringComparison.OrdinalIgnoreCase);
    }

    /// <summary>Both sides, when there is a save here and a different one in the package; else null.</summary>
    public static (PetSaveSummary Local, PetSaveSummary Backup)? PetConflict(AppGroupPlan? pets, string root, Func<string, string>? petName = null)
    {
        var file = Path.Combine(root, CareFile);
        if (pets?.Files.FirstOrDefault(f => f.Path.Equals(CareFile, StringComparison.OrdinalIgnoreCase)) is not { Status: RestoreStatus.Changed } incoming
            || !File.Exists(file)) return null;
        petName ??= id => PetLibrary.IsBuiltInId(id) ? PetLibrary.Get(id).Name : id;
        var local = Summary(File.ReadAllBytes(file), File.GetLastWriteTimeUtc(file), petName);
        // A save that was never used is nothing to lose; one that cannot be read is.
        if (local is { Days: 0, Pets.Count: 0 }) return null;
        return (local, Summary(incoming.Content, pets.BackupTime ?? default, petName));
    }

    private static PetSaveSummary Summary(byte[] bytes, DateTime saved, Func<string, string> petName)
    {
        var pets = new List<(string, int)>();
        var days = 0;
        if (AppDataSecrets.Parse(bytes) is not JsonObject root) return new(-1, pets, saved);
        if (root["DaysTogether"] is JsonValue d && d.TryGetValue<int>(out var count)) days = count;
        if (root["Pets"] is JsonObject all)
            foreach (var (id, pet) in all.Take(12))
            {
                if (pet is not JsonObject record || record["MetOn"] is null) continue;
                var name = (root["Names"] as JsonObject)?[id] is JsonValue own && own.TryGetValue<string>(out var given) ? given : petName(id);
                var bond = record["Bond"] is JsonValue b && b.TryGetValue<double>(out var value) ? value : 0;
                pets.Add((name.Length > 40 ? name[..40] : name, PetCare.LevelOf(bond)));
            }
        return new(days, pets, saved);
    }
}
