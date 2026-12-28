using System.Diagnostics;
using System.IO;
using System.Net.Http;
using System.Text.Json;
using System.Text;
using System.Windows;
using System.Windows.Input;
using OwOWinDeployer.App.Services.Pets;
using OwOWinDeployer.Core.I18n;

namespace OwOWinDeployer.App.ViewModels.Tools;

/// <summary>A pet on the page.</summary>
public sealed record PetCard(PetDesign Design, string Note, bool IsCurrent, bool CanUse, bool CanInstall, bool CanRemove, PetEntry? Entry, PetStatus? Status = null, string DisplayName = "")
{
    public string Name => DisplayName.Length > 0 ? DisplayName : Design.Name;
    public string About => Design.About;
    public bool HasStatus => Status != null;
}

/// <summary>One of today's tasks. Whether it is done shows in a symbol and a word.</summary>
public sealed record TaskRow(DailyTask Task, bool IsDone, string Text)
{
    public string State => Localizer.T(IsDone ? "pets.task.done" : "pets.task.open");
    public string Mark => IsDone ? "\uE73E" : "\uE76C";
    public string Spoken => $"{Text}: {State}";
}

/// <summary>A mood to choose when the guess was wrong.</summary>
public sealed record MoodChoice(MusicMood Mood, bool IsCurrent)
{
    public static readonly MusicMood[] All = { MusicMood.Happy, MusicMood.Wild, MusicMood.Calm, MusicMood.Tender, MusicMood.Sad };
    public string Name => NameOf(Mood);
    public static string NameOf(MusicMood mood) => Localizer.T("pets.mood." + mood.ToString().ToLowerInvariant());
}

/// <summary>宠物小窝: choose the desktop pet, see how each one is, look after the pantry, change what the pet does, make one,
/// and get the ones other people made.</summary>
public sealed class PetsViewModel : LocalizedObject
{
    private IReadOnlyList<PetDesign>? _offered;
    private readonly PetCare _care;
    private readonly Dictionary<PetDesign, PetStatus> _statuses = new();

    public PetsViewModel() : this(PetCare.Shared) { }

