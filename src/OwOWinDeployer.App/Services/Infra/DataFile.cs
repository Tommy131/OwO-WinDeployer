using System.Collections.Concurrent;
using System.IO;
using System.Text.Json;
using System.Text.Json.Nodes;
using System.Text.RegularExpressions;

namespace OwOWinDeployer.App.Services.Infra;

/// <summary>Something in a file that could not be read, and where it was (<c>$.Pets.cat.Fed</c>).</summary>
public sealed record UnreadItem(string Path, JsonNode Value);

/// <summary>
/// Reads and writes the app's own JSON files so that a damaged or busy file never costs more than what is damaged:
/// one bad value drops that value (in a list: that entry), a copy of the damaged file is kept, and a file that could
/// not be read is not overwritten either.
/// </summary>
public static class DataFile
{
    private const int MostUnread = 1000;
    private static readonly object Gate = new();
    /// <summary>Files that are there but could not be opened. Writing them would replace what is in them.</summary>
    private static readonly ConcurrentDictionary<string, byte> Unopened = new(StringComparer.OrdinalIgnoreCase);
    private static readonly ConcurrentDictionary<JsonSerializerOptions, JsonSerializerOptions> Strict = new();
    private static readonly JsonDocumentOptions Lenient = new() { AllowTrailingCommas = true, CommentHandling = JsonCommentHandling.Skip };

    /// <summary>What the file holds. Null when there is none, or when nothing in it can be used.</summary>
    public static T? Read<T>(string file, JsonSerializerOptions? options = null) where T : class
    {
        if (ReadText(file) is not { } text) return null;
        var unread = new List<UnreadItem>();
        T? read = null;
        try { read = Parse<T>(text, options, unread); }
        catch (JsonException) { }
        if (read != null && unread.Count == 0) return read;
        SetAside(file);
        AuditLog.Warn($"{Path.GetFileName(file)} 有内容无法读取（{(read == null ? "整个文件" : string.Join("，", unread.Select(u => u.Path)))}），原文件已另存。");
        return read;
    }

    /// <summary>Null when there is no file or it cannot be opened, see <see cref="CanWrite"/>. Another program often holds a
    /// file for a moment only, so this tries more than once.</summary>
    public static string? ReadText(string file, int tries = 5)
    {
        file = Path.GetFullPath(file);
        for (var attempt = 1; ; attempt++)
            try
            {
                var text = File.Exists(file) ? File.ReadAllText(file) : null;
                Unopened.TryRemove(file, out _);
                return text;
            }
            catch (Exception e) when (e is IOException or UnauthorizedAccessException)
            {
                if (attempt < tries) { Thread.Sleep(80); continue; }
                Unopened[file] = 0;
                AuditLog.Warn($"{Path.GetFileName(file)} 暂时打不开，这次不会改写它：{e.Message}");
                return null;
            }
    }

    public static bool CanWrite(string file) => !Unopened.ContainsKey(Path.GetFullPath(file));

    /// <summary>Written beside the old file first, so that a crash in between leaves one of them whole.</summary>
    public static bool Write(string file, string text)
    {
        if (!CanWrite(file)) return false;
        try
        {
            lock (Gate)
            {
                Directory.CreateDirectory(Path.GetDirectoryName(Path.GetFullPath(file))!);
                File.WriteAllText(file + ".tmp", text);
                File.Move(file + ".tmp", file, overwrite: true);
            }
            return true;
        }
        catch (Exception e) when (e is IOException or UnauthorizedAccessException)
        {
            AuditLog.Warn($"{Path.GetFileName(file)} 没能保存：{e.Message}");
            return false;
        }
    }

    public static bool Write<T>(string file, T value, JsonSerializerOptions? options = null) => Write(file, JsonSerializer.Serialize(value, options));

    /// <summary>Leaves out what cannot be read. Throws <see cref="JsonException"/> when that leaves nothing.</summary>
    /// <param name="unread">Gets what was left out.</param>
    public static T? Parse<T>(string text, JsonSerializerOptions? options, ICollection<UnreadItem> unread) where T : class
        => Tree(text) is { } root ? Parse<T>(root, options, unread) : null;

