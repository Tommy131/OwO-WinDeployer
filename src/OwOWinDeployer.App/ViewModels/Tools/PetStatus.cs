using OwOWinDeployer.App.Services.Pets;
using OwOWinDeployer.Core.I18n;

namespace OwOWinDeployer.App.ViewModels.Tools;

/// <summary>What is known about one snack: null while nobody has offered it.</summary>
public sealed record PetTasteNote(Snack Snack, Taste? Taste)
{
    public string Name => SnackNames.Of(Snack);
    public string Text => Localizer.T("pets.taste." + (Taste?.ToString().ToLowerInvariant() ?? "unknown"));
    /// <summary>Not by colour alone.</summary>
    public string Mark => Taste switch { Services.Pets.Taste.Loved => "\uEB52", Services.Pets.Taste.Fine => "\uE73E", Services.Pets.Taste.Disliked => "\uE711", _ => "\uE897" };
    public bool IsKnown => Taste != null;
    public bool IsLoved => Taste == Services.Pets.Taste.Loved;
    public string Spoken => $"{Name}: {Text}";
}

/// <summary>A station on the way to friendship.</summary>
public sealed record BondStep(string Name, bool IsReached, bool IsLast);

/// <summary>Something it wrote down, with what it drew beside it: a snack, or a symbol.</summary>
public sealed record DiaryNote(string Text, Snack? Snack = null, string Symbol = "")
{
    public bool HasSnack => Snack != null;
    public bool HasSymbol => Symbol.Length > 0;
}

/// <summary>One day in the diary.</summary>
/// <param name="Thought">What goes through its head right now; only on the page of today.</param>
public sealed record DiaryPage(DateOnly Day, DiaryNote? Thought, IReadOnlyList<DiaryNote> Notes)
{
    public string Date => Day.ToString("M", System.Globalization.CultureInfo.GetCultureInfo(Localizer.Current));
    public string Weekday => Day.ToString("dddd", System.Globalization.CultureInfo.GetCultureInfo(Localizer.Current));
    public bool HasThought => Thought != null;
    public bool Says(DiaryPage other) => Day == other.Day && Thought == other.Thought && Notes.SequenceEqual(other.Notes);
}

/// <summary>The diary of a pet, a page for each day, written by the pet itself.</summary>
public sealed class PetJournal : ObservableObject
{
    private IReadOnlyList<DiaryPage> _pages = Array.Empty<DiaryPage>();
    private int _at;

    public PetJournal()
    {
        OlderCommand = new RelayCommand(_ => Turn(-1), _ => _at > 0);
        NewerCommand = new RelayCommand(_ => Turn(1), _ => _at < _pages.Count - 1);
    }

    public RelayCommand OlderCommand { get; }
    public RelayCommand NewerCommand { get; }
    public DiaryPage? Page => _at < _pages.Count ? _pages[_at] : null;
    public int Number => _at + 1;
    public int Count => _pages.Count;
    public string PlaceText => Localizer.Format("pets.journal.page", Number, Count);
    public string PlaceShort => $"{Number} / {Count}";
    public bool IsOpen => _pages.Count > 0;

    private void Turn(int by)
    {
        var to = Math.Clamp(_at + by, 0, Math.Max(0, _pages.Count - 1));
        if (to == _at) return;
        _at = to;
        Raise(page: true);
    }

    /// <summary>The oldest first. Whoever reads an old page stays there; the open book otherwise shows the last one.</summary>
    public void Write(IReadOnlyList<DiaryPage> pages)
    {
        if (pages.Count == _pages.Count && pages.Zip(_pages).All(p => p.First.Says(p.Second))) return;
        var atEnd = _at >= _pages.Count - 1;
        var before = Page;
        _pages = pages;
        _at = atEnd ? Math.Max(0, pages.Count - 1) : Math.Min(_at, Math.Max(0, pages.Count - 1));
        Raise(page: before == null || Page == null || !Page.Says(before));
    }

