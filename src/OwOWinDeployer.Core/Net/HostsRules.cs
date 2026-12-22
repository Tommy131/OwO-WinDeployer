using System.Net;
using System.Net.Sockets;

namespace OwOWinDeployer.Core.Net;

/// <summary>Which field of a mapping or group failed a check. The UI turns this into a sentence.</summary>
public enum HostsField { Address, Host, Note, GroupName }

/// <summary>Why a field was rejected. Stable codes, not user-facing text, so the core stays language-neutral.</summary>
public enum HostsIssue { Empty, TooLong, BadAddress, BadHost, Newline }

/// <summary>One failed check. <see cref="HostsRules"/> returns these instead of throwing.</summary>
public readonly record struct HostsFieldError(HostsField Field, HostsIssue Issue);

/// <summary>
/// Checks a mapping or a group name before it is stored. A hosts line is one physical line, so a value
/// that contains a line break would write extra mappings; that is rejected outright.
/// </summary>
public static class HostsRules
{
    public const int AddressMax = 45;    // longest textual IPv6
    public const int HostMax = 253;      // DNS name limit
    public const int NoteMax = 200;
    public const int GroupNameMax = 60;

    public static IReadOnlyList<HostsFieldError> CheckEntry(string? address, string? host, string? note)
    {
        var errors = new List<HostsFieldError>();
        Add(errors, HostsField.Address, CheckAddress(address));
        Add(errors, HostsField.Host, CheckHost(host));
        Add(errors, HostsField.Note, CheckText(note, NoteMax, required: false));
        return errors;
    }

    public static IReadOnlyList<HostsFieldError> CheckGroupName(string? name)
    {
        var errors = new List<HostsFieldError>();
        Add(errors, HostsField.GroupName, CheckText(name, GroupNameMax, required: true));
        return errors;
    }

    /// <summary>Ids of enabled entries whose hostname repeats an earlier enabled entry in an enabled group.
    /// Windows uses the first match, so only the later copies are flagged.</summary>
    public static HashSet<string> DuplicateIds(HostsDocument doc)
    {
        var seen = new HashSet<string>(StringComparer.OrdinalIgnoreCase);
        var dupes = new HashSet<string>(StringComparer.Ordinal);
        foreach (var g in doc.Groups)
        {
            if (!g.Enabled) continue;
            foreach (var e in g.Entries)
            {
                if (!e.Enabled || e.Host.Length == 0) continue;
                if (!seen.Add(e.Host)) dupes.Add(e.Id);
            }
        }
        return dupes;
    }

    private static void Add(List<HostsFieldError> errors, HostsField field, HostsIssue? issue)
    {
        if (issue is { } i) errors.Add(new HostsFieldError(field, i));
    }

    private static HostsIssue? CheckAddress(string? raw)
    {
        var value = raw?.Trim() ?? "";
        if (value.Length == 0) return HostsIssue.Empty;
        if (value.Length > AddressMax || HasBreak(value)) return HostsIssue.BadAddress;
        return IsIpAddress(value) ? null : HostsIssue.BadAddress;
    }

    private static HostsIssue? CheckHost(string? raw)
    {
        var value = raw?.Trim() ?? "";
        if (value.Length == 0) return HostsIssue.Empty;
        if (value.Length > HostMax || HasBreak(value)) return HostsIssue.BadHost;
        // A hostname here is a label Windows can match: letters, digits, hyphen, dot, underscore.
        // A leading dot or hyphen, an empty label, and '*' are rejected — hosts has no wildcards.
        foreach (var label in value.Split('.'))
        {
            if (label.Length == 0 || label.Length > 63) return HostsIssue.BadHost;
            if (label[0] == '-' || label[^1] == '-') return HostsIssue.BadHost;
            foreach (var c in label)
                if (!(char.IsAsciiLetterOrDigit(c) || c is '-' or '_')) return HostsIssue.BadHost;
        }
        return null;
    }

    private static HostsIssue? CheckText(string? raw, int max, bool required)
    {
        var value = raw?.Trim() ?? "";
        if (value.Length == 0) return required ? HostsIssue.Empty : null;
        if (HasBreak(value)) return HostsIssue.Newline;
        return value.Length > max ? HostsIssue.TooLong : null;
    }

    private static bool HasBreak(string value) => value.Contains('\n') || value.Contains('\r');

    /// <summary>True for a textual IPv4 (four 0–255 parts, leading zeros allowed) or IPv6 address.</summary>
    public static bool IsIpAddress(string value)
    {
        if (value.Contains(':'))
            return IPAddress.TryParse(value, out var ip) && ip.AddressFamily == AddressFamily.InterNetworkV6;
        var parts = value.Split('.');
        if (parts.Length != 4) return false;
        foreach (var p in parts)
        {
            if (p.Length is 0 or > 3) return false;
            foreach (var c in p)
                if (!char.IsAsciiDigit(c)) return false;
            if (int.Parse(p) > 255) return false;
        }
        return true;
    }
}
