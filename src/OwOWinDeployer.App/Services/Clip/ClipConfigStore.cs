using System.IO;
using System.Text.Json;
using System.Text.Json.Nodes;

namespace OwOWinDeployer.App.Services.Clip;

/// <summary>Persists clipboard-sync settings to %LOCALAPPDATA%/OwOWinDeployer/clipsync.json, and (only when the
/// user opts in via <see cref="ClipSyncConfig.PersistHistory"/>) the shared board to clipsync-history.json.
/// Removed IDs are saved separately so reconnects respect deletions even without persisted history.</summary>
public static class ClipConfigStore
{
    private const string HistoryFile = "clipsync-history.json", RemovedFile = "clipsync-removed.json",
        BoardStateFile = "clipsync-board-state.json";

    private static readonly JsonSerializerOptions Opt = new()
    {
        WriteIndented = true,
        DefaultIgnoreCondition = System.Text.Json.Serialization.JsonIgnoreCondition.WhenWritingNull,
        Converters = { new System.Text.Json.Serialization.JsonStringEnumConverter() },
    };

    public static ClipSyncConfig Load() => Load(AppPaths.DataRoot);

    internal static ClipSyncConfig Load(string root)
        => LoadSettings(root).Config;

    internal static (ClipSyncConfig Config, bool Writable, bool CleanupAllowed) LoadSettings(string root)
    {
        try
        {
            var file = Path.Combine(root, AppData.ClipSettingsFile);
            if (DataFile.Tree(File.ReadAllText(file)) is not JsonObject node) return (new(), false, false);
            var unread = new List<UnreadItem>();
            var config = DataFile.Parse<ClipSyncConfig>(node, Opt, unread);
            if (config == null) return (new(), false, false);
            var intact = unread.Count == 0;
            return (config, intact, intact && node[nameof(ClipSyncConfig.PersistHistory)] is JsonValue value
                && value.TryGetValue<bool>(out var persist) && !persist);
        }
        catch (Exception ex) when (ex is FileNotFoundException or DirectoryNotFoundException) { return (new(), true, false); }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException or JsonException) { return (new(), false, false); }
    }

    internal static bool Save(string root, ClipSyncConfig cfg, bool omitHistoryPolicy = false)
    {
        var path = Path.Combine(root, AppData.ClipSettingsFile);
        if (!omitHistoryPolicy) return DataFile.Write(path, cfg, Opt);
        var node = JsonSerializer.SerializeToNode(cfg, Opt)!.AsObject();
        node.Remove(nameof(ClipSyncConfig.PersistHistory));
        return DataFile.Write(path, node, Opt);
    }

    internal static ClipSyncConfig? RenewIdentity(string root, ClipSyncConfig cfg, bool omitHistoryPolicy = false)
    {
        var renewed = cfg.Clone();
        renewed.InstanceId = Guid.NewGuid().ToString("N");
        return Save(root, renewed, omitHistoryPolicy) ? renewed : null;
    }

    internal static bool ReadHistory(string root, Action<ClipEntry> accept, Func<int> retained, out bool trimmed)
    {
        trimmed = false;
        try
        {
            using var stream = File.OpenRead(Path.Combine(root, HistoryFile));
            // Read old history one record at a time so an oversized file never becomes a second board in memory.
            var entries = JsonSerializer.DeserializeAsyncEnumerable<ClipEntry>(stream, Opt).GetAsyncEnumerator();
            var count = 0;
            try
            {
                while (entries.MoveNextAsync().AsTask().GetAwaiter().GetResult())
                {
                    count++;
                    if (entries.Current is { } entry) accept(entry);
                }
            }
            finally { entries.DisposeAsync().AsTask().GetAwaiter().GetResult(); }
            trimmed = retained() < count;
            return true;
        }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException or JsonException) { return false; }
    }

    internal static void SaveHistory(string root, IEnumerable<ClipEntry> entries)
        => DataFile.Write(Path.Combine(root, HistoryFile), entries, Opt);

    internal static IEnumerable<string> LoadRemovedIds(string root)
        => DataFile.Read<List<string>>(Path.Combine(root, RemovedFile), Opt) ?? new();

    internal static ClipBoardState LoadBoardState(string root)
        => DataFile.Read<ClipBoardState>(Path.Combine(root, BoardStateFile), Opt) ?? new();

    internal static void SaveBoardState(string root, ClipBoardState state)
        => DataFile.Write(Path.Combine(root, BoardStateFile), state, Opt);

    /// <summary>Remove any persisted history (called when the user turns persistence off or clears the board).</summary>
    internal static bool ClearHistory(string root)
    {
        try
        {
            var ok = true;
            foreach (var file in Directory.GetFiles(root, HistoryFile + "*"))
            {
                var name = Path.GetFileName(file);
                if (!name.Equals(HistoryFile, StringComparison.OrdinalIgnoreCase)
                    && !name.Equals(HistoryFile + ".tmp", StringComparison.OrdinalIgnoreCase)
                    && !name.StartsWith(HistoryFile + ".broken-", StringComparison.OrdinalIgnoreCase)) continue;
                try { File.Delete(file); }
                catch (Exception ex) when (ex is IOException or UnauthorizedAccessException) { ok = false; }
            }
            return ok;
        }
        catch (DirectoryNotFoundException) { return true; }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException) { return false; }
    }
}

internal sealed class ClipBoardState
{
    public long Clock { get; set; }
    public long ClearedThrough { get; set; }
    public long Sequence { get; set; }
    public string[] DeletedIds { get; set; } = [];
    public Dictionary<string, Guid>? DeletionGrants { get; set; }
}
