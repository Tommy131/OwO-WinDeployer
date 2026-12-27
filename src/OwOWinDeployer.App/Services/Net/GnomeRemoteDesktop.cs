using System.Diagnostics;
using System.IO;
using System.Net;
using System.Net.Sockets;
using System.Text;
using OwOWinDeployer.App.Services.Infra;

namespace OwOWinDeployer.App.Services.Net;

/// <summary>Generates and launches RDP profiles through mstsc or FreeRDP. VNC is in <see cref="VncClient"/>.</summary>
public static class GnomeRemoteDesktop
{
    public static string Validate(GnomeRemoteProfile profile) => Errors(profile).FirstOrDefault() ?? "";

    /// <summary>The fields that are wrong, in the order of the page. An unknown type is only asked for what every type has.</summary>
    public static IEnumerable<string> Errors(GnomeRemoteProfile profile)
    {
        if (string.IsNullOrWhiteSpace(profile.Name)) yield return "name";
        if (!IsHost(profile.Host, profile.Type)) yield return "host";
        if (profile.Port is < 1 or > 65535) yield return "port";
        if (!RemoteType.IsRdp(profile.Type)) yield break;
        if (string.IsNullOrWhiteSpace(profile.UserName)) yield return "user";
        if (profile.DesktopWidth is < 640 or > 7680) yield return "width";
        if (profile.DesktopHeight is < 480 or > 4320) yield return "height";
    }

    /// <summary>A VNC host is a command line argument, where a leading "-" or a "=" would make it an option.</summary>
    internal static bool IsHost(string value, string type)
        => TryNormalizeHost(value, out var host) && !host.StartsWith('-') &&
           (type != RemoteType.Vnc || host.All(c => char.IsLetterOrDigit(c) || c is '.' or '-' or '_' or ':' or '%'));

    /// <summary>Build the plain-text .rdp payload. It contains no password or secret material.</summary>
    public static string BuildRdpFile(GnomeRemoteProfile profile)
    {
        if (!RemoteType.IsRdp(profile.Type) || Validate(profile) != "") throw new ArgumentException("Invalid RDP profile.", nameof(profile));
        var host = NormalizeHost(profile.Host);
        var endpointHost = FormatEndpointHost(host);
        var sb = new StringBuilder();
        sb.AppendLine("screen mode id:i:" + (profile.FullScreen ? "2" : "1"));
        sb.AppendLine("use multimon:i:0");
        sb.AppendLine($"desktopwidth:i:{profile.DesktopWidth}");
        sb.AppendLine($"desktopheight:i:{profile.DesktopHeight}");
        sb.AppendLine("session bpp:i:32");
        sb.AppendLine($"full address:s:{endpointHost}:{profile.Port}");
        sb.AppendLine($"username:s:{EscapeRdpValue(profile.UserName)}");
        sb.AppendLine("compression:i:1");
        sb.AppendLine("redirectclipboard:i:1");
        sb.AppendLine("redirectprinters:i:0");
        AppendLocalResources(sb, profile);
        sb.AppendLine("audiomode:i:0");
        // GNOME system remote-login hands the session over to GDM through an RDP
        // server-redirection PDU. mstsc must reconnect using the redirected server
        // name; without this flag GNOME cannot present the multi-user login screen.
        if (profile.Type == RemoteType.Gnome) sb.AppendLine("use redirection server name:i:1");
        // Current GNOME Remote Desktop uses NLA/CredSSP for credential authentication. Disabling it
        // makes mstsc show 0xB09 even though the endpoint is reachable. Windows asks for NLA as well;
        // xrdp and KDE with system passwords offer TLS only, which "negotiate" falls back to.
        sb.AppendLine("authentication level:i:2");
        sb.AppendLine("enablecredsspsupport:i:1");
        sb.AppendLine("negotiate security layer:i:1");
        sb.AppendLine("prompt for credentials on client:i:" + (profile.PasswordSaved ? "0" : "1"));
        sb.AppendLine("gatewayusagemethod:i:4");
        return sb.ToString();
    }

