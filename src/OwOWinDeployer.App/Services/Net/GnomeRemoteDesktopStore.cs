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
        return DataFile.Read<GnomeRemoteProfileConfig>(FilePathValue, Options)?.Profiles ?? new();
    }

    public static void Save(IEnumerable<GnomeRemoteProfile> profiles)
    {
        var config = new GnomeRemoteProfileConfig { Profiles = profiles.ToList() };
        DataFile.Write(FilePathValue, config, Options);
    }
}
