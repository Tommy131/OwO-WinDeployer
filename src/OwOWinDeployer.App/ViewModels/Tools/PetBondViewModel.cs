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

/// <summary>Compact daily summary row for 7d / 30d / All range view.</summary>
public sealed record BondDaySummary(DateOnly Day, string Label, string Sum, bool IsGain);

/// <summary>Where the friendship with a pet comes from: per-day inspection, month calendar, and range summaries.</summary>
public sealed class PetBondViewModel : ObservableObject
{
    private readonly PetRecord _record;
    private readonly DateOnly _today;
    private int _filter;
    private int _rangeMode; // 0 = single day, 1 = 7d, 2 = 30d, 3 = all
    private DateOnly _selectedDay;

    public PetBondViewModel(PetStatus status, PetCare care, DateOnly today)
    {
        (Status, _today) = (status, today);
        _record = care.Household.Pets.GetValueOrDefault(status.Design.Id) ?? new PetRecord();
        var isToday = _record.BondDay == today;
        var (gained, lost) = isToday ? (_record.BondToday, _record.LostToday) : (0, 0);
        (Gained, Lost, Room) = (PetStatus.Signed(gained), PetStatus.Signed(-lost), Number(PetCare.ToNextLevel(_record.Bond)));
        if (gained == 0) Gained = "0";
        if (lost == 0) Lost = "0";

        ShowCommand = new RelayCommand(p => { if (int.TryParse(p as string, out var filter)) { _filter = filter; Fill(); } });
        RangeCommand = new RelayCommand(p => { if (int.TryParse(p as string, out var mode)) { _rangeMode = Math.Clamp(mode, 0, 3); UpdateView(); } });
        PrevDayCommand = new RelayCommand(_ => StepDay(-1), _ => DayIndex > 0);
        NextDayCommand = new RelayCommand(_ => StepDay(1), _ => DayIndex >= 0 && DayIndex < ActiveDays.Count - 1);
        SelectDayCommand = new RelayCommand(p =>
        {
            if (p is DateOnly d)
            {
                _selectedDay = d;
                _rangeMode = 0;
                UpdateView();
            }
        });

        _selectedDay = today;
        Fill();
    }

    public PetStatus Status { get; }
    public string Title => Localizer.Format("pets.bond.title", Status.Name);
    public string TotalText => Localizer.Format("pets.bond.total", Number(_record.Bond));
    public string Gained { get; }
    public string Lost { get; }
    public string Room { get; }

    public RelayCommand ShowCommand { get; }
    public RelayCommand RangeCommand { get; }
    public RelayCommand PrevDayCommand { get; }
    public RelayCommand NextDayCommand { get; }
    public RelayCommand SelectDayCommand { get; }

    public bool ShowsAll => _filter == 0;
    public bool ShowsGains => _filter == 1;
    public bool ShowsLosses => _filter == 2;

    public bool IsDayMode => _rangeMode == 0;
    public bool IsRangeMode => _rangeMode > 0;
    public bool Is7Days => _rangeMode == 1;
    public bool Is30Days => _rangeMode == 2;
    public bool IsAllRange => _rangeMode == 3;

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
    /// <summary>Gains or losses alone are asked for, and there are older days of which only the net sum is known.</summary>
    public bool HidesRolledUp => _filter != 0 && _record.BondDaySums is { Count: > 0 };

    public IReadOnlyList<BondDaySummary> RangeDays { get; private set; } = Array.Empty<BondDaySummary>();
    public string RangeTotalText { get; private set; } = "";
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
        var filtered = _record.Bonds.Where(b => _filter == 0 || b.By > 0 == (_filter == 1)).ToList();
        Days = filtered.AsEnumerable().Reverse().GroupBy(b => DateOnly.FromDateTime(b.At)).Select(g =>
        {
            var sum = Math.Round(g.Sum(b => b.By), 2);
            return new BondDay(Label(g.Key), FormatSum(sum), sum >= 0, g.Select(b => new BondLine(b)).ToList());
        }).ToList();

        var dayNets = new Dictionary<DateOnly, double>();
        foreach (var g in filtered.GroupBy(b => DateOnly.FromDateTime(b.At)))
            dayNets[g.Key] = Math.Round(g.Sum(b => b.By), 2);

        // A net sum is neither a gain nor a loss, so the two filters leave it out.
        if (_filter == 0 && _record.BondDaySums != null)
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
                .Where(b => DateOnly.FromDateTime(b.At) == _selectedDay && (_filter == 0 || b.By > 0 == (_filter == 1)))
                .Reverse()
                .Select(b => new BondLine(b))
                .ToList();
            var hasRolledUp = _record.BondDaySums?.ContainsKey(_selectedDay.ToString("yyyy-MM-dd", CultureInfo.InvariantCulture)) == true;
            IsCurrentDayRolledUp = _filter == 0 && hasRolledUp;
        }

        DateOnly? cutoff = _rangeMode switch
        {
            1 => _today.AddDays(-6),
            2 => _today.AddDays(-29),
            _ => null,
        };
        var rangeList = ActiveDays
            .Where(d => cutoff == null || d >= cutoff.Value)
            .OrderByDescending(d => d)
            .Select(d =>
            {
                var net = _dayNets[d];
                return new BondDaySummary(d, Label(d), FormatSum(net), net >= 0);
            })
            .ToList();
        RangeDays = rangeList;
        var total = Math.Round(ActiveDays.Where(d => cutoff == null || d >= cutoff.Value).Sum(d => _dayNets[d]), 2);
        RangeTotalText = Localizer.Format("pets.bond.rangeTotal", FormatSum(total), rangeList.Count);

        foreach (var name in new[]
        {
            nameof(Days), nameof(IsEmpty), nameof(ShowsAll), nameof(ShowsGains), nameof(ShowsLosses),
            nameof(IsDayMode), nameof(IsRangeMode), nameof(Is7Days), nameof(Is30Days), nameof(IsAllRange),
            nameof(SelectedDay), nameof(CurrentDayLabel), nameof(CurrentDaySum), nameof(CurrentDayIsGain),
            nameof(CurrentLines), nameof(HasCurrentLines), nameof(IsCurrentDayRolledUp), nameof(HidesRolledUp),
            nameof(RangeDays), nameof(RangeTotalText), nameof(CalendarMarks),
        }) OnPropertyChanged(name);
        System.Windows.Input.CommandManager.InvalidateRequerySuggested();
    }

    private static string FormatSum(double sum) => sum == 0 ? "±0" : PetStatus.Signed(sum);

    private string Label(DateOnly day)
        => day == _today ? Localizer.T("pets.bond.today") : day == _today.AddDays(-1) ? Localizer.T("pets.bond.yesterday") : day.ToString("M", CultureInfo.GetCultureInfo(Localizer.Current));
}
