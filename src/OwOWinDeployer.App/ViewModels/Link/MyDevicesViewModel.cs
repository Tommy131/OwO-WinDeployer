using OwOWinDeployer.App.Services.Link.Typing;
using OwOWinDeployer.App.Services.Link.Input;
using System.Diagnostics;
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
    private readonly DispatcherTimer _countdown, _networkTimer;
    private readonly DeviceFirewallState _firewall = new(TimeProvider.System);
    private DeviceNetworkSnapshot _network = DeviceNetworkSnapshot.Empty;
    private bool _visible, _networkReading, _networkRefreshPending, _needsFirewall;
    private long _lastNetworkRead;
    private LinkDevice? _peer;
    private DeviceConnectionStatus _connection;
    private DateTime _statusDay = DateTime.Today;
    private bool? _connectionNotices;
    private bool _busy, _firewallBusy, _manual, _powerToysInstalled;
    private string? _code, _messageKey, _firewallKey, _startKey;
    private string _input = "", _address = "", _port = LinkEdition.TcpPort.ToString();
    private LinkPeer? _selected;

    /// <summary>Features with a switch of their own on this page; each needs a devices.feature.* text.</summary>
    internal static readonly string[] SwitchFeatures = LinkFeatures.Names
        .Where(f => f != TypingMessage.Feature && f is not ("input" or "files" or LinkFeatures.ClipboardFiles)).ToArray();

    public MyDevicesViewModel(MyDevices devices)
    {
        _devices = devices;
        FileTransfers = new(devices);
        Typing = new(devices, () => _peer, AllowTyping);
        Features = SwitchFeatures.Select(feature => new DeviceFeatureViewModel(this, feature)).ToArray();
        FileTransfers.Switch = new(this, "files");
        InputSharing = new(this, devices);
        _countdown = new DispatcherTimer { Interval = TimeSpan.FromSeconds(1) };
        _countdown.Tick += (_, _) => RefreshCode();
        _networkTimer = new DispatcherTimer { Interval = TimeSpan.FromSeconds(1) };
        _networkTimer.Tick += (_, _) =>
        {
            UpdateFirewallVisibility();
            UpdatePeerSong();
            if (TimeProvider.System.GetElapsedTime(_lastNetworkRead) >= TimeSpan.FromSeconds(5))
                _ = RefreshNetworkAsync();
        };
        var connectionTimer = new DispatcherTimer { Interval = TimeSpan.FromSeconds(1) };
        connectionTimer.Tick += (_, _) => RefreshConnection(checkNotices: true);
        if (Application.Current is { } app)
        {
            connectionTimer.Start();
            app.Exit += (_, _) => connectionTimer.Stop();
        }
        TryNowCommand = new RelayCommand(_ => Hub?.ReconnectNow(), _ => Running && HasPair && !IsConnected);
        ShowCodeCommand = new RelayCommand(_ => ShowCode(), _ => CanPair && !_busy && !HasCode);
        CloseCodeCommand = new RelayCommand(_ => Hub?.ClosePairing());
        PairCommand = new RelayCommand(async _ => await PairAsync(), _ => CanPair && !_busy);
        UnpairCommand = new RelayCommand(_ => Unpair(), _ => HasPeer);
        EnableCommand = new RelayCommand(_ => Enabled = true);
        RetryCommand = new RelayCommand(_ => Apply(), _ => CanRetry);
        FirewallCommand = new RelayCommand(async _ => await AllowFirewallAsync(), _ => !_firewallBusy && NeedsFirewall);
        NetworkSettingsCommand = new RelayCommand(_ => OpenNetworkSettings());
        _devices.HubCreated += hub => hub.Changed += OnHubChanged;
        MusicEar.Shared.DanceAvailabilityChanged += OnDanceAvailabilityChanged;
        Refresh();
    }

    private DeviceHub? Hub => _devices.Hub;
    internal event Action<string>? ConnectionNotice;
    public RelayCommand TryNowCommand { get; }
    public RelayCommand ShowCodeCommand { get; }
    public RelayCommand CloseCodeCommand { get; }
    public RelayCommand PairCommand { get; }
    public RelayCommand UnpairCommand { get; }
    public RelayCommand EnableCommand { get; }
    public RelayCommand RetryCommand { get; }
    public RelayCommand FirewallCommand { get; }
    public RelayCommand NetworkSettingsCommand { get; }
    public RelayCommand? OpenClipboardCommand { get; set; }
    public RelayCommand? InstallPowerToysCommand { get; set; }
    public InputShareViewModel InputSharing { get; }
    internal LinkDevice? PairedPeer => _peer;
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
    public bool ShowFileTransfers => HasPeer || Hub?.FileTransfers?.Jobs.Any(j => j.Finished != null) == true;
    public string PeerName => _peer?.Name is { Length: > 0 } name ? name : Localizer.T("devices.unnamed");
    public bool HasPair => _connection.State != DeviceConnectionState.NotPaired;
    public bool IsConnected => _connection.State == DeviceConnectionState.Connected;
    public bool IsOffline => _connection.State == DeviceConnectionState.Offline;
    public string ConnectionGlyph => _connection.State switch
    {
        DeviceConnectionState.Connected => "\uE73E",
        DeviceConnectionState.Reconnecting => "\uE777",
        DeviceConnectionState.Offline => "\uE711",
        _ => "\uE772",
    };
    public string ConnectionName => string.IsNullOrWhiteSpace(_connection.Name) ? Localizer.T("devices.unnamed") : _connection.Name;
    public string ConnectionStateText => Localizer.T(_connection.State switch
    {
        DeviceConnectionState.Connected => "devices.online",
        DeviceConnectionState.Reconnecting => "devices.reconnecting",
        DeviceConnectionState.Offline => "devices.offline",
        _ => "devices.notPaired",
    });
    public string ConnectionText => _connection.State switch
    {
        DeviceConnectionState.Reconnecting => Localizer.Format("devices.reconnectSeconds", _connection.Seconds),
        DeviceConnectionState.Offline when _connection.LastSeen is { } seen => seen.Date == _statusDay
            ? Localizer.Format("devices.lastSeenToday", seen)
            : Localizer.Format("devices.lastSeenDate", seen),
        _ => ConnectionStateText,
    };
    public string ConnectionSummary => HasPair ? Localizer.Format("devices.connectionSummary", ConnectionName, ConnectionText) : "";

    public bool ConnectionNotices
    {
        get => _connectionNotices ??= SettingsStore.Load().MyDevicesConnectionNotices;
        set
        {
            if (ConnectionNotices == value) return;
            var settings = SettingsStore.Load();
            settings.MyDevicesConnectionNotices = value;
            SettingsStore.Save(settings);
            _connectionNotices = value;
            if (!value) Hub?.TakeNotice(false, false);
            OnPropertyChanged(nameof(ConnectionNotices));
        }
    }

    private void RefreshConnection(bool checkNotices = false)
    {
        var next = Hub?.Connection ?? default;
        var today = DateTime.Today;
        if (next != _connection || next.LastSeen != null && today != _statusDay)
        {
            (_connection, _statusDay) = (next, today);
            OnPropertyChanged(nameof(ConnectionSummary));
            OnPropertyChanged(nameof(HasPair));
            OnPropertyChanged(nameof(IsConnected));
            OnPropertyChanged(nameof(IsOffline));
            OnPropertyChanged(nameof(ConnectionName));
            OnPropertyChanged(nameof(ConnectionStateText));
            OnPropertyChanged(nameof(ConnectionGlyph));
            OnPropertyChanged(nameof(ConnectionText));
            CommandManager.InvalidateRequerySuggested();
        }
        if (checkNotices && Hub?.TakeNotice(ConnectionNotices, UserPresence.MayDisturb) is { } notice)
            ConnectionNotice?.Invoke(Localizer.Format(notice == DeviceConnectionNotice.Lost ? "devices.noticeLost" : "devices.noticeReturned", ConnectionName));
    }
    public string Capacity => Localizer.Format("devices.capacity", LinkEdition.MaxDevices);
    public TypingCardViewModel Typing { get; }
    public IReadOnlyList<DeviceFeatureViewModel> Features { get; }
    public Files.FileTransfersViewModel FileTransfers { get; }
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
    public string LocalAddresses => string.Join(Environment.NewLine, _network.Addresses);
    public bool HasPublicNetwork => _network.HasPublic;

    private string _peerSong = "";
    /// <summary>What the other computer plays, while the pet here dances to it.</summary>
    public string PeerSong { get => _peerSong; private set { if (_peerSong == value) return; _peerSong = value; OnPropertyChanged(); } }
    private void UpdatePeerSong() => PeerSong = MusicEar.Shared.Playback.RemoteText ?? "";

    public void ShowPage()
    {
        if (_visible) return;
        _visible = true;
        NetworkChange.NetworkAddressChanged += OnNetworkChanged;
        _networkTimer.Start();
        InputSharing.ShowPage();
        UpdatePeerSong();
        Refresh();
        _ = RefreshNetworkAsync();
    }

    public void HidePage()
    {
        if (!_visible) return;
        _visible = false;
        NetworkChange.NetworkAddressChanged -= OnNetworkChanged;
        _networkTimer.Stop();
        InputSharing.HidePage();
    }

    private void OnNetworkChanged(object? sender, EventArgs e)
        => _networkTimer.Dispatcher.InvokeAsync(() => _ = RefreshNetworkAsync());

    private async Task RefreshNetworkAsync()
    {
        if (!_visible) return;
        if (_networkReading) { _networkRefreshPending = true; return; }
        _networkReading = true;
        try
        {
            do
            {
                _networkRefreshPending = false;
                _lastNetworkRead = TimeProvider.System.GetTimestamp();
                var snapshot = await Task.Run(DeviceNetworkSnapshot.Read);
                if (!_visible) return;
                _network = snapshot;
                OnPropertyChanged(nameof(LocalAddresses));
                OnPropertyChanged(nameof(HasPublicNetwork));
            } while (_networkRefreshPending);
        }
        finally { _networkReading = false; }
    }

    private void OpenNetworkSettings()
    {
        try { Process.Start(new ProcessStartInfo("ms-settings:network-status") { UseShellExecute = true })?.Dispose(); }
        catch (System.ComponentModel.Win32Exception)
        {
            _firewallKey = "devices.networkSettingsFailed";
            OnPropertyChanged(nameof(FirewallMessage));
            OnPropertyChanged(nameof(HasFirewallMessage));
        }
    }

    public string Message => _messageKey == null ? "" : Localizer.T(_messageKey);
    public string StartMessage => _startKey == null ? "" : Localizer.Format(_startKey, LinkEdition.TcpPort);
    public bool NeedsFirewall => _needsFirewall;

    private void UpdateFirewallVisibility()
    {
        if (!Set(ref _needsFirewall, _firewall.Update(Running, _peer), nameof(NeedsFirewall))) return;
        CommandManager.InvalidateRequerySuggested();
    }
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
        RefreshConnection();
        UpdateFirewallVisibility();
        var next = Hub?.Discovered ?? [];
        var selected = Selected?.Fingerprint;
        if (!Candidates.SequenceEqual(next))
        {
            Candidates.Clear();
            foreach (var peer in next) Candidates.Add(peer);
            Selected = Candidates.FirstOrDefault(p => p.Fingerprint == selected) ?? Candidates.FirstOrDefault();
        }
        Typing.RaiseAllPropertiesChanged();
        foreach (var feature in Features.Append(FileTransfers.Switch!)) feature.RaiseAllPropertiesChanged();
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

    private void OnDanceAvailabilityChanged()
    {
        Typing.RaiseAllPropertiesChanged();
        foreach (var feature in Features.Append(FileTransfers.Switch!)) feature.RaiseAllPropertiesChanged();
    }

    internal bool ShowDanceHint(string feature)
        => feature == "music" && _peer?.Active.Contains(feature) == true && !MusicEar.Shared.CanDance;

    internal string RemoteConsent(string feature, bool alwaysShowRemote = false) => Localizer.T(ConsentKey(alwaysShowRemote || IsAllowed(feature),
        _peer?.Online == true ? _peer.RemoteAllowed.Contains(feature) : null));

    /// <summary>The status at the top says already that the other computer is offline.</summary>
    internal bool ShowConsent(string feature) => _peer?.Online == true || !IsAllowed(feature);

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

    internal void AllowInput(bool allowed)
    {
        if (_peer is not { } peer || allowed == IsAllowed(InputShare.Feature)) return;
        try
        {
            if (allowed && !InputShareViewModel.ConfirmOnce(SettingsStore.Load(), peer.Fingerprint, () => Dialogs.Choose(
                    Localizer.T("input.consent") + "\n\n" + Localizer.T("input.limit"),
                    Localizer.T("input.title"), MessageBoxImage.Warning,
                    new DialogChoice(Localizer.T("input.allowAction"), IsPrimary: true),
                    new DialogChoice(Localizer.T("common.cancel"), IsDefault: true, IsCancel: true)) == 0,
                    x => SettingsStore.Save(x))) return;
            if (_peer?.PairingInstance == peer.PairingInstance) Allow(InputShare.Feature, allowed);
        }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException)
        {
            SetMessage("devices.saveFailed");
        }
        finally
        {
            // Re-read the switch after its two-way binding has finished updating the source.
            _networkTimer.Dispatcher.InvokeAsync(InputSharing.RaiseAllPropertiesChanged);
        }
    }

    private void AllowTyping(bool allowed)
    {
        if (_peer is not { } peer) return;
        var confirmed = allowed && !peer.TypingConsent;
        if (confirmed && Dialogs.Choose(Localizer.Format("typingShare.consent", PeerName), Localizer.T("typingShare.title"),
                MessageBoxImage.Warning, new DialogChoice(Localizer.T("typingShare.allow")),
                new DialogChoice(Localizer.T("common.cancel"), IsDefault: true, IsCancel: true)) != 0) return;
        ChangeTrust(() => Hub?.AllowTyping(peer.Fingerprint, allowed, confirmed, peer.PairingInstance) == true);
        Refresh();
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
        Typing.RaiseAllPropertiesChanged();
        foreach (var feature in Features.Append(FileTransfers.Switch!)) feature.RaiseAllPropertiesChanged();
    }
}

public sealed class DeviceFeatureViewModel(MyDevicesViewModel owner, string feature) : ObservableObject
{
    public bool IsClipboard => feature == ClipSyncManager.Feature;
    public bool IsMusic => feature == "music";
    public string Label => Localizer.T($"devices.feature.{feature}");
    public bool Allowed { get => owner.IsAllowed(feature); set => owner.Allow(feature, value); }
    public string RemoteConsent => owner.RemoteConsent(feature);
    public bool ShowConsent => owner.ShowConsent(feature);
    public bool ShowDanceHint => owner.ShowDanceHint(feature);
}
