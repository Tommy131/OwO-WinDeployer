using System.IO;
using System.Text;
using System.Text.Json;
using System.Text.Json.Nodes;
using System.Text.RegularExpressions;
using OwOWinDeployer.Core.Config;

namespace OwOWinDeployer.App.Services.Infra;

/// <summary>Takes secrets out of the app's own JSON files on the way into a backup, and fills them in again on the way
/// back. Goes by what a value is (DPAPI blob, token, password in an address) and by what it is called, so that a field
/// added later does not slip through unnoticed.</summary>
public static partial class AppDataSecrets
{
    /// <summary>Marks a value that was encrypted for this Windows user and travels decrypted.</summary>
    private const string Dpapied = "$dpapi";
    private const string Mask = "***REDACTED***";

    [GeneratedRegex(@"passw|passphrase|passwd|pwd|secret|token|api[_-]?key|access[_-]?key|private[_-]?key|session[_-]?key|credential|cookie|salt$|hash$|authorization|protected$|^auth$|^pin$|^key$|_key$|(?-i:[a-z](?:Key|Enc)$)",
        RegexOptions.IgnoreCase)]
    private static partial Regex SecretName();

    /// <summary>Dictionaries whose names are the user's or a program's, not field names.</summary>
    private static readonly HashSet<string> FreeNames = new(StringComparer.Ordinal) { "InstallPaths", "TypingBest" };

    [GeneratedRegex(@"\b([a-z][a-z0-9+.\-]*://)[^/\s@?#""']+@", RegexOptions.IgnoreCase)]
    private static partial Regex UrlLogin();
    [GeneratedRegex(@"([?&](?:token|key|api_?key|access_token|secret|password|pwd|auth|sig)=)[^&#\s""']+", RegexOptions.IgnoreCase)]
    private static partial Regex UrlSecret();
    [GeneratedRegex(@"((?:--?|/)(?:password|passwd|pwd|token|secret|api-?key|access-?key)(?:[=:]|\s+))(""[^""]*""|[^\s""]+)", RegexOptions.IgnoreCase)]
    private static partial Regex ArgumentSecret();
    [GeneratedRegex(@"\b([A-Z0-9_]*(?:TOKEN|SECRET|PASSWORD|PASSWD|API_?KEY)[A-Z0-9_]*=)([^\s&|""']+)", RegexOptions.IgnoreCase)]
    private static partial Regex VariableSecret();
    [GeneratedRegex(@"((?:Bearer|Basic)\s+)[A-Za-z0-9._~+/=\-]{8,}")]
    private static partial Regex Bearer();
    [GeneratedRegex(@"eyJ[A-Za-z0-9_\-]{8,}\.[A-Za-z0-9_\-]{8,}\.[A-Za-z0-9_\-]*|-----BEGIN [A-Z ]*PRIVATE KEY-----[\s\S]*")]
    private static partial Regex Blob();

    public static bool IsDpapi(string value)
    {
        // Version 1 and the provider's GUID, as every DPAPI blob begins.
        if (value.Length < 64 || !value.StartsWith("AQAAANCMnd8BFdERjHoA", StringComparison.Ordinal)) return false;
        try { _ = Convert.FromBase64String(value); return true; }
        catch (FormatException) { return false; }
    }

    private static bool IsSecretName(string name)
        => name != "HotKey" && (SecretName().IsMatch(name)
            || Secrets.ExtraKeywords.Any(k => !string.IsNullOrWhiteSpace(k) && name.Contains(k, StringComparison.OrdinalIgnoreCase)));

    public static string CleanText(string value)
    {
        value = Blob().Replace(value, Mask);
        value = UrlLogin().Replace(value, "$1");
        value = UrlSecret().Replace(value, "$1" + Mask);
        value = ArgumentSecret().Replace(value, "$1" + Mask);
        value = VariableSecret().Replace(value, "$1" + Mask);
        value = Bearer().Replace(value, "$1" + Mask);
        return Secrets.Redact(value).Text;
    }

    private static readonly JsonSerializerOptions Write = new() { WriteIndented = true, Encoder = System.Text.Encodings.Web.JavaScriptEncoder.UnsafeRelaxedJsonEscaping };
    private static readonly JsonDocumentOptions Lenient = new() { AllowTrailingCommas = true, CommentHandling = JsonCommentHandling.Skip };

    /// <summary>Null when the bytes are not a JSON object or list.</summary>
    public static JsonNode? Parse(byte[] bytes)
    {
        try
        {
            using var reader = new StreamReader(new MemoryStream(bytes), Encoding.UTF8, true);
            var node = JsonNode.Parse(reader.ReadToEnd(), documentOptions: Lenient);
            if (node is not (JsonObject or JsonArray)) return null;
            _ = node.ToJsonString();   // a name used twice only shows when the tree is walked
            return node;
        }
        catch (Exception e) when (e is JsonException or ArgumentException or InvalidOperationException) { return null; }
    }

    public static byte[] Bytes(JsonNode node) => Encoding.UTF8.GetBytes(node.ToJsonString(Write));

