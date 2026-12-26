using System.Text.Json;
using OwOWinDeployer.Core.Models;

namespace OwOWinDeployer.Core;

/// <summary>Loads catalog.json and profile files. JSON allows // comments and trailing commas.</summary>
public static class CatalogLoader
{
    public static readonly JsonSerializerOptions Json = new()
    {
        PropertyNameCaseInsensitive = true,
        ReadCommentHandling = JsonCommentHandling.Skip,
        AllowTrailingCommas = true,
        PropertyNamingPolicy = JsonNamingPolicy.CamelCase,
    };

    public static Catalog Load(string path)
    {
        var json = File.ReadAllText(path);
        return JsonSerializer.Deserialize<Catalog>(json, Json)
               ?? throw new InvalidDataException($"Empty or invalid catalog: {path}");
    }

    /// <summary>Merge per-language summary translations from <c>catalog/i18n/&lt;lang&gt;.json</c> (id → summary)
    /// into each item's <see cref="CatalogItem.LocalizedSummary"/>. zh uses catalog.json's own <c>summary</c>
    /// (no file needed). Best-effort: a missing/invalid file leaves items falling back to the zh summary.
    /// Call once per non-zh language after <see cref="Load"/>.</summary>
    public static void ApplyLocalizedSummaries(Catalog cat, string catalogDir, string lang)
    {
        if (lang == "zh") return;
        var path = Path.Combine(catalogDir, "i18n", lang + ".json");
        if (File.Exists(path))
        {
            try
            {
                var map = JsonSerializer.Deserialize<Dictionary<string, string>>(File.ReadAllText(path), Json);
                if (map != null)
                    foreach (var it in cat.Items)
                        if (map.TryGetValue(it.Id, out var s) && !string.IsNullOrWhiteSpace(s))
                            it.LocalizedSummary[lang] = s;
            }
            catch { /* leave items on the zh summary */ }
        }

        var namesPath = Path.Combine(catalogDir, "i18n", $"names-{lang}.json");
        if (File.Exists(namesPath))
        {
            try
            {
                var map = JsonSerializer.Deserialize<Dictionary<string, string>>(File.ReadAllText(namesPath), Json);
                if (map != null)
                    foreach (var it in cat.Items)
                        if (map.TryGetValue(it.Id, out var n) && !string.IsNullOrWhiteSpace(n))
                            it.LocalizedName[lang] = n;
            }
            catch { /* leave items on the zh name */ }
        }
    }

    public static Profile LoadProfile(string catalogDir, string name)
    {
        var path = Path.Combine(catalogDir, "profiles", name + ".json");
        if (!File.Exists(path)) throw new FileNotFoundException($"Profile not found: {path}");
        return JsonSerializer.Deserialize<Profile>(File.ReadAllText(path), Json)
               ?? throw new InvalidDataException($"Invalid profile: {path}");
    }

    /// <summary>Write <paramref name="profile"/> to <c>&lt;catalogDir&gt;/profiles/&lt;Name&gt;.json</c>
    /// (creating the folder). Used by "save current selection as a profile". Returns the file path.</summary>
    public static string SaveProfile(string catalogDir, Profile profile)
    {
        var dir = Path.Combine(catalogDir, "profiles");
        Directory.CreateDirectory(dir);
        var path = Path.Combine(dir, profile.Name + ".json");
        var opts = new JsonSerializerOptions(Json)
        {
            WriteIndented = true,
            DefaultIgnoreCondition = System.Text.Json.Serialization.JsonIgnoreCondition.WhenWritingNull,
        };
        File.WriteAllText(path, JsonSerializer.Serialize(profile, opts));
        return path;
    }

    /// <summary>Whether a profile file with this name already exists.</summary>
    public static bool ProfileExists(string catalogDir, string name)
        => File.Exists(Path.Combine(catalogDir, "profiles", name + ".json"));

    /// <summary>Walks up from <paramref name="startDir"/> looking for catalog/catalog.json.</summary>
    public static string? FindCatalogDir(string startDir)
    {
        var dir = new DirectoryInfo(startDir);
        while (dir != null)
        {
            var candidate = Path.Combine(dir.FullName, "catalog", "catalog.json");
            if (File.Exists(candidate)) return Path.Combine(dir.FullName, "catalog");
            dir = dir.Parent;
        }
        return null;
    }
}
