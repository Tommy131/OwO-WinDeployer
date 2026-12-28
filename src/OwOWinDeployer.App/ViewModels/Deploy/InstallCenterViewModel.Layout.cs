using System.Collections.ObjectModel;
using OwOWinDeployer.App.Services;

namespace OwOWinDeployer.App.ViewModels.Deploy;

/// <summary>One line of tiles.</summary>
public sealed record CardRow(IReadOnlyList<AppItemViewModel> Items);

// Each occurrence needs its own row identity when ScrollIntoView finds it by item.
public sealed class SoftwareLine(AppItemViewModel item)
{
    public AppItemViewModel Item { get; } = item;
}

/// <summary>Turns the filtered groups into the rows the page virtualizes: a heading per group, then either
/// lines of tiles or one line per item.</summary>
public sealed partial class InstallCenterViewModel
{
    private bool _listView;
    private int _columns = 1;
    private readonly CategoryGroupViewModel _featured = new("featured");
    private readonly HashSet<string> _filterCollapsed = new();
    private bool IsSearchingOrFiltering => _searchText.Trim().Length > 0 || IsFiltering;

    public ObservableCollection<object> Rows { get; private set; } = new();
    public IReadOnlyList<CategoryGroupViewModel> VisibleCategories { get; private set; } = [];
    public bool IsEmpty => !IsLoading && !HasError && Rows.Count == 0;
    public bool IsListView { get => _listView; set { if (value) SetListView(true); } }
    public bool IsCardView { get => !_listView; set { if (value) SetListView(false); } }

    private RelayCommand? _collapseCategories, _expandCategories;
    public RelayCommand CollapseCategoriesCommand => _collapseCategories ??= new(_ => SetCategoriesExpanded(false));
    public RelayCommand ExpandCategoriesCommand => _expandCategories ??= new(_ => SetCategoriesExpanded(true));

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
            _settings.InstallListView = list;
            SaveLayout();
            ScrollOffset = 0;
            RebuildRows();
        }
        OnPropertyChanged(nameof(IsListView));
        OnPropertyChanged(nameof(IsCardView));
    }

    private void SaveLayout()
    {
        try { _saveSettings(_settings); } catch { /* best effort */ }
    }

    private HashSet<string> ActiveCollapsed => IsSearchingOrFiltering ? _filterCollapsed : _settings.InstallCollapsedCategories;

    private void SetCategoriesExpanded(bool expanded)
    {
        var collapsed = ActiveCollapsed;
        foreach (var group in VisibleCategories)
        {
            if (expanded) collapsed.Remove(group.Key);
            else collapsed.Add(group.Key);
        }
        if (!IsSearchingOrFiltering) SaveLayout();
        RebuildRows();
    }

    private void OnGroupExpansionChanged(CategoryGroupViewModel group)
    {
        if (group.IsExpanded) ActiveCollapsed.Remove(group.Key);
        else ActiveCollapsed.Add(group.Key);
        if (!IsSearchingOrFiltering) SaveLayout();

        // Keeping the heading container in place preserves focus while its virtualized rows change.
        var heading = Rows.IndexOf(group);
        if (heading < 0) return;
        if (group.IsExpanded)
        {
            foreach (var row in SoftwareRows(group)) Rows.Insert(++heading, row);
        }
        else
        {
            while (heading + 1 < Rows.Count && Rows[heading + 1] is not CategoryGroupViewModel)
                Rows.RemoveAt(heading + 1);
        }
    }

    private IEnumerable<object> SoftwareRows(CategoryGroupViewModel group)
    {
        var items = group.Items.Where(i => i.IsVisible);
        return _listView ? items.Select(i => new SoftwareLine(i)) : items.Chunk(_columns).Select(line => new CardRow(line));
    }

    private void RebuildRows()
    {
        var groups = Groups.OrderBy(g => _level == UsageLevel.Basic && g.Key == "system");
        VisibleCategories = groups.Prepend(_featured).Where(g => g.IsVisible && g.Items.Count > 0).ToArray();
        var rows = new ObservableCollection<object>();
        foreach (var group in VisibleCategories)
        {
            group.SetExpansion(!ActiveCollapsed.Contains(group.Key));
            rows.Add(group);
            if (group.IsExpanded)
                foreach (var row in SoftwareRows(group)) rows.Add(row);
        }
        Rows = rows;
        OnPropertyChanged(nameof(VisibleCategories));
        OnPropertyChanged(nameof(Rows));
        OnPropertyChanged(nameof(IsEmpty));
    }
}
