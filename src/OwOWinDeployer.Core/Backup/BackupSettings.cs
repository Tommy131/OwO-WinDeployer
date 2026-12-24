using System.Text.Json;

namespace OwOWinDeployer.Core.Backup;

/// <summary>What the user chose last time; the scheduled backup runs with the same choices.</summary>
public sealed class BackupSettings
{
    public string Destination { get; set; } = "";
    public List<string> Skipped { get; set; } = new();
    public List<CustomEntry> Custom { get; set; } = new();
    public bool IncludeSoftware { get; set; } = true;

    public static string DefaultDestination
        => Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.MyDocuments), "OwO Backup");

    public static BackupSettings Load(string file)
    {
        BackupSettings? settings = null;
        try
        {
            if (File.Exists(file)) settings = JsonSerializer.Deserialize<BackupSettings>(File.ReadAllText(file), CatalogLoader.Json);
        }
        catch (Exception e) when (e is IOException or JsonException or UnauthorizedAccessException) { }
        settings ??= new BackupSettings();
        if (settings.Destination.Length == 0) settings.Destination = DefaultDestination;
        return settings;
    }

    public void Save(string file)
    {
        Directory.CreateDirectory(Path.GetDirectoryName(file)!);
        File.WriteAllText(file, JsonSerializer.Serialize(this, new JsonSerializerOptions(CatalogLoader.Json) { WriteIndented = true }));
    }
}
