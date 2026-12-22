using OwOWinDeployer.App.Services;

namespace OwOWinDeployer.App.ViewModels.Deploy;

/// <summary>One line of tiles.</summary>
public sealed record CardRow(IReadOnlyList<AppItemViewModel> Items);

/// <summary>Turns the filtered groups into the rows the page virtualizes: a heading per group, then either
/// lines of tiles or one line per item.</summary>
public sealed partial class InstallCenterViewModel
{
    private bool _listView = SettingsStore.Load().InstallListView;
    private int _columns = 4;

    public IReadOnlyList<object> Rows { get; private set; } = [];
    public bool IsEmpty => !IsLoading && !HasError && Rows.Count == 0;
    public bool IsListView => _listView;
    public bool IsCardView => !_listView;

    private RelayCommand? _showCards, _showList;
    public RelayCommand ShowCardsCommand => _showCards ??= new(_ => SetListView(false));
    public RelayCommand ShowListCommand => _showList ??= new(_ => SetListView(true));

    /// <summary>Tiles per line, set by the page from its width.</summary>
    public int Columns
    {
        get => _columns;
        set
        {
            if (_columns == value || value < 1) return;
            _columns = value;
            if (!_listView) RebuildRows();
        }
    }

    private void SetListView(bool list)
    {
        if (_listView != list)
        {
            _listView = list;
            SettingsStore.SetInstallListView(list);
            ScrollOffset = 0;
            RebuildRows();
        }
        // Raised even when unchanged: clicking the pressed toggle must not leave it looking released.
        OnPropertyChanged(nameof(IsListView));
        OnPropertyChanged(nameof(IsCardView));
    }

    private void RebuildRows()
    {
        var rows = new List<object>();
        foreach (var group in Groups.Where(g => g.IsVisible))
        {
            rows.Add(group);
            var items = group.Items.Where(i => i.IsVisible);
            if (_listView) rows.AddRange(items);
            else rows.AddRange(items.Chunk(_columns).Select(line => new CardRow(line)));
        }
        Rows = rows;
        OnPropertyChanged(nameof(Rows));
        OnPropertyChanged(nameof(IsEmpty));
    }
}