    public PetsViewModel(PetCare care)
    {
        _care = care;
        ShowMineCommand = new RelayCommand(_ => Select(0));
        ShowPantryCommand = new RelayCommand(_ => Select(1));
        ShowOptionsCommand = new RelayCommand(_ => Select(2));
        ShowMakeCommand = new RelayCommand(_ => Select(3));
        PreviousCommand = new RelayCommand(_ => Go(-1));
        NextCommand = new RelayCommand(_ => Go(1));
        LookCommand = new RelayCommand(p => { if (p is PetCard card) Picked = card; });
        BondCommand = new RelayCommand(_ => { if (_picked?.Status is { } status) ModalWindow.Show(new PetBondDialog(new PetBondViewModel(status, _care, DateOnly.FromDateTime(DateTime.Now)))); });
        HomeCommand = new RelayCommand(_ => OpenHome());
        TryReminderCommand = new RelayCommand(_ => { if (CanCare) TryReminder?.Invoke(PetLibrary.Get(_settings?.KeyWidgetPet)); });
        FeedCommand = new RelayCommand(p => { if (p is PantryShelf shelf) Feed(shelf); });
        RenameCommand = new RelayCommand(p => { if (p is PetCard card) RenamePet(card); }, _ => CanEditPets);
        ExchangeCommand = new RelayCommand(_ => OpenExchange(), _ => CanEditPets);
        ShowCommand = new RelayCommand(_ => { if (_settings is { } s) { s.KeyWidgetShowPet = true; s.ShowKeyWidget = true; } });
        ResetNightsCommand = new RelayCommand(_ => { if (Dialogs.ConfirmDanger(Localizer.T("pets.nights.resetAsk"), Localizer.T("pets.nights.reset"), Localizer.T("pets.nights.reset"))) _care.ResetNights(DateTime.UtcNow); }, _ => CanCare);
        _care.Changed += UpdateCare;
        _care.BundleReplaced += () => { _statuses.Clear(); Refresh(); OnPropertyChanged(nameof(HasPetsToBringBack)); };
        _care.SyncCopyChanged += () => { Refresh(); UpdateTasks(); OnPropertyChanged(nameof(FollowStatus)); };
        _care.HomeChanged += FollowChanged;
        ChooseHomeCommand = new RelayCommand(_ => PetFollowText.Choose(_care.Following, Current?.Name));
        BringBackPetsCommand = new RelayCommand(_ => PetFollowText.BringBack(_care, _settings?.KeyWidgetPet ?? "owl", id => { if (_settings is { } settings) settings.KeyWidgetPet = id; }));
        RecoverPetCommand = new RelayCommand(_ => PetFollowText.Recover(_care.Following));
        ResetPetHomeCommand = new RelayCommand(_ => PetFollowText.Reset(_care.Following));
        ShowDamagedCommand = new RelayCommand(_ => { if (_care.Household.Trouble?.File is { } file) Try(() => ShellOps.RevealInExplorer(file)); });
        DismissTroubleCommand = new RelayCommand(_ => _care.DismissTrouble());
        UseCommand = new RelayCommand(p => { if (p is PetCard c) Use(c.Design.Id); }, _ => CanEditPets);
        InstallCommand = new RelayCommand(p => { if (p is PetCard c) Try(() => Install(c.Design)); }, _ => CanEditPets);
        RemoveCommand = new RelayCommand(p => { if (p is PetCard { Entry: { } entry } c) Remove(entry, c.Name); }, _ => CanEditPets);
        CopyCommand = new RelayCommand(p => { if (p is PetCard c) Try(() => { ShellOps.RevealInExplorer(PetLibrary.SaveAsTemplate(c.Design)); Note = Localizer.T("pets.copied"); }); }, _ => CanCare);
        ImportCommand = new RelayCommand(_ => Import(), _ => CanEditPets);
        FolderCommand = new RelayCommand(_ => Try(() => { Directory.CreateDirectory(PetLibrary.Folder); PetLibrary.Watch(); Open(PetLibrary.Folder); }));
        GuideCommand = new RelayCommand(_ => Try(() => Open(PetCommunity.GuideUrl + (Localizer.Current == "zh" ? "Desktop-Pet-zh" : "Desktop-Pet"))));
        TeachCommand = new RelayCommand(p => { if (p is MoodChoice c) Teach(c.Mood); }, _ => CanEditPets);
        LoveSongCommand = new RelayCommand(_ => { if (MusicEar.Shared.Now != null && MusicEar.Shared.Song is { } song) Favourite(song, true); }, _ => CanEditPets);
        ForgetSongCommand = new RelayCommand(p => { if (p is string song) Favourite(song, false); }, _ => CanEditPets);
        HearMusicCommand = new RelayCommand(_ => { if (_settings is { } s) { s.KeyWidgetMusic = true; Listen(); } });
        ForgetMoodCommand = new RelayCommand(_ => Teach(null), _ => CanEditPets);
        BrowseCommand = new RelayCommand(_ => _ = BrowseAsync(), _ => !IsBusy);
        PetLibrary.Changed += Refresh;
    }

    /// <summary>Set once by the shell: the pet and its switches are ordinary settings.</summary>
    public SettingsViewModel? Settings
    {
        get => _settings;
        set
        {
            _settings = value;
            if (value == null) return;
            value.PropertyChanged += (_, e) =>
            {
                if (e.PropertyName is nameof(SettingsViewModel.ShowKeyWidget) or nameof(SettingsViewModel.KeyWidgetShowPet))
                    {
                    foreach (var name in new[] { nameof(IsHidden), nameof(CanShow), nameof(IsHere) }) OnPropertyChanged(name);
                    UpdateHomes();
                }
            };
            ShowCommand = new RelayCommand(_ => { value.KeyWidgetShowPet = true; value.ShowKeyWidget = true; });
            Refresh();
        }
    }
    private SettingsViewModel? _settings;

    public bool CanCare => _care.CanCare;
    public bool CanEditPets => CanCare || _care.Following?.CanAskOwner == true;
    public string SyncNotice => _care.Following?.SyncNoticeKey is { } key ? Localizer.T(key) : "";
    public bool HasPetsToBringBack => _care.HasKeptPets;
    public RelayCommand BringBackPetsCommand { get; }
    public bool HabitsShared => _care.Following?.HabitsShared == true;
    public string FollowStatus => PetFollowText.Status(_care.Following);
    public string FollowError => _care.Following?.ErrorKey is { } key ? Localizer.T(key) : "";
    public bool HasFollowStatus => FollowStatus.Length != 0 || FollowError.Length != 0;
    public bool CanChooseHome => _care.Following?.CanChoose == true;
    public bool CanRecoverPet => _care.Following?.CanRecover == true;
    public bool CanResetPetHome => _care.Following?.CanReset == true;
    public RelayCommand ChooseHomeCommand { get; }
    public RelayCommand RecoverPetCommand { get; }
    public RelayCommand ResetPetHomeCommand { get; }

