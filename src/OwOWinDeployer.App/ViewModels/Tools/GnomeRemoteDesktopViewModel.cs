using System.Collections.ObjectModel;
using System.IO;
using System.Windows;
using System.Windows.Threading;
using OwOWinDeployer.App.Services.Net;
using OwOWinDeployer.Core.I18n;

namespace OwOWinDeployer.App.ViewModels.Tools;

public sealed class GnomeRemoteProfileRowViewModel : ObservableObject
{
    public GnomeRemoteProfile Profile { get; }
    public GnomeRemoteProfileRowViewModel(GnomeRemoteProfile profile) => Profile = profile;
    public string Name => Profile.Name;
    public string Endpoint => $"{Profile.Host}:{Profile.Port}";
    public string UserName => Profile.UserName;
    public string TypeText => RemoteType.All.Contains(Profile.Type)
        ? Localizer.T("gnomerdp.type." + Profile.Type) : Localizer.Format("gnomerdp.type.unknown", Profile.Type);
    public string Who => UserName.Length == 0 ? TypeText : $"{TypeText} · {UserName}";
    public string PasswordStatus => Profile.PasswordSaved
        ? Localizer.T("gnomerdp.password.saved") : Localizer.T("gnomerdp.password.prompt");
}

public sealed class ShareableDriveRow : ObservableObject
{
    public ShareableDriveRow(LocalDriveDevice device, bool isChecked)
    {
        Letter = device.Letter;
        Label = device.Label;
        Kind = device.Kind;
        _checked = isChecked;
    }

    public string Letter { get; }
    public string Label { get; }
    public string Kind { get; }
    public string Display => string.IsNullOrWhiteSpace(Label) ? Letter : $"{Letter}  {Label}";
    public string KindText => Localizer.T("gnomerdp.drive." + Kind);
    private bool _checked;
    public bool IsChecked { get => _checked; set { if (Set(ref _checked, value)) Changed?.Invoke(); } }
    public Action? Changed { get; init; }
}

public sealed class ShareableUsbRow : ObservableObject
{
    public ShareableUsbRow(LocalUsbDevice device, bool isChecked, bool showId = true)
    {
        IsInput = device.IsInput;
        _showId = showId;
        InstanceId = device.InstanceId;
        Name = device.Name;
        Kind = device.Kind;
        VidPid = device.VidPid;
        _checked = isChecked;
    }

    public string InstanceId { get; }
    public string Name { get; }
    public string Kind { get; }
    public string VidPid { get; }
    public string KindText => Localizer.T("gnomerdp.usb.kind." + Kind);
    private readonly bool _showId;
    /// <summary>The id only where two devices have the same name.</summary>
    public string Detail => string.IsNullOrWhiteSpace(VidPid) || !_showId ? KindText : $"{KindText}  {VidPid}";
    public bool IsInput { get; }
    private bool _checked;
    public bool IsChecked { get => _checked; set { if (Set(ref _checked, value)) Changed?.Invoke(); } }
    public Action? Changed { get; init; }
}

public sealed class RemoteTypeOption(string key) : ObservableObject
{
    public string Key { get; } = key;
    public string Label => Localizer.T("gnomerdp.type." + Key);
    public override string ToString() => Label;
}

public enum UnsavedChoice { Save, Discard, Cancel }

/// <summary>The Windows credential store, as far as this page uses it.</summary>
internal sealed record RemoteCredentials(Func<string, int, bool> Has, Action<string, int, string, string> Write,
    Action<string, int> Delete, Action<string, int, string> Migrate)
{
    public static readonly RemoteCredentials Windows = new(WindowsCredentialStore.HasGeneric, WindowsCredentialStore.Write,
        WindowsCredentialStore.Delete, (host, port, user) => WindowsCredentialStore.MigrateLegacy(host, port, user));
}

