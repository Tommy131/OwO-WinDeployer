using System.Collections.ObjectModel;
using System.Windows.Media;
using OwOWinDeployer.Core.I18n;

namespace OwOWinDeployer.App.ViewModels.Shell;

/// <summary>A button of the pet's panel. <paramref name="Key"/> is set for the ones the user can change.</summary>
public sealed record PanelTile(string Glyph, string Text, Action Run, string? Key = null, ImageSource? Icon = null)
{
    public bool IsOwn => Key != null;
    public bool HasIcon => Icon != null;
}

/// <summary>Something for the pet, with how much of it is left; water has no number.</summary>
public sealed record PanelTreat(Snack Snack, int? Left)
{
    public string Name => SnackNames.Of(Snack);
    public string Tip
    {
        get
        {
            if (Snack == Snack.Water) return Name;
            var n = Snacks.Nutrition(Snack);
            return $"{Name} ({n.Calories} kcal · +{n.Fullness}%)";
        }
    }
    public string LeftText => Left is { } n ? $"× {n}" : "";
    public bool IsThere => Left is not <= 0;
    public string Spoken => $"{Name} {LeftText}".Trim();
}

public static class SnackNames
{
    public static string Of(Snack snack) => Localizer.T("pets.snack." + snack.ToString().ToLowerInvariant());
}

/// <summary>The shortcuts the user chose, in order.</summary>
public sealed class PanelShortcuts(IEnumerable<string> keys, Action<IReadOnlyList<string>> save)
{
    public const int Most = 6;
    public const string AppPrefix = "app:";
    private readonly List<string> _keys = keys.Distinct().Take(Most).ToList();

    public IReadOnlyList<string> Keys => _keys;
    public bool IsFull => _keys.Count >= Most;
    public bool Has(string key) => _keys.Contains(key);

    /// <summary>Forget what no longer exists, such as removed software. Saved with the next change by the user.</summary>
    public void Keep(Func<string, bool> exists) => _keys.RemoveAll(k => !exists(k));

    public bool Add(string key)
    {
        if (key.Length == 0 || IsFull || Has(key)) return false;
        _keys.Add(key);
        save(_keys);
        return true;
    }

    public bool Remove(string key)
    {
        if (!_keys.Remove(key)) return false;
        save(_keys);
        return true;
    }

    /// <summary>Put it at this place among the shortcuts; places outside mean the nearest one.</summary>
    public bool Move(string key, int place)
    {
        var from = _keys.IndexOf(key);
        place = Math.Clamp(place, 0, Math.Max(0, _keys.Count - 1));
        if (from < 0 || from == place) return false;
        _keys.RemoveAt(from);
        _keys.Insert(place, key);
        save(_keys);
        return true;
    }
}

/// <summary>A search result in the panel, with what its shortcut button does.</summary>
public sealed record PanelResult(SearchEntry Entry, bool IsShortcut, bool IsFull)
{
    public bool HasButton => IsShortcut || Entry.CanBeShortcut;
    public bool CanPress => IsShortcut || !IsFull;
    public string ButtonGlyph => IsShortcut ? "\uE73E" : "\uE710";
    public string ButtonText => Localizer.T(IsShortcut ? "panel.unpin" : IsFull ? "panel.full" : "panel.pin");
    public bool IsMissing => Entry is { Kind: SearchKind.App, Installed: false };
}

/// <summary>The panel that opens on a right click on the pet: search, the user's shortcuts, and what is left of the
/// AI quotas. The first and the last shortcut are fixed. Running anything closes it.</summary>
public sealed class PetPanelViewModel : ObservableObject
{
    private readonly PanelShortcuts _shortcuts;
    private readonly PanelTile _first, _last;
    private readonly Dictionary<string, SearchEntry> _entries;
    internal PetCare? Care { get; }

