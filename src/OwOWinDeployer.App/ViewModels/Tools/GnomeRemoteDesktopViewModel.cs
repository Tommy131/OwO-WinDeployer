using System.Collections.ObjectModel;
using System.IO;
using System.Windows;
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
    public bool IsChecked { get => _checked; set => Set(ref _checked, value); }
}

public sealed class ShareableUsbRow : ObservableObject
{
    public ShareableUsbRow(LocalUsbDevice device, bool isChecked)
    {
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
    public string Detail => string.IsNullOrWhiteSpace(VidPid) ? KindText : $"{KindText}  {VidPid}";
    private bool _checked;
    public bool IsChecked { get => _checked; set => Set(ref _checked, value); }
}

/// <summary>Saved Ubuntu GNOME RDP sites. The page owns metadata; the selected RDP client owns the session.</summary>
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
    public event Action? PasswordCleared;

    private GnomeRemoteProfileRowViewModel? _selectedProfile;
    public GnomeRemoteProfileRowViewModel? SelectedProfile
    {
        get => _selectedProfile;
        set { if (Set(ref _selectedProfile, value)) { if (value != null) Apply(value.Profile); Requery(); } }
    }

    private string _name = "";
    public string Name { get => _name; set => Set(ref _name, value); }
    private string _host = "";
    public string Host { get => _host; set => Set(ref _host, value); }
    private int _port = 3389;
    public int Port { get => _port; set => Set(ref _port, value); }
    private string _userName = "";
    public string UserName { get => _userName; set => Set(ref _userName, value); }
    private string _password = "";
    public string Password { get => _password; set => Set(ref _password, value); }
    private bool _savePassword = true;
    public bool SavePassword { get => _savePassword; set => Set(ref _savePassword, value); }
    private bool _fullScreen = true;
    public bool FullScreen { get => _fullScreen; set => Set(ref _fullScreen, value); }
    private int _desktopWidth = 1920;
    public int DesktopWidth { get => _desktopWidth; set => Set(ref _desktopWidth, value); }
    private int _desktopHeight = 1080;
    public int DesktopHeight { get => _desktopHeight; set => Set(ref _desktopHeight, value); }
    private bool _shareDynamicDrives;
    public bool ShareDynamicDrives { get => _shareDynamicDrives; set => Set(ref _shareDynamicDrives, value); }
    private bool _hasDrives;
    public bool HasDrives { get => _hasDrives; private set => Set(ref _hasDrives, value); }
    private bool _hasUsbDevices;
    public bool HasUsbDevices { get => _hasUsbDevices; private set => Set(ref _hasUsbDevices, value); }
    private bool _usbRedirectionReady;
    public bool UsbRedirectionReady { get => _usbRedirectionReady; private set => Set(ref _usbRedirectionReady, value); }
    private UsbRedirectionPolicy.Mode _usbPolicy = UsbRedirectionPolicy.Mode.Disabled;
    public string UsbPolicyNote => _usbPolicy == UsbRedirectionPolicy.Mode.AdminsOnly
        ? Localizer.T("gnomerdp.usb.policy.admins") : Localizer.T("gnomerdp.usb.policy.off");

    private readonly List<string> _savedDrives = new();
    private readonly List<string> _savedUsb = new();
    private bool _pageOpen;
    private bool _devicesLoaded;
    private int _refreshGeneration;

    // The hint about the profile being edited is kept as a way to say it, so that it follows the language; the outcome
    // of an action stays as it was reported.
    private Func<string>? _hint = () => Localizer.T("gnomerdp.note");
    private string _note = "";
    public string Note { get => _hint?.Invoke() ?? _note; private set { _hint = null; Set(ref _note, value); } }
    private void Hint(Func<string> say) { _hint = say; OnPropertyChanged(nameof(Note)); }
    private bool _busy;
    public bool IsBusy { get => _busy; private set { if (Set(ref _busy, value)) Requery(); } }

    public GnomeRemoteDesktopViewModel()
    {
        NewCommand = new RelayCommand(_ => NewProfile());
        SaveCommand = new RelayCommand(_ => SaveCurrent(), _ => !IsBusy);
        DeleteCommand = new RelayCommand(_ => DeleteCurrent(), _ => SelectedProfile != null && !IsBusy);
        TestCommand = new RelayCommand(_ => _ = TestAsync(), _ => !IsBusy);
        ConnectCommand = new RelayCommand(_ => Connect(), _ => !IsBusy);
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
        foreach (var profile in GnomeRemoteDesktopStore.Load().Where(IsSane)) AddRow(profile);
        if (Profiles.Count > 0) SelectedProfile = Profiles[0];
        else NewProfile();
    }