/// <summary>Saved remote desktops. The page owns metadata; the RDP or VNC client owns the session.</summary>
public sealed class GnomeRemoteDesktopViewModel : LocalizedObject
{
    public ObservableCollection<GnomeRemoteProfileRowViewModel> Profiles { get; } = new();
    public ObservableCollection<ShareableDriveRow> Drives { get; } = new();
    public ObservableCollection<ShareableUsbRow> UsbDevices { get; } = new();
    public RelayCommand NewCommand { get; }
    public RelayCommand SaveCommand { get; }
    public RelayCommand DeleteCommand { get; }
    public RelayCommand TestCommand { get; }
    public RelayCommand ConnectCommand { get; }
    public RelayCommand OpenDataCommand { get; }
    public RelayCommand RefreshDevicesCommand { get; }
    public RelayCommand EnableUsbRedirectionCommand { get; }
    public UsbIpGuideViewModel UsbIp { get; } = new();
    public IReadOnlyList<RemoteTypeOption> Types { get; } = RemoteType.All.Select(t => new RemoteTypeOption(t)).ToList();
    public RelayCommand InstallVncCommand { get; }
    /// <summary>Shows the VNC viewer in the install centre.</summary>
    public Action? OpenVncInstall { get; set; }
    public event Action? PasswordCleared;
    public event Action? FieldsRejected;

    private readonly string _file;
    private readonly RemoteCredentials _credentials;
    private readonly Func<string?> _findVnc;
    internal Func<UnsavedChoice> AskUnsaved { get; set; }
    // A dialog cannot be opened while the list is still in the middle of changing its selection.
    internal Action<Action> Later { get; set; } = action => Dispatcher.CurrentDispatcher.BeginInvoke(action);
    private string _baseline = "";

    private GnomeRemoteProfileRowViewModel? _selectedProfile;
    public GnomeRemoteProfileRowViewModel? SelectedProfile
    {
        get => _selectedProfile;
        set
        {
            // The list reports null while a saved row is being replaced.
            if (value == null || ReferenceEquals(value, _selectedProfile)) return;
            if (!IsDirty) { Select(value); return; }
            Later(() =>
            {
                if (MayLeave()) Select(value);
                else OnPropertyChanged(nameof(SelectedProfile));   // the highlight goes back
            });
        }
    }

    private string _type = RemoteType.Gnome;
    public string Type
    {
        get => _type;
        set
        {
            var previous = _type;
            if (string.IsNullOrEmpty(value) || !Set(ref _type, value)) return;
            PortText = RemoteType.FollowPort(PortText, previous, value);
            VncMissing = false;
            ClearErrors();
            TypeChanged();
        }
    }
    public bool IsGnome => Type == RemoteType.Gnome;
    public bool IsRdp => RemoteType.IsRdp(Type);
    public bool IsVnc => Type == RemoteType.Vnc;
    public bool ShowUsbRedirection => Type is RemoteType.Gnome or RemoteType.Windows;
    public bool ShowUsbIp => Type is RemoteType.Gnome or RemoteType.Linux;
    public string TypeNote => Localizer.T("gnomerdp.typeNote." + (RemoteType.All.Contains(Type) ? Type : "unknown"));

    private string _name = "";
    public string Name { get => _name; set { if (Set(ref _name, value)) ClearError("name"); } }
    private string _host = "";
    public string Host { get => _host; set { if (Set(ref _host, value)) ClearError("host"); } }
    private string _portText = "3389";
    public string PortText { get => _portText; set { if (Set(ref _portText, value)) ClearError("port"); } }
    private string _userName = "";
    public string UserName { get => _userName; set { if (Set(ref _userName, value)) ClearError("user"); } }
    private string _password = "";
    public string Password { get => _password; set => Set(ref _password, value); }
    private bool _savePassword = true;
    public bool SavePassword { get => _savePassword; set => Set(ref _savePassword, value); }
    private bool _fullScreen = true;
    public bool FullScreen { get => _fullScreen; set => Set(ref _fullScreen, value); }
    private string _widthText = "1920";
    public string WidthText { get => _widthText; set { if (Set(ref _widthText, value)) ClearError("width"); } }
    private string _heightText = "1080";
    public string HeightText { get => _heightText; set { if (Set(ref _heightText, value)) ClearError("height"); } }

