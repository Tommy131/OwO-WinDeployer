using System.ComponentModel;

namespace OwOWinDeployer.App.ViewModels.Shell;

/// <summary>The way from the classic look to the Clear one: who is invited, and the card that stays on the screen while
/// the new look is tried, with the way back on it.</summary>
public sealed class LookTrialViewModel : ObservableObject
{
    private readonly SettingsViewModel _settings;
    private readonly TourViewModel _tour;
    private bool _running;

    public LookTrialViewModel(SettingsViewModel settings, TourViewModel tour)
    {
        (_settings, _tour) = (settings, tour);
        KeepCommand = new RelayCommand(_ => Stop());
        RevertCommand = new RelayCommand(_ => _settings.IsLookClassic = true);   // ends the trial, see below
        settings.PropertyChanged += OnSettings;
        // The tour has its card in the same corner and goes first.
        tour.PropertyChanged += (_, _) => OnPropertyChanged(nameof(IsActive));
    }

    public RelayCommand KeepCommand { get; }
    public RelayCommand RevertCommand { get; }
    public bool IsActive => _running && !_tour.IsActive;

    /// <summary>Once per installation, and only for someone who knows the app with the classic look: a new user has the
    /// welcome and the tour already, and to them neither look is new.</summary>
    public static bool ShouldInvite(AppSettings settings, bool firstRun)
        => !firstRun && !settings.LookInviteSeen && Skin.Parse(settings.UiStyle) == UiStyle.Classic;

    public void Start()
    {
        _settings.IsLookClear = true;
        _running = true;
        OnPropertyChanged(nameof(IsActive));
    }

    private void Stop()
    {
        _running = false;
        OnPropertyChanged(nameof(IsActive));
    }

    // Also when the user goes back in the settings or with the search instead of on the card.
    private void OnSettings(object? sender, PropertyChangedEventArgs e)
    {
        if (_running && e.PropertyName == nameof(SettingsViewModel.IsLookClear) && !_settings.IsLookClear) Stop();
    }
}
