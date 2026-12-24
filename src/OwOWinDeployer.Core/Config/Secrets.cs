using System.Text.RegularExpressions;

namespace OwOWinDeployer.Core.Config;

/// <summary>
/// Best-effort redaction of secrets when capturing configs into the repo, so tokens/passwords
/// never land in version control. Not a substitute for review, but a strong default.
/// </summary>
public static partial class Secrets
{
    private const string Mask = "***REDACTED***";

    /// <summary>Extra key substrings to redact (settable from the GUI settings page).</summary>
    public static string[] ExtraKeywords { get; set; } = Array.Empty<string>();

    // Provider-prefixed token blobs (GitHub, Slack, AWS, OpenAI, …).
    [GeneratedRegex(@"\b(gh[opusr]_|github_pat_|xox[baprs]-|sk-[A-Za-z0-9]|AKIA|ASIA)[A-Za-z0-9_\-]{6,}\b")]
    private static partial Regex TokenBlob();

    // JSON: "<key containing token/secret/password/apikey/auth>": "<value>"
    [GeneratedRegex("(\"[^\"]*(?:token|secret|password|api[_-]?key|access[_-]?key|auth)[^\"]*\"\\s*:\\s*\")([^\"]*)(\")",
        RegexOptions.IgnoreCase)]
    private static partial Regex JsonSecret();

    // INI / gitconfig: key = value, where the key looks sensitive. Quotes and the line ending stay outside the mask.
    [GeneratedRegex(@"(?im)^(\s*[^=\n]*(?:token|secret|password|api[_-]?key|access[_-]?key|oauth)[^=\n]*=[ \t]*)([""']?)([^\r\n]+?)(\2)(?=[ \t]*\r?$)")]
    private static partial Regex IniSecret();

    // XML: <password>value</password> (Maven settings.xml and friends).
    [GeneratedRegex(@"(?i)(<(password|passphrase|token|secret|apikey)>)([^<]+)(</\2>)")]
    private static partial Regex XmlSecret();

    // The name a masked value belongs to: the last "key:", "key =" or "<key>" before it on its line.
    [GeneratedRegex(@"([^\s""'=:<>,{}\[\]]+)[""']?\s*(?:[:=]|>)\s*[""']?[^""'=:<>]*$")]
    private static partial Regex KeyBeforeValue();

    private static readonly HashSet<string> TextExt = new(StringComparer.OrdinalIgnoreCase)
    {
        ".json", ".txt", ".xml", ".yml", ".yaml", ".ini", ".conf", ".config", ".cfg", ".toml", ".env", ".ps1", "",
    };

    // Dotfiles whose basename (not extension) marks them as text so secrets in them get redacted on export.
    private static readonly HashSet<string> TextNames = new(StringComparer.OrdinalIgnoreCase)
    {
        ".gitconfig", "config", ".npmrc", ".condarc", ".wslconfig", ".yarnrc", ".netrc",
    };

    public static bool IsTextConfig(string fileName)
        => TextExt.Contains(Path.GetExtension(fileName)) || TextNames.Contains(fileName);

    /// <summary>Returns the redacted text and how many secrets were masked.</summary>
    public static (string Text, int Count) Redact(string content)
    {
        var n = 0;
        content = TokenBlob().Replace(content, _ => { n++; return Mask; });
        content = JsonSecret().Replace(content, m => { n++; return m.Groups[1].Value + Mask + m.Groups[3].Value; });
        content = IniSecret().Replace(content, m => { n++; return m.Groups[1].Value + m.Groups[2].Value + Mask + m.Groups[4].Value; });
        content = XmlSecret().Replace(content, m => { n++; return m.Groups[1].Value + Mask + m.Groups[4].Value; });

        foreach (var kw in ExtraKeywords)
        {
            if (string.IsNullOrWhiteSpace(kw)) continue;
            var re = new Regex("(\"[^\"]*" + Regex.Escape(kw) + "[^\"]*\"\\s*:\\s*\")([^\"]*)(\")", RegexOptions.IgnoreCase);
            content = re.Replace(content, m => { n++; return m.Groups[1].Value + Mask + m.Groups[3].Value; });
        }
        return (content, n);
    }

    public static bool HasMask(string content) => content.Contains(Mask, StringComparison.Ordinal);

    /// <summary>Puts this machine's own values back where <paramref name="masked"/> was redacted, matching them
    /// by key name in order. <c>Missing</c> counts the masks this machine has no value for; they stay.</summary>
    public static (string Text, int Missing) Unredact(string masked, string? local)
    {
        var values = new Dictionary<string, Queue<string>>(StringComparer.Ordinal);
        foreach (var (key, value) in local is null ? [] : MaskedValues(local))
        {
            if (!values.TryGetValue(key, out var queue)) values[key] = queue = new();
            queue.Enqueue(value);
        }

        var result = new System.Text.StringBuilder();
        var missing = 0;
        var from = 0;
        for (var at = masked.IndexOf(Mask, StringComparison.Ordinal); at >= 0; at = masked.IndexOf(Mask, from, StringComparison.Ordinal))
        {
            result.Append(masked, from, at - from);
            if (values.TryGetValue(KeyOf(masked, at), out var queue) && queue.Count > 0) result.Append(queue.Dequeue());
            else { result.Append(Mask); missing++; }
            from = at + Mask.Length;
        }
        return (result.Append(masked, from, masked.Length - from).ToString(), missing);
    }

    /// <summary>What <see cref="Redact"/> would hide in <paramref name="original"/>, with the key of each value.</summary>
    private static List<(string Key, string Value)> MaskedValues(string original)
    {
        var found = new List<(string, string)>();
        var (redacted, _) = Redact(original);
        var parts = redacted.Split(Mask);
        if (parts.Length == 1 || !original.StartsWith(parts[0], StringComparison.Ordinal)) return found;

        var pos = parts[0].Length;
        var redactedPos = parts[0].Length;
        for (var i = 1; i < parts.Length; i++)
        {
            var next = parts[i];
            var end = i == parts.Length - 1 ? original.Length - next.Length
                : next.Length == 0 ? -1 : original.IndexOf(next, pos, StringComparison.Ordinal);
            if (end < pos) break;
            found.Add((KeyOf(redacted, redactedPos), original[pos..end]));
            pos = end + next.Length;
            redactedPos += Mask.Length + next.Length;
        }
        return found;
    }

    private static string KeyOf(string text, int maskAt)
    {
        var line = text.LastIndexOf('\n', Math.Max(0, maskAt - 1)) + 1;
        var before = text[Math.Min(line, maskAt)..maskAt];
        var match = KeyBeforeValue().Match(before);
        return match.Success ? match.Groups[1].Value : before.Trim();
    }
}
