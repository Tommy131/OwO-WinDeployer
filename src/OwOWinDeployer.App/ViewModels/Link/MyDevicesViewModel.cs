using System.Collections.ObjectModel;
using System.IO;
using System.Net;
using System.Net.NetworkInformation;
using System.Net.Sockets;
using System.Windows;
using System.Windows.Input;
using System.Windows.Threading;
using OwOWinDeployer.Core.I18n;

namespace OwOWinDeployer.App.ViewModels.Link;

public sealed class MyDevicesViewModel : LocalizedObject
{
    private readonly MyDevices _devices;
    private readonly DispatcherTimer _countdown;
    private LinkDevice? _peer;
    private bool _busy, _firewallBusy, _manual, _powerToysInstalled;
    private string? _code, _messageKey, _firewallKey, _startKey;
    private string _input = "", _address = "", _port = LinkEdition.TcpPort.ToString();
    private LinkPeer? _selected;

    public MyDevicesViewModel(MyDevices devices)
    {
        _devices = devices;
        Features = LinkFeatures.Names.Select(feature => new DeviceFeatureViewModel(this, feature)).ToArray();
        _countdown = new DispatcherTimer { Interval = TimeSpan.FromSeconds(1) };
        _countdown.Tick += (_, _) => RefreshCode();
        ShowCodeCommand = new RelayCommand(_ => ShowCode(), _ => CanPair && !_busy && !HasCode);
        CloseCodeCommand = new RelayCommand(_ => Hub?.ClosePairing());
        PairCommand = new RelayCommand(async _ => await PairAsync(), _ => CanPair && !_busy);
        UnpairCommand = new RelayCommand(_ => Unpair(), _ => HasPeer);
        RetryCommand = new RelayCommand(_ => Apply(), _ => CanRetry);
        FirewallCommand = new RelayCommand(async _ => await AllowFirewallAsync(), _ => !_firewallBusy);
        _devices.HubCreated += hub => hub.Changed += OnHubChanged;
        Refresh();
    }

    private DeviceHub? Hub => _devices.Hub;
    public RelayCommand ShowCodeCommand { get; }
    public RelayCommand CloseCodeCommand { get; }
    public RelayCommand PairCommand { get; }
    public RelayCommand UnpairCommand { get; }
    public RelayCommand RetryCommand { get; }
    public RelayCommand FirewallCommand { get; }
    public RelayCommand? OpenClipboardCommand { get; set; }
    public RelayCommand? InstallPowerToysCommand { get; set; }
    public bool PowerToysInstalled { get => _powerToysInstalled; set => Set(ref _powerToysInstalled, value); }

    public bool Enabled
    {
        get => SettingsStore.Load().MyDevicesEnabled;
        set
        {
            var settings = SettingsStore.Load();
            if (settings.MyDevicesEnabled == value) return;
            settings.MyDevicesEnabled = value;
            SettingsStore.Save(settings);
            Apply();
            OnPropertyChanged(nameof(Enabled));
        }
    }

    public bool Running => _devices.Running;
    public bool CanRetry => Enabled && !Running;
    public bool CanPair => Running && !HasPeer;
    public bool HasPeer => _peer != null;
    public string PeerName => _peer?.Name is { Length: > 0 } name ? name : Localizer.T("devices.unnamed");
    public string PeerStatus => Localizer.T(_peer?.Online == true ? "devices.online" : "devices.offline");
    public string Capacity => Localizer.Format("devices.capacity", LinkEdition.MaxDevices);
    public IReadOnlyList<DeviceFeatureViewModel> Features { get; }
    public ObservableCollection<LinkPeer> Candidates { get; } = new();
    public bool HasCandidates => Candidates.Count > 0;
    public LinkPeer? Selected { get => _selected; set => Set(ref _selected, value); }
    public bool Manual { get => _manual; set => Set(ref _manual, value); }
    public string Address { get => _address; set => Set(ref _address, value); }
    public string Port { get => _port; set => Set(ref _port, value); }
    public string Input { get => _input; set => Set(ref _input, value); }
    public bool Busy => _busy;
    public string? Code => _code;
    public bool HasCode => _code != null;
    public string Remaining => Localizer.Format("devices.remaining", (int)Math.Ceiling((Hub?.PairingRemaining ?? TimeSpan.Zero).TotalSeconds));
    public string LocalAddresses => string.Join(Environment.NewLine, ToType(Adapters()));