    private readonly HashSet<string> _errors = new();
    private string ErrorText(string field) => _errors.Contains(field) ? Localizer.T("gnomerdp.err." + field) : "";
    public string NameError => ErrorText("name");
    public string HostError => ErrorText("host");
    public string PortError => ErrorText("port");
    public string UserError => ErrorText("user");
    public string SizeError => ErrorText(_errors.Contains("width") ? "width" : "height");

    private bool _vncMissing;
    public bool VncMissing { get => _vncMissing; private set => Set(ref _vncMissing, value); }
    private bool _shareDynamicDrives;
    public bool ShareDynamicDrives { get => _shareDynamicDrives; set { if (Set(ref _shareDynamicDrives, value)) RaiseSummaries(); } }
    private bool _hasDrives;
    public bool HasDrives { get => _hasDrives; private set => Set(ref _hasDrives, value); }
    private bool _hasUsbDevices;
    public bool HasUsbDevices { get => _hasUsbDevices; private set => Set(ref _hasUsbDevices, value); }
    private static string Count(int chosen) => chosen == 0 ? Localizer.T("gnomerdp.chosen.none") : Localizer.Format("gnomerdp.chosen", chosen);
    // Before the page has looked for devices, what the connection was saved with counts.
    public string DrivesSummary => Count((_devicesLoaded ? Drives.Count(d => d.IsChecked) : _savedDrives.Count) + (ShareDynamicDrives ? 1 : 0));
    public string UsbSummary => Count(_devicesLoaded ? UsbDevices.Count(d => d.IsChecked) : _savedUsb.Count);
    private void RaiseSummaries() { OnPropertyChanged(nameof(DrivesSummary)); OnPropertyChanged(nameof(UsbSummary)); }
    private bool _usbRedirectionReady;
    public bool UsbRedirectionReady { get => _usbRedirectionReady; private set => Set(ref _usbRedirectionReady, value); }
    private bool _showUsbNextConnection;
    public bool ShowUsbNextConnection { get => _showUsbNextConnection; private set => Set(ref _showUsbNextConnection, value); }

    private UsbRedirectionPolicy.Mode _usbPolicy = UsbRedirectionPolicy.Mode.Disabled;
    public string UsbPolicyNote => _usbPolicy == UsbRedirectionPolicy.Mode.AdminsOnly
        ? Localizer.T("gnomerdp.usb.policy.admins") : Localizer.T("gnomerdp.usb.policy.off");

    private readonly List<string> _savedDrives = new();
    private readonly List<string> _savedUsb = new();
    private bool _pageOpen;
    private bool _devicesLoaded;
    private int _refreshGeneration;

    private string _note = "";
    /// <summary>How the last action ended; empty while there is nothing to say.</summary>
    public string Note { get => _note; private set => Set(ref _note, value); }
    private bool _busy;
    public bool IsBusy { get => _busy; private set { if (Set(ref _busy, value)) Requery(); } }

    public GnomeRemoteDesktopViewModel() : this(GnomeRemoteDesktopStore.FilePath, RemoteCredentials.Windows, VncClient.Find) { }

