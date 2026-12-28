using OwOWinDeployer.App.Services.Link.Typing;

namespace OwOWinDeployer.App.ViewModels.Link;

public sealed class TypingCardViewModel : ObservableObject
{
    private readonly Func<LinkDevice?> _peer;
    private readonly Action<bool> _allow;
    private readonly MyDevices _devices;

    internal TypingCardViewModel(MyDevices devices, Func<LinkDevice?> peer, Action<bool> allow)
    {
        (_devices, _peer, _allow) = (devices, peer, allow);
        devices.TypingPauseChanged += () => OnPropertyChanged(nameof(Paused));
        TogglePause = new(_ => devices.ToggleTypingPause?.Invoke(), _ => Allowed && devices.ToggleTypingPause != null);
        Copy = new(_ => devices.CopyTyping?.Invoke(), _ => devices.CanCopyTyping?.Invoke() == true);
    }

    public RelayCommand TogglePause { get; }
    public RelayCommand Copy { get; }
    public bool Paused => _devices.TypingPaused?.Invoke() ?? (_peer()?.TypingPaused == true);

    public bool Allowed
    {
        get => _peer()?.Allowed.Contains(TypingMessage.Feature) == true;
        set { if (value != Allowed) _allow(value); OnPropertyChanged(); }
    }

    public bool Waiting => Allowed && _peer()?.Active.Contains(TypingMessage.Feature) != true;

    public bool ShowHere
    {
        get => SettingsStore.Load().ShowReceivedTyping;
        set
        {
            var settings = SettingsStore.Load();
            settings.ShowReceivedTyping = value;
            SettingsStore.Save(settings);
            OnPropertyChanged();
        }
    }

    public int TextSize
    {
        get => Math.Clamp(SettingsStore.Load().ReceivedTypingSize, 0, 2);
        set
        {
            if (value is < 0 or > 2) return;
            var settings = SettingsStore.Load();
            settings.ReceivedTypingSize = value;
            SettingsStore.Save(settings);
            OnPropertyChanged();
        }
    }
}
