using System.Collections.ObjectModel;
using System.Windows;
using OwOWinDeployer.App.Services.Net;
using OwOWinDeployer.Core.I18n;

namespace OwOWinDeployer.App.ViewModels.Tools;

public sealed class UsbIpDeviceRow : ObservableObject
{
    public UsbIpDeviceRow(UsbIpDevice device)
    {
        BusId = device.BusId;
        VidPid = device.VidPid;
        Name = device.Name;
        State = device.State;
    }

    public string BusId { get; }
    public string VidPid { get; }
    public string Name { get; }
    public string State { get; }
    public string Display => $"{BusId}   {VidPid}   {Name}";
    public string Ids => $"{BusId} · {VidPid}";
    private bool _selected;
    public bool IsSelected { get => _selected; set => Set(ref _selected, value); }
    public string StateText
    {
        get
        {
            var key = UsbIpShare.StateKey(State);
            return key.Length == 0 ? State : Localizer.T(key);
        }
    }
}

/// <summary>Guides USB/IP sharing: install usbipd-win, bind one device, and show the remote Linux commands.</summary>
public sealed class UsbIpGuideViewModel : LocalizedObject
{
    public ObservableCollection<UsbIpDeviceRow> Devices { get; } = new();
    public ObservableCollection<string> Addresses { get; } = new();
    public RelayCommand RefreshCommand { get; }
    public RelayCommand InstallCommand { get; }
    public RelayCommand BindCommand { get; }
    public RelayCommand UnbindCommand { get; }
    public RelayCommand CopyCommand { get; }
    public RelayCommand SelectDeviceCommand { get; }

    private UsbIpDeviceRow? _selectedDevice;
    public UsbIpDeviceRow? SelectedDevice
    {
        get => _selectedDevice;
        set
        {
            if (!Set(ref _selectedDevice, value)) return;
            foreach (var row in Devices) row.IsSelected = ReferenceEquals(row, value);
            RebuildCommands();
            Requery();
        }
    }

    private string? _selectedAddress;
    public string? SelectedAddress
    {
        get => _selectedAddress;
        set { if (Set(ref _selectedAddress, value)) RebuildCommands(); }
    }

    private bool _installed;
    public bool IsInstalled { get => _installed; private set { if (Set(ref _installed, value)) Requery(); } }

    /// <summary>For the closed group: what is shared, or what is missing.</summary>
    public string Summary => !IsInstalled ? Localizer.T("gnomerdp.usbip.needed")
        : Devices.Count(d => UsbIpShare.StateKey(d.State) is "gnomerdp.usbip.state.shared" or "gnomerdp.usbip.state.attached") is > 0 and var n ? Localizer.Format("gnomerdp.usbip.sharing", n)
        : Localizer.T("gnomerdp.usbip.state.idle");

    private bool _hasDevices;
    public bool HasDevices { get => _hasDevices; private set => Set(ref _hasDevices, value); }

    private string _commands = "";
    public string Commands { get => _commands; private set => Set(ref _commands, value); }

    private string _note = "";
    public string Note { get => _note; private set => Set(ref _note, value); }

    private bool _busy;
    public bool IsBusy { get => _busy; private set { if (Set(ref _busy, value)) Requery(); } }

    private int _generation;

    public UsbIpGuideViewModel()
    {
        RefreshCommand = new RelayCommand(_ => Refresh(), _ => !IsBusy);
        InstallCommand = new RelayCommand(_ => _ = InstallAsync(), _ => !IsBusy && !IsInstalled);
        BindCommand = new RelayCommand(_ => _ = ChangeShareAsync(bind: true), _ => !IsBusy && IsInstalled && SelectedDevice != null);
        UnbindCommand = new RelayCommand(_ => _ = ChangeShareAsync(bind: false), _ => !IsBusy && IsInstalled && SelectedDevice != null);
        CopyCommand = new RelayCommand(_ => Copy());
        SelectDeviceCommand = new RelayCommand(p => { if (p is UsbIpDeviceRow row) SelectedDevice = row; });
        RebuildCommands();
    }

    protected override void OnCultureChanged()
    {
        base.OnCultureChanged();
        foreach (var row in Devices) row.RaiseAllPropertiesChanged();
        RebuildCommands();
    }

    public void Refresh() => _ = RefreshAsync();

