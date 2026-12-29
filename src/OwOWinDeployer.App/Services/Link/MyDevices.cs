using System.Diagnostics;
using System.IO;
using System.Net;
using System.Net.NetworkInformation;
using Microsoft.Win32;
using System.Text.Json;
using System.Text;
using OwOWinDeployer.Core.Util;
using OwOWinDeployer.App.Services.Link.Input;
using OwOWinDeployer.App.Views.Link;
using System.Windows;

namespace OwOWinDeployer.App.Services.Link;

public sealed class MyDevices : IDisposable
{
    private static readonly Lazy<MyDevices> Instance = new(() => new MyDevices(AppPaths.DataRoot, onCreate: hub =>
    {
        ListenTogether.Attach(hub);
        var files = hub.EnableFileTransfers(Files.FilePaths.DefaultFolder());
        files.Received += Files.FileTransferActions.NotifyReceipt;
    }, windowsInput: true, watchNetwork: true, profile: () => UserProfile.Store));
    private sealed record SavedAddress(string Fingerprint, string Address, int Port);
    private readonly string _root, _addressFile;
    private readonly ILinkDiscovery? _discovery;
    private readonly Action<DeviceHub>? _onCreate;
    private readonly Func<ProfileStore>? _profile;
    private readonly bool _windowsInput;
    private InputBadge? _inputBadge;
    private ProfileSync? _profileSync;
    private readonly bool _watchNetwork;
    public static MyDevices Shared => Instance.Value;
    public DeviceHub? Hub { get; private set; }
    internal InputController? Input { get; private set; }
    internal event Action<DeviceHub>? HubCreated;
    internal event Action? Stopped;
    internal Action? CopyTyping { get; set; }
    internal Func<bool>? CanCopyTyping { get; set; }
    internal Action? ToggleTypingPause { get; set; }
    internal Func<bool>? TypingPaused { get; set; }
    internal event Action? TypingPauseChanged;
    internal void NotifyTypingPause() => TypingPauseChanged?.Invoke();

    internal MyDevices(string root, ILinkDiscovery? discovery = null, Action<DeviceHub>? onCreate = null, bool windowsInput = false,
        bool watchNetwork = false, Func<ProfileStore>? profile = null)
    {
        _root = root;
        _watchNetwork = watchNetwork;
        _discovery = discovery;
        _onCreate = onCreate;
        _profile = profile;
        _windowsInput = windowsInput;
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
        try
        {
            _onCreate?.Invoke(hub);
            if (_windowsInput && Application.Current?.Dispatcher is { } dispatcher)
            {
                var platform = new WindowsInput(shared: true);
                var input = new InputController(hub, platform, TimeProvider.System, _root,
                    action => dispatcher.BeginInvoke(action), InputShare.Carry, shared: true) { Log = AuditLog.App };
                Input = input;
                platform.ObserveSession(input);
                var carry = new PetCarryAdapter(InputShare.Carry, action => dispatcher.BeginInvoke(action), input.CancelCarry);
                PetFollow.Attach(hub, () => PetCarryAdapter.Side(input.ActiveEdge), () => InputShare.KeysGoToPeer, carry);
                _inputBadge = new();
                Input.StatusChanged += InputShare.Publish;
                Input.StatusChanged += _inputBadge.Update;
            }
            if (_profile != null) _profileSync = new(hub, _profile());
        }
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
        if (enabled)
        {
            if (Running) return;
            (Hub ?? CreateHub()).Start(port);
            if (_watchNetwork)
            {
                NetworkChange.NetworkAddressChanged += OnNetworkChanged;
                SystemEvents.PowerModeChanged += OnPowerChanged;
            }
        }
        else if (Hub is { } hub)
        {
            StopWatchingNetwork();
            hub.Stop();
            Stopped?.Invoke();
        }
    }

    private void OnNetworkChanged(object? sender, EventArgs e) => Hub?.ReconnectNow(checkConnection: true);

    private void OnPowerChanged(object sender, PowerModeChangedEventArgs e)
    {
        if (e.Mode == PowerModes.Resume) Hub?.ReconnectNow(checkConnection: true);
    }

    private void StopWatchingNetwork()
    {
        if (!_watchNetwork) return;
        NetworkChange.NetworkAddressChanged -= OnNetworkChanged;
        SystemEvents.PowerModeChanged -= OnPowerChanged;
    }