    /// <summary>The addresses worth typing at the other computer. Adapters of virtual machines have no gateway; the port
    /// is the one the other computer already suggests.</summary>
    internal static IEnumerable<string> ToType(IReadOnlyCollection<(string Ip, bool HasGateway)> adapters)
        => (adapters.Any(a => a.HasGateway) ? adapters.Where(a => a.HasGateway) : adapters).Select(a => a.Ip).Distinct();

    private static List<(string, bool)> Adapters()
    {
        try
        {
            return NetworkInterface.GetAllNetworkInterfaces()
                .Where(n => n.OperationalStatus == OperationalStatus.Up && n.NetworkInterfaceType != NetworkInterfaceType.Loopback)
                .Select(n => n.GetIPProperties())
                .SelectMany(p => p.UnicastAddresses.Where(a => a.Address.AddressFamily == AddressFamily.InterNetwork)
                    .Select(a => (a.Address.ToString(), p.GatewayAddresses.Any(g => g.Address.AddressFamily == AddressFamily.InterNetwork && !g.Address.Equals(IPAddress.Any)))))
                .ToList();
        }
        catch (NetworkInformationException) { return new(); }
    }
    public string Message => _messageKey == null ? "" : Localizer.T(_messageKey);
    public string StartMessage => _startKey == null ? "" : Localizer.Format(_startKey, LinkEdition.TcpPort);
    /// <summary>Two computers that are connected have nothing to open.</summary>
    public bool NeedsFirewall => Running && _peer?.Online != true;
    public bool HasFirewallMessage => _firewallKey != null;
    public string FirewallMessage => _firewallKey == null ? "" : Localizer.T(_firewallKey);

