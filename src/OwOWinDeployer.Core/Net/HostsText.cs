using System.Text;

namespace OwOWinDeployer.Core.Net;

/// <summary>
/// Reads and writes a hosts file as a <see cref="HostsDocument"/>.
///
/// Managed mappings live between two marker lines. Everything outside those markers is returned
/// as <see cref="HostsDocument.Prefix"/> and <see cref="HostsDocument.Suffix"/> and written back
/// byte-for-line, so the system's own localhost lines and comments are never rewritten.
/// A file with no markers is imported: real mapping lines become one group, everything else stays
/// in the prefix. Parsing never throws; a line that does not fit is kept verbatim.
///
/// A mapping line holds the address and the hostname and nothing else, and the block is plain ASCII. Notes used to
/// follow the hostname after a <c>#</c>, and with such a line Windows was seen not to resolve the name. They are kept
/// by the app now; reading one here still works, so that a file from an earlier version loses nothing.
/// </summary>
public static class HostsText
{
    public const string BeginMarker = "# >>> OwO hosts begin";
    public const string EndMarker = "# <<< OwO hosts end";

    private const string GroupPrefix = "# group: ";
    private const string OffPrefix = "# off | ";
    private const string GroupOffPrefix = "# grp | ";

    /// <summary>Parse <paramref name="text"/>. <paramref name="importedGroupName"/> names the group
    /// created when the file has no managed block, or when mappings appear before the first group line.</summary>
    public static HostsDocument Parse(string? text, string importedGroupName)
    {
        var lines = SplitLines(text ?? "");
        var begin = IndexOf(lines, BeginMarker);
        var end = IndexOf(lines, EndMarker);
        if (begin >= 0 && end > begin)
        {
            var doc = new HostsDocument { Managed = true };
            doc.Prefix = string.Join("\n", lines[..begin]);
            doc.Suffix = string.Join("\n", lines[(end + 1)..]);
            ParseBlock(doc, lines[(begin + 1)..end], importedGroupName);
            return doc;
        }
        return Import(lines, importedGroupName);
    }

    /// <summary>Render with Windows CRLF line endings and exactly one trailing newline. Parsing the
    /// result and rendering again produces the same text.</summary>
    public static string Render(HostsDocument doc)
    {
        var lines = new List<string>();
        if (doc.Prefix.Length > 0) lines.AddRange(SplitLines(doc.Prefix));
        lines.Add(BeginMarker);
        lines.Add("# schema: " + HostsDocument.SchemaVersion);
        foreach (var group in doc.Groups)
        {
            lines.Add(GroupPrefix + group.Id + " | " + Escape(group.Name) + " | " + (group.Enabled ? "on" : "off"));
            foreach (var entry in group.Entries)
                lines.Add(RenderEntry(group, entry));
        }
        foreach (var foreign in doc.ForeignLines)
            lines.Add(foreign is BeginMarker or EndMarker ? "# " + foreign : foreign);
        lines.Add(EndMarker);
        if (doc.Suffix.Length > 0) lines.AddRange(SplitLines(doc.Suffix));
        return lines.Count == 0 ? "" : string.Join("\r\n", lines) + "\r\n";
    }

    /// <summary>Line-ending-insensitive comparison, so a rewrite can be skipped when nothing changed.</summary>
    public static bool Same(string? a, string? b)
        => string.Equals(Normalize(a), Normalize(b), StringComparison.Ordinal);

    public static string Normalize(string? text)
        => (text ?? "").Replace("\r\n", "\n").Replace('\r', '\n');

    private static string RenderEntry(HostsGroup group, HostsEntry entry)
    {
        var body = OneLine(entry.Address) + " " + OneLine(entry.Host);
        if (!entry.Enabled) return OffPrefix + body;
        if (!group.Enabled) return GroupOffPrefix + body;
        return body;
    }

    private static void ParseBlock(HostsDocument doc, string[] lines, string importedGroupName)
    {
        HostsGroup? current = null;
        foreach (var raw in lines)
        {
            var line = raw.Trim();
            if (line.Length == 0 || line.StartsWith("# schema:", StringComparison.Ordinal)) continue;

            if (line.StartsWith(GroupPrefix, StringComparison.Ordinal))
            {
                doc.Outdated |= !System.Text.Ascii.IsValid(line);
                if (TryParseGroup(line, out var group)) { doc.Groups.Add(group); current = group; }
                else doc.ForeignLines.Add(line);
                continue;
            }

            var ownSwitchOff = false;
            var body = line;
            if (line.StartsWith(OffPrefix, StringComparison.Ordinal)) { ownSwitchOff = true; body = line[OffPrefix.Length..]; }
            else if (line.StartsWith(GroupOffPrefix, StringComparison.Ordinal)) body = line[GroupOffPrefix.Length..];
            else if (line.StartsWith('#')) { doc.ForeignLines.Add(line); continue; }

            if (!TryParseMapping(body, out var address, out var hosts)) { doc.ForeignLines.Add(line); continue; }

            current ??= AddGroup(doc, importedGroupName);
            doc.Outdated |= hosts[0].Note.Length > 0;
            foreach (var (host, note) in hosts)
                current.Entries.Add(new HostsEntry { Address = address, Host = host, Note = note, Enabled = !ownSwitchOff });
        }
    }