    private void FollowChanged()
    {
        UpdateTasks();
        UpdateHomes();
        CommandManager.InvalidateRequerySuggested();
        foreach (var name in new[] { nameof(CanCare), nameof(HasPetsToBringBack), nameof(HabitsShared), nameof(FollowStatus), nameof(FollowError), nameof(HasFollowStatus),
            nameof(CanChooseHome), nameof(CanRecoverPet), nameof(CanResetPetHome), nameof(CanFeed), nameof(CanEditPets),
            nameof(CanShow), nameof(IsHere), nameof(SyncNotice) }) OnPropertyChanged(name);
    }

    // ── the parts of the page ──
    private int _tab;
    public bool IsMineTab => _tab == 0;
    public bool IsPantryTab => _tab == 1;
    public bool IsOptionsTab => _tab == 2;
    public bool IsMakeTab => _tab == 3;
    public RelayCommand ShowMineCommand { get; }
    public RelayCommand ShowPantryCommand { get; }
    public RelayCommand ShowOptionsCommand { get; }
    public RelayCommand ShowMakeCommand { get; }

    private void Select(int tab)
    {
        _tab = tab;
        Note = Error = "";
        foreach (var name in new[] { nameof(IsMineTab), nameof(IsPantryTab), nameof(IsOptionsTab), nameof(IsMakeTab) }) OnPropertyChanged(name);
    }

    // ── when the saved friendship could not be read ──
    public string TroubleText => _care.IsWaiting ? Localizer.T("pets.save.waiting") : _care.Household.Trouble switch
    {
        { Kind: PetTroubleKind.Partly, Items: var items } => Localizer.Format("pets.save.partly", items),
        { Kind: PetTroubleKind.Backup, Backup: var day } => Localizer.Format("pets.save.backup", day?.ToString("d") ?? "?"),
        { Kind: PetTroubleKind.Lost } => Localizer.T("pets.save.lost"),
        _ => "",
    };
    public bool HasTrouble => TroubleText.Length > 0;
    public bool CanDismissTrouble => !_care.IsWaiting;
    public bool CanShowDamaged => !_care.IsWaiting && File.Exists(_care.Household.Trouble?.File);
    public RelayCommand ShowDamagedCommand { get; }
    public RelayCommand DismissTroubleCommand { get; }

    // ── how they are ──
    private readonly PetLines _lines = new(new Random());
    private PetCard? _picked;
    private string _says = "";
    /// <summary>The pet on the stage. Looking at one does not choose it yet.</summary>
    public PetCard? Picked { get => _picked; private set { if (Set(ref _picked, value)) ShowPicked(); } }
    /// <summary>Its place in <see cref="Mine"/>.</summary>
    public int PickedIndex
    {
        get => _picked == null ? 0 : Math.Max(0, Mine.ToList().IndexOf(_picked));
        set { if (Mine.Count > 0) Picked = Mine[(value % Mine.Count + Mine.Count) % Mine.Count]; }
    }
    public RelayCommand PreviousCommand { get; }
    public RelayCommand NextCommand { get; }
    public RelayCommand LookCommand { get; }
    /// <summary>Opens where the friendship comes from.</summary>
    public RelayCommand BondCommand { get; }
    public RelayCommand TryReminderCommand { get; }
    /// <summary>Sends a notification from this pet; set by the shell.</summary>
    public Action<PetDesign>? TryReminder { get; set; }
    private void Go(int by) => PickedIndex += by;

    /// <summary>What it says as it steps forward.</summary>
    public string Says { get => _says; private set => Set(ref _says, value); }
    public string PlaceText => Localizer.Format("pets.stage.place", PickedIndex + 1, Mine.Count);
    public bool CanPick => _picked is { IsCurrent: false };
    /// <summary>It is the chosen one, but cannot be seen.</summary>
    public bool CanShow => CanCare && _picked is { IsCurrent: true } && IsHidden;
    public bool IsHere => CanCare && _picked is { IsCurrent: true } && !IsHidden;
    public bool IsElsewhere => !CanCare && _picked is { IsCurrent: true };