    private void AddRow(GnomeRemoteProfile profile) => Profiles.Add(new GnomeRemoteProfileRowViewModel(profile));

    private void NewProfile()
    {
        _selectedProfile = null;
        OnPropertyChanged(nameof(SelectedProfile));
        Name = ""; Host = ""; Port = 3389; UserName = ""; Password = ""; SavePassword = true;
        FullScreen = true; DesktopWidth = 1920; DesktopHeight = 1080;
        ReplaceDeviceSelection([], [], dynamicDrives: false);
        PasswordCleared?.Invoke();
        Hint(() => Localizer.T("gnomerdp.note.new"));
        Requery();
    }

    private void Apply(GnomeRemoteProfile profile)
    {
        Name = profile.Name; Host = profile.Host; Port = profile.Port; UserName = profile.UserName;
        Password = ""; SavePassword = profile.PasswordSaved; FullScreen = profile.FullScreen;
        DesktopWidth = profile.DesktopWidth; DesktopHeight = profile.DesktopHeight;
        ReplaceDeviceSelection(profile.SharedDrives, profile.SharedUsbDevices, profile.ShareDynamicDrives);
        PasswordCleared?.Invoke();
        var loaded = profile.Name;
        Hint(() => Localizer.Format("gnomerdp.note.loaded", loaded));
    }

    private GnomeRemoteProfile? BuildProfile()
    {
        var profile = SelectedProfile?.Profile.Clone() ?? new GnomeRemoteProfile();
        profile.Name = Name.Trim();
        profile.Host = Host.Trim();
        profile.Port = Port;
        profile.UserName = UserName.Trim();
        profile.PasswordSaved = SavePassword && (Password.Length > 0 || profile.PasswordSaved);
        profile.FullScreen = FullScreen;
        profile.DesktopWidth = DesktopWidth;
        profile.DesktopHeight = DesktopHeight;
        SyncDeviceSelectionFromUi();
        profile.ShareDynamicDrives = ShareDynamicDrives;
        profile.SharedDrives = _savedDrives.ToList();
        profile.SharedUsbDevices = _savedUsb.ToList();
        return profile;
    }

    private void SaveCurrent()
    {
        var profile = BuildProfile();
        if (profile == null) return;
        var error = GnomeRemoteDesktop.Validate(profile);
        if (error != "") { Note = Localizer.Format("gnomerdp.invalid", Localizer.T("gnomerdp.field." + error)); return; }
        try
        {
            RemovePreviousCredential(profile);
            if (SavePassword && Password.Length > 0)
                WindowsCredentialStore.Write(profile.Host, profile.Port, profile.UserName, Password);
            else if (SavePassword && !WindowsCredentialStore.HasGeneric(profile.Host, profile.Port))
                WindowsCredentialStore.MigrateLegacy(profile.Host, profile.Port, profile.UserName);
            else if (!SavePassword)
                WindowsCredentialStore.Delete(profile.Host, profile.Port);
            profile.PasswordSaved = SavePassword && WindowsCredentialStore.HasGeneric(profile.Host, profile.Port);
            Upsert(profile);
            Note = Localizer.Format("gnomerdp.note.saved", profile.Name);
        }
        catch (Exception ex) { Note = Localizer.Format("gnomerdp.error", ex.Message); }
    }

    private void Connect()
    {
        var profile = BuildProfile();
        if (profile == null) return;
        var error = GnomeRemoteDesktop.Validate(profile);
        if (error != "") { Note = Localizer.Format("gnomerdp.invalid", Localizer.T("gnomerdp.field." + error)); return; }
        try
        {
            RemovePreviousCredential(profile);
            var path = GnomeRemoteDesktop.Launch(profile, Password, SavePassword);
            Upsert(profile);
            Note = Localizer.Format("gnomerdp.note.launched", path);
            var drives = profile.ShareDynamicDrives ? $"{profile.SharedDrives.Count}+" : profile.SharedDrives.Count.ToString();
            AuditLog.Action($"GNOME RDP 连接启动：{profile.Name} · {profile.Host}:{profile.Port} · 共享硬盘 {drives} · USB {profile.SharedUsbDevices.Count}");
        }
        catch (Exception ex) { Note = Localizer.Format("gnomerdp.error", ex.Message); }
    }