    /// <summary>FreeRDP fallback arguments for the drives and USB devices selected on the profile.
    /// <c>DynamicDrives</c> is an mstsc setting and has no FreeRDP equivalent.</summary>
    public static IReadOnlyList<string> BuildFreeRdpResourceArguments(GnomeRemoteProfile profile)
    {
        var args = new List<string>();
        foreach (var letter in NormalizeDrives(profile.SharedDrives))
            args.Add($"/drive:{letter.TrimEnd(':')},{letter}\\");
        var seen = new HashSet<string>(StringComparer.OrdinalIgnoreCase);
        foreach (var id in NormalizeUsbIds(SharedUsb(profile)))
        {
            var vidPid = LocalResourceCatalog.UsbVidPid(id);
            if (vidPid.Length == 0 || !seen.Add(vidPid)) continue;
            args.Add("/usb:id:" + vidPid);
        }
        return args;
    }

    private static void AppendLocalResources(StringBuilder sb, GnomeRemoteProfile profile)
    {
        var drives = new List<string>(NormalizeDrives(profile.SharedDrives));
        if (profile.ShareDynamicDrives) drives.Add("DynamicDrives");
        if (drives.Count > 0) sb.AppendLine("drivestoredirect:s:" + string.Join(";", drives));
        var usb = NormalizeUsbIds(SharedUsb(profile));
        // mstsc redirects these through RemoteFX USB. The client policy must allow it; the page explains that.
        if (usb.Count > 0) sb.AppendLine("usbdevicestoredirect:s:" + string.Join(";", usb));
    }

    // Neither xrdp nor KDE takes redirected USB devices; a list left from another type is not sent.
    private static IEnumerable<string>? SharedUsb(GnomeRemoteProfile profile)
        => profile.Type == RemoteType.Linux ? null : profile.SharedUsbDevices;

    private static List<string> NormalizeDrives(IEnumerable<string>? drives)
    {
        var result = new List<string>();
        var seen = new HashSet<string>(StringComparer.OrdinalIgnoreCase);
        if (drives == null) return result;
        foreach (var raw in drives)
        {
            var letter = NormalizeDriveLetter(raw);
            if (letter == null || !seen.Add(letter)) continue;
            result.Add(letter);
        }
        result.Sort(StringComparer.OrdinalIgnoreCase);
        return result;
    }

    private static string? NormalizeDriveLetter(string? value)
    {
        if (string.IsNullOrWhiteSpace(value)) return null;
        var text = value.Trim().TrimEnd('\\');
        if (text.Length == 1 && char.IsAsciiLetter(text[0])) text += ":";
        if (text.Length != 2 || !char.IsAsciiLetter(text[0]) || text[1] != ':') return null;
        return char.ToUpperInvariant(text[0]) + ":";
    }

    private static List<string> NormalizeUsbIds(IEnumerable<string>? ids)
    {
        var result = new List<string>();
        var seen = new HashSet<string>(StringComparer.OrdinalIgnoreCase);
        if (ids == null) return result;
        foreach (var raw in ids)
        {
            if (!LocalResourceCatalog.TryNormalizeUsbInstanceId(raw, out var id) || !seen.Add(id)) continue;
            result.Add(id);
        }
        result.Sort(StringComparer.OrdinalIgnoreCase);
        return result;
    }

    public static async Task<(bool Ok, string Message)> TestAsync(
        string host, int port, CancellationToken cancellationToken = default)
    {
        if (!TryNormalizeHost(host, out var normalized) || port is < 1 or > 65535)
            return (false, "invalid");
        using var client = new TcpClient();
        using var timeout = CancellationTokenSource.CreateLinkedTokenSource(cancellationToken);
        timeout.CancelAfter(TimeSpan.FromSeconds(8));
        try
        {
            await client.ConnectAsync(normalized, port, timeout.Token).ConfigureAwait(false);
            return (true, "connected");
        }
        catch (OperationCanceledException) when (!cancellationToken.IsCancellationRequested)
        { return (false, "timeout"); }
        catch (Exception ex) { return (false, ex.Message); }
    }