    private void Raise(bool page)
    {
        if (page) OnPropertyChanged(nameof(Page));
        foreach (var name in new[] { nameof(Number), nameof(Count), nameof(PlaceText), nameof(PlaceShort), nameof(IsOpen) }) OnPropertyChanged(name);
        System.Windows.Input.CommandManager.InvalidateRequerySuggested();
    }
}

/// <summary>How one pet is, for the page about it. The words are what counts; nobody has to read a number.</summary>
public sealed class PetStatus : ObservableObject
{
    private readonly PetCare _care;

    public PetStatus(PetDesign design, PetCare care)
    {
        (Design, _care) = (design, care);
        Update();
    }

    public PetDesign Design { get; }
    public string Name => Design.Name;
    public PetJournal Journal { get; } = new();
    public string JournalTitle => Localizer.Format("pets.journal.of", Name);

    private double _fed, _watered, _mood, _bondShare;
    public double Fed { get => _fed; private set => Set(ref _fed, value); }
    public double Watered { get => _watered; private set => Set(ref _watered, value); }
    public double Mood { get => _mood; private set => Set(ref _mood, value); }
    /// <summary>The way to the next stage, 0 … 100.</summary>
    public double BondShare { get => _bondShare; private set => Set(ref _bondShare, value); }

    private string _fedText = "", _wateredText = "", _moodText = "", _bondText = "", _bondHint = "", _bondNext = "";
    public string FedText { get => _fedText; private set => Set(ref _fedText, value); }
    public string WateredText { get => _wateredText; private set => Set(ref _wateredText, value); }
    public string MoodText { get => _moodText; private set => Set(ref _moodText, value); }
    public string BondText { get => _bondText; private set => Set(ref _bondText, value); }
    /// <summary>What the stage means for how it behaves.</summary>
    public string BondHint { get => _bondHint; private set => Set(ref _bondHint, value); }
    public string BondNext { get => _bondNext; private set => Set(ref _bondNext, value); }
    public IReadOnlyList<BondStep> BondSteps { get; private set; } = Array.Empty<BondStep>();
    public IReadOnlyList<PetTasteNote> Tastes { get; private set; } = Array.Empty<PetTasteNote>();
    /// <summary>The occasion that fits how it feels, for what it says on the stage.</summary>
    public string Occasion { get; private set; } = "hello";

    public void Update()
    {
        var record = _care.Household.Pets.GetValueOrDefault(Design.Id) ?? new PetRecord();
        var (fed, watered, mood) = _care.Feelings(Design.Id, DateTime.UtcNow);
        (Fed, Watered, Mood) = (Math.Round(fed), Math.Round(watered), Math.Round(mood));
        FedText = Word("fed", fed, 75);
        WateredText = Word("watered", watered, 75);
        MoodText = Word("mood", mood, 72);
        Occasion = fed < PetCare.Wants && fed <= watered ? "hungry" : watered < PetCare.Wants ? "thirsty" : "hello";

        var stage = PetCare.StageOf(record.Bond);
        BondText = NameOf(stage);
        BondHint = Localizer.T($"pets.bond.{stage.ToString().ToLowerInvariant()}.hint");
        BondShare = Math.Round(100 * PetCare.StageShare(record.Bond));
        BondNext = stage == BondStage.Inseparable ? Localizer.T("pets.bond.top") : Localizer.Format("pets.bond.next", NameOf(stage + 1));
        var steps = Enum.GetValues<BondStage>().Select(s => new BondStep(NameOf(s), s <= stage, s == BondStage.Inseparable)).ToList();
        if (!steps.SequenceEqual(BondSteps)) { BondSteps = steps; OnPropertyChanged(nameof(BondSteps)); }
        var tastes = Snacks.Stored.Select(s => new PetTasteNote(s, record.Tasted.Contains(s) ? Design.TasteOf(s) : null)).ToList();
        if (!tastes.SequenceEqual(Tastes)) { Tastes = tastes; OnPropertyChanged(nameof(Tastes)); }
        Journal.Write(Pages(record, fed, watered, mood));
    }

