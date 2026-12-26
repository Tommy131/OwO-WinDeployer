using System.Net;
using System.Text.RegularExpressions;

namespace OwOWinDeployer.App.Services.Net;

/// <summary>Shared input validation for the 网络工具 tools (host / port / port-list / URL). Ported from the
/// Flutter <c>network_input_rules.dart</c>. Returns a localized error string or null when valid.</summary>
public static partial class NetInputRules
{
    // The last label may not be all digits, so a mistyped IPv4 address is not taken for a name. Names without a
    // dot are allowed: "localhost", or a device on the local network.
    [GeneratedRegex(@"^(?=.{1,253}$)(?:[A-Za-z0-9](?:[A-Za-z0-9\-]{0,61}[A-Za-z0-9])?\.)*(?![0-9]+$)[A-Za-z0-9](?:[A-Za-z0-9\-]{0,61}[A-Za-z0-9])?$")]
    private static partial Regex HostNameRx();

    private static bool IsValidIpv4(string value)
        => IPAddress.TryParse(value, out var ip) && ip.AddressFamily == System.Net.Sockets.AddressFamily.InterNetwork
           && value.Split('.').Length == 4;

    // No zone index ("%12"): an address is taken only in its plain form.
    private static bool IsValidIpv6(string value)
        => value.Contains(':') && !value.Contains('%') && IPAddress.TryParse(value, out var ip)
           && ip.AddressFamily == System.Net.Sockets.AddressFamily.InterNetworkV6;

    /// <summary>The host as the tools use it: trimmed, and an IPv6 address without the brackets of a URL.</summary>
    public static string NormalizeHost(string? value)
    {
        var v = (value ?? "").Trim();
        return v.Length > 2 && v[0] == '[' && v[^1] == ']' ? v[1..^1] : v;
    }

    public static bool IsValidHostTarget(string? value)
    {
        var v = NormalizeHost(value);
        if (IPAddress.TryParse(v, out _)) return IsValidIpv4(v) || IsValidIpv6(v);
        return HostNameRx().IsMatch(v);
    }

    /// <summary>Host must be a non-empty IPv4 or IPv6 address, or a host name.</summary>
    public static string? ValidateHostTarget(string? value, string fieldLabel)
    {
        var v = (value ?? "").Trim();
        if (v.Length == 0) return T("nettools.err.empty", fieldLabel);
        if (!IsValidHostTarget(v)) return T("nettools.err.host", fieldLabel);
        return null;
    }

    /// <summary>Positive integer in [min, max] (max &lt; 0 = no upper bound).</summary>
    public static string? ValidatePositiveInt(string? value, string fieldLabel, int min = 1, int max = -1)
    {
        var v = (value ?? "").Trim();
        if (v.Length == 0) return T("nettools.err.empty", fieldLabel);
        if (!int.TryParse(v, out var n)) return T("nettools.err.number", fieldLabel);
        if (n < min || (max >= 0 && n > max))
            return max >= 0 ? T("nettools.err.range", fieldLabel, min, max) : T("nettools.err.min", fieldLabel, min);
        return null;
    }

    /// <summary>Comma-separated ports and ranges ("80,443,8000-8100"), each 1–65535.</summary>
    public static string? ValidatePortList(string? value)
    {
        var v = (value ?? "").Trim();
        if (v.Length == 0) return Core.I18n.Localizer.T("nettools.err.portListEmpty");
        foreach (var raw in SplitPorts(v))
        {
            var part = raw.Trim();
            if (part.Length == 0) return Core.I18n.Localizer.T("nettools.err.portListFormat");
            var ends = part.Split('-');
            if (ends.Length > 2) return Core.I18n.Localizer.T("nettools.err.portListFormat");
            foreach (var end in ends)
                if (ValidatePositiveInt(end, Core.I18n.Localizer.T("nettools.field.port"), 1, 65535) is { } err) return err;
            if (ends.Length == 2 && int.Parse(ends[0]) > int.Parse(ends[1])) return Core.I18n.Localizer.T("nettools.err.portListFormat");
        }
        return null;
    }

    /// <summary>Commas, semicolons (Chinese ones too) or spaces separate the items; "80 - 90" stays one range.</summary>
    private static string[] SplitPorts(string value)
        => System.Text.RegularExpressions.Regex.Split(System.Text.RegularExpressions.Regex.Replace(value, @"\s*-\s*", "-"),
            @"\s*[,\uFF0C;\uFF1B\u3001]\s*|\s+");

    /// <summary>Expand a validated port list into its distinct ports in ascending order.</summary>
    public static List<int> ParsePortList(string value)
        => SplitPorts(value.Trim()).Select(p => p.Split('-').Select(int.Parse).ToArray())
            .SelectMany(ends => Enumerable.Range(ends[0], ends[^1] - ends[0] + 1)).Distinct().Order().ToList();

    /// <summary>Site URL must parse, have an http/https scheme and a non-empty host.</summary>
    public static string? ValidateSiteUrl(string? value)
    {
        var v = (value ?? "").Trim();
        if (v.Length == 0) return Core.I18n.Localizer.T("nettools.err.urlEmpty");
        if (!Uri.TryCreate(v, UriKind.Absolute, out var uri) || string.IsNullOrEmpty(uri.Host))
            return Core.I18n.Localizer.T("nettools.err.urlFormat");
        if (uri.Scheme is not ("http" or "https")) return Core.I18n.Localizer.T("nettools.err.urlScheme");
        return null;
    }

    private static string T(string key, params object?[] args) => Core.I18n.Localizer.Format(key, args);
}