    internal GnomeRemoteDesktopViewModel(string file, RemoteCredentials credentials, Func<string?> findVnc)
    {
        _file = file;
        _credentials = credentials;
        _findVnc = findVnc;
        AskUnsaved = AskWithDialog;
        NewCommand = new RelayCommand(_ => { if (MayLeave()) NewProfile(); });
        InstallVncCommand = new RelayCommand(_ => OpenVncInstall?.Invoke());
        SaveCommand = new RelayCommand(_ => SaveCurrent(), _ => !IsBusy);
        DeleteCommand = new RelayCommand(_ => DeleteCurrent(), _ => SelectedProfile != null && !IsBusy);
        TestCommand = new RelayCommand(_ => _ = TestAsync(), _ => !IsBusy);
        ConnectCommand = new RelayCommand(_ => Connect(), _ => !IsBusy && RemoteType.All.Contains(Type));
        OpenDataCommand = new RelayCommand(_ => OpenDataFolder());
        RefreshDevicesCommand = new RelayCommand(_ => RefreshDevices(), _ => !IsBusy);
        EnableUsbRedirectionCommand = new RelayCommand(_ => _ = EnableUsbRedirectionAsync(), _ => !IsBusy && !UsbRedirectionReady);
        LoadProfiles();
        RefreshPolicy();
    }

    protected override void OnCultureChanged()
    {
        base.OnCultureChanged();
        foreach (var row in Profiles) row.RaiseAllPropertiesChanged();
        foreach (var row in Drives) row.RaiseAllPropertiesChanged();
        foreach (var row in UsbDevices) row.RaiseAllPropertiesChanged();
        foreach (var option in Types) option.RaiseAllPropertiesChanged();
        OnPropertyChanged(nameof(UsbPolicyNote));
    }

    /// <summary>Rescan drives and USB devices. Called when the page is shown and from the refresh button.</summary>
    public void OnPageOpened()
    {
        _pageOpen = true;
        RefreshDevices();
        UsbIp.Refresh();
    }

    public void RefreshDevices() => _ = RefreshDevicesAsync();

    private void LoadProfiles()
    {
        foreach (var profile in GnomeRemoteDesktopStore.Read(_file).Profiles.Where(IsSane)) AddRow(profile);
        if (Profiles.Count > 0) Select(Profiles[0]);
        else NewProfile();
    }

    private void AddRow(GnomeRemoteProfile profile) => Profiles.Add(new GnomeRemoteProfileRowViewModel(profile));

    private void Select(GnomeRemoteProfileRowViewModel row)
    {
        _selectedProfile = row;
        OnPropertyChanged(nameof(SelectedProfile));
        OnPropertyChanged(nameof(IsSaved));
        Apply(row.Profile);
        Requery();
    }

    private void NewProfile()
    {
        _selectedProfile = null;
        OnPropertyChanged(nameof(SelectedProfile));
        OnPropertyChanged(nameof(IsSaved));
        Fill(new GnomeRemoteProfile(), savePassword: true);
        Note = "";
        Requery();
    }

    private void Apply(GnomeRemoteProfile profile)
    {
        Fill(profile, profile.PasswordSaved);
        Note = "";
    }

    private void Fill(GnomeRemoteProfile profile, bool savePassword)
    {
        // The stored port is shown as it is, so the type is set without moving the port preset.
        _type = profile.Type;
        TypeChanged();
        Name = profile.Name; Host = profile.Host; PortText = profile.Port.ToString(); UserName = profile.UserName;
        Password = ""; SavePassword = savePassword; FullScreen = profile.FullScreen;
        WidthText = profile.DesktopWidth.ToString(); HeightText = profile.DesktopHeight.ToString();
        ReplaceDeviceSelection(profile.SharedDrives, profile.SharedUsbDevices, profile.ShareDynamicDrives);
        VncMissing = false;
        ClearErrors();
        PasswordCleared?.Invoke();
        _baseline = Snapshot();
    }

    private void TypeChanged()
    {
        foreach (var name in new[] { nameof(Type), nameof(IsGnome), nameof(IsRdp), nameof(IsVnc), nameof(ShowUsbRedirection),
                     nameof(ShowUsbIp), nameof(TypeNote) })
            OnPropertyChanged(name);
        Requery();
    }

    internal bool IsDirty => Snapshot() != _baseline;