    private IReadOnlyList<DiaryPage> Pages(PetRecord record, double fed, double watered, double mood)
    {
        if (record.MetOn == null) return Array.Empty<DiaryPage>();
        var today = DateOnly.FromDateTime(DateTime.Now);
        var thought = record.RestingSince != null ? "Resting" : fed < PetCare.Wants && fed <= watered ? "Hungry" : watered < PetCare.Wants ? "Thirsty" : mood < 45 ? "Glum" : mood >= 72 ? "Happy" : "Fine";
        var pages = record.Diary.Where(d => d.Day < today).GroupBy(d => d.Day).OrderBy(g => g.Key).Select(g => new DiaryPage(g.Key, null, g.Select(Note).ToList())).ToList();
        pages.Add(new DiaryPage(today, new DiaryNote(Design.Diary("thought" + thought), thought switch { "Hungry" => Snack.Cookie, "Thirsty" => Snack.Water, _ => null },
            thought switch { "Resting" => "☾", "Glum" => "☁", "Happy" => "♥", "Fine" => "☀", _ => "" }), record.Diary.Where(d => d.Day >= today).Select(Note).ToList()));
        return pages;
    }

    private DiaryNote Note(DiaryEntry entry)
    {
        switch (entry.Kind)
        {
            case DiaryKind.Loves or DiaryKind.Dislikes when Enum.TryParse<Snack>(entry.Detail, out var snack):
                return new(Design.Diary(entry.Kind == DiaryKind.Loves ? "loves" : "dislikes", SnackNames.Of(snack)), snack);
            case DiaryKind.FirstDrink: return new(Design.Diary("firstDrink"), Snack.Water);
            case DiaryKind.Bond when Enum.TryParse<BondStage>(entry.Detail, out var stage) && stage > BondStage.New: return new(Design.Diary("bond" + stage), Symbol: "♥");
            case DiaryKind.Days: return new(Design.Diary("days", entry.Detail), Symbol: "★");
            case DiaryKind.FirstLift: return new(Design.Diary("firstLift"), Symbol: "!");
            case DiaryKind.FirstStroke: return new(Design.Diary("firstStroke"), Symbol: "♥");
            default: return new(Design.Diary("met"), Symbol: "✿");
        }
    }

    private static string NameOf(BondStage stage) => Localizer.T("pets.bond." + stage.ToString().ToLowerInvariant());
    private static string Word(string what, double value, double good) => Localizer.T($"pets.{what}.{(value < PetCare.Wants ? "low" : value < good ? "fine" : "good")}");
}

/// <summary>A shelf of the pantry.</summary>
public sealed class PantryShelf(Snack snack) : ObservableObject
{
    public Snack Snack { get; } = snack;
    /// <summary>A label here, not a word in a sentence.</summary>
    public string Name => SnackNames.Of(Snack) is { Length: > 0 } name ? char.ToUpper(name[0]) + name[1..] : "";
    public string About => Localizer.T($"pets.snack.{Snack.ToString().ToLowerInvariant()}.about");
    private int _count;
    public int Count { get => _count; private set { if (!Set(ref _count, value)) return; OnPropertyChanged(nameof(CountText)); OnPropertyChanged(nameof(IsEmpty)); } }
    public bool IsEmpty => Snack != Snack.Water && Count == 0;
    public string CountText => Snack == Snack.Water ? Localizer.T("pets.pantry.always") : $"× {Count}";
    private string _fans = "";
    /// <summary>Who is known to love it.</summary>
    public string Fans { get => _fans; private set => Set(ref _fans, value); }

    public void Update(PetCare care, IReadOnlyList<PetDesign> pets)
    {
        Count = care.Household.Pantry.GetValueOrDefault(Snack);
        var fans = pets.Where(p => p.TasteOf(Snack) == Taste.Loved && care.Household.Pets.GetValueOrDefault(p.Id)?.Tasted.Contains(Snack) == true).Select(p => p.Name).ToList();
        Fans = fans.Count == 0 ? "" : Localizer.Format("pets.pantry.fans", string.Join(Localizer.T("pets.listComma"), fans));
    }
}
