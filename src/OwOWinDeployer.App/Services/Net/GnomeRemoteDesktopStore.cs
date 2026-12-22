using System.IO;
using System.Text.Json;
using OwOWinDeployer.App.Services.Infra;

namespace OwOWinDeployer.App.Services.Net;

/// <summary>Persists GNOME RDP connection metadata. Passwords are intentionally not part of this file.</summary>
public static class GnomeRemoteDesktopStore
{
    private static readonly string FilePathValue = Path.Combine(AppPaths.DataRoot, "gnome-remote-desktop.json");
    private static readonly JsonSerializerOptions Options = new() { WriteIndented = true };

    public static string FilePath => FilePathValue;

    public static List<GnomeRemoteProfile> Load()
    {
        try
        {
            if (!File.Exists(FilePathValue)) return new();
            var config = JsonSerializer.Deserialize<GnomeRemoteProfileConfig>(File.ReadAllText(FilePathValue), Options);
            return config?.Profiles ?? new();
        }
        catch { return new(); }
    }

    public static void Save(IEnumerable<GnomeRemoteProfile> profiles)
    {
        try
        {
            Directory.CreateDirectory(AppPaths.DataRoot);
            var config = new GnomeRemoteProfileConfig { Profiles = profiles.ToList() };
            File.WriteAllText(FilePathValue, JsonSerializer.Serialize(config, Options));
        }
        catch { /* the current session remains usable when the data folder is read-only */ }
    }
}