    public static JsonNode? Tree(string text)
    {
        try { return JsonNode.Parse(text, documentOptions: Lenient); }
        catch (ArgumentException e) { throw new JsonException(e.Message, e); }
    }

    public static T? Parse<T>(JsonNode root, JsonSerializerOptions? options, ICollection<UnreadItem> unread) where T : class
    {
        // A null where the code expects a list would only show later, as a crash.
        var strict = Strict.GetOrAdd(options ?? JsonSerializerOptions.Default, o => new(o) { RespectNullableAnnotations = true });
        try
        {
            DropNullEntries(root);
            while (true)
                try { return root.Deserialize<T>(strict); }
                catch (JsonException e)
                {
                    if (unread.Count >= MostUnread || Remove(root, e.Path) is not { } gone) throw;
                    unread.Add(gone);
                }
        }
        catch (Exception e) when (e is ArgumentException or InvalidOperationException or NotSupportedException) { throw new JsonException(e.Message, e); }   // the same name twice, for example
    }

    private static void DropNullEntries(JsonNode? node)
    {
        if (node is JsonArray list)
        {
            for (var i = list.Count - 1; i >= 0; i--)
                if (list[i] == null) list.RemoveAt(i); else DropNullEntries(list[i]);
        }
        else if (node is JsonObject item) foreach (var (_, value) in item) DropNullEntries(value);
    }

    // The names in such a path are not escaped.
    private static readonly Regex Step = new(@"\G(?:\.(?<name>[^.\[]+)|\['(?<quoted>.*?)'\](?=[.\[]|$)|\[(?<index>\d+)\])");

    /// <summary>The steps of a path as strings (names) and ints (places in a list); null when it cannot be followed.</summary>
    public static List<object>? Steps(string? path)
    {
        if (path is not ['$', ..]) return null;
        var steps = new List<object>();
        for (var at = 1; at < path.Length;)
        {
            var match = Step.Match(path, at);
            if (!match.Success) return null;
            steps.Add(match.Groups["index"].Success ? int.Parse(match.Groups["index"].Value)
                : match.Groups["name"].Success ? match.Groups["name"].Value : match.Groups["quoted"].Value);
            at += match.Length;
        }
        return steps;
    }

    private static UnreadItem? Remove(JsonNode root, string? path)
    {
        if (Steps(path) is not { Count: > 0 } steps) return null;
        // An entry of a list without one of its values could mean something else, so the whole entry goes.
        var inList = steps.FindLastIndex(s => s is int);
        if (inList >= 0) steps.RemoveRange(inList + 1, steps.Count - inList - 1);
        var parent = root;
        foreach (var step in steps.SkipLast(1))
            parent = step is int i ? (parent as JsonArray)?.ElementAtOrDefault(i) : (parent as JsonObject)?[(string)step];
        JsonNode? value;
        if (steps[^1] is int index)
        {
            if (parent is not JsonArray list || index >= list.Count) return null;
            value = list[index];
            list.RemoveAt(index);
        }
        else if (parent is not JsonObject item || !item.Remove((string)steps[^1], out value)) return null;
        return new(path!, value ?? JsonValue.Create("")!);
    }

    /// <summary>Keeps a copy of a damaged file: somebody may be able to repair it. Returns the copy.</summary>
    public static string? SetAside(string file)
    {
        try
        {
            var folder = Path.GetDirectoryName(Path.GetFullPath(file))!;
            var content = File.ReadAllBytes(file);
            // Read again before it was saved again: the copy is there already.
            foreach (var old in Directory.EnumerateFiles(folder, Path.GetFileName(file) + ".broken-*"))
                if (File.ReadAllBytes(old).AsSpan().SequenceEqual(content)) return old;
            var name = $"{file}.broken-{DateTime.Now:yyyyMMdd-HHmmss}";
            var copy = name;
            for (var n = 2; File.Exists(copy); n++) copy = $"{name}-{n}";
            File.WriteAllBytes(copy, content);
            return copy;
        }
        catch (Exception e) when (e is IOException or UnauthorizedAccessException) { return null; }
    }
}