    // ── their homes ──
    /// <summary>In the order of <see cref="Mine"/>.</summary>
    public IReadOnlyList<PetHomeLook> Homes { get; private set; } = Array.Empty<PetHomeLook>();
    public RelayCommand HomeCommand { get; }
    /// <summary>Somebody who is out says nothing here.</summary>
    public bool IsAtHome => _picked == null || PlaceOf(_picked) == PetPlace.Home;
    public string HomeTitle => _picked == null ? "" : PetHomes.TitleOf(_picked.Design.Id);
    public string HomeCount => _picked == null ? "" : PetHomeViewModel.CountOf(_care, _picked.Design.Id);
    public bool HasNewPiece => _picked != null && Pieces(_picked.Design.Id).Any(k => !SettingsStore.Load().PetHomeSeen.Contains(PetHomeViewModel.SeenKey(_picked.Design.Id, k)));
    public string HomeSpoken => $"{HomeTitle}, {HomeCount}" + (HasNewPiece ? ", " + Localizer.T("pets.home.new") : "");
    public string AboutText => _picked == null ? "" : IsAtHome ? _picked.About : Localizer.T(Pieces(_picked.Design.Id).Count > 0 ? "pets.home.away" : "pets.home.awayEmpty");
    public string StageText => _picked == null ? "" : string.Join(", ", new[] { PlaceText, HomeTitle, HomeCount, IsHere ? Localizer.T("pets.stage.here") : IsElsewhere ? Localizer.T("pets.home.elsewhere") : "" }.Where(t => t.Length > 0));

    private PetPlace PlaceOf(PetCard card) => !card.IsCurrent ? PetPlace.Home : !CanCare ? PetPlace.Elsewhere : IsHidden ? PetPlace.Home : PetPlace.Desk;
    private IReadOnlyList<string> Pieces(string pet)
    {
        var had = _care.Household.Pets.GetValueOrDefault(pet)?.Home?.Had;
        return had == null ? Array.Empty<string>() : PetHomes.Of(pet).Where(p => had.ContainsKey(p.Key)).Select(p => p.Key).ToList();
    }

    private void UpdateHomes()
    {
        var homes = Mine.Select(c => new PetHomeLook(PlaceOf(c), Pieces(c.Design.Id))).ToList();
        if (!homes.SequenceEqual(Homes)) { Homes = homes; OnPropertyChanged(nameof(Homes)); }
        foreach (var name in new[] { nameof(IsAtHome), nameof(IsElsewhere), nameof(HomeTitle), nameof(HomeCount), nameof(HasNewPiece), nameof(HomeSpoken), nameof(AboutText), nameof(StageText) }) OnPropertyChanged(name);
    }

    private void OpenHome()
    {
        if (_picked is not { } card) return;
        var settings = SettingsStore.Load();
        var grey = Application.Current?.TryFindResource("TextSecondary") is System.Windows.Media.SolidColorBrush brush ? brush.Color : System.Windows.Media.Colors.Gray;
        var (home, shown) = (new PetHomeViewModel(card.Design, _care, settings.PetHomeSeen, ThemeManager.IsDark, grey), Pieces(card.Design.Id));
        if (shown.Count(k => settings.PetHomeSeen.Add(PetHomeViewModel.SeenKey(card.Design.Id, k))) > 0) SettingsStore.Save(settings);
        UpdateHomes();
        ModalWindow.Show(new PetHomeDialog(home));
    }

    private void ShowPicked()
    {
        if (_picked is { Status: { } status } card)
        {
            if (_shelvesOf != card.Design)
            {
                _lines.Design = card.Design;
                Says = _lines.Pick(status.Occasion);
                _shelvesOf = card.Design;
                Shelves = card.Design.Menu.Append(Snack.Water).Select(s => new PantryShelf(s, card.Design, _care)).ToList();
                OnPropertyChanged(nameof(Shelves));
            }
        }
        foreach (var name in new[] { nameof(PickedIndex), nameof(PlaceText), nameof(CanPick), nameof(CanShow), nameof(IsHere), nameof(CanFeed), nameof(FeedText), nameof(RestingText) }) OnPropertyChanged(name);
        UpdateHomes();
    }

    private PetDesign? _shelvesOf;
    /// <summary>The pantry of the picked pet: what is on its menu, and water.</summary>
    public IReadOnlyList<PantryShelf> Shelves { get; private set; } = Array.Empty<PantryShelf>();
    /// <summary>Only the one on the desktop eats; the others rest.</summary>
    public bool CanFeed => CanCare && _picked is { IsCurrent: true };
    public string RestingText => Localizer.Format("pets.pantry.resting", _picked?.Name ?? "");
    public RelayCommand FeedCommand { get; }
    public RelayCommand RenameCommand { get; }
    public RelayCommand ExchangeCommand { get; }
    /// <summary>The pet on the desktop, when it can be given something; set by the shell.</summary>
    public Func<ITreatTaker?> Taker { get; set; } = () => null;
    public PetCard? Current => Mine.FirstOrDefault(c => c.IsCurrent);
    public string TogetherText => Localizer.Format("pets.together", _care.Household.DaysTogether);
    public string FeedText => Localizer.Format("pets.pantry.feed", _picked?.Name ?? "");
    public double KeysShare => 100.0 * _care.Household.KeysTowardsSnack / PetCare.KeysForSnack;
    public string KeysText => Localizer.Format("pets.pantry.keys", _care.Household.KeysTowardsSnack, PetCare.KeysForSnack);
    public string DailyText => Localizer.Format("pets.pantry.daily", PetCare.DailySnacks);
    public string TypingText => Localizer.Format("pets.pantry.typing", PetCare.KeysForSnack);
    public string SupplyCountdownText
    {
        get
        {
            var left = _care.NextSupplyIn(DateTime.UtcNow);
            if (left <= TimeSpan.Zero) return Localizer.T("pets.pantry.supplyReady");
            return Localizer.Format("pets.pantry.nextSupply", $"{(int)left.TotalHours}:{left.Minutes:00}");
        }
    }

