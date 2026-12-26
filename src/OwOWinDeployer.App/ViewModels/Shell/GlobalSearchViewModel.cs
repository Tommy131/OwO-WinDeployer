using System.Globalization;
using System.Windows.Media;
using OwOWinDeployer.Core.I18n;

namespace OwOWinDeployer.App.ViewModels.Shell;

public enum SearchKind { Page, Action, App }

/// <summary>Something the global search can open. <paramref name="Keywords"/> is matched but never shown.</summary>
public sealed record SearchEntry(SearchKind Kind, string Title, string Detail, string Glyph, string Keywords, Action Run, ImageSource? Icon = null)
{
    /// <summary>Whether running it only makes sense with the main window on screen.</summary>
    public bool OpensWindow { get; init; } = true;

    /// <summary>Names it in the settings when it becomes a shortcut; empty for what cannot be one.</summary>
    public string Key { get; init; } = "";
    /// <summary>Fits on a shortcut, where the title may be too long.</summary>
    public string? ShortTitle { get; init; }
    /// <summary>For software: null while that is still being checked.</summary>
    public bool? Installed { get; init; }
    /// <summary>What a shortcut does, when that differs from picking it in the search.</summary>
    public Action? Shortcut { get; init; }
    /// <summary>For software above the usage level: the level that lists it. Offered only on request.</summary>
    public UsageLevel? HiddenAt { get; init; }

    /// <summary>A page that exists or software that is there.</summary>
    public bool CanBeShortcut => Key.Length > 0 && (Kind != SearchKind.App || Installed == true);

    public string KindText => Kind switch
    {
        SearchKind.Page => Localizer.T("shell.search.page"),
        SearchKind.Action => Localizer.T("shell.search.action"),
        _ => $"{Localizer.T("shell.search.app")} · {Localizer.T(Installed switch { null => "install.status.checking", true => "detail.status.installed", _ => "detail.status.notInstalled" })}",
    };
    public bool HasIcon => Icon != null;
}

/// <summary>Ranks entries for a query. Every word has to occur somewhere; where it occurs decides the order.
/// Case, accents and full-width forms are ignored, so "uber" finds "Über".</summary>
public static class SearchRanking
{
    private const CompareOptions Loose = CompareOptions.IgnoreCase | CompareOptions.IgnoreNonSpace | CompareOptions.IgnoreWidth;

    public static List<SearchEntry> Rank(IEnumerable<SearchEntry> entries, string query, int limit)
    {
        var words = query.Split((char[]?)null, StringSplitOptions.RemoveEmptyEntries);
        if (words.Length == 0) return entries.Where(e => e.Kind == SearchKind.Page).Take(limit).ToList();
        return entries.Select(e => (Entry: e, Score: Score(e, words)))
            .Where(x => x.Score >= 0)
            .OrderBy(x => x.Score).ThenBy(x => x.Entry.Kind).ThenBy(x => x.Entry.Title.Length)
            .Take(limit).Select(x => x.Entry).ToList();
    }

    private static int Score(SearchEntry entry, string[] words)
    {
        var total = 0;
        foreach (var word in words)
        {
            var at = Find(entry.Title, word);
            var score = at == 0 ? 0 : at > 0 && !char.IsLetterOrDigit(entry.Title[at - 1]) ? 1 : at > 0 ? 2
                : Find(entry.Keywords, word) >= 0 ? 4 : Find(entry.Detail, word) >= 0 ? 6
                : word.Length >= 3 && (FuzzyFind(entry.Title, word) || FuzzyFind(entry.Keywords, word)) ? 8 : -1;
            if (score < 0) return -1;
            total += score;
        }
        return total;
    }

    private static bool FuzzyFind(string text, string word)
    {
        if (string.IsNullOrEmpty(text)) return false;
        foreach (var token in text.Split((char[]?)null, StringSplitOptions.RemoveEmptyEntries))
        {
            var t = token.Trim(',', '.', ':', ';', '(', ')', '·', '-', '/');
            if (Math.Abs(t.Length - word.Length) <= 1 && EditDistanceAtMostOne(t, word)) return true;
        }
        return false;
    }

