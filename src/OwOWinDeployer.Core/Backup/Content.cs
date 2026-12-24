using System.Text;
using System.Text.Encodings.Web;
using System.Text.Json;
using System.Text.Json.Nodes;
using OwOWinDeployer.Core.Config;

namespace OwOWinDeployer.Core.Backup;

/// <summary>Reading config files as they are on disk: shared with the program that owns them, and keeping
/// the encoding when text has to be rewritten.</summary>
internal static class Content
{
    public static byte[] ReadAll(string file)
    {
        using var stream = new FileStream(file, FileMode.Open, FileAccess.Read, FileShare.ReadWrite | FileShare.Delete);
        using var memory = new MemoryStream();
        stream.CopyTo(memory);
        return memory.ToArray();
    }

    /// <summary>Text and its encoding, or null when the bytes are not text.</summary>
    public static (string Text, Encoding Encoding)? Decode(byte[] bytes)
    {
        Encoding encoding = bytes switch
        {
            [0xEF, 0xBB, 0xBF, ..] => new UTF8Encoding(true),
            [0xFF, 0xFE, ..] => Encoding.Unicode,
            [0xFE, 0xFF, ..] => Encoding.BigEndianUnicode,
            _ => new UTF8Encoding(false, true),
        };
        if (encoding.Preamble.Length == 0 && bytes.Contains((byte)0)) return null;
        try { return (encoding.GetString(bytes.AsSpan(encoding.Preamble.Length)), encoding); }
        catch (DecoderFallbackException) { return null; }   // a legacy code page: leave the file alone
    }

    public static byte[] Encode(string text, Encoding encoding) => [.. encoding.Preamble, .. encoding.GetBytes(text)];

    /// <summary>The redacted bytes, or null when there was nothing to hide.</summary>
    public static byte[]? Redact(string file, byte[] bytes)
    {
        if (!Secrets.IsTextConfig(Path.GetFileName(file)) || Decode(bytes) is not { } decoded) return null;
        var (text, count) = Secrets.Redact(decoded.Text);
        return count == 0 ? null : Encode(text, decoded.Encoding);
    }
}

/// <summary>Some top-level keys of a JSON file, taken out and merged back without touching the rest.</summary>
internal static class JsonSections
{
    private static readonly JsonSerializerOptions Write = new() { WriteIndented = true, Encoder = JavaScriptEncoder.UnsafeRelaxedJsonEscaping };
    private static readonly JsonDocumentOptions Read = new() { CommentHandling = JsonCommentHandling.Skip, AllowTrailingCommas = true };

    public static JsonObject? Parse(string file)
    {
        try { return File.Exists(file) ? JsonNode.Parse(Content.ReadAll(file), documentOptions: Read) as JsonObject : null; }
        catch (Exception e) when (e is IOException or JsonException or UnauthorizedAccessException) { return null; }
    }

    public static string Text(JsonNode node) => node.ToJsonString(Write);

    /// <summary>The listed keys that hold something, as their own JSON document.</summary>
    public static JsonObject? Extract(string file, IEnumerable<string> keys)
    {
        if (Parse(file) is not { } root) return null;
        var part = new JsonObject();
        foreach (var key in keys)
            if (root[key] is { } value && value is not JsonObject { Count: 0 })
                part[key] = value.DeepClone();
        return part.Count == 0 ? null : part;
    }

    /// <summary>Entries of an object are added or replaced by name; anything else replaces the key.</summary>
    public static void Merge(JsonObject root, JsonObject part)
    {
        foreach (var (key, value) in part)
        {
            if (root[key] is JsonObject current && value is JsonObject incoming)
                foreach (var (name, entry) in incoming) current[name] = entry?.DeepClone();
            else root[key] = value?.DeepClone();
        }
    }
}
