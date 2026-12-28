using System.Collections.Generic;
using System.Windows;
using OwOWinDeployer.Core.I18n;

namespace OwOWinDeployer.App.ViewModels.Clip;

public sealed class ClipSyncViewModel : LocalizedObject
{
    private readonly ClipSyncManager _manager;
    private readonly Queue<string> _log = new();

    public ClipSyncViewModel(MyDevices devices, Link.MyDevicesViewModel devicePage)
    {
        _manager = new ClipSyncManager(AppPaths.DataRoot, devices.Hub);
        devices.HubCreated += _manager.Attach;
        devices.Stopped += _manager.OnHubChanged;
        Board = new ClipBoardViewModel(_manager, devicePage, () => OpenDevicesCommand?.Execute(null));
        Board.Reload();
        Settings = new ClipSettingsViewModel(_manager);
        _current = Board;
        ShowBoardCommand = new RelayCommand(_ => Select(Board));
        ShowSettingsCommand = new RelayCommand(_ => Select(Settings));
        ClearLogCommand = new RelayCommand(_ => { _log.Clear(); OnPropertyChanged(nameof(LogText)); });

        _manager.BoardChanged += () => OnUi(Board.Reload);
        _manager.SharingChanged += () => OnUi(() =>
        {
            OnPropertyChanged(nameof(IsRunning));
            OnPropertyChanged(nameof(IsConnected));
            OnPropertyChanged(nameof(SharingStatus));
            Board.RefreshEmptyState();
            System.Windows.Input.CommandManager.InvalidateRequerySuggested();
        });
        if (_manager.HistoryRecovered) _log.Enqueue(Localizer.T("devices.clipHistoryRecovered"));
        _manager.Log += line => OnUi(() =>
        {
            _log.Enqueue(line);
            if (_log.Count > 200) _log.Dequeue();
            OnPropertyChanged(nameof(LogText));
        });
    }

    public ClipBoardViewModel Board { get; }
    public ClipSettingsViewModel Settings { get; }
    public RelayCommand ShowBoardCommand { get; }
    public RelayCommand ShowSettingsCommand { get; }
    public RelayCommand ClearLogCommand { get; }
    public RelayCommand? OpenDevicesCommand { get; set; }
    public bool IsRunning => _manager.Running;
    public bool IsConnected => _manager.Connected;
    public string SharingStatus => Localizer.T(IsConnected ? "devices.clipActive" : IsRunning ? "devices.clipWaiting" : "devices.clipOff");
    public string LogText => string.Join(Environment.NewLine, _log);

    private bool _showMigration;
    public bool ShowMigration { get => _showMigration; private set => Set(ref _showMigration, value); }

    private object _current;
    public object Current { get => _current; private set => Set(ref _current, value); }
    public bool IsBoardTab => Current == Board;
    public bool IsSettingsTab => Current == Settings;

    private void Select(object page)
    {
        Current = page;
        OnPropertyChanged(nameof(IsBoardTab));
        OnPropertyChanged(nameof(IsSettingsTab));
    }

    public void Activate()
    {
        var settings = SettingsStore.Load();
        if (!NeedsMigrationNotice(_manager.Config, settings.ClipboardDeviceMigrationSeen)) return;
        settings.ClipboardDeviceMigrationSeen = true;
        SettingsStore.Save(settings);
        ShowMigration = true;
    }

    internal static bool NeedsMigrationNotice(ClipSyncConfig config, bool seen)
        => !seen && !string.IsNullOrWhiteSpace(config.InstanceId);

    private static void OnUi(Action action)
    {
        var ui = Application.Current?.Dispatcher;
        if (ui == null || ui.CheckAccess()) action();
        else ui.InvokeAsync(action);
    }

    public void Shutdown() => _manager.Dispose();
}