    private async Task TestAsync()
    {
        if (string.IsNullOrWhiteSpace(Host) || Port is < 1 or > 65535)
        { Note = Localizer.T("gnomerdp.invalidHost"); return; }
        IsBusy = true; Note = Localizer.T("gnomerdp.note.testing");
        try
        {
            var result = await GnomeRemoteDesktop.TestAsync(Host, Port);
            Note = result.Ok ? Localizer.Format("gnomerdp.note.testOk", Host, Port)
                : Localizer.Format("gnomerdp.note.testFail", result.Message);
        }
        finally { IsBusy = false; }
    }

    private void DeleteCurrent()
    {
        if (SelectedProfile is not { } row) return;
        if (!Dialogs.ConfirmDanger(Localizer.Format("gnomerdp.delete.confirm", row.Name), Localizer.T("gnomerdp.delete.title"), Localizer.T("common.delete"))) return;
        var profile = row.Profile;
        WindowsCredentialStore.Delete(profile.Host, profile.Port);
        Profiles.Remove(row);
        GnomeRemoteDesktopStore.Save(Profiles.Select(x => x.Profile));
        NewProfile();
        Note = Localizer.Format("gnomerdp.note.deleted", profile.Name);
    }

    private void Upsert(GnomeRemoteProfile profile)
    {
        var existing = Profiles.FirstOrDefault(x => x.Profile.Id == profile.Id);
        if (existing == null) AddRow(profile);
        else
        {
            var index = Profiles.IndexOf(existing);
            Profiles[index] = new GnomeRemoteProfileRowViewModel(profile);
        }
        _selectedProfile = Profiles.First(x => ReferenceEquals(x.Profile, profile));
        OnPropertyChanged(nameof(SelectedProfile));
        GnomeRemoteDesktopStore.Save(Profiles.Select(x => x.Profile));
        Requery();
    }

    private void OpenDataFolder()
    {
        try
        {
            Directory.CreateDirectory(AppPaths.DataRoot);
            System.Diagnostics.Process.Start(new System.Diagnostics.ProcessStartInfo(AppPaths.DataRoot) { UseShellExecute = true });
        }
        catch (Exception ex) { Note = Localizer.Format("gnomerdp.error", ex.Message); }
    }

    private void RemovePreviousCredential(GnomeRemoteProfile profile)
    {
        var previous = SelectedProfile?.Profile;
        if (previous == null || previous.Host.Equals(profile.Host, StringComparison.OrdinalIgnoreCase) &&
            previous.Port == profile.Port && previous.UserName.Equals(profile.UserName, StringComparison.Ordinal))
            return;
        WindowsCredentialStore.Delete(previous.Host, previous.Port);
        if (Password.Length == 0) profile.PasswordSaved = false;
    }

    private void ReplaceDeviceSelection(IEnumerable<string>? drives, IEnumerable<string>? usb, bool dynamicDrives)
    {
        _savedDrives.Clear();
        _savedUsb.Clear();
        if (drives != null) _savedDrives.AddRange(drives.Where(d => !string.IsNullOrWhiteSpace(d)));
        if (usb != null) _savedUsb.AddRange(usb.Where(d => !string.IsNullOrWhiteSpace(d)));
        ShareDynamicDrives = dynamicDrives;
        _devicesLoaded = false;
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
            Drives.Add(new ShareableDriveRow(device, Contains(_savedDrives, device.Letter)));
        UsbDevices.Clear();
        foreach (var device in snapshot.UsbDevices)
            UsbDevices.Add(new ShareableUsbRow(device, Contains(_savedUsb, device.InstanceId)));
        HasDrives = Drives.Count > 0;
        HasUsbDevices = UsbDevices.Count > 0;
        _devicesLoaded = true;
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
            Note = code == 0 && UsbRedirectionReady
                ? Localizer.T("gnomerdp.usb.enable.ok")
                : Localizer.T("gnomerdp.usb.enable.fail");
        }
        catch (System.ComponentModel.Win32Exception ex) when (ex.NativeErrorCode == 1223)
        { Note = Localizer.T("gnomerdp.usb.enable.fail"); }
        catch (Exception ex) { Note = Localizer.Format("gnomerdp.error", ex.Message); }
        finally { IsBusy = false; }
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

    private static bool IsSane(GnomeRemoteProfile p) => !string.IsNullOrWhiteSpace(p.Id) &&
        !string.IsNullOrWhiteSpace(p.Name) && !string.IsNullOrWhiteSpace(p.Host);

    private static void Requery() => System.Windows.Input.CommandManager.InvalidateRequerySuggested();
}
