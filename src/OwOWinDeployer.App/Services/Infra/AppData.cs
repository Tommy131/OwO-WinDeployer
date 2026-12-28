using System.IO;
using System.Text.Json.Nodes;
using System.Text.RegularExpressions;
using OwOWinDeployer.Core.Backup;

namespace OwOWinDeployer.App.Services.Infra;

/// <summary>What of the app's data folder goes into a backup, in three groups. Only what is listed here: a new file is
/// left out until somebody has decided what it holds.</summary>
public static partial class AppData
{
    public const string Settings = "app:settings", Pets = "app:pets", Connections = "app:connections";
    internal const string ClipSettingsFile = "clipsync.json";
    public static readonly string[] Groups = { Settings, Pets, Connections };

    private static readonly string[] SettingsFiles = { "settings.json", "launcher.json", "backup.json", "profile.json" };
    private static readonly string[] ConnectionFiles =
        { "ftp.json", "ftp-clients.json", "ftp-client-groups.json", "gnome-remote-desktop.json", ClipSettingsFile, "cloudflare.json", "quota.json" };

    internal static bool IsClipSettings(string path)
        => Path.GetFileName(path).Equals(ClipSettingsFile, StringComparison.OrdinalIgnoreCase);

    internal static bool IsClipIdentity(string name)
        => name.Equals("InstanceId", StringComparison.OrdinalIgnoreCase) || name.Equals("DeviceName", StringComparison.OrdinalIgnoreCase);

    internal static void StripClipIdentity(JsonObject settings)
    {
        foreach (var name in settings.Select(p => p.Key).Where(IsClipIdentity).ToArray()) settings.Remove(name);
    }

    [GeneratedRegex(@"^pets\\(replaced\\)?[^\\]+\.pet\.json$", RegexOptions.IgnoreCase)]
    private static partial Regex PetFile();
    [GeneratedRegex(@"^pet-diary\\[^\\]+\\\d{4}-\d{2}\.json$", RegexOptions.IgnoreCase)]
    private static partial Regex DiaryFile();
    [GeneratedRegex(@"^(con|prn|aux|nul|com[0-9¹²³]|lpt[0-9¹²³]|conin\$|conout\$)(\s*\..*)?$", RegexOptions.IgnoreCase)]
    private static partial Regex Reserved();

    public static bool IsApp(string source) => source.StartsWith("app:", StringComparison.Ordinal);

    /// <summary>The group of a path relative to the data folder; null for anything that is not backed up or restored,
    /// including every path that could lead elsewhere.</summary>
    public static string? GroupOf(string relative)
    {
        var bad = Path.GetInvalidFileNameChars();
        foreach (var part in relative.Split('\\'))
            if (part.Length == 0 || part.IndexOfAny(bad) >= 0 || part.EndsWith('.') || part.EndsWith(' ') || Reserved().IsMatch(part)) return null;
        if (SettingsFiles.Contains(relative, StringComparer.OrdinalIgnoreCase)) return Settings;
        if (ConnectionFiles.Contains(relative, StringComparer.OrdinalIgnoreCase)) return Connections;
        if (relative.Equals("pet-care.json", StringComparison.OrdinalIgnoreCase) || relative.Equals("song-moods.json", StringComparison.OrdinalIgnoreCase)
            || PetFile().IsMatch(relative) || DiaryFile().IsMatch(relative)) return Pets;
        return null;
    }

    /// <summary>Files of the group that are in the folder, relative to it. Links are not followed.</summary>
    public static IEnumerable<string> Files(string root, string group)
    {
        IEnumerable<string> All()
        {
            foreach (var name in SettingsFiles.Concat(ConnectionFiles).Append("pet-care.json").Append("song-moods.json")) yield return name;
            var walk = new EnumerationOptions { RecurseSubdirectories = true, AttributesToSkip = FileAttributes.ReparsePoint, MaxRecursionDepth = 2 };
            foreach (var folder in new[] { "pets", "pet-diary" })
            {
                var dir = new DirectoryInfo(Path.Combine(root, folder));
                if (!dir.Exists || dir.LinkTarget is not null) continue;
                foreach (var file in dir.EnumerateFiles("*.json", walk)) yield return Path.GetRelativePath(root, file.FullName);
            }
        }
        return All().Where(f => GroupOf(f) == group && File.Exists(Path.Combine(root, f)));
    }

    /// <summary>The groups that have something, as sources of the usual backup.</summary>
    public static List<Collected> Scan(string root, Func<string, string>? unprotect = null)
    {
        unprotect ??= Dpapi.Unprotect;
        var found = new List<Collected>();
        foreach (var group in Groups)
        {
            var byName = group != Pets;
            var collected = new Collected
            {
                Source = group,
                Name = group,
                Transform = (path, bytes, include) =>
                {
                    if (group == Connections && IsClipSettings(path))
                    {
                        if (AppDataSecrets.Parse(bytes) is not JsonObject clip) return null;
                        StripClipIdentity(clip);
                        bytes = AppDataSecrets.Bytes(clip);
                    }
                    return AppDataSecrets.Export(bytes, byName, include, unprotect);
                },
            };
            foreach (var relative in Files(root, group))
            {
                var file = new FileInfo(Path.Combine(root, relative));
                collected.Files.Add(new FoundFile(file.FullName, false, file.Length));
            }
            if (collected.Files.Count > 0) found.Add(collected);
        }
        return found;
    }
}