    private void Feed(PantryShelf shelf)
    {
        Error = "";
        Note = "";
        foreach (var s in Shelves) s.ClearFeedback();
        if (Taker() is not { } taker) { shelf.SetFeedback(Localizer.T(Bedtime.IsNow ? "pets.pantry.asleep" : "pets.pantry.notHere")); return; }
        if (shelf.IsEmpty) { shelf.SetFeedback(Localizer.T("pets.pantry.empty")); return; }
        var outcome = taker.Serve(shelf.Snack);
        var key = outcome switch
        {
            Serving.Loved => "pets.pantry.fed.loved",
            Serving.Eaten => "pets.pantry.fed.eaten",
            Serving.Pushed => "pets.pantry.fed.pushed",
            Serving.Full => "pets.pantry.fed.full",
            Serving.Pestered => "pets.pantry.fed.pestered",
            _ => "pets.pantry.notHere",
        };
        shelf.SetFeedback(Localizer.T(key));
    }

    private void RenamePet(PetCard card)
    {
        if (!CanEditPets) return;
        var generation = _care.SaveGeneration;
        var user = _care.Household.UserName ?? "";
        var dlg = new PetRenameDialog(card.Name, card.Design.Name, user);
        if (ModalWindow.Show(dlg) != true) return;
        if (_care.SaveGeneration != generation || !Mine.Any(p => p.Design.Id == card.Design.Id)) return;
        var name = dlg.ResultName == card.Name ? null : dlg.ResultName;
        var newUser = dlg.UserName == user ? null : dlg.UserName;
        if (name == null && newUser == null) return;
        if (!CanCare) { _care.Following?.AskOwner(new(PetAction.Rename, card.Design.Id, Text: name, User: newUser)); return; }
        if (name != null) _care.Rename(card.Design.Id, name, DateTime.UtcNow);
        if (newUser != null) _care.CallUser(newUser, DateTime.UtcNow);
        Refresh();
    }

    private void OpenExchange()
    {
        if (!CanEditPets) return;
        var pets = Mine.Select(c => c.Design).ToList();
        if (pets.Count == 0) return;
        var dlg = new PetExchangeDialog(_care, pets, _picked?.Design.Id);
        ModalWindow.Show(dlg);
    }

    private void Favourite(string song, bool love)
    {
        if (_picked is not { } card) return;
        if (!CanCare)
        {
            song = song.Trim();
            if (song.Length > PetCare.MostSongLetters) song = song[..PetCare.MostSongLetters];
            _care.Following?.AskOwner(new(PetAction.Favourite, card.Design.Id, Text: song, Flag: love));
            return;
        }
        _care.LoveSong(card.Design.Id, song, love, DateTime.UtcNow);
        Listen();
    }

    private void Teach(MusicMood? mood)
    {
        if (MusicEar.Shared.Now == null) return;
        if (!CanCare)
        {
            if (MusicEar.Shared.Song is { } song) _care.Following?.AskOwner(new(PetAction.Mood, Text: SongMoods.Fingerprint(song), Mood: mood));
            return;
        }
        MusicEar.Shared.Teach(mood);
        Listen();
    }

    /// <summary>In place, so that nothing on the page is built again while somebody looks at it.</summary>
    private void UpdateCare()
    {
        foreach (var card in Mine) card.Status?.Update();
        foreach (var shelf in Shelves) shelf.Update();
        UpdateHomes();
        foreach (var name in new[] { nameof(TogetherText), nameof(KeysShare), nameof(KeysText), nameof(SupplyCountdownText), nameof(TroubleText), nameof(HasTrouble), nameof(CanDismissTrouble), nameof(CanShowDamaged), nameof(NightsText), nameof(HasNights) }) OnPropertyChanged(name);
    }

