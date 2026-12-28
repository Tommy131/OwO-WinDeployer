using System.Diagnostics;
using System.Windows.Input;
using System.Windows.Threading;
using OwOWinDeployer.App.Services.Link.Input;
using OwOWinDeployer.App.Views.Link;
using OwOWinDeployer.Core.I18n;

namespace OwOWinDeployer.App.ViewModels.Link;

public sealed class InputShareViewModel : LocalizedObject
{
    private readonly MyDevicesViewModel _owner;
    private readonly MyDevices _devices;
    private readonly DispatcherTimer _poll = new() { Interval = TimeSpan.FromSeconds(4) };
    private bool _recording, _powerToysRunning;
    private InputController? Controller => _devices.Input;
    private InputPreferences Options => Controller?.Preferences ?? InputPreferences.Default;

    internal InputShareViewModel(MyDevicesViewModel owner, MyDevices devices)
    {
        _owner = owner;
        _devices = devices;
        owner.PropertyChanged += (_, _) => RaiseAllPropertiesChanged();
        devices.HubCreated += _ => Observe();
        Observe();
        _poll.Tick += (_, _) => CheckPowerToys();
        MoveCommand = new RelayCommand(value => Move((InputEdge)value!), value => HasPeer && value is InputEdge);
        ResetCommand = new RelayCommand(_ => Controller?.SetShortcut(InputShortcut.Default), _ => HasPeer);
        ClearCommand = new RelayCommand(_ => Controller?.SetShortcut(default), _ => HasPeer);
        PowerToysCommand = new RelayCommand(_ => _owner.InstallPowerToysCommand?.Execute(null));
        PowerToysHelpCommand = new RelayCommand(_ => Dialogs.Show(Localizer.T("devices.powerToysSetup"),
            Localizer.T("devices.powerToys"), System.Windows.MessageBoxButton.OK, System.Windows.MessageBoxImage.Information));
    }

    private void Observe()
    {
        if (Controller is { } controller) controller.Changed += RaiseAllPropertiesChanged;
    }

    private void CheckPowerToys()
    {
        var running = false;
        foreach (var process in Process.GetProcessesByName("PowerToys.MouseWithoutBorders"))
        {
            running = true;
            process.Dispose();
        }
        Set(ref _powerToysRunning, running, nameof(PowerToysRunning));
    }

    internal void ShowPage() { CheckPowerToys(); _poll.Start(); }
    internal void HidePage() { _poll.Stop(); Recording = false; }
    public bool HasPeer => _owner.HasPeer;
    public bool Allowed { get => _owner.IsAllowed(InputShare.Feature); set => _owner.AllowInput(value); }
    public string Consent => _owner.RemoteConsent(InputShare.Feature, alwaysShowRemote: true);
    public string PeerName => _owner.PeerName;
    public bool PowerToysRunning => _powerToysRunning;
    public bool FullScreen { get => Options.AvoidFullScreen; set => Controller?.SetFullScreen(value); }
    public RelayCommand MoveCommand { get; }
    public RelayCommand ClearCommand { get; }
    public RelayCommand ResetCommand { get; }
    public RelayCommand PowerToysCommand { get; }
    public RelayCommand PowerToysHelpCommand { get; }
    public InputEdge Edge => _owner.PairedPeer is { } peer
        ? Options.Peer == peer.Fingerprint ? Options.Edge
            : string.CompareOrdinal(_devices.Hub?.Fingerprint, peer.Fingerprint) < 0 ? InputEdge.Right : InputEdge.Left
        : InputEdge.Right;
    public string ArrangementPosition => Localizer.Format("input.position", Localizer.T(Edge switch
    {
        InputEdge.Left => "input.left",
        InputEdge.Top => "input.top",
        InputEdge.Bottom => "input.bottom",
        _ => "input.right",
    }));
    public string ArrangementHelp => ArrangementPosition + " " + Localizer.T("input.arrangeHelp");
    public string Status => Controller is { } controller ? InputBadge.Text(controller.Status) : "";

    public bool Recording
    {
        get => _recording;
        set
        {
            if (!Set(ref _recording, value)) return;
            Controller?.RecordShortcut(value);
            OnPropertyChanged(nameof(Shortcut));
        }
    }

    public string Shortcut => Recording ? Localizer.T("input.pressShortcut")
        : Options.Shortcut is { Key: > 0 } key ? ShortcutText(key) : Localizer.T("input.shortcutOff");

    internal void Move(InputEdge edge)
    {
        if (_owner.PairedPeer is { } peer) Controller?.SetEdge(peer.Fingerprint, edge);
    }

    internal static bool ConfirmOnce(AppSettings settings, string peer, Func<bool> ask, Action<AppSettings> save)
    {
        if (settings.InputSharingConsentPeer == peer) return true;
        if (!ask()) return false;
        var before = settings.InputSharingConsentPeer;
        settings.InputSharingConsentPeer = peer;
        try { save(settings); }
        catch
        {
            settings.InputSharingConsentPeer = before;
            throw;
        }
        return true;
    }

    internal void SaveShortcut(InputShortcut shortcut)
    {
        if (!shortcut.Valid || shortcut.Key == 0) return;
        Controller?.SetShortcut(shortcut);
        Recording = false;
    }

    private static string ShortcutText(InputShortcut shortcut)
    {
        var key = shortcut.Key == InputPacket.PauseScan ? Key.Pause : KeyInterop.KeyFromVirtualKey(KeyLayout.VirtualKeyOf(shortcut.Key));
        var modifiers = ModifierKeys.None;
        if ((shortcut.Modifiers & 1) != 0) modifiers |= ModifierKeys.Control;
        if ((shortcut.Modifiers & 2) != 0) modifiers |= ModifierKeys.Alt;
        if ((shortcut.Modifiers & 4) != 0) modifiers |= ModifierKeys.Shift;
        if ((shortcut.Modifiers & 8) != 0) modifiers |= ModifierKeys.Windows;
        if (key == Key.None) return Localizer.T("input.shortcutSet");
        var label = new KeyConverter().ConvertToString(key) ?? "";
        return modifiers == ModifierKeys.None ? label : $"{new ModifierKeysConverter().ConvertToString(modifiers)}+{label}";
    }
}
