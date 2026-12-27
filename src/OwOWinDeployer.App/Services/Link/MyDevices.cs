using System.Diagnostics;
using System.IO;
using System.Net;
using System.Text.Json;
using System.Text;
using OwOWinDeployer.Core.Util;

namespace OwOWinDeployer.App.Services.Link;

public sealed class MyDevices : IDisposable
{
    private static readonly Lazy<MyDevices> Instance = new(() => new MyDevices(AppPaths.DataRoot, onCreate: hub => { PetFollow.Attach(hub); ListenTogether.Attach(hub); }));
    private sealed record SavedAddress(string Fingerprint, string Address, int Port);
    private readonly string _root, _addressFile;
    private readonly ILinkDiscovery? _discovery;
    private readonly Action<DeviceHub>? _onCreate;
    public static MyDevices Shared => Instance.Value;
    public DeviceHub? Hub { get; private set; }
    internal event Action<DeviceHub>? HubCreated;
    internal event Action? Stopped;

    internal MyDevices(string root, ILinkDiscovery? discovery = null, Action<DeviceHub>? onCreate = null)
    {
        _root = root;
        _discovery = discovery;
        _onCreate = onCreate;
        _addressFile = Path.Combine(root, "devices-address.json");
    }

    private DeviceHub CreateHub()
    {
        var hub = new DeviceHub(_root, ClipConfigStore.Load(_root).DeviceName, _discovery);
        try
        {
            using var file = File.OpenRead(_addressFile);
            if (file.Length <= 1024 && JsonSerializer.Deserialize<SavedAddress>(file) is { } saved
                && LinkIdentity.ValidFingerprint(saved.Fingerprint) && IPAddress.TryParse(saved.Address, out var address))
                hub.RememberTrustedAddress(saved.Fingerprint, address, saved.Port);
        }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException or JsonException) { }
        try { _onCreate?.Invoke(hub); }
        catch { hub.Dispose(); throw; }
        Hub = hub;
        HubCreated?.Invoke(hub);
        return hub;
    }

    internal async Task<(PairResult Result, bool AddressSaved)> PairAddressAsync(IPAddress address, int port, string code)
    {
        if (Hub is not { } hub) return (PairResult.Disabled, true);
        var result = await hub.PairAddressAsync(address, port, code);
        if (result != PairResult.Done || hub.Devices.SingleOrDefault() is not { } peer) return (result, true);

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
        if (Hub?.Unpair(fingerprint) != true) return false;
        try { File.Delete(_addressFile); }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException) { }
        return true;
    }

    public bool Running => Hub is { Port: > 0 };

    // The default stays off, even if a trust list from a previous run exists.
    public void Apply(bool enabled, int port = LinkEdition.TcpPort)
    {
        if (enabled) (Hub ?? CreateHub()).Start(port);
        else if (Hub is { } hub)
        {
            hub.Stop();
            Stopped?.Invoke();
        }
    }

    public void Dispose() => Hub?.Dispose();

    internal static string FirewallScript(string path)
    {
        // PowerShell treats smart quotes as quote delimiters too.
        var escaped = string.Concat(path.Select(c => c is '\'' or '\u2018' or '\u2019' or '\u201A' or '\u201B'
            ? new string(c, 2) : c.ToString()));
        return "$ErrorActionPreference='Stop'; " + $"$program='{escaped}'; "
            + Rule("TCP", LinkEdition.TcpPort) + Rule("UDP", LinkEdition.DiscoveryPort);
    }

    public static async Task<bool> RequestFirewallAsync()
    {
        var path = Environment.ProcessPath;
        if (path == null) return false;
        // Limit inbound rules to this executable and the local subnet on private networks.
        var encoded = Convert.ToBase64String(Encoding.Unicode.GetBytes(FirewallScript(path)));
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
