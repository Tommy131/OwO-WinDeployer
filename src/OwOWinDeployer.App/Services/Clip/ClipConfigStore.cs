using System.IO;
using System.Text.Json;

namespace OwOWinDeployer.App.Services.Clip;

/// <summary>Persists clipboard-sync settings to %LOCALAPPDATA%/OwOWinDeployer/clipsync.json, and (only when the
/// user opts in via <see cref="ClipSyncConfig.PersistHistory"/>) the shared board to clipsync-history.json.
/// Removed IDs are saved separately so reconnects respect deletions even without persisted history.</summary>
public static class ClipConfigStore
{
    private const string HistoryFile = "clipsync-history.json", RemovedFile = "clipsync-removed.json";

    private static readonly JsonSerializerOptions Opt = new()
    {
        WriteIndented = true,
        DefaultIgnoreCondition = System.Text.Json.Serialization.JsonIgnoreCondition.WhenWritingNull,
        Converters = { new System.Text.Json.Serialization.JsonStringEnumConverter() },
    };

    public static ClipSyncConfig Load() => Load(AppPaths.DataRoot);

    internal static ClipSyncConfig Load(string root)
        => DataFile.Read<ClipSyncConfig>(Path.Combine(root, AppData.ClipSettingsFile), Opt) ?? new();

    internal static bool Save(string root, ClipSyncConfig cfg)
        => DataFile.Write(Path.Combine(root, AppData.ClipSettingsFile), cfg, Opt);

    internal static ClipSyncConfig? RenewIdentity(string root, ClipSyncConfig cfg)
    {
        var renewed = cfg.Clone();
        renewed.InstanceId = Guid.NewGuid().ToString("N");
        return Save(root, renewed) ? renewed : null;
    }

    internal static List<ClipEntry> LoadHistory(string root)
        => DataFile.Read<List<ClipEntry>>(Path.Combine(root, HistoryFile), Opt) ?? new();

    internal static void SaveHistory(string root, IEnumerable<ClipEntry> entries)
        => DataFile.Write(Path.Combine(root, HistoryFile), entries, Opt);

    internal static IEnumerable<string> LoadRemovedIds(string root)
        => DataFile.Read<List<string>>(Path.Combine(root, RemovedFile), Opt) ?? new();

    internal static void SaveRemovedIds(string root, IEnumerable<string> ids)
        => DataFile.Write(Path.Combine(root, RemovedFile), ids, Opt);

    /// <summary>Remove any persisted history (called when the user turns persistence off or clears the board).</summary>
    internal static void ClearHistory(string root)
    {
        try { File.Delete(Path.Combine(root, HistoryFile)); }
        catch { /* best effort */ }
    }
}