    private string Snapshot()
    {
        SyncDeviceSelectionFromUi();
        static string Set(IEnumerable<string> values) => string.Join(";", values.Select(v => v.ToUpperInvariant()).Distinct().Order());
        return string.Join("\n", Type, Name, Host, PortText, UserName, Password, SavePassword, FullScreen, WidthText, HeightText,
            ShareDynamicDrives, Set(_savedDrives), Set(_savedUsb));
    }

    /// <summary>Whether the form may be replaced: unsaved changes are saved or given up first, as the user says.</summary>
    internal bool MayLeave() => !IsDirty || AskUnsaved() switch
    {
        UnsavedChoice.Save => SaveCurrent(),
        UnsavedChoice.Discard => true,
        _ => false,
    };

    private static UnsavedChoice AskWithDialog() => Dialogs.Choose(Localizer.T("gnomerdp.unsaved.body"), Localizer.T("gnomerdp.unsaved.title"),
        MessageBoxImage.Question,
        new DialogChoice(Localizer.T("common.save"), IsDefault: true),
        new DialogChoice(Localizer.T("gnomerdp.unsaved.discard")),
        new DialogChoice(Localizer.T("common.cancel"), IsCancel: true)) switch
    {
        0 => UnsavedChoice.Save,
        1 => UnsavedChoice.Discard,
        _ => UnsavedChoice.Cancel,
    };

    private GnomeRemoteProfile BuildProfile()
    {
        var profile = SelectedProfile?.Profile.Clone() ?? new GnomeRemoteProfile();
        profile.Type = Type;
        profile.Name = Name.Trim();
        profile.Host = Host.Trim();
        profile.Port = Number(PortText);
        profile.UserName = UserName.Trim();
        if (IsRdp) profile.PasswordSaved = SavePassword && (Password.Length > 0 || profile.PasswordSaved);
        profile.FullScreen = FullScreen;
        // A type without a resolution keeps what was saved, whatever is left in the hidden boxes.
        if (IsRdp)
        {
            profile.DesktopWidth = Number(WidthText);
            profile.DesktopHeight = Number(HeightText);
        }
        SyncDeviceSelectionFromUi();
        profile.ShareDynamicDrives = ShareDynamicDrives;
        profile.SharedDrives = _savedDrives.ToList();
        profile.SharedUsbDevices = _savedUsb.ToList();
        return profile;
    }

    private static int Number(string text) => int.TryParse(text.Trim(), out var n) ? n : 0;

    /// <summary>The profile of the form, or null with the wrong fields marked.</summary>
    private GnomeRemoteProfile? Checked()
    {
        var profile = BuildProfile();
        return Mark(GnomeRemoteDesktop.Errors(profile)) ? null : profile;
    }

    private bool Mark(IEnumerable<string> fields)
    {
        _errors.Clear();
        _errors.UnionWith(fields);
        RaiseErrors();
        if (_errors.Count == 0)
        {
            Note = "";
            return false;
        }
        Note = Localizer.T("gnomerdp.invalid");
        FieldsRejected?.Invoke();
        return true;
    }

    private void ClearErrors() { _errors.Clear(); RaiseErrors(); }
    private void ClearError(string field) { if (_errors.Remove(field)) RaiseErrors(); }

    private void RaiseErrors()
    {
        foreach (var name in new[] { nameof(NameError), nameof(HostError), nameof(PortError), nameof(UserError), nameof(SizeError) })
            OnPropertyChanged(name);
    }

