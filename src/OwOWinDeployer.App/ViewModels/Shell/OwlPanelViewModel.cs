namespace OwOWinDeployer.App.ViewModels.Shell;

/// <summary>A button of the owl's panel.</summary>
public sealed record PanelTile(string Glyph, string Text, Action Run);

/// <summary>The panel that opens on a right click on the owl: search, shortcuts into the app, and what is left of the
/// AI quotas. Running anything closes it.</summary>
public sealed class OwlPanelViewModel : ObservableObject
{
    public OwlPanelViewModel(Func<IEnumerable<SearchEntry>> collect, Action showMainWindow, IReadOnlyList<PanelTile> tiles, IReadOnlyList<PanelTile> owlActions, QuotaViewModel quota)
    {
        Search = new GlobalSearchViewModel(() => collect().Select(e => e.OpensWindow ? e with { Run = () => { showMainWindow(); e.Run(); } } : e));
        Search.PropertyChanged += (_, e) =>
        {
            if (e.PropertyName == nameof(GlobalSearchViewModel.Query)) { OnPropertyChanged(nameof(IsSearching)); OnPropertyChanged(nameof(IsNotSearching)); }
            if (e.PropertyName == nameof(GlobalSearchViewModel.IsOpen) && !Search.IsOpen) Closed?.Invoke();
        };
        (Tiles, OwlActions, Quota) = (tiles, owlActions, quota);
        RunCommand = new RelayCommand(p => { if (p is not PanelTile tile) return; Closed?.Invoke(); tile.Run(); });
        Search.Open();
    }

    /// <summary>The panel is done and should disappear.</summary>
    public event Action? Closed;

    public GlobalSearchViewModel Search { get; }
    public IReadOnlyList<PanelTile> Tiles { get; }
    public IReadOnlyList<PanelTile> OwlActions { get; }
    public QuotaViewModel Quota { get; }
    public bool IsSearching => Search.Query.Trim().Length > 0;
    public bool IsNotSearching => !IsSearching;
    public RelayCommand RunCommand { get; }
}
