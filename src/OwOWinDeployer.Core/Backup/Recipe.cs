using System.Text.Json;

namespace OwOWinDeployer.Core.Backup;

/// <summary>Where one program keeps its settings. The list is <c>catalog/backup.json</c>.</summary>
public sealed class Recipe
{
    public string Id { get; set; } = "";
    public string Name { get; set; } = "";

    /// <summary>agent · editor · terminal · dev · tool</summary>
    public string Group { get; set; } = "tool";

    /// <summary>Path patterns starting with a location token. <c>*</c> is one segment, a final <c>**</c> is
    /// everything below.</summary>
    public List<string> Files { get; set; } = new();

    /// <summary>Keys and password stores: taken only when the user asks for secrets.</summary>
    public List<string> Sensitive { get; set; } = new();

    /// <summary>Names (with wildcards) of files or folders to leave out wherever they appear below a pattern.</summary>
    public List<string> Exclude { get; set; } = new();

    /// <summary>Files of which only some top-level keys are settings, the rest being state or account data.</summary>
    public List<JsonSection> Sections { get; set; } = new();

    /// <summary>"code" or "cursor": the editor command whose extension list goes into the backup.</summary>
    public string? Extensions { get; set; }
}

public sealed class JsonSection
{
    public string File { get; set; } = "";
    public List<string> Keys { get; set; } = new();
}

public static class RecipeList
{
    private sealed class Document { public List<Recipe> Recipes { get; set; } = new(); }

    public static IReadOnlyList<Recipe> Load(string catalogDir)
    {
        var file = Path.Combine(catalogDir, "backup.json");
        return File.Exists(file)
            ? JsonSerializer.Deserialize<Document>(File.ReadAllText(file), CatalogLoader.Json)?.Recipes ?? new()
            : Array.Empty<Recipe>();
    }
}
