using System.Diagnostics;
using System.IO;
using System.Net.Http;
using System.Text.Json;
using System.Windows;
using OwOWinDeployer.App.Services.Pets;
using OwOWinDeployer.Core.I18n;

namespace OwOWinDeployer.App.ViewModels.Tools;

/// <summary>A pet on the page.</summary>
public sealed record PetCard(PetDesign Design, string Note, bool IsCurrent, bool CanUse, bool CanInstall, bool CanRemove, PetEntry? Entry)
{
    public string Name => Design.Name;
    public string About => Design.About;
}

/// <summary>A mood to choose when the guess was wrong.</summary>
public sealed record MoodChoice(MusicMood Mood, bool IsCurrent)
{
    public static readonly MusicMood[] All = { MusicMood.Happy, MusicMood.Wild, MusicMood.Calm, MusicMood.Tender, MusicMood.Sad };
    public string Name => NameOf(Mood);
    public static string NameOf(MusicMood mood) => Localizer.T("pets.mood." + mood.ToString().ToLowerInvariant());
}

/// <summary>宠物小窝: choose the desktop pet, make one, and get the ones other people made.</summary>
public sealed class PetsViewModel : LocalizedObject
{
    private IReadOnlyList<PetDesign>? _offered;

    public PetsViewModel()
    {
        UseCommand = new RelayCommand(p => { if (p is PetCard c) Use(c.Design.Id); });
        InstallCommand = new RelayCommand(p => { if (p is PetCard c) Try(() => { PetLibrary.Install(c.Design); Use(c.Design.Id); Note = Localizer.Format("pets.installed", c.Name); }); });
        RemoveCommand = new RelayCommand(p => { if (p is PetCard { Entry: { } entry } c) Remove(entry, c.Name); });
        CopyCommand = new RelayCommand(p => { if (p is PetCard c) Try(() => { ShellOps.RevealInExplorer(PetLibrary.SaveAsTemplate(c.Design)); Note = Localizer.T("pets.copied"); }); });
        ImportCommand = new RelayCommand(_ => Import());
        FolderCommand = new RelayCommand(_ => Try(() => { Directory.CreateDirectory(PetLibrary.Folder); PetLibrary.Watch(); Open(PetLibrary.Folder); }));
        GuideCommand = new RelayCommand(_ => Try(() => Open(PetCommunity.GuideUrl + (Localizer.Current == "zh" ? "Desktop-Pet-zh.md" : "Desktop-Pet.md"))));
        TeachCommand = new RelayCommand(p => { if (p is MoodChoice c) { MusicEar.Shared.Teach(c.Mood); Listen(); } });
        ForgetMoodCommand = new RelayCommand(_ => { MusicEar.Shared.Teach(null); Listen(); });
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
                if (e.PropertyName is nameof(SettingsViewModel.ShowKeyWidget) or nameof(SettingsViewModel.KeyWidgetShowPet)) OnPropertyChanged(nameof(IsHidden));
            };
            ShowCommand = new RelayCommand(_ => { value.KeyWidgetShowPet = true; value.ShowKeyWidget = true; });
            Refresh();
        }
    }
    private SettingsViewModel? _settings;

    public RelayCommand UseCommand { get; }
    public RelayCommand InstallCommand { get; }
    public RelayCommand RemoveCommand { get; }
    public RelayCommand CopyCommand { get; }
    public RelayCommand ImportCommand { get; }
    public RelayCommand FolderCommand { get; }
    public RelayCommand GuideCommand { get; }
    public RelayCommand BrowseCommand { get; }
    public RelayCommand TeachCommand { get; }
    public RelayCommand ForgetMoodCommand { get; }
    public RelayCommand? ShowCommand { get; private set; }

    /// <summary>The chosen pet cannot be seen on the desktop.</summary>
    public bool IsHidden => _settings is { } s && !(s.ShowKeyWidget && s.KeyWidgetShowPet);

    public IReadOnlyList<PetCard> Mine { get; private set; } = Array.Empty<PetCard>();
    public IReadOnlyList<PetCard> Offered { get; private set; } = Array.Empty<PetCard>();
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

    /// <summary>Called every second while the page is on screen.</summary>
    public void Listen()
    {
        var on = _settings?.KeyWidgetMusic == true && !IsHidden;
        var ear = MusicEar.Shared;
        if (on) ear.AskForSong();
        var music = on ? ear.Now : null;
        Hearing = !on ? Localizer.T("pets.hear.wait") : Bedtime.IsNow ? Localizer.T("pets.hear.asleep") : Describe(music);
        CanTeach = music != null;
        IsTaught = music?.IsTaught == true;
        TeachText = ear.Song is { } song ? Localizer.Format(IsTaught ? "pets.teach.known" : "pets.teach.song", song) : Localizer.T("pets.teach.noName");
        var choices = MoodChoice.All.Select(m => new MoodChoice(m, music?.Mood == m)).ToList();
        if (!choices.SequenceEqual(Moods)) { Moods = choices; OnPropertyChanged(nameof(Moods)); }
    }

    public IReadOnlyList<MoodChoice> Moods { get; private set; } = Array.Empty<MoodChoice>();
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
        var current = PetLibrary.Get(_settings?.KeyWidgetPet).Id;
        Mine = PetLibrary.Pets.Select(p => new PetCard(p.Design, p.IsBuiltIn ? Localizer.T("pets.builtIn") : By(p.Design), p.Design.Id == current, p.Design.Id != current, false, !p.IsBuiltIn, p)).ToList();
        var have = PetLibrary.Pets.ToDictionary(p => p.Design.Id, p => p.Design.Source);
        Offered = (_offered ?? Array.Empty<PetDesign>()).Select(d => new PetCard(d, By(d), false, false, have.GetValueOrDefault(d.Id) != d.Source, false, null)).ToList();
        Problems = string.Join("\n", PetLibrary.Problems);
        foreach (var name in new[] { nameof(Mine), nameof(Offered), nameof(Problems), nameof(HasProblems) }) OnPropertyChanged(name);
    }

    private static string By(PetDesign d) => d.Author.Length > 0 ? Localizer.Format("pets.by", d.Author) : "";

    protected override void OnCultureChanged() { Note = Error = ""; Refresh(); }

    private void Use(string id)
    {
        if (_settings == null) return;
        _settings.KeyWidgetPet = id;
        Note = Error = "";
        Refresh();
    }

    private void Import()
    {
        var dialog = new Microsoft.Win32.OpenFileDialog { Title = Localizer.T("pets.import"), Filter = $"{Localizer.T("pets.file")}|*{PetLibrary.Extension}" };
        if (dialog.ShowDialog() == true) Import(dialog.FileName);
    }

    public void Import(string file) => Try(() =>
    {
        var design = PetDesign.Load(file);
        var old = PetLibrary.Pets.FirstOrDefault(p => p.Design.Id == design.Id && !p.IsBuiltIn);
        if (old != null && old.Design.Source != design.Source
            && Dialogs.Show(Localizer.Format("pets.replace", old.Design.Name, design.Name), Localizer.T("pets.import"), MessageBoxButton.YesNo, MessageBoxImage.Question) != MessageBoxResult.Yes) return;
        PetLibrary.Install(design);
        Use(design.Id);
        Note = Localizer.Format("pets.installed", design.Name);
    });

    private void Remove(PetEntry entry, string name)
    {
        if (Dialogs.Show(Localizer.Format("pets.removeAsk", name), Localizer.T("pets.remove"), MessageBoxButton.YesNo, MessageBoxImage.Warning) != MessageBoxResult.Yes) return;
        Try(() => { PetLibrary.Remove(entry); Note = ""; });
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
