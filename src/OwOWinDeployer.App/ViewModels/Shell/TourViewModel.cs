using OwOWinDeployer.Core.I18n;

namespace OwOWinDeployer.App.ViewModels.Shell;

public sealed record TourStep(NavItemViewModel Page, string BodyKey);

/// <summary>The short tour: it opens one page after another with a card beside it and never clicks anything
/// on them.</summary>
public sealed class TourViewModel : LocalizedObject
{
    private readonly Action<object> _navigate;
    private IReadOnlyList<TourStep> _steps = Array.Empty<TourStep>();
    private int _at;

    public TourViewModel(Action<object> navigate)
    {
        _navigate = navigate;
        NextCommand = new RelayCommand(_ => Go(_at + 1));
        BackCommand = new RelayCommand(_ => Go(_at - 1), _ => _at > 0);
        StopCommand = new RelayCommand(_ => Stop());
    }

    public RelayCommand NextCommand { get; }
    public RelayCommand BackCommand { get; }
    public RelayCommand StopCommand { get; }

    public bool IsActive => _at < _steps.Count;
    public string Title => IsActive ? _steps[_at].Page.Label : "";
    public string Body => IsActive ? Localizer.T(_steps[_at].BodyKey) : "";
    public string Position => IsActive ? $"{_at + 1} / {_steps.Count}" : "";
    public string NextText => Localizer.T(_at == _steps.Count - 1 ? "usage.tour.done" : "usage.tour.next");

    public void Start(IReadOnlyList<TourStep> steps)
    {
        _steps = steps;
        Go(0);
    }

    public void Stop()
    {
        _steps = Array.Empty<TourStep>();
        Go(0);
    }

    private void Go(int step)
    {
        _at = Math.Max(0, step);
        if (IsActive) _navigate(_steps[_at].Page.Page);
        OnPropertyChanged(string.Empty);
        System.Windows.Input.CommandManager.InvalidateRequerySuggested();
    }

    protected override void OnCultureChanged() => OnPropertyChanged(string.Empty);
}