    public void Apply()
    {
        _startKey = null;
        try { _devices.Apply(Enabled); }
        catch (SocketException) { _startKey = "devices.startFailed"; }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException or System.Security.Cryptography.CryptographicException)
        {
            _startKey = "devices.identityUnavailable";
        }
        Refresh();
    }

    private void OnHubChanged()
    {
        // Discovery and permission updates can arrive while a control is editing a value.
        Application.Current?.Dispatcher.InvokeAsync(Refresh);
    }

    public void Refresh()
    {
        _peer = Hub?.Devices.FirstOrDefault();
        var next = Hub?.Discovered ?? [];
        var selected = Selected?.Fingerprint;
        if (!Candidates.SequenceEqual(next))
        {
            Candidates.Clear();
            foreach (var peer in next) Candidates.Add(peer);
            Selected = Candidates.FirstOrDefault(p => p.Fingerprint == selected) ?? Candidates.FirstOrDefault();
        }
        foreach (var feature in Features) feature.RaiseAllPropertiesChanged();
        RefreshCode();
        RaiseAllPropertiesChanged();
        CommandManager.InvalidateRequerySuggested();
    }

    private void ShowCode()
    {
        try
        {
            _code = Hub?.OpenPairing();
            SetMessage(null);
            _countdown.Start();
            RefreshCode();
        }
        catch (InvalidOperationException) { SetMessage("devices.pairUnavailable"); }
        RaiseAllPropertiesChanged();
    }

    private void RefreshCode()
    {
        if (_code == null) return;
        var state = Hub?.PairingState;
        if (state == PairingStatus.Open)
        {
            OnPropertyChanged(nameof(Remaining));
            return;
        }
        _code = null;
        _countdown.Stop();
        OnPropertyChanged(nameof(Code));
        OnPropertyChanged(nameof(HasCode));
        SetMessage(state switch
        {
            PairingStatus.Done => "devices.paired",
            PairingStatus.Expired => "devices.expired",
            PairingStatus.TooManyAttempts => "devices.tooManyAttempts",
            _ => null,
        });
        CommandManager.InvalidateRequerySuggested();
    }

    private async Task PairAsync()
    {
        if (Input.Trim() is not { Length: 6 } code || !code.All(char.IsAsciiDigit))
        {
            SetMessage("devices.invalidCode");
            return;
        }
        if (!Manual && Selected == null) { SetMessage("devices.selectDevice"); return; }
        IPAddress? ip = null;
        int port = 0;
        if (Manual && (!IPAddress.TryParse(Address.Trim(), out ip) || ip.AddressFamily != AddressFamily.InterNetwork
                       || !int.TryParse(Port.Trim(), out port) || port is < 1 or > 65535))
        {
            SetMessage("devices.invalidAddress");
            return;
        }

        if (ip != null && IsThisComputer(ip.ToString(), PeerDiscovery.LocalIPv4Interfaces(null).Select(nic => nic.Ip.ToString())))
        {
            SetMessage("devices.self");
            return;
        }

        if (Hub is not { } hub) return;
        _busy = true;
        SetMessage(null);
        OnPropertyChanged(nameof(Busy));
        CommandManager.InvalidateRequerySuggested();
        try
        {
            var (result, addressSaved) = ip != null ? await _devices.PairAddressAsync(ip, port, code)
                : (await hub.PairWithResultAsync(Selected!, code), true);
            if (result == PairResult.Done) Input = "";
            SetMessage(result switch
            {
                PairResult.Done => addressSaved ? "devices.paired" : "devices.addressNotSaved",
                PairResult.Capacity => "devices.pairCapacity",
                PairResult.Disabled => "devices.pairUnavailable",
                PairResult.Busy => "devices.pairBusy",
                PairResult.Invalid => "devices.invalidAddress",
                PairResult.Unreachable => "devices.unreachable",
                PairResult.RemoteUnavailable => "devices.remoteUnavailable",
                PairResult.CodeRejected => "devices.codeRejected",
                PairResult.SaveFailed => "devices.saveFailed",
                PairResult.Self => "devices.self",
                _ => "devices.interrupted",
            });
        }
        finally
        {
            _busy = false;
            Refresh();
        }
    }

    internal static bool IsThisComputer(string ip, IEnumerable<string> localAddresses)
        => IPAddress.TryParse(ip, out var address)
            && (IPAddress.IsLoopback(address) || address.Equals(IPAddress.Any) || localAddresses.Contains(address.ToString()));

    private void SetMessage(string? key)
    {
        _messageKey = key;
        OnPropertyChanged(nameof(Message));
    }

    private void Unpair()
    {
        if (_peer is not { } peer || !Dialogs.ConfirmDanger(Localizer.Format("devices.confirmUnpair", PeerName),
                Localizer.T("devices.title"), Localizer.T("devices.unpair"))) return;
        ChangeTrust(() => _devices.Unpair(peer.Fingerprint));
        Refresh();
    }

    internal bool IsAllowed(string feature) => _peer?.Allowed.Contains(feature) == true;

    internal string RemoteConsent(string feature) => Localizer.T(ConsentKey(IsAllowed(feature),
        _peer?.Online == true ? _peer.RemoteAllowed.Contains(feature) : null));

    internal static string ConsentKey(bool local, bool? remote) => !local ? "devices.consentOff" : remote switch
    {
        true => "devices.consentYes",
        false => "devices.consentNo",
        null => "devices.consentUnknown",
    };

    internal void Allow(string feature, bool allowed)
    {
        if (_peer is { } peer && allowed != IsAllowed(feature))
        {
            ChangeTrust(() => Hub?.Allow(peer.Fingerprint, feature, allowed) == true);
            Refresh();
        }
    }

    private void ChangeTrust(Func<bool> change)
    {
        try { SetMessage(change() ? null : "devices.deviceGone"); }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException) { SetMessage("devices.saveFailed"); }
    }

    private async Task AllowFirewallAsync()
    {
        if (!Dialogs.ConfirmDanger(Localizer.T("devices.firewallConfirm"), Localizer.T("devices.title"),
                Localizer.T("devices.firewall"))) return;
        _firewallBusy = true;
        CommandManager.InvalidateRequerySuggested();
        try { _firewallKey = await MyDevices.RequestFirewallAsync() ? "devices.firewallDone" : "devices.firewallFailed"; }
        finally
        {
            _firewallBusy = false;
            OnPropertyChanged(nameof(FirewallMessage));
            OnPropertyChanged(nameof(HasFirewallMessage));
            CommandManager.InvalidateRequerySuggested();
        }
    }

    protected override void OnCultureChanged()
    {
        base.OnCultureChanged();
        foreach (var feature in Features) feature.RaiseAllPropertiesChanged();
    }
}

public sealed class DeviceFeatureViewModel(MyDevicesViewModel owner, string feature) : ObservableObject
{
    public string Label => Localizer.T($"devices.feature.{feature}");
    public bool Allowed { get => owner.IsAllowed(feature); set => owner.Allow(feature, value); }
    public string RemoteConsent => owner.RemoteConsent(feature);
}