    public RelayCommand UseCommand { get; }
    public RelayCommand ResetNightsCommand { get; }
    private NightLog Nights => _care.Household.Nights;
    public bool HasNights => Nights.Late + Nights.AllNighters > 0;
    public string NightsText => Localizer.Format("pets.nights.count", Nights.Late, Nights.AllNighters)
        + (Nights.LastOn is { } last ? "\n" + Localizer.Format("pets.nights.last", last.ToString("d", System.Globalization.CultureInfo.GetCultureInfo(Localizer.Current))) : "");
    public RelayCommand InstallCommand { get; }
    public RelayCommand RemoveCommand { get; }
    public RelayCommand CopyCommand { get; }
    public RelayCommand ImportCommand { get; }
    public RelayCommand FolderCommand { get; }
    public RelayCommand GuideCommand { get; }
    public RelayCommand BrowseCommand { get; }
    public RelayCommand TeachCommand { get; }
    public RelayCommand LoveSongCommand { get; }
    public RelayCommand ForgetSongCommand { get; }
    public RelayCommand HearMusicCommand { get; }
    public RelayCommand ForgetMoodCommand { get; }
    public RelayCommand? ShowCommand { get; private set; }

    /// <summary>The chosen pet cannot be seen on the desktop.</summary>
    public bool IsHidden => _settings is { } s && !(s.ShowKeyWidget && s.KeyWidgetShowPet);

    public IReadOnlyList<PetCard> Mine { get; private set; } = Array.Empty<PetCard>();
    public IReadOnlyList<PetCard> Offered { get; private set; } = Array.Empty<PetCard>();
    public IReadOnlyList<BrokenPet> BrokenFiles { get; private set; } = Array.Empty<BrokenPet>();
    public string Problems { get; private set; } = "";
    public bool HasProblems => Problems.Length > 0;

    private string _note = "";
    public string Note { get => _note; private set => Set(ref _note, value); }
    private string _error = "";
    public string Error { get => _error; private set => Set(ref _error, value); }

    private bool _isBusy;
    public bool IsBusy { get => _isBusy; private set => Set(ref _isBusy, value); }
    private string _offerText = "";
    /// <summary>Why the list of other people's pets is empty.</summary>
    public string OfferText { get => _offerText; private set => Set(ref _offerText, value); }

    private string _hearing = "";
    /// <summary>What the pet hears right now.</summary>
    public string Hearing { get => _hearing; private set => Set(ref _hearing, value); }

    public DailyTasks? Tasks { get; set; }
    /// <summary>Opens the page with this key.</summary>
    public Action<string>? OpenPage { get; set; }
    private RelayCommand? _openTask;
    public RelayCommand OpenTaskCommand => _openTask ??= new(p => { if (p is TaskRow row) OpenPage?.Invoke(row.Task.PageKey); });
    public IReadOnlyList<TaskRow> TaskRows { get; private set; } = Array.Empty<TaskRow>();
    public bool ShowTasks => Tasks?.IsActive == true || !CanCare && TaskRows.Count > 0;
    public bool HasNoTasks => TaskRows.Count == 0;

    private void UpdateTasks()
    {
        var today = CanCare ? Tasks?.Today() : DailyTasks.SavedToday(_care.Household.Tasks);
        var rows = today?.Select(t => new TaskRow(t.Task, t.IsDone, Localizer.T(t.Task.TextKey))).ToList() ?? new();
        // Only when something differs, so that the keyboard focus stays where it is.
        if (!rows.SequenceEqual(TaskRows)) { TaskRows = rows; OnPropertyChanged(nameof(TaskRows)); }
        OnPropertyChanged(nameof(ShowTasks));
        OnPropertyChanged(nameof(HasNoTasks));
    }