    private static HostsDocument Import(string[] lines, string groupName)
    {
        var doc = new HostsDocument();
        var prefix = new List<string>();
        HostsGroup? group = null;
        foreach (var raw in lines)
        {
            var line = raw.TrimEnd();
            if (TryParseMapping(line.Trim(), out var address, out var hosts) && !IsSystemLocalhost(address, hosts))
            {
                group ??= AddGroup(doc, groupName);
                foreach (var (host, note) in hosts)
                    group.Entries.Add(new HostsEntry { Address = address, Host = host, Note = note });
            }
            else prefix.Add(line);
        }
        doc.Prefix = string.Join("\n", prefix);
        return doc;
    }

    private static HostsGroup AddGroup(HostsDocument doc, string name)
    {
        var group = new HostsGroup { Name = name };
        doc.Groups.Add(group);
        return group;
    }

    private static bool TryParseGroup(string line, out HostsGroup group)
    {
        group = null!;
        var rest = line[GroupPrefix.Length..];
        var flagAt = rest.LastIndexOf(" | ", StringComparison.Ordinal);
        if (flagAt < 0) return false;
        var flag = rest[(flagAt + 3)..].Trim();
        if (flag is not ("on" or "off")) return false;

        var head = rest[..flagAt];
        var idAt = head.IndexOf(" | ", StringComparison.Ordinal);
        if (idAt <= 0) return false;
        var id = head[..idAt].Trim();
        if (id.Length is < 8 or > 40 || id.Any(c => !char.IsAsciiLetterOrDigit(c) && c != '-')) return false;

        group = new HostsGroup { Id = id, Name = Unescape(head[(idAt + 3)..].Trim()), Enabled = flag == "on" };
        return true;
    }

    /// <summary>A mapping line is an address plus one or more hostnames, with an optional <c>#</c> note.
    /// Returns false for comments, blank lines, and lines whose first word is not an IP address.</summary>
    private static bool TryParseMapping(string line, out string address, out List<(string Host, string Note)> hosts)
    {
        address = "";
        hosts = new List<(string, string)>();
        if (line.Length == 0 || line.StartsWith('#')) return false;

        var note = "";
        var body = line;
        var hash = body.IndexOf(" # ", StringComparison.Ordinal);
        if (hash >= 0) { note = body[(hash + 3)..].Trim(); body = body[..hash]; }

        var tokens = body.Split((char[]?)null, StringSplitOptions.RemoveEmptyEntries);
        if (tokens.Length < 2 || !HostsRules.IsIpAddress(tokens[0])) return false;
        address = tokens[0];
        for (var i = 1; i < tokens.Length; i++) hosts.Add((tokens[i], note));
        return true;
    }

    private static bool IsSystemLocalhost(string address, List<(string Host, string Note)> hosts)
        => address is "127.0.0.1" or "::1"
           && hosts.Count > 0
           && hosts.All(h => h.Host.Equals("localhost", StringComparison.OrdinalIgnoreCase));

    private static string Escape(string name)
        => string.Concat(OneLine(name).Select(c => c is '\\' or '|' ? "\\" + c : c < 128 ? c.ToString() : $"\\u{(int)c:x4}"));

    private static string Unescape(string raw)
    {
        var sb = new StringBuilder(raw.Length);
        for (var i = 0; i < raw.Length; i++)
        {
            if (raw[i] == '\\' && i + 5 < raw.Length && raw[i + 1] == 'u'
                && int.TryParse(raw.AsSpan(i + 2, 4), System.Globalization.NumberStyles.AllowHexSpecifier, null, out var code)) { sb.Append((char)code); i += 5; continue; }
            if (raw[i] == '\\' && i + 1 < raw.Length) { sb.Append(raw[++i]); continue; }
            sb.Append(raw[i]);
        }
        return sb.ToString();
    }

    private static string OneLine(string? value)
        => (value ?? "").Replace('\r', ' ').Replace('\n', ' ').Trim();

    private static int IndexOf(string[] lines, string marker)
    {
        for (var i = 0; i < lines.Length; i++)
            if (lines[i].Trim() == marker) return i;
        return -1;
    }

    private static string[] SplitLines(string text)
    {
        if (text.Length == 0) return Array.Empty<string>();
        var parts = text.Replace("\r\n", "\n").Replace('\r', '\n').Split('\n');
        return parts.Length > 0 && parts[^1].Length == 0 ? parts[..^1] : parts;
    }
}
