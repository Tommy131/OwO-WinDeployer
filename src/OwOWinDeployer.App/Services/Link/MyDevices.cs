using System.Diagnostics;
using System.IO;
using System.Net;
using System.Text.Json;
using System.Text;
using OwOWinDeployer.Core.Util;

namespace OwOWinDeployer.App.Services.Link;

public sealed class MyDevices
{
    private static readonly Lazy<MyDevices> Instance = new(() => new MyDevices(AppPaths.DataRoot));
    private sealed record SavedAddress(string Fingerprint, string Address, int Port);
    private readonly string _addressFile;
    public static MyDevices Shared => Instance.Value;
    public DeviceHub Hub { get; }

    internal MyDevices(string root, ILinkDiscovery? discovery = null)
    {
        Hub = new DeviceHub(root, ClipConfigStore.Load(root).DeviceName, discovery);
        _addressFile = Path.Combine(root, "devices-address.json");
        try
        {
            using var file = File.OpenRead(_addressFile);
            if (file.Length <= 1024 && JsonSerializer.Deserialize<SavedAddress>(file) is { } saved
                && LinkIdentity.ValidFingerprint(saved.Fingerprint) && IPAddress.TryParse(saved.Address, out var address))
                Hub.RememberTrustedAddress(saved.Fingerprint, address, saved.Port);
        }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException or JsonException) { }
    }

    internal async Task<(PairResult Result, bool AddressSaved)> PairAddressAsync(IPAddress address, int port, string code)
    {
        var result = await Hub.PairAddressAsync(address, port, code);
        if (result != PairResult.Done || Hub.Devices.SingleOrDefault() is not { } peer) return (result, true);

        // A manually entered endpoint is a dial hint. The hub still pins every reconnect to the paired certificate.
        try
        {
            LinkState.Write(_addressFile, JsonSerializer.SerializeToUtf8Bytes(new SavedAddress(peer.Fingerprint, address.ToString(), port)));
            return (result, true);
        }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException) { return (result, false); }
    }

    internal bool Unpair(string fingerprint)
    {
        if (!Hub.Unpair(fingerprint)) return false;
        try { File.Delete(_addressFile); }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException) { }
        return true;
    }

    public bool Running => Hub.Port != 0;

    // The default stays off, even if a trust list from a previous run exists.
    public void Apply(bool enabled, int port = LinkEdition.TcpPort)
    {
        if (enabled) Hub.Start(port);
        else Hub.Stop();
    }

    public static async Task<bool> RequestFirewallAsync()
    {
        var path = Environment.ProcessPath;
        if (path == null) return false;
        // Limit inbound rules to this executable and the local subnet on private networks.
        var script = "$ErrorActionPreference='Stop'; " +
            $"$program='{path.Replace("'", "''")}'; " +
            Rule("TCP", LinkEdition.TcpPort) + Rule("UDP", LinkEdition.DiscoveryPort);
        var encoded = Convert.ToBase64String(Encoding.Unicode.GetBytes(script));
        try
        {
            using var process = Process.Start(new ProcessStartInfo(
                Path.Combine(Environment.SystemDirectory, "WindowsPowerShell", "v1.0", "powershell.exe"),
                $"-NoProfile -NonInteractive -WindowStyle Hidden -EncodedCommand {encoded}")
            {
                UseShellExecute = true,
                Verb = "runas",
                WindowStyle = ProcessWindowStyle.Hidden,
            });
            if (process == null) return false;
            await process.WaitForExitAsync();
            return process.ExitCode == 0;
        }
        catch (System.ComponentModel.Win32Exception) { return false; }
    }

    private static string Rule(string protocol, int port)
    {
        var name = $"OwOWinDeployer-MyDevices-{protocol}";
        return $"if (Get-NetFirewallRule -Name '{name}' -ErrorAction SilentlyContinue) {{ " +
               $"Set-NetFirewallRule -Name '{name}' -Program $program -Enabled True -Profile Private -Direction Inbound " +
               $"-Action Allow -RemoteAddress LocalSubnet -Protocol {protocol} -LocalPort {port} }} else {{ " +
               $"New-NetFirewallRule -Name '{name}' -DisplayName 'OwO Win Deployer - My Devices ({protocol})' " +
               $"-Program $program -Profile Private -Direction Inbound -Action Allow -RemoteAddress LocalSubnet " +
               $"-Protocol {protocol} -LocalPort {port} | Out-Null }}; ";
    }
}