    /// <summary>Called every second while the page is on screen.</summary>
    public void Listen()
    {
        UpdateTasks();
        var on = _settings?.KeyWidgetMusic == true && !IsHidden;
        // The ones that rest recover without anything being written.
        foreach (var card in Mine) card.Status?.Update();
        OnPropertyChanged(nameof(SupplyCountdownText));
        var ear = MusicEar.Shared;
        if (on) ear.AskForSong();
        var playback = ear.Playback;
        var remote = playback.RemoteText;
        var music = on ? playback.LocalGroove : null;
        Hearing = remote ?? (!on ? Localizer.T("pets.hear.wait") : Bedtime.IsNow ? Localizer.T("pets.hear.asleep") : Describe(music));
        CanTeach = music != null;
        var playing = music != null ? ear.Song : null;
        var liked = _picked is { } card2 && _care.LikesSong(card2.Design.Id, playing);
        IsMusicOff = remote == null && _settings?.KeyWidgetMusic == false;
        CanLoveSong = playing != null && !liked && _picked?.Status?.Songs.Count < PetCare.MostSongs;
        SongText = remote ?? (IsMusicOff ? Localizer.T("pets.songs.off")
            : playing != null ? Localizer.Format(liked ? "pets.songs.liked" : "pets.songs.playing", playing)
            : Localizer.T(music != null ? "pets.songs.noName" : "pets.songs.none"));
        IsTaught = music?.IsTaught == true;
        TeachText = ear.Song is { } song ? Localizer.Format(IsTaught ? "pets.teach.known" : "pets.teach.song", song) : Localizer.T("pets.teach.noName");
        var choices = MoodChoice.All.Select(m => new MoodChoice(m, music?.Mood == m)).ToList();
        if (!choices.SequenceEqual(Moods)) { Moods = choices; OnPropertyChanged(nameof(Moods)); }
    }

    public IReadOnlyList<MoodChoice> Moods { get; private set; } = Array.Empty<MoodChoice>();
    private bool _canLoveSong, _isMusicOff;
    private string _songText = "";
    /// <summary>What plays, or how to get a song into the list.</summary>
    public string SongText { get => _songText; private set => Set(ref _songText, value); }
    public bool CanLoveSong { get => _canLoveSong; private set => Set(ref _canLoveSong, value); }
    public bool IsMusicOff { get => _isMusicOff; private set => Set(ref _isMusicOff, value); }
    private bool _canTeach, _isTaught;
    private string _teachText = "";
    public bool CanTeach { get => _canTeach; private set => Set(ref _canTeach, value); }
    /// <summary>The user corrected this song.</summary>
    public bool IsTaught { get => _isTaught; private set => Set(ref _isTaught, value); }
    public string TeachText { get => _teachText; private set => Set(ref _teachText, value); }

    public static string Describe(Groove? music)
    {
        if (music is not { } m) return Localizer.T("pets.hear.none");
        if (m.Mood == MusicMood.Unknown) return Localizer.T("pets.hear.unknown");
        var mood = MoodChoice.NameOf(m.Mood);
        return m.HasBeat ? Localizer.Format("pets.hear.beat", mood, Math.Round(m.Bpm)) : Localizer.Format("pets.hear.now", mood);
    }

    private void Refresh()
    {
        var selected = _care.PendingKeyWidgetPet ?? _care.Following?.SelectedPetId ?? _settings?.KeyWidgetPet;
        var current = PetLibrary.Get(selected).Id;
        // The chosen pet stays on the stage when another one is chosen, here or on the other computer.
        var picked = _picked is { IsCurrent: false } looking ? looking.Design.Id : null;
        var cards = PetLibrary.Pets.Select(p => new PetCard(p.Design, p.IsBuiltIn ? Localizer.T("pets.builtIn") : By(p.Design), p.Design.Id == current, p.Design.Id != current, false, !p.IsBuiltIn, p, StatusOf(p.Design), _care.DisplayName(p.Design))).ToList();
        if (!Mine.SequenceEqual(cards))
        {
            Mine = cards;
            OnPropertyChanged(nameof(Mine));
            OnPropertyChanged(nameof(Current));
            Picked = Mine.FirstOrDefault(c => c.Design.Id == picked) ?? Mine.First(c => c.IsCurrent);
        }
        var have = PetLibrary.Pets.ToDictionary(p => p.Design.Id, p => p.Design.Source);
        var offered = (_offered ?? Array.Empty<PetDesign>()).Select(d => new PetCard(d, By(d), false, false, have.GetValueOrDefault(d.Id) != d.Source, false, null)).ToList();
        if (!Offered.SequenceEqual(offered)) { Offered = offered; OnPropertyChanged(nameof(Offered)); }
        BrokenFiles = PetLibrary.BrokenFiles;
        Problems = string.Join("\n", PetLibrary.Problems);
        foreach (var name in new[] { nameof(BrokenFiles), nameof(Problems), nameof(HasProblems), nameof(FeedText) }) OnPropertyChanged(name);
        UpdateCare();
    }

    private PetStatus StatusOf(PetDesign design) => _statuses.TryGetValue(design, out var status) ? status : _statuses[design] = new PetStatus(design, _care);

    private static string By(PetDesign d) => d.Author.Length > 0 ? Localizer.Format("pets.by", d.Author) : "";