    private static bool EditDistanceAtMostOne(string a, string b)
    {
        if (a.Length < b.Length) (a, b) = (b, a);
        var diff = a.Length - b.Length;
        if (diff > 1) return false;
        int i = 0, j = 0, edits = 0;
        while (i < a.Length && j < b.Length)
        {
            if (char.ToLowerInvariant(a[i]) == char.ToLowerInvariant(b[j])) { i++; j++; continue; }
            if (++edits > 1) return false;
            if (diff == 1) i++; else { i++; j++; }
        }
        return edits + (a.Length - i) + (b.Length - j) <= 1;
    }

    private static int Find(string text, string word) => CultureInfo.InvariantCulture.CompareInfo.IndexOf(text, word, Loose);
}

/// <summary>The Ctrl+K overlay. Entries are collected each time it opens, so pages hidden outside developer
/// mode never show up and labels follow the current language.</summary>
public sealed class GlobalSearchViewModel : LocalizedObject
{
    private const int MaxResults = 40;
    private readonly Func<IEnumerable<SearchEntry>> _collect;
    private List<SearchEntry> _entries = new();

    public GlobalSearchViewModel(Func<IEnumerable<SearchEntry>> collect)
    {
        _collect = collect;
        OpenCommand = new RelayCommand(_ => Open());
        CloseCommand = new RelayCommand(_ => IsOpen = false);
        RunCommand = new RelayCommand(p =>
        {
            // Enter on an empty list shows what there is at a higher level.
            if ((p as SearchEntry ?? Selected) is { } entry) Run(entry);
            else ShowMore();
        });
        ShowMoreCommand = new RelayCommand(_ => ShowMore());
    }

    public RelayCommand ShowMoreCommand { get; }
    private bool _showHidden;
    private int _moreCount;
    private UsageLevel _moreLevel;
    public bool HasMore => _moreCount > 0;
    public string MoreText => Localizer.Format("shell.search.more", _moreCount, Localizer.T($"usage.{UsageLevels.Key(_moreLevel)}.name"));
    /// <summary>Nothing to list and nothing further to offer.</summary>
    public bool HasNothing => HasNoResults && !HasMore;

    private void ShowMore()
    {
        if (!HasMore) return;
        _showHidden = true;
        Update();
    }

    public RelayCommand OpenCommand { get; }
    public RelayCommand CloseCommand { get; }
    public RelayCommand RunCommand { get; }

    private bool _isOpen;
    public bool IsOpen { get => _isOpen; private set => Set(ref _isOpen, value); }

    private string _query = "";
    public string Query { get => _query; set { if (Set(ref _query, value)) { _showHidden = false; Update(); } } }

    private IReadOnlyList<SearchEntry> _results = Array.Empty<SearchEntry>();
    public IReadOnlyList<SearchEntry> Results { get => _results; private set => Set(ref _results, value); }
    public bool HasNoResults => _results.Count == 0;

    private SearchEntry? _selected;
    public SearchEntry? Selected { get => _selected; set => Set(ref _selected, value); }

    public void Open()
    {
        _entries = _collect().ToList();
        _query = "";
        _showHidden = false;
        OnPropertyChanged(nameof(Query));
        Update();
        IsOpen = true;
    }

    public void Move(int step)
    {
        if (_results.Count == 0) return;
        var at = Selected == null ? -1 : _results.ToList().IndexOf(Selected);
        Selected = _results[((at + step) % _results.Count + _results.Count) % _results.Count];
    }

    private void Update()
    {
        var hidden = _showHidden || _query.Trim().Length == 0
            ? new List<SearchEntry>()
            : SearchRanking.Rank(_entries.Where(e => e.HiddenAt != null), _query, int.MaxValue);
        _moreCount = hidden.Count;
        _moreLevel = hidden.Count == 0 ? default : hidden.Max(e => e.HiddenAt!.Value);
        Results = SearchRanking.Rank(_entries.Where(e => _showHidden || e.HiddenAt == null), _query, MaxResults);
        Selected = _results.FirstOrDefault();
        OnPropertyChanged(nameof(HasNoResults));
        OnPropertyChanged(nameof(HasNothing));
        OnPropertyChanged(nameof(HasMore));
        OnPropertyChanged(nameof(MoreText));
    }

    private void Run(SearchEntry? entry)
    {
        if (entry == null) return;
        IsOpen = false;
        entry.Run();
    }
}
