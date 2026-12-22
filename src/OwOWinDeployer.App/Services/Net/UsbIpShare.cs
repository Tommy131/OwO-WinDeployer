using System.Diagnostics;
using System.IO;
using System.Net.NetworkInformation;
using System.Net.Sockets;
using System.Text.RegularExpressions;
using OwOWinDeployer.Core.I18n;
using OwOWinDeployer.Core.Util;

namespace OwOWinDeployer.App.Services.Net;

/// <summary>One USB device reported by <c>usbipd list</c>.</summary>
public sealed record UsbIpDevice(string BusId, string VidPid, string Name, string State);

/// <summary>Installs and drives usbipd-win, and builds the commands a remote Linux machine runs to attach a device.</summary>
public static class UsbIpShare
{
    public const string WingetId = "dorssel.usbipd-win";

    private static readonly Regex ListLine = new(
        @"^(?<bus>\d+-\d+(?:\.\d+)*)\s+(?<vid>[0-9a-fA-F]{4}:[0-9a-fA-F]{4})\s+(?<rest>.+)$",
        RegexOptions.CultureInvariant | RegexOptions.Compiled);
    private static readonly Regex SafeHost = new(@"^[A-Za-z0-9.-]{1,253}$", RegexOptions.CultureInvariant | RegexOptions.Compiled);
    private static readonly Regex SafeBus = new(@"^\d+-\d+(?:\.\d+)*$", RegexOptions.CultureInvariant | RegexOptions.Compiled);

    public static string? FindExecutable()
    {
        var roots = new[]
        {
            Environment.GetFolderPath(Environment.SpecialFolder.ProgramFiles),
            Environment.GetFolderPath(Environment.SpecialFolder.ProgramFilesX86),
        };
        foreach (var root in roots)
        {
            if (string.IsNullOrWhiteSpace(root)) continue;
            var candidate = Path.Combine(root, "usbipd-win", "usbipd.exe");
            if (File.Exists(candidate)) return candidate;
        }

        var path = Environment.GetEnvironmentVariable("PATH") ?? "";
        foreach (var directory in path.Split(';', StringSplitOptions.RemoveEmptyEntries | StringSplitOptions.TrimEntries))
        {
            var candidate = Path.Combine(directory, "usbipd.exe");
            if (File.Exists(candidate)) return candidate;
        }
        return null;
    }

    public static IReadOnlyList<string> ListLocalAddresses()
    {
        var preferred = new List<string>();
        var other = new List<string>();
        try
        {
            foreach (var nic in NetworkInterface.GetAllNetworkInterfaces())
            {
                if (nic.OperationalStatus != OperationalStatus.Up) continue;
                if (nic.NetworkInterfaceType == NetworkInterfaceType.Loopback) continue;
                var properties = nic.GetIPProperties();
                var routed = properties.GatewayAddresses.Any(g =>
                    g.Address.AddressFamily == AddressFamily.InterNetwork && !System.Net.IPAddress.IsLoopback(g.Address) &&
                    g.Address.GetAddressBytes().Any(b => b != 0));
                foreach (var address in properties.UnicastAddresses)
                {
                    if (address.Address.AddressFamily != AddressFamily.InterNetwork) continue;
                    var text = address.Address.ToString();
                    if (text.StartsWith("169.254.", StringComparison.Ordinal)) continue;
                    var target = routed ? preferred : other;
                    if (!preferred.Contains(text) && !other.Contains(text)) target.Add(text);
                }
            }
        }
        catch { /* a machine with no readable adapters still gets a placeholder in the command */ }
        preferred.AddRange(other);
        return preferred;
    }

    /// <summary>Parse <c>usbipd list</c>. The persisted-GUID section is ignored.</summary>
    public static IReadOnlyList<UsbIpDevice> ParseList(string? text)
    {
        var devices = new List<UsbIpDevice>();
        if (string.IsNullOrWhiteSpace(text)) return devices;
        foreach (var raw in text.Split('\n'))
        {
            var match = ListLine.Match(raw.Trim());
            if (!match.Success) continue;
            var rest = match.Groups["rest"].Value.TrimEnd();
            var state = "Not shared";
            string name;
            if (TryCutState(rest, "Not shared", out name)) state = "Not shared";
            else if (TryCutState(rest, "Attached", out name)) state = "Attached";
            else if (TryCutState(rest, "Shared", out name)) state = "Shared";
            else name = rest.Trim();
            if (name.Length == 0) continue;
            devices.Add(new UsbIpDevice(match.Groups["bus"].Value, match.Groups["vid"].Value.ToLowerInvariant(), name, state));
        }
        return devices;
    }

    public static string StateKey(string state) => state.Trim() switch
    {
        "Not shared" => "gnomerdp.usbip.state.idle",
        "Shared" => "gnomerdp.usbip.state.shared",
        "Attached" => "gnomerdp.usbip.state.attached",
        _ => "",
    };