    private async Task RefreshAsync()
    {
        var generation = ++_generation;
        var keepBus = SelectedDevice?.BusId;
        var keepAddress = SelectedAddress;
        IsInstalled = UsbIpShare.FindExecutable() != null;
        IReadOnlyList<string> addresses = Array.Empty<string>();
        IReadOnlyList<UsbIpDevice> devices = Array.Empty<UsbIpDevice>();
        try
        {
            addresses = await Task.Run(UsbIpShare.ListLocalAddresses);
            if (IsInstalled) devices = await UsbIpShare.ListAsync();
        }
        catch (Exception ex) { if (generation == _generation) Bubble.Failed(Localizer.Format("gnomerdp.error", ex.Message), "gnomerdp.usbip.refresh"); }
        if (generation != _generation) return;

        Addresses.Clear();
        foreach (var address in addresses) Addresses.Add(address);
        SelectedAddress = addresses.FirstOrDefault(a => a == keepAddress) ?? addresses.FirstOrDefault();

        Devices.Clear();
        foreach (var device in devices) Devices.Add(new UsbIpDeviceRow(device));
        HasDevices = Devices.Count > 0;
        OnPropertyChanged(nameof(Summary));
        SelectedDevice = Devices.FirstOrDefault(d => d.BusId == keepBus) ?? Devices.FirstOrDefault();
        RebuildCommands();
    }

    private async Task InstallAsync()
    {
        if (Dialogs.Show(Localizer.T("gnomerdp.usbip.install.confirm"), Localizer.T("gnomerdp.usbip.install.title"),
                MessageBoxButton.YesNo, MessageBoxImage.Information) != MessageBoxResult.Yes) return;
        IsBusy = true;
        Note = Localizer.T("gnomerdp.usbip.install.working");
        try
        {
            var code = await UsbIpShare.InstallAsync();
            IsInstalled = UsbIpShare.FindExecutable() != null;
            var ok = code == 0 || IsInstalled;
            Bubble.Tell(ok, Localizer.T(ok ? "gnomerdp.usbip.install.ok" : "gnomerdp.usbip.install.fail"), "gnomerdp.usbip.install");
            if (IsInstalled) AuditLog.Action("USB/IP 已安装 usbipd-win");
        }
        catch (System.ComponentModel.Win32Exception ex) when (ex.NativeErrorCode == 1223)
        { Bubble.Failed(Localizer.T("gnomerdp.usbip.install.fail"), "gnomerdp.usbip.install"); }
        catch (Exception ex) { Bubble.Failed(Localizer.Format("gnomerdp.error", ex.Message), "gnomerdp.usbip.install"); }
        finally { Note = ""; IsBusy = false; }
        if (IsInstalled) await RefreshAsync();
    }

    private async Task ChangeShareAsync(bool bind)
    {
        if (SelectedDevice is not { } device) return;
        var confirm = bind ? "gnomerdp.usbip.bind.confirm" : "gnomerdp.usbip.unbind.confirm";
        var title = bind ? "gnomerdp.usbip.bind.title" : "gnomerdp.usbip.unbind.title";
        if (Dialogs.Show(Localizer.Format(confirm, device.Name, device.BusId), Localizer.T(title),
                MessageBoxButton.YesNo, MessageBoxImage.Warning) != MessageBoxResult.Yes) return;
        IsBusy = true;
        var key = $"gnomerdp.usbip.share.{device.BusId}";
        Note = Localizer.T(bind ? "gnomerdp.usbip.bind.working" : "gnomerdp.usbip.unbind.working");
        try
        {
            var code = bind ? await UsbIpShare.BindAsync(device.BusId) : await UsbIpShare.UnbindAsync(device.BusId);
            Bubble.Tell(code == 0, code == 0
                ? Localizer.Format(bind ? "gnomerdp.usbip.bind.ok" : "gnomerdp.usbip.unbind.ok", device.BusId)
                : Localizer.T(bind ? "gnomerdp.usbip.bind.fail" : "gnomerdp.usbip.unbind.fail"), key);
            if (code == 0)
                AuditLog.Action(bind
                    ? $"USB/IP 共享：{device.BusId} · {device.Name}"
                    : $"USB/IP 停止共享：{device.BusId} · {device.Name}");
        }
        catch (System.ComponentModel.Win32Exception ex) when (ex.NativeErrorCode == 1223)
        { Bubble.Failed(Localizer.T(bind ? "gnomerdp.usbip.bind.fail" : "gnomerdp.usbip.unbind.fail"), key); }
        catch (Exception ex) { Bubble.Failed(Localizer.Format("gnomerdp.error", ex.Message), key); }
        finally { Note = ""; IsBusy = false; }
        await RefreshAsync();
    }

    private void Copy()
    {
        try
        {
            Clipboard.SetText(Commands);
            Bubble.Done(Localizer.T("gnomerdp.usbip.copied"), "gnomerdp.usbip.copy");
        }
        catch (Exception ex) { Bubble.Failed(Localizer.Format("gnomerdp.error", ex.Message), "gnomerdp.usbip.copy"); }
    }

    private void RebuildCommands()
        => Commands = UsbIpShare.BuildLinuxCommands(SelectedAddress, SelectedDevice?.BusId);

    private static void Requery() => System.Windows.Input.CommandManager.InvalidateRequerySuggested();
}