    public static string Launch(GnomeRemoteProfile profile, string password, bool savePassword)
    {
        var error = Validate(profile);
        if (error != "") throw new ArgumentException("Invalid RDP profile: " + error, nameof(profile));
        var host = NormalizeHost(profile.Host);
        if (savePassword && password.Length > 0)
        {
            WindowsCredentialStore.Write(host, profile.Port, profile.UserName, password);
            profile.PasswordSaved = true;
        }
        else if (savePassword)
        {
            // Upgrade credentials written by the previous build. mstsc reads Generic TERMSRV
            // credentials, so a legacy Domain credential alone must not be treated as saved.
            if (!WindowsCredentialStore.HasGeneric(host, profile.Port))
                WindowsCredentialStore.MigrateLegacy(host, profile.Port, profile.UserName);
            profile.PasswordSaved = WindowsCredentialStore.HasGeneric(host, profile.Port);
        }
        else if (!savePassword)
        {
            WindowsCredentialStore.Delete(host, profile.Port);
            profile.PasswordSaved = false;
        }

        var dir = Path.Combine(AppPaths.DataRoot, "gnome-rdp");
        Directory.CreateDirectory(dir);
        var path = Path.Combine(dir, SafeFileName(profile.Id) + ".rdp");
        File.WriteAllText(path, BuildRdpFile(profile), new UTF8Encoding(false));

        var directPassword = password;
        if (savePassword && directPassword.Length == 0)
            WindowsCredentialStore.TryReadPassword(host, profile.Port, out directPassword);

        var mstsc = Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.System), "mstsc.exe");
        if (File.Exists(mstsc))
        {
            try
            {
                Process.Start(new ProcessStartInfo(mstsc, $"\"{path}\"") { UseShellExecute = false });
                return path;
            }
            catch
            {
                // Fall through to FreeRDP when the Windows client cannot be started.
            }
        }

        // FreeRDP remains useful for installations without mstsc, but its current
        // command-line client does not apply the RDP-file redirection-server flag
        // to its RDSTLS negotiation. It is therefore deliberately a fallback for
        // GNOME system remote-login, not the primary handover client.
        if (FreeRdpClient.TryLaunch(profile, directPassword)) return path;

        throw new InvalidOperationException("No compatible RDP client is available.");
    }

    internal static string CredentialTarget(string host, int port)
    {
        var targetHost = FormatEndpointHost(NormalizeHost(host));
        return port == 3389 ? $"TERMSRV/{targetHost}" : $"TERMSRV/{targetHost}:{port}";
    }

    internal static string LegacyCredentialTarget(string host, int port)
        => $"TERMSRV/{FormatEndpointHost(NormalizeHost(host))}:{port}";

    private static bool TryNormalizeHost(string value, out string host)
    {
        host = value.Trim();
        var hostForValidation = host.Trim('[', ']');
        if (hostForValidation.Length == 0 || hostForValidation.Length > 253 || hostForValidation.Contains('\\') || hostForValidation.Contains('/') ||
            hostForValidation.Any(char.IsWhiteSpace) || hostForValidation.Contains(':') && !IPAddress.TryParse(hostForValidation, out _))
        { host = ""; return false; }
        host = hostForValidation;
        return true;
    }

    private static string NormalizeHost(string host) => host.Trim().Trim('[', ']');

    private static string FormatEndpointHost(string host) => host.Contains(':') ? $"[{host}]" : host;

    private static string EscapeRdpValue(string value) => value.Replace("\r", "").Replace("\n", "");

    private static string SafeFileName(string value)
    {
        var invalid = Path.GetInvalidFileNameChars();
        var sb = new StringBuilder(value.Length);
        foreach (var c in value) sb.Append(invalid.Contains(c) ? '_' : c);
        return sb.Length == 0 ? "profile" : sb.ToString();
    }
}