    /// <summary>Debian/Ubuntu commands. An unsafe host or bus id is replaced with a visible placeholder.</summary>
    public static string BuildLinuxCommands(string? host, string? busId)
    {
        var remote = SafeHost.IsMatch(host?.Trim() ?? "") ? host!.Trim() : "<Windows-IP>";
        var bus = SafeBus.IsMatch(busId?.Trim() ?? "") ? busId!.Trim() : "<BUSID>";
        return string.Join("\n", new[]
        {
            "# " + Localizer.Format("gnomerdp.usbip.cmd.comment", remote),
            "sudo apt-get update",
            "sudo apt-get install -y linux-tools-generic linux-tools-$(uname -r) hwdata",
            "sudo modprobe usbip-core vhci-hcd",
            "if ! command -v usbip >/dev/null 2>&1; then sudo ln -sfn \"/usr/lib/linux-tools/$(uname -r)/usbip\" /usr/local/bin/usbip; fi",
            "usbip list --remote=" + remote,
            "sudo usbip attach --remote=" + remote + " --busid=" + bus,
            "lsusb",
            "# " + Localizer.T("gnomerdp.usbip.cmd.serial"),
            "# sudo usermod -aG dialout \"$USER\"",
            "# " + Localizer.T("gnomerdp.usbip.cmd.detach"),
            "# sudo usbip detach --port=0",
        });
    }

    public static async Task<IReadOnlyList<UsbIpDevice>> ListAsync(CancellationToken cancellationToken = default)
    {
        var exe = FindExecutable();
        if (exe == null) return Array.Empty<UsbIpDevice>();
        var result = await Proc.RunAsync(exe, new[] { "list" }, timeoutSeconds: 20, ct: cancellationToken);
        return ParseList(result.StdOut + "\n" + result.StdErr);
    }

    public static Task<int> InstallAsync(CancellationToken cancellationToken = default)
        => RunAsync("winget", new[]
        {
            "install", "--id", WingetId, "-e",
            "--accept-source-agreements", "--accept-package-agreements", "--disable-interactivity",
        }, elevate: true, timeoutMs: 600_000, cancellationToken);

    public static Task<int> BindAsync(string busId, CancellationToken cancellationToken = default)
    {
        var exe = FindExecutable() ?? throw new InvalidOperationException("usbipd is not installed.");
        if (!SafeBus.IsMatch(busId)) throw new ArgumentException("Invalid USB/IP bus id.", nameof(busId));
        return RunAsync(exe, new[] { "bind", "--busid=" + busId }, elevate: true, timeoutMs: 60_000, cancellationToken);
    }

    public static Task<int> UnbindAsync(string busId, CancellationToken cancellationToken = default)
    {
        var exe = FindExecutable() ?? throw new InvalidOperationException("usbipd is not installed.");
        if (!SafeBus.IsMatch(busId)) throw new ArgumentException("Invalid USB/IP bus id.", nameof(busId));
        return RunAsync(exe, new[] { "unbind", "--busid=" + busId }, elevate: true, timeoutMs: 60_000, cancellationToken);
    }

    private static bool TryCutState(string rest, string state, out string name)
    {
        name = "";
        if (!rest.EndsWith(state, StringComparison.Ordinal)) return false;
        var cut = rest.Length - state.Length;
        if (cut == 0 || !char.IsWhiteSpace(rest[cut - 1])) return false;
        name = rest[..cut].TrimEnd();
        return name.Length > 0;
    }

    private static async Task<int> RunAsync(string file, IReadOnlyList<string> args, bool elevate, int timeoutMs, CancellationToken cancellationToken)
    {
        if (!elevate || OwOWinDeployer.App.AppInfo.IsAdministrator)
        {
            var result = await Proc.RunAsync(file, args, timeoutSeconds: Math.Max(1, timeoutMs / 1000), ct: cancellationToken);
            return result.ExitCode;
        }

        var start = new ProcessStartInfo
        {
            FileName = file,
            Arguments = string.Join(" ", args.Select(Quote)),
            UseShellExecute = true,
            Verb = "runas",
            WindowStyle = ProcessWindowStyle.Hidden,
        };
        using var process = Process.Start(start) ?? throw new InvalidOperationException("Unable to start " + file + ".");
        using var cancel = cancellationToken.Register(() => { try { process.Kill(entireProcessTree: true); } catch { /* already gone */ } });
        if (!process.WaitForExit(timeoutMs))
        {
            try { process.Kill(entireProcessTree: true); } catch { /* the elevated process may already have exited */ }
            return -1;
        }
        return process.ExitCode;
    }

    private static string Quote(string value) => value.Contains(' ') ? "\"" + value + "\"" : value;
}
