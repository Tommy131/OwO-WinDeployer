namespace OwOWinDeployer.App.ViewModels.Shell;

/// <summary>Width state of the navigation rail. The choice made in a window wide enough for the full rail is
/// remembered; a narrow window folds the rail by itself, and opening it there lasts until the window is resized
/// across the limit again.</summary>
public sealed class NavRail : ObservableObject
{
    public const double ExpandedWidth = 240, WideWidth = 280, CollapsedWidth = 60;
    /// <summary>Below this window width the content needs the space more than the labels do.</summary>
    public const double AutoCollapseBelow = 960, WideFrom = 1360;

    private readonly Action<bool> _save;
    private bool _preferCollapsed, _narrow, _wide, _held;

    public NavRail(bool preferCollapsed, Action<bool> save)
    {
        _preferCollapsed = _isCollapsed = preferCollapsed;
        _save = save;
        ToggleCommand = new RelayCommand(_ => Toggle());
    }

    public RelayCommand ToggleCommand { get; }

    private bool _isCollapsed;
    public bool IsCollapsed
    {
        get => _isCollapsed;
        private set { if (Set(ref _isCollapsed, value)) OnPropertyChanged(nameof(Width)); }
    }

    public double Width => _isCollapsed ? CollapsedWidth : _wide ? WideWidth : ExpandedWidth;

    public void Toggle()
    {
        IsCollapsed = !IsCollapsed;
        if (_narrow) return;
        _preferCollapsed = IsCollapsed;
        _save(IsCollapsed);
    }

    public void OnWindowWidth(double width)
    {
        if (_wide != width >= WideFrom) { _wide = !_wide; OnPropertyChanged(nameof(Width)); }
        var narrow = width < AutoCollapseBelow;
        if (narrow == _narrow) return;
        _narrow = narrow;
        IsCollapsed = !_held && (narrow || _preferCollapsed);
    }

    /// <summary>Open for as long as something points into it (the tour), then back to how it was. Not remembered.</summary>
    public void HoldOpen(bool hold)
    {
        if (hold == _held) return;
        _held = hold;
        IsCollapsed = !hold && (_narrow || _preferCollapsed);
    }
}
