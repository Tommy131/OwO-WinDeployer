using System.IO;
using System.Text.Json;

namespace OwOWinDeployer.App.Services.Ftp;

/// <summary>Pin store for server identities: FTPS certificates keyed by "host:port", and SSH host keys keyed by
/// "sftp://host:port", which are only stored after the user confirmed them. FTPS uses trust on first use: the first
/// time a non-CA-trusted (e.g. self-signed) cert is seen for a host it is pinned — accepted and recorded; on a
/// later connection a <em>different</em> cert for the same host is rejected (possible MITM). This keeps the
/// self-signed-server workflow usable while still detecting interception after the first connect. Persisted to
/// %LOCALAPPDATA%/OwOWinDeployer/ftp_trust.json.</summary>
public static class FtpTrustStore
{
    private static readonly string DirPath = AppPaths.DataRoot;
    private static readonly string FilePathValue = Path.Combine(DirPath, "ftp_trust.json");
    private static readonly JsonSerializerOptions Opt = new() { WriteIndented = true };
    private static readonly object Gate = new();

    private static Dictionary<string, string> LoadMap()
    {
        try
        {
            if (File.Exists(FilePathValue))
                return JsonSerializer.Deserialize<Dictionary<string, string>>(File.ReadAllText(FilePathValue)) ?? new();
        }
        catch { /* unreadable / corrupt → start empty */ }
        return new();
    }

    /// <summary>The pinned SHA-256 thumbprint for a host:port, or null if none is recorded yet.</summary>
    public static string? Get(string hostKey)
    {
        lock (Gate) return LoadMap().TryGetValue(hostKey, out var tp) ? tp : null;
    }

    /// <summary>Pin (or update) the thumbprint for a host:port. Load-modify-save so it never clobbers others.</summary>
    public static void Set(string hostKey, string thumbprint)
    {
        lock (Gate)
        {
            try
            {
                var map = LoadMap();
                map[hostKey] = thumbprint;
                Directory.CreateDirectory(DirPath);
                File.WriteAllText(FilePathValue, JsonSerializer.Serialize(map, Opt));
            }
            catch { /* best effort */ }
        }
    }

    /// <summary>Remove the pinned thumbprint for a host:port so the next connection can re-pin a new cert.</summary>
    public static void Remove(string hostKey)
    {
        lock (Gate)
        {
            try
            {
                var map = LoadMap();
                if (!map.Remove(hostKey)) return;
                Directory.CreateDirectory(DirPath);
                File.WriteAllText(FilePathValue, JsonSerializer.Serialize(map, Opt));
            }
            catch { /* best effort */ }
        }
    }
}
