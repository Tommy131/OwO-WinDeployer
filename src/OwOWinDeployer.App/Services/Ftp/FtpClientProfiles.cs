using System.IO;
using System.Text.Json;
using System.Text.Json.Serialization;

namespace OwOWinDeployer.App.Services.Ftp;

/// <summary>A saved client login (FileZilla-style "site"). The password is stored DPAPI-encrypted, never clear.</summary>
public sealed class FtpClientProfile
{
    public string Name { get; set; } = "";
    public string Host { get; set; } = "";
    public int Port { get; set; } = 21;
    public string TlsMode { get; set; } = FtpModes.Explicit;   // one of FtpModes
    public string UserName { get; set; } = "";
    /// <summary>DPAPI-encrypted (current Windows user) base64; empty = no saved password.</summary>
    public string PasswordEnc { get; set; } = "";
    /// <summary>SFTP only: private key file to log in with. The saved password is then its passphrase.</summary>
    public string KeyPath { get; set; } = "";
    /// <summary>Name of its <see cref="FtpClientGroup"/>, or empty.</summary>
    public string Group { get; set; } = "";

    [JsonIgnore] public string Summary => $"{FtpModes.ProtocolName(TlsMode)} · {Host}";

    public FtpClientProfile Copy() => (FtpClientProfile)MemberwiseClone();
}

/// <summary>A heading that saved connections are sorted under. The stored list also holds the order and empty groups.</summary>
public sealed class FtpClientGroup
{
    public string Name { get; set; } = "";
    public bool Collapsed { get; set; }
}

/// <summary>Persists saved client logins to ftp-clients.json in the data folder. Their groups have a file of their own,
/// so the format of the first one stays readable for earlier versions.</summary>
public static class FtpClientStore
{
    private static readonly string DirPath = AppPaths.DataRoot;
    private static readonly string FilePathValue = Path.Combine(DirPath, "ftp-clients.json");
    private static readonly string GroupsPath = Path.Combine(DirPath, "ftp-client-groups.json");
    private static readonly JsonSerializerOptions Opt = new() { WriteIndented = true };

    public static List<FtpClientProfile> Load() => Read<FtpClientProfile>(FilePathValue);
    public static List<FtpClientGroup> LoadGroups() => Read<FtpClientGroup>(GroupsPath);
    public static void SaveGroups(IEnumerable<FtpClientGroup> groups) => Write(GroupsPath, groups);
    public static void Save(IEnumerable<FtpClientProfile> profiles) => Write(FilePathValue, profiles);

    private static List<T> Read<T>(string path)
    {
        try
        {
            if (File.Exists(path)) return JsonSerializer.Deserialize<List<T>>(File.ReadAllText(path)) ?? new();
        }
        catch { /* fall through */ }
        return new();
    }

    private static void Write<T>(string path, IEnumerable<T> items)
    {
        try
        {
            Directory.CreateDirectory(DirPath);
            File.WriteAllText(path, JsonSerializer.Serialize(items, Opt));
        }
        catch { /* best effort */ }
    }
}