    internal bool SaveCurrent()
    {
        if (Checked() is not { } profile) return false;
        try
        {
            if (RemoteType.IsRdp(profile.Type))
            {
                RemovePreviousCredential(profile);
                if (SavePassword && Password.Length > 0)
                    _credentials.Write(profile.Host, profile.Port, profile.UserName, Password);
                else if (SavePassword && !_credentials.Has(profile.Host, profile.Port))
                    _credentials.Migrate(profile.Host, profile.Port, profile.UserName);
                else if (!SavePassword)
                    _credentials.Delete(profile.Host, profile.Port);
                profile.PasswordSaved = SavePassword && _credentials.Has(profile.Host, profile.Port);
            }
            else if (profile.Type == RemoteType.Vnc) ForgetRdpPassword(profile);
            Upsert(profile);
            Bubble.Done(Localizer.Format("gnomerdp.note.saved", profile.Name), "gnomerdp.save");
            return true;
        }
        catch (Exception ex) { Bubble.Failed(Localizer.Format("gnomerdp.error", ex.Message), "gnomerdp.save"); return false; }
    }

    private void Connect()
    {
        if (Checked() is not { } profile) return;
        try
        {
            if (profile.Type == RemoteType.Vnc) { ConnectVnc(profile); return; }
            RemovePreviousCredential(profile);
            var path = GnomeRemoteDesktop.Launch(profile, Password, SavePassword);
            ShowUsbNextConnection = false;
            Upsert(profile);
            Bubble.Done(Localizer.Format("gnomerdp.note.launched", path), "gnomerdp.connect");
            var drives = profile.ShareDynamicDrives ? $"{profile.SharedDrives.Count}+" : profile.SharedDrives.Count.ToString();
            AuditLog.Action($"远程桌面连接启动（{profile.Type}）：{profile.Name} · {profile.Host}:{profile.Port} · 共享硬盘 {drives} · USB {profile.SharedUsbDevices.Count}");
        }
        catch (Exception ex) { Bubble.Failed(Localizer.Format("gnomerdp.error", ex.Message), "gnomerdp.connect"); }
    }

    private void ConnectVnc(GnomeRemoteProfile profile)
    {
        var viewer = _findVnc();
        VncMissing = viewer == null;
        if (viewer == null) { Bubble.Failed(Localizer.T("gnomerdp.vnc.missing"), "gnomerdp.connect"); return; }
        ForgetRdpPassword(profile);
        using (System.Diagnostics.Process.Start(VncClient.StartInfo(viewer, profile))) { }
        Upsert(profile);
        Bubble.Done(Localizer.Format("gnomerdp.note.vnc", profile.Name), "gnomerdp.connect");
        AuditLog.Action($"VNC 连接启动：{profile.Name} · {profile.Host}:{profile.Port}");
    }

    private async Task TestAsync()
    {
        var port = Number(PortText);
        var wrong = new List<string>();
        if (!GnomeRemoteDesktop.IsHost(Host, Type)) wrong.Add("host");
        if (port is < 1 or > 65535) wrong.Add("port");
        if (Mark(wrong)) return;
        var host = Host;
        IsBusy = true; Note = Localizer.T("gnomerdp.note.testing");
        try
        {
            var result = await GnomeRemoteDesktop.TestAsync(host, port);
            Bubble.Tell(result.Ok, result.Ok ? Localizer.Format("gnomerdp.note.testOk", host, port)
                : Localizer.Format("gnomerdp.note.testFail", result.Message), "gnomerdp.test");
        }
        finally { Note = ""; IsBusy = false; }
    }

    private void DeleteCurrent()
    {
        if (SelectedProfile is not { } row) return;
        var profile = row.Profile;
        var rdp = RemoteType.IsRdp(profile.Type);
        if (!Dialogs.ConfirmDanger(Localizer.Format(rdp ? "gnomerdp.delete.confirm" : "gnomerdp.delete.confirm.plain", row.Name),
                Localizer.T("gnomerdp.delete.title"), Localizer.T("common.delete"))) return;
        try
        {
            if (!GnomeRemoteDesktopStore.Save(_file, Profiles.Where(x => x != row).Select(x => x.Profile)))
            {
                Bubble.Failed(Localizer.T("gnomerdp.saveFailed"), "gnomerdp.delete");
                return;
            }
            Profiles.Remove(row);
            NewProfile();
            // A VNC connection to the same host must not take the password of an RDP one with it.
            if (rdp) _credentials.Delete(profile.Host, profile.Port);
            Bubble.Done(Localizer.Format("gnomerdp.note.deleted", profile.Name), "gnomerdp.delete");
        }
        catch (Exception ex) { Bubble.Failed(Localizer.Format("gnomerdp.error", ex.Message), "gnomerdp.delete"); }
    }

