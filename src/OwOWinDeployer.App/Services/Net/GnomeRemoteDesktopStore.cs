using System.IO;
using System.Text.Json;
using OwOWinDeployer.App.Services.Infra;

namespace OwOWinDeployer.App.Services.Net;

/// <summary>Persists remote desktop connections. Passwords are intentionally not part of this file.</summary>
public static class GnomeRemoteDesktopStore
{
    private static readonly string FilePathValue = Path.Combine(AppPaths.DataRoot, "gnome-remote-desktop.json");
    private static readonly JsonSerializerOptions Options = new() { WriteIndented = true };

    public static string FilePath => FilePathValue;

    public static List<GnomeRemoteProfile> Load()
    {
        return Read(FilePathValue).Profiles ?? new();
    }

    public static void Save(IEnumerable<GnomeRemoteProfile> profiles) => Save(FilePathValue, profiles);

    internal static GnomeRemoteProfileConfig Read(string file)
        => DataFile.Read<GnomeRemoteProfileConfig>(file, Options) ?? new();

    internal static bool Save(string file, IEnumerable<GnomeRemoteProfile> profiles)
    {
        // Read again for what a newer version keeps beside the list.
        var config = Read(file);
        config.Profiles = profiles.ToList();
        return DataFile.Write(file, config, Options);
    }
}