    /// <summary>What goes into the backup. Null when the file cannot be read, so cannot be made safe.</summary>
    /// <param name="byName">False for files whose names are the user's own, such as pets.</param>
    public static byte[]? Export(byte[] bytes, bool byName, bool includeSecrets, Func<string, string> unprotect)
    {
        if (Parse(bytes) is not { } root) return null;
        return Scrub(root, byName, includeSecrets, unprotect) ? Bytes(root) : bytes;
    }

    private static bool Scrub(JsonNode node, bool byName, bool include, Func<string, string> unprotect)
    {
        var changed = false;
        if (node is JsonObject item)
            foreach (var (name, value) in item.ToList())
            {
                var secret = byName && IsSecretName(name);
                if (Text(value) is { } text)
                {
                    if (IsDpapi(text))
                    {
                        if (include && unprotect(text) is { Length: > 0 } plain) item[name] = new JsonObject { [Dpapied] = plain };
                        else item.Remove(name);
                        changed = true;
                    }
                    else if (include || text.Length == 0) continue;
                    else if (secret) { item.Remove(name); changed = true; }
                    else if (CleanText(text) is var clean && clean != text) { item[name] = clean; changed = true; }
                }
                else if (!include && secret && value is not null && value.GetValueKind() is not (JsonValueKind.True or JsonValueKind.False))
                {
                    item.Remove(name);
                    changed = true;
                }
                else if (value is not null) changed |= Scrub(value, byName && !FreeNames.Contains(name), include, unprotect);
            }
        else if (node is JsonArray list)
            for (var i = list.Count - 1; i >= 0; i--)
                if (Text(list[i]) is { } text)
                {
                    if (IsDpapi(text)) { list.RemoveAt(i); changed = true; }
                    else if (!include && CleanText(text) is var clean && clean != text) { list[i] = clean; changed = true; }
                }
                else if (list[i] is { } child) changed |= Scrub(child, byName, include, unprotect);
        return changed;
    }

    private static string? Text(JsonNode? node) => node is JsonValue value && value.TryGetValue<string>(out var text) ? text : null;

    /// <summary>Turns the decrypted values of a package into ones encrypted by <paramref name="transform"/>, or (for
    /// comparing) encrypted ones into decrypted.</summary>
    public static JsonNode? Protect(JsonNode? node, Func<string, string> protect)
    {
        if (node is JsonObject item)
        {
            if (item.Count == 1 && Text(item[Dpapied]) is { } plain) return JsonValue.Create(protect(plain));
            foreach (var (name, value) in item.ToList())
                if (value is not null && Protect(value, protect) is var made && !ReferenceEquals(made, value)) item[name] = made;
        }
        else if (node is JsonArray list)
            for (var i = 0; i < list.Count; i++)
                if (list[i] is { } value && Protect(value, protect) is var made && !ReferenceEquals(made, value)) list[i] = made;
        return node;
    }

    /// <summary>Two encryptions of the same value differ, so they are compared decrypted.</summary>
    public static bool Same(JsonNode a, JsonNode b, Func<string, string> unprotect)
    {
        JsonNode Open(JsonNode node)
        {
            var copy = node.DeepClone();
            Scrub(copy, byName: false, include: true, unprotect);
            return copy;
        }
        return JsonNode.DeepEquals(Open(a), Open(b));
    }

    /// <summary>Gives <paramref name="incoming"/> the secrets this computer has and the backup lacks. An entry of a list
    /// only gets them when it is still the same account on the same server: a backup must not be able to send a saved
    /// password somewhere else.</summary>
    public static void KeepLocal(JsonNode incoming, JsonNode? local)
    {
        if (incoming is JsonObject item && local is JsonObject old)
        {
            // These say where the secret beside them is used.
            var here = SameValues(item, old, "Email", "CertPath");
            foreach (var (name, value) in old)
                if (here && value is not null && !item.ContainsKey(name) && IsSecret(name, value)) item[name] = value.DeepClone();
            foreach (var (name, value) in item.ToList())
            {
                var mine = old[name];
                if (Text(value) is { } text)
                {
                    if (!here || Text(mine) is not { } kept || kept == text) continue;
                    if (text.Length == 0 ? IsSecret(name, mine!) : CleanText(kept) == text) item[name] = kept;
                }
                else if (value is not null) KeepLocal(value, mine);
            }
        }
        else if (incoming is JsonArray list && local is JsonArray others)
            foreach (var entry in list.OfType<JsonObject>())
            {
                var match = others.OfType<JsonObject>().FirstOrDefault(o => Text(entry["Id"] ?? entry["Name"]) is { Length: > 0 } key
                    && Text(o["Id"] ?? o["Name"]) == key);
                if (match is not null && SameValues(entry, match, "Host", "Port", "UserName", "Provider", "ConfigDir")) KeepLocal(entry, match);
            }
    }

    private static bool IsSecret(string name, JsonNode value)
        => Text(value) is { } text ? text.Length > 0 && (IsDpapi(text) || IsSecretName(name))
            : value.GetValueKind() is not (JsonValueKind.True or JsonValueKind.False or JsonValueKind.Object or JsonValueKind.Array) && IsSecretName(name);

    private static bool SameValues(JsonObject a, JsonObject b, params string[] names)
        => names.All(n => JsonNode.DeepEquals(a[n], b[n]));
}
