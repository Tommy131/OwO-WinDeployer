using System.Globalization;
using OwOWinDeployer.App.Services.Pets;
using OwOWinDeployer.App.Views.Tools;
using OwOWinDeployer.Core.I18n;

namespace OwOWinDeployer.App.ViewModels.Tools;

/// <summary>One reason why the friendship changed.</summary>
public sealed record BondLine(BondChange Change)
{
    public string Time => Change.At.ToString("HH:mm", CultureInfo.InvariantCulture);
    public string Text => Localizer.Format("pets.why." + Key(Change.Cause), Detail);
    public string By => PetStatus.Signed(Change.By);
    public bool IsGain => Change.By > 0;
    public string Mark => IsGain ? "\uEB52" : "\uEA92";
    public Snack? Snack => Change.Cause == BondCause.Drink ? Services.Pets.Snack.Water : Enum.TryParse<Snack>(Change.Detail, out var snack) ? snack : null;
    public bool HasSnack => Snack != null;
    private string Detail => Change.Cause == BondCause.Friend ? PetLibrary.Get(Change.Detail).Name : Snack is { } s ? SnackNames.Of(s) : Change.Detail;

    public static string Key(BondCause cause) => cause.ToString().ToLowerInvariant();
}

/// <summary>A day with everything that happened, the latest first.</summary>
public sealed record BondDay(string Label, string Sum, bool IsGain, IReadOnlyList<BondLine> Lines);

/// <summary>Where the friendship with a pet comes from: day by day, with a month calendar.</summary>
public sealed class PetBondViewModel : ObservableObject
{
    private PetRecord _record = new();
    private readonly DateOnly _today;
    private DateOnly _selectedDay;

    public PetBondViewModel(PetStatus status, PetCare care, DateOnly today)
    {
        Care = care;
        (Status, _today) = (status, today);

        PrevDayCommand = new RelayCommand(_ => StepDay(-1), _ => DayIndex > 0);
        NextDayCommand = new RelayCommand(_ => StepDay(1), _ => DayIndex >= 0 && DayIndex < ActiveDays.Count - 1);
        SelectDayCommand = new RelayCommand(p =>
        {
            if (p is DateOnly d)
            {
                _selectedDay = d;
                UpdateView();
            }
        });

        _selectedDay = today;
        RefreshCopy();
    }

    public PetStatus Status { get; }
    internal PetCare Care { get; }
    public string Title => Localizer.Format("pets.bond.title", Status.Name);
    public string TotalText => Localizer.Format("pets.bond.total", Number(_record.Bond));
    public string Gained => _record.BondDay == _today && _record.BondToday != 0 ? PetStatus.Signed(_record.BondToday) : "0";
    public string Lost => _record.BondDay == _today && _record.LostToday != 0 ? PetStatus.Signed(-_record.LostToday) : "0";
    public string Room => Number(PetCare.ToNextLevel(_record.Bond));

    internal void RefreshCopy()
    {
        _record = Care.Household.Pets.GetValueOrDefault(Status.Design.Id) ?? new PetRecord();
        Fill();
        foreach (var name in new[] { nameof(Title), nameof(TotalText), nameof(Gained), nameof(Lost), nameof(Room) }) OnPropertyChanged(name);
    }

    public RelayCommand PrevDayCommand { get; }
    public RelayCommand NextDayCommand { get; }
    public RelayCommand SelectDayCommand { get; }

    public IReadOnlyList<BondDay> Days { get; private set; } = Array.Empty<BondDay>();
    public bool IsEmpty => ActiveDays.Count == 0;

    public IReadOnlyList<DateOnly> ActiveDays { get; private set; } = Array.Empty<DateOnly>();
    public DateOnly SelectedDay => _selectedDay;
    private int DayIndex => ActiveDays is IList<DateOnly> list ? list.IndexOf(_selectedDay) : -1;

    public string CurrentDayLabel { get; private set; } = "";
    public string CurrentDaySum { get; private set; } = "±0";
    public bool CurrentDayIsGain { get; private set; } = true;
    public IReadOnlyList<BondLine> CurrentLines { get; private set; } = Array.Empty<BondLine>();
    public bool HasCurrentLines => CurrentLines.Count > 0;
    public bool IsCurrentDayRolledUp { get; private set; }
    public IReadOnlyDictionary<DateOnly, CalendarDayMark> CalendarMarks { get; private set; } = new Dictionary<DateOnly, CalendarDayMark>();

