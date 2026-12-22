using System.Net;
using System.Text.RegularExpressions;

namespace OwOWinDeployer.App.Services.Net;

/// <summary>Shared input validation for the 网络工具 tools (host / port / port-list / URL). Ported from the
/// Flutter <c>network_input_rules.dart</c>. Returns a localized error string or null when valid.</summary>
public static partial class NetInputRules
{
    // Character allow-lists used as live input filters (host, port list, URL).
    public static readonly Regex HostAllowed = HostAllowedRx();
    public static readonly Regex PortListAllowed = PortListAllowedRx();
    public static readonly Regex SiteUrlAllowed = SiteUrlAllowedRx();

    [GeneratedRegex(@"^[0-9A-Za-z.\-]+$")] private static partial Regex HostAllowedRx();
    [GeneratedRegex(@"^[0-9,\s]+$")] private static partial Regex PortListAllowedRx();
    [GeneratedRegex(@"^[0-9A-Za-z:/?&=._#%+\-~]+$")] private static partial Regex SiteUrlAllowedRx();

    [GeneratedRegex(@"^(?=.{1,253}$)(?:[A-Za-z0-9](?:[A-Za-z0-9\-]{0,61}[A-Za-z0-9])?\.)+[A-Za-z]{2,63}$")]
    private static partial Regex DomainRx();

    private static bool IsValidIpv4(string value)
        => IPAddress.TryParse(value, out var ip) && ip.AddressFamily == System.Net.Sockets.AddressFamily.InterNetwork
           && value.Split('.').Length == 4;

    private static bool IsValidDomain(string value) => DomainRx().IsMatch(value);

    public static bool IsValidHostTarget(string? value)
    {
        var v = (value ?? "").Trim();
        return v.Length != 0 && (IsValidIpv4(v) || IsValidDomain(v));
    }

    /// <summary>Host must be a non-empty IPv4 address or valid domain name.</summary>
    public static string? ValidateHostTarget(string? value, string fieldLabel)
    {
        var v = (value ?? "").Trim();
        if (v.Length == 0) return T("nettools.err.empty", fieldLabel);
        if (!IsValidIpv4(v) && !IsValidDomain(v)) return T("nettools.err.host", fieldLabel);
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

    /// <summary>Comma-separated list of individual ports (no dash ranges), each 1–65535.</summary>
    public static string? ValidatePortList(string? value)
    {
        var v = (value ?? "").Trim();
        if (v.Length == 0) return Core.I18n.Localizer.T("nettools.err.portListEmpty");
        foreach (var raw in v.Split(','))
        {
            var part = raw.Trim();
            if (part.Length == 0) return Core.I18n.Localizer.T("nettools.err.portListFormat");
            var err = ValidatePositiveInt(part, Core.I18n.Localizer.T("nettools.field.port"), 1, 65535);
            if (err != null) return err;
        }
        return null;
    }

    /// <summary>Parse a validated port list into an ordered list (no dedup / sort), preserving input order.</summary>
    public static List<int> ParsePortList(string value)
        => value.Split(',').Select(p => p.Trim()).Where(p => p.Length > 0).Select(int.Parse).ToList();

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