    public PetPanelViewModel(Func<IEnumerable<SearchEntry>> collect, Action showMainWindow, PanelShortcuts shortcuts, PanelTile first, PanelTile last, IReadOnlyList<PanelTile> petActions, QuotaViewModel quota, string moodText = "", IReadOnlyList<PanelTile>? moods = null, ITreatTaker? taker = null, PetCare? care = null, PetDesign? pet = null)
    {
        Care = care;
        if (care?.CanCare == false)
        {
            petActions = petActions.Where(a => a.Glyph is not ("\uE805" or "\uEA92" or "\uEB51" or "\uE708")).ToList();
            moods = null;
            taker = null;
        }
        (_shortcuts, _first, _last, PetActions, Quota) = (shortcuts, first, last, petActions, quota);
        (MoodText, Moods) = (moodText, moods ?? Array.Empty<PanelTile>());
        Taker = taker;
        if (taker != null && care != null && pet != null) Treats = pet.Menu.Select(s => new PanelTreat(s, care.Left(pet.Id, s))).Append(new PanelTreat(Snack.Water, null)).ToList();
        ServeCommand = new RelayCommand(p => { if (p is not PanelTreat t) return; Closed?.Invoke(); Taker?.Serve(t.Snack); }, p => p is PanelTreat { IsThere: true });
        var entries = collect().Select(e => e.OpensWindow ? e with { Run = () => { showMainWindow(); e.Run(); }, Shortcut = e.Shortcut } : e).ToList();
        _entries = entries.Where(e => e.CanBeShortcut).GroupBy(e => e.Key).ToDictionary(g => g.Key, g => g.First());
        // Software whose state is not known yet is not gone.
        var checking = entries.Where(e => e is { Kind: SearchKind.App, Installed: null }).Select(e => e.Key).ToHashSet();
        shortcuts.Keep(k => _entries.ContainsKey(k) || checking.Contains(k));
        foreach (var e in entries.Where(e => checking.Contains(e.Key) && shortcuts.Has(e.Key))) _entries[e.Key] = e;

        Search = new GlobalSearchViewModel(() => entries);
        Search.PropertyChanged += (_, e) =>
        {
            if (e.PropertyName == nameof(GlobalSearchViewModel.Query)) { OnPropertyChanged(nameof(IsSearching)); OnPropertyChanged(nameof(IsNotSearching)); IsEditing = false; }
            if (e.PropertyName == nameof(GlobalSearchViewModel.Results)) ShowResults();
            if (e.PropertyName == nameof(GlobalSearchViewModel.IsOpen) && !Search.IsOpen) Closed?.Invoke();
        };
        RunCommand = new RelayCommand(p => { if (p is not PanelTile tile || IsEditing && tile.IsOwn) return; Closed?.Invoke(); tile.Run(); });
        PinCommand = new RelayCommand(p => { if (p is PanelResult r) TogglePin(r.Entry); });
        RemoveCommand = new RelayCommand(p => { if (p is PanelTile { Key: { } key } && _shortcuts.Remove(key)) ShowTiles(); });
        BackCommand = new RelayCommand(p => Step(p, -1), p => CanStep(p, -1));
        ForwardCommand = new RelayCommand(p => Step(p, 1), p => CanStep(p, 1));
        DoneCommand = new RelayCommand(_ => IsEditing = false);
        ChooseHomeCommand = new RelayCommand(_ => { Closed?.Invoke(); PetFollowText.Choose(Care?.Following, pet == null ? null : Care?.DisplayName(pet)); });
        RecoverPetCommand = new RelayCommand(_ => { Closed?.Invoke(); PetFollowText.Recover(Care?.Following); });
        MovePetCommand = new RelayCommand(_ => { if (Care?.Following?.RequestMove(PetMoveReason.Asked) == true) Closed?.Invoke(); });
        ShowTiles();
        Search.Open();
    }

    /// <summary>The panel is done and should disappear.</summary>
    public event Action? Closed;

    public string FollowStatus => PetFollowText.Status(Care?.Following);
    public bool CanChooseHome => Care?.Following?.CanChoose == true;
    public bool CanRecoverPet => Care?.Following?.CanRecover == true;
    public RelayCommand ChooseHomeCommand { get; }
    public RelayCommand RecoverPetCommand { get; }
    public RelayCommand MovePetCommand { get; }
    public bool HasPetMove => Care?.Following?.MovePeerName != null;
    public bool CanMovePet => HasPetMove && Care?.Following?.MoveProblem == null;
    public string MovePetText => PetFollowText.Move(Care?.Following);
    public string? MovePetTip => PetFollowText.MoveTip(Care?.Following);

    internal void UpdateHome()
    {
        OnPropertyChanged(nameof(FollowStatus));
        OnPropertyChanged(nameof(CanChooseHome));
        OnPropertyChanged(nameof(CanRecoverPet));
        OnPropertyChanged(nameof(HasPetMove));
        OnPropertyChanged(nameof(CanMovePet));
        OnPropertyChanged(nameof(MovePetText));
        OnPropertyChanged(nameof(MovePetTip));
    }