    private void Upsert(GnomeRemoteProfile profile)
    {
        var existing = Profiles.FirstOrDefault(x => x.Profile.Id == profile.Id);
        var updated = existing == null ? Profiles.Select(x => x.Profile).Append(profile)
            : Profiles.Select(x => x == existing ? profile : x.Profile);
        if (!GnomeRemoteDesktopStore.Save(_file, updated))
            throw new System.IO.IOException(Localizer.T("gnomerdp.saveFailed"));
        if (existing == null) AddRow(profile);
        else
        {
            var index = Profiles.IndexOf(existing);
            Profiles[index] = new GnomeRemoteProfileRowViewModel(profile);
        }
        _selectedProfile = Profiles.First(x => ReferenceEquals(x.Profile, profile));
        OnPropertyChanged(nameof(SelectedProfile));
        OnPropertyChanged(nameof(IsSaved));
        _baseline = Snapshot();
        Requery();
    }

    private void OpenDataFolder()
    {
        try
        {
            Directory.CreateDirectory(AppPaths.DataRoot);
            System.Diagnostics.Process.Start(new System.Diagnostics.ProcessStartInfo(AppPaths.DataRoot) { UseShellExecute = true });
        }
        catch (Exception ex) { Bubble.Failed(Localizer.Format("gnomerdp.error", ex.Message), "gnomerdp.openFolder"); }
    }

    private void RemovePreviousCredential(GnomeRemoteProfile profile)
    {
        var previous = SelectedProfile?.Profile;
        if (previous == null || !RemoteType.IsRdp(previous.Type) || previous.Host.Equals(profile.Host, StringComparison.OrdinalIgnoreCase) &&
            previous.Port == profile.Port && previous.UserName.Equals(profile.UserName, StringComparison.Ordinal))
            return;
        _credentials.Delete(previous.Host, previous.Port);
        if (Password.Length == 0) profile.PasswordSaved = false;
    }

    private void ForgetRdpPassword(GnomeRemoteProfile profile)
    {
        if (SelectedProfile?.Profile is { PasswordSaved: true } previous && RemoteType.IsRdp(previous.Type))
            _credentials.Delete(previous.Host, previous.Port);
        profile.PasswordSaved = false;
    }

    private void ReplaceDeviceSelection(IEnumerable<string>? drives, IEnumerable<string>? usb, bool dynamicDrives)
    {
        _savedDrives.Clear();
        _savedUsb.Clear();
        if (drives != null) _savedDrives.AddRange(drives.Where(d => !string.IsNullOrWhiteSpace(d)));
        if (usb != null) _savedUsb.AddRange(usb.Where(d => !string.IsNullOrWhiteSpace(d)));
        ShareDynamicDrives = dynamicDrives;
        _devicesLoaded = false;
        RaiseSummaries();
        if (_pageOpen) RefreshDevices();
    }

    private void SyncDeviceSelectionFromUi()
    {
        if (!_devicesLoaded) return;
        var drives = new HashSet<string>(_savedDrives, StringComparer.OrdinalIgnoreCase);
        foreach (var row in Drives)
        {
            if (row.IsChecked) drives.Add(row.Letter);
            else drives.Remove(row.Letter);
        }
        _savedDrives.Clear();
        _savedDrives.AddRange(drives.OrderBy(d => d, StringComparer.OrdinalIgnoreCase));

        var usb = new HashSet<string>(_savedUsb, StringComparer.OrdinalIgnoreCase);
        foreach (var row in UsbDevices)
        {
            if (row.IsChecked) usb.Add(row.InstanceId);
            else usb.Remove(row.InstanceId);
        }
        _savedUsb.Clear();
        _savedUsb.AddRange(usb.OrderBy(d => d, StringComparer.OrdinalIgnoreCase));
    }