    private static string Number(double value) => value.ToString("0.##", CultureInfo.GetCultureInfo(Localizer.Current));

    private void StepDay(int delta)
    {
        var idx = DayIndex;
        if (idx < 0) return;
        var next = Math.Clamp(idx + delta, 0, ActiveDays.Count - 1);
        if (next == idx) return;
        _selectedDay = ActiveDays[next];
        UpdateView();
    }

    private Dictionary<DateOnly, double> _dayNets = new();

    private void Fill()
    {
        Days = _record.Bonds.AsEnumerable().Reverse().GroupBy(b => DateOnly.FromDateTime(b.At)).Select(g =>
        {
            var sum = Math.Round(g.Sum(b => b.By), 2);
            return new BondDay(Label(g.Key), FormatSum(sum), sum >= 0, g.Select(b => new BondLine(b)).ToList());
        }).ToList();

        var dayNets = new Dictionary<DateOnly, double>();
        foreach (var g in _record.Bonds.GroupBy(b => DateOnly.FromDateTime(b.At)))
            dayNets[g.Key] = Math.Round(g.Sum(b => b.By), 2);

        if (_record.BondDaySums != null)
        {
            foreach (var (key, val) in _record.BondDaySums)
            {
                if (!DateOnly.TryParseExact(key, "yyyy-MM-dd", CultureInfo.InvariantCulture, DateTimeStyles.None, out var day)) continue;
                dayNets[day] = Math.Round(dayNets.GetValueOrDefault(day) + val, 2);
            }
        }

        _dayNets = dayNets;
        ActiveDays = dayNets.Keys.OrderBy(d => d).ToList();
        CalendarMarks = dayNets.ToDictionary(kv => kv.Key, kv => new CalendarDayMark(kv.Value, $"{Label(kv.Key)}: {FormatSum(kv.Value)}"));

        if (ActiveDays.Count > 0 && !dayNets.ContainsKey(_selectedDay))
            _selectedDay = dayNets.ContainsKey(_today) ? _today : ActiveDays[^1];

        UpdateView();
    }

    private void UpdateView()
    {
        if (ActiveDays.Count == 0)
        {
            CurrentDayLabel = Label(_today);
            CurrentDaySum = "±0";
            CurrentDayIsGain = true;
            CurrentLines = Array.Empty<BondLine>();
            IsCurrentDayRolledUp = false;
        }
        else
        {
            if (!_dayNets.ContainsKey(_selectedDay))
                _selectedDay = ActiveDays[^1];
            var net = _dayNets.GetValueOrDefault(_selectedDay);
            CurrentDayLabel = Label(_selectedDay);
            CurrentDaySum = FormatSum(net);
            CurrentDayIsGain = net >= 0;
            CurrentLines = _record.Bonds
                .Where(b => DateOnly.FromDateTime(b.At) == _selectedDay)
                .Reverse()
                .Select(b => new BondLine(b))
                .ToList();
            IsCurrentDayRolledUp = _record.BondDaySums?.ContainsKey(_selectedDay.ToString("yyyy-MM-dd", CultureInfo.InvariantCulture)) == true;
        }

        foreach (var name in new[]
        {
            nameof(Days), nameof(IsEmpty), nameof(SelectedDay), nameof(CurrentDayLabel), nameof(CurrentDaySum), nameof(CurrentDayIsGain),
            nameof(CurrentLines), nameof(HasCurrentLines), nameof(IsCurrentDayRolledUp), nameof(CalendarMarks),
        }) OnPropertyChanged(name);
        System.Windows.Input.CommandManager.InvalidateRequerySuggested();
    }

    private static string FormatSum(double sum) => sum == 0 ? "±0" : PetStatus.Signed(sum);

    private string Label(DateOnly day)
        => day == _today ? Localizer.T("pets.bond.today") : day == _today.AddDays(-1) ? Localizer.T("pets.bond.yesterday") : day.ToString("M", CultureInfo.GetCultureInfo(Localizer.Current));
}