    public GlobalSearchViewModel Search { get; }
    /// <summary>The fixed first one, the user's, and the fixed last one.</summary>
    public ObservableCollection<PanelTile> Tiles { get; } = new();
    public IReadOnlyList<PanelTile> PetActions { get; }
    /// <summary>Null while the pet cannot be given anything.</summary>
    public ITreatTaker? Taker { get; }
    public IReadOnlyList<PanelTreat> Treats { get; } = Array.Empty<PanelTreat>();
    public bool HasTreats => Treats.Count > 0;
    public RelayCommand ServeCommand { get; }
    public QuotaViewModel Quota { get; }
    /// <summary>What the pet hears, and what it could be instead. Empty without music.</summary>
    public string MoodText { get; }
    public bool HasMoodText => MoodText.Length > 0;
    public IReadOnlyList<PanelTile> Moods { get; }
    public bool HasMoods => Moods.Count > 0;
    public IReadOnlyList<PanelResult> Results { get; private set; } = Array.Empty<PanelResult>();
    public bool IsSearching => Search.Query.Trim().Length > 0;
    public bool IsNotSearching => !IsSearching;
    /// <summary>There is room for another shortcut.</summary>
    public bool HasRoom => !_shortcuts.IsFull;

    public RelayCommand RunCommand { get; }
    public RelayCommand PinCommand { get; }
    public RelayCommand RemoveCommand { get; }
    public RelayCommand BackCommand { get; }
    public RelayCommand ForwardCommand { get; }
    public RelayCommand DoneCommand { get; }

    private bool _isEditing;
    /// <summary>The shortcuts can be dragged and removed, and do not run.</summary>
    public bool IsEditing { get => _isEditing; set => Set(ref _isEditing, value); }

    /// <summary>Make it a shortcut, or no longer one.</summary>
    public void TogglePin(SearchEntry entry)
    {
        if (!(_shortcuts.Has(entry.Key) ? _shortcuts.Remove(entry.Key) : entry.CanBeShortcut && _shortcuts.Add(entry.Key))) return;
        ShowTiles();
        ShowResults();
    }

    /// <summary>Move a shortcut to a place among all tiles, where 0 is the fixed first one.</summary>
    public void Move(string key, int tile) { if (_shortcuts.Move(key, tile - 1)) ShowTiles(); }

    private bool CanStep(object? p, int step) => p is PanelTile { Key: { } key } && _shortcuts.Keys.ToList().IndexOf(key) + step is var to && to >= 0 && to < _shortcuts.Keys.Count;
    private void Step(object? p, int step) { if (CanStep(p, step)) Move(((PanelTile)p!).Key!, _shortcuts.Keys.ToList().IndexOf(((PanelTile)p!).Key!) + step + 1); }

    private void ShowTiles()
    {
        var wanted = _shortcuts.Keys.Select(k => _entries[k]).Select(e => new PanelTile(e.Glyph, e.ShortTitle ?? e.Title, e.Shortcut ?? e.Run, e.Key, e.Icon)).Prepend(_first).Append(_last).ToList();
        // Tiles that stay keep their button, so that one being dragged is not replaced under the pointer.
        for (var i = 0; i < wanted.Count; i++)
        {
            var at = Tiles.Select((t, n) => (t, n)).Where(x => x.n >= i && x.t.Key == wanted[i].Key && x.t.Text == wanted[i].Text).Select(x => (int?)x.n).FirstOrDefault();
            if (at == null) Tiles.Insert(i, wanted[i]);
            else if (at != i) Tiles.Move(at.Value, i);
        }
        while (Tiles.Count > wanted.Count) Tiles.RemoveAt(Tiles.Count - 1);
        if (_shortcuts.Keys.Count == 0) IsEditing = false;
        OnPropertyChanged(nameof(HasRoom));
    }

    private void ShowResults()
    {
        var selected = Search.Selected;
        Results = Search.Results.Select(e => new PanelResult(e, _shortcuts.Has(e.Key), _shortcuts.IsFull)).ToList();
        OnPropertyChanged(nameof(Results));
        if (selected != null && Search.Results.Contains(selected)) Search.Selected = selected;
    }
}