    private async Task RefreshDevicesAsync()
    {
        if (_devicesLoaded) SyncDeviceSelectionFromUi();
        var generation = ++_refreshGeneration;
        LocalResourceSnapshot snapshot;
        try { snapshot = await Task.Run(LocalResourceCatalog.Capture); }
        catch { return; }
        if (generation != _refreshGeneration) return;
        // A toggle made while the scan was running still lives on the current rows.
        if (_devicesLoaded) SyncDeviceSelectionFromUi();

        Drives.Clear();
        foreach (var device in snapshot.Drives)
            Drives.Add(new ShareableDriveRow(device, Contains(_savedDrives, device.Letter)) { Changed = RaiseSummaries });
        UsbDevices.Clear();
        foreach (var device in snapshot.UsbDevices)
            UsbDevices.Add(new ShareableUsbRow(device, Contains(_savedUsb, device.InstanceId), snapshot.UsbDevices.Count(d => d.Name == device.Name) > 1) { Changed = RaiseSummaries });
        HasDrives = Drives.Count > 0;
        HasUsbDevices = UsbDevices.Count > 0;
        _devicesLoaded = true;
        RaiseSummaries();
        RefreshPolicy();
    }

    private async Task EnableUsbRedirectionAsync()
    {
        if (!Dialogs.ConfirmDanger(Localizer.T("gnomerdp.usb.enable.confirm"), Localizer.T("gnomerdp.usb.enable.title"), Localizer.T("common.allow"))) return;
        IsBusy = true;
        Note = Localizer.T("gnomerdp.usb.enable.working");
        try
        {
            var code = await Task.Run(UsbRedirectionPolicy.EnableForEveryone);
            RefreshPolicy();
            var ok = code == 0 && UsbRedirectionReady;
            if (ok) ShowUsbNextConnection = true;
            Bubble.Tell(ok, Localizer.T(ok ? "gnomerdp.usb.enable.ok" : "gnomerdp.usb.enable.fail"), "gnomerdp.usb.enable");
        }
        catch (System.ComponentModel.Win32Exception ex) when (ex.NativeErrorCode == 1223)
        { Bubble.Failed(Localizer.T("gnomerdp.usb.enable.fail"), "gnomerdp.usb.enable"); }
        catch (Exception ex) { Bubble.Failed(Localizer.Format("gnomerdp.error", ex.Message), "gnomerdp.usb.enable"); }
        finally { Note = ""; IsBusy = false; }
    }

    private void RefreshPolicy()
    {
        _usbPolicy = UsbRedirectionPolicy.Read();
        UsbRedirectionReady = UsbRedirectionPolicy.IsAvailableForCurrentUser();
        OnPropertyChanged(nameof(UsbPolicyNote));
        Requery();
    }

    private static bool Contains(List<string> values, string candidate)
        => values.Any(value => value.Equals(candidate, StringComparison.OrdinalIgnoreCase));

    // A type this version does not know may not need a host; it is listed all the same, or saving would drop it.
    private static bool IsSane(GnomeRemoteProfile p) => !string.IsNullOrWhiteSpace(p.Id) &&
        (!RemoteType.All.Contains(p.Type) || !string.IsNullOrWhiteSpace(p.Name) && !string.IsNullOrWhiteSpace(p.Host));

    /// <summary>Deleting is offered for what was saved.</summary>
    public bool IsSaved => _selectedProfile != null;

    private static void Requery() => System.Windows.Input.CommandManager.InvalidateRequerySuggested();
}