    protected override void OnCultureChanged()
    {
        Note = Error = "";
        Refresh();
        foreach (var shelf in Shelves) shelf.RaiseAllPropertiesChanged();
        foreach (var status in _statuses.Values) { status.Update(); status.RaiseAllPropertiesChanged(); }
        ShowPicked();
        if (_picked?.Status is { } current) Says = _lines.Pick(current.Occasion);
        base.OnCultureChanged();
    }

    private void Use(string id)
    {
        if (!CanCare) { _care.Following?.AskOwner(new(PetAction.Select, id)); return; }
        if (_settings == null) return;
        _care.RememberEdit("selection");
        _settings.KeyWidgetPet = id;
        _care.Keep(DateTime.UtcNow);
        Note = Error = "";
        Refresh();
        Picked = Current;
    }

    private void Import()
    {
        var dialog = new Microsoft.Win32.OpenFileDialog { Title = Localizer.T("pets.import"), Filter = $"{Localizer.T("pets.file")}|*{PetLibrary.Extension}" };
        if (dialog.ShowDialog() == true) Import(dialog.FileName);
    }

    public void Import(string file) => Try(() => Install(PetDesign.Load(file)));

    private void Install(PetDesign design) => Install(design, () => Dialogs.Choose(
        Localizer.Format("pets.replace", string.Join(", ", PetLibrary.FilesOf(design.Id).Select(Path.GetFileName)), design.Name), Localizer.T("pets.import"), MessageBoxImage.Question,
        new DialogChoice(Localizer.T("pets.keepBoth"), IsDefault: true), new DialogChoice(Localizer.T("pets.replaceOld")), new DialogChoice(Localizer.T("common.cancel"), IsCancel: true)));

    /// <param name="ask">0 keeps both, 1 replaces the old one, anything else does nothing.</param>
    internal void Install(PetDesign design, Func<int> ask)
    {
        if (!CanEditPets) return;
        var generation = _care.SaveGeneration;
        var beside = false;
        if (!PetLibrary.IsBuiltInId(design.Id) && PetLibrary.Clashes(design))
        {
            var decision = ask();
            if (_care.SaveGeneration != generation || decision is not (0 or 1)) return;
            beside = decision == 0;
        }
        if (!CanCare) { _care.Following?.AskOwner(new(PetAction.Install, Flag: beside, Design: Encoding.UTF8.GetBytes(design.Source))); return; }
        if (beside) design = PetLibrary.InstallBeside(design);
        else PetLibrary.Install(design);
        _care.RememberEdit("design:" + design.Id);
        Use(design.Id);
        Note = Localizer.Format("pets.installed", design.Name);
    }

    private void Remove(PetEntry entry, string name)
    {
        var generation = _care.SaveGeneration;
        if (!Dialogs.ConfirmDanger(Localizer.Format("pets.removeAsk", name), Localizer.T("pets.remove"), Localizer.T("pets.remove"))) return;
        if (_care.SaveGeneration != generation) return;
        if (!CanCare) { _care.Following?.AskOwner(new(PetAction.Remove, entry.Design.Id)); return; }
        if (PetLibrary.Pets.FirstOrDefault(p => p.Design.Id == entry.Design.Id && !p.IsBuiltIn) is not { } current) return;
        Try(() =>
        {
            PetLibrary.Remove(current);
            _care.RememberEdit("design:" + entry.Design.Id);
            _care.SyncDesignRemoved(entry.Design.Id);
            if (_settings?.KeyWidgetPet == entry.Design.Id) Use(PetLibrary.DefaultId);
            else _care.Keep(DateTime.UtcNow);
            Note = "";
        });
    }

    private async Task BrowseAsync()
    {
        if (IsBusy) return;
        IsBusy = true;
        OfferText = Localizer.T("pets.loading");
        try
        {
            _offered = await PetCommunity.LoadAsync();
            OfferText = _offered.Count == 0 ? Localizer.T("pets.nothingYet") : "";
        }
        catch (HttpRequestException e) when (e.StatusCode == System.Net.HttpStatusCode.NotFound) { OfferText = Localizer.T("pets.nothingYet"); }
        catch (Exception e) when (e is HttpRequestException or TaskCanceledException or JsonException or InvalidOperationException or KeyNotFoundException) { OfferText = Localizer.Format("pets.offline", e.Message); }
        finally { IsBusy = false; }
        Refresh();
    }

    private void Try(Action action)
    {
        Error = "";
        try { action(); }
        catch (Exception e) when (e is PetDesignException or IOException or UnauthorizedAccessException or System.ComponentModel.Win32Exception) { Note = ""; Error = e.Message; }
    }

    private static void Open(string target) => Process.Start(new ProcessStartInfo(target) { UseShellExecute = true });
}
