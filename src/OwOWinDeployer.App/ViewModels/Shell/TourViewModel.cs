using OwOWinDeployer.Core.I18n;

namespace OwOWinDeployer.App.ViewModels.Shell;

public sealed record TourStep(NavItemViewModel Page, string BodyKey);

/// <summary>The short tour: it opens one page after another, points at the thing to know there and never clicks anything
/// on them. It ends where the work begins.</summary>
public sealed class TourViewModel : LocalizedObject
{
    private readonly Action<object> _navigate;
    private readonly object? _home;
    private IReadOnlyList<TourStep> _steps = Array.Empty<TourStep>();
    private int _at;

    public TourViewModel(Action<object> navigate, object? home = null)
    {
        _navigate = navigate;
        _home = home;
        NextCommand = new RelayCommand(_ => Next());
        BackCommand = new RelayCommand(_ => Go(_at - 1), _ => _at > 0);
        StopCommand = new RelayCommand(_ => Stop());
    }

    public RelayCommand NextCommand { get; }
    public RelayCommand BackCommand { get; }
    public RelayCommand StopCommand { get; }

    public bool IsActive => _at < _steps.Count;
    public NavItemViewModel? Page => IsActive ? _steps[_at].Page : null;
    public string? BodyKey => IsActive ? _steps[_at].BodyKey : null;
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

    private void Next()
    {
        var last = IsActive && _at == _steps.Count - 1;
        Go(_at + 1);
        if (last && _home != null) _navigate(_home);
    }

    /// <summary>The user went to another page: go on from there, or stop when the tour has nothing to say about it.</summary>
    public void Follow(object? page)
    {
        if (!IsActive || ReferenceEquals(_steps[_at].Page.Page, page)) return;
        var at = _steps.ToList().FindIndex(s => ReferenceEquals(s.Page.Page, page));
        if (at < 0) { Stop(); return; }
        _at = at;
        Changed();
    }

    private void Go(int step)
    {
        _at = Math.Max(0, step);
        if (IsActive) _navigate(_steps[_at].Page.Page);
        Changed();
    }

    private void Changed()
    {
        OnPropertyChanged(string.Empty);
        System.Windows.Input.CommandManager.InvalidateRequerySuggested();
    }

    protected override void OnCultureChanged() => OnPropertyChanged(string.Empty);
}