    public void Dispose()
    {
        StopWatchingNetwork();
        if (Input is { } input)
        {
            if (_inputBadge is { } badge) input.StatusChanged -= badge.Update;
            input.Dispose();
            Input = null;
        }
        _inputBadge?.Dispose();
        _inputBadge = null;
        _profileSync?.Dispose();
        _profileSync = null;
        Hub?.Dispose();
    }

    internal static string FirewallScript(string path)
    {
        // PowerShell treats smart quotes as quote delimiters too.
        var escaped = string.Concat(path.Select(c => c is '\'' or '\u2018' or '\u2019' or '\u201A' or '\u201B'
            ? new string(c, 2) : c.ToString()));
        return "$ErrorActionPreference='Stop'; " + $"$program='{escaped}'; " + $$"""
            $program = [IO.Path]::GetFullPath($program)
            function Test-ThisProgram($rule) {
                $filter = Get-NetFirewallApplicationFilter -AssociatedNetFirewallRule $rule
                $candidate = [Environment]::ExpandEnvironmentVariables([string]$filter.Program)
                if (![IO.Path]::IsPathRooted($candidate)) { return $false }
                try { $candidate = [IO.Path]::GetFullPath($candidate) }
                catch { return $false }
                return [string]::Equals($program, $candidate, [StringComparison]::OrdinalIgnoreCase)
            }

            function Find-ProgramBlocks($rules) {
                $rules | Where-Object {
                    $_.Direction -eq 'Inbound' -and $_.Action -eq 'Block' -and
                        $_.Enabled -eq 'True' -and (Test-ThisProgram $_)
                }
            }

            function Set-DeviceRule($name, $protocol, $port) {
                $rule = $localRules | Where-Object Name -eq $name
                if ($rule) {
                    if (@($rule).Count -ne 1 -or !(Test-ThisProgram $rule)) { throw 'Firewall rule name conflict' }
                    Set-NetFirewallRule -InputObject $rule -Program $program -Enabled True -Profile Private -Direction Inbound `
                        -Action Allow -RemoteAddress LocalSubnet -Protocol $protocol -LocalPort $port | Out-Null
                } else {
                    New-NetFirewallRule -PolicyStore PersistentStore -Name $name -DisplayName "OwO Win Deployer - My Devices ($protocol)" `
                        -Program $program -Profile Private -Direction Inbound -Enabled True -Action Allow `
                        -RemoteAddress LocalSubnet -Protocol $protocol -LocalPort $port | Out-Null
                }
            }

            function Test-DeviceRule($name, $protocol, $number, $port) {
                $rule = $activeRules | Where-Object Name -eq $name
                if (@($rule).Count -ne 1 -or !$rule -or $rule.Enabled -ne 'True' -or $rule.Direction -ne 'Inbound' -or
                    $rule.Action -ne 'Allow' -or $rule.Profile -ne 'Private' -or !(Test-ThisProgram $rule)) { return $false }
                $ports = Get-NetFirewallPortFilter -AssociatedNetFirewallRule $rule
                $addresses = Get-NetFirewallAddressFilter -AssociatedNetFirewallRule $rule
                return ($ports.Protocol -in @($protocol, $number)) -and
                    (($ports.LocalPort -join ',') -eq [string]$port) -and (($addresses.RemoteAddress -join ',') -eq 'LocalSubnet')
            }

            $localRules = @(Get-NetFirewallRule -PolicyStore PersistentStore)
            Set-DeviceRule 'OwOWinDeployer-MyDevices-TCP' TCP {{LinkEdition.TcpPort}}
            Set-DeviceRule 'OwOWinDeployer-MyDevices-UDP' UDP {{LinkEdition.DiscoveryPort}}
            foreach ($rule in (Find-ProgramBlocks (Get-NetFirewallRule -PolicyStore PersistentStore))) {
                Disable-NetFirewallRule -InputObject $rule | Out-Null
            }

            $activeRules = @(Get-NetFirewallRule -PolicyStore ActiveStore)
            if ((Find-ProgramBlocks $activeRules) -or
                !(Test-DeviceRule 'OwOWinDeployer-MyDevices-TCP' TCP 6 {{LinkEdition.TcpPort}}) -or
                !(Test-DeviceRule 'OwOWinDeployer-MyDevices-UDP' UDP 17 {{LinkEdition.DiscoveryPort}})) {
                throw 'Private firewall rules are not effective'
            }
            exit 0
            """;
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
}
