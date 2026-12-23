using System.Globalization;
using OwOWinDeployer.App.Services.Pets;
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

public sealed record BondRuleLine(BondCause Cause, BondRule Rule)
{
    public string Text => Localizer.T("pets.rule." + BondLine.Key(Cause));
    public string By => PetStatus.Signed(Rule.By);
    public string Every => Rule.Pause.TotalMinutes >= 2 ? Localizer.Format("pets.bond.every", Rule.Pause.TotalMinutes) : "";
}

/// <summary>Where the friendship with a pet comes from: every change, and the rules behind them.</summary>
public sealed class PetBondViewModel : ObservableObject
{
    private readonly PetRecord _record;
    private int _filter;

    public PetBondViewModel(PetStatus status, PetCare care, DateOnly today)
    {
        (Status, _today) = (status, today);
        _record = care.Household.Pets.GetValueOrDefault(status.Design.Id) ?? new PetRecord();
        var isToday = _record.BondDay == today;
        var (gained, lost) = isToday ? (_record.BondToday, _record.LostToday) : (0, 0);
        (Gained, Lost, Room) = (PetStatus.Signed(gained), PetStatus.Signed(-lost), Number(Math.Max(0, PetCare.MostBondADay - gained)));
        if (gained == 0) Gained = "0";
        if (lost == 0) Lost = "0";
        ShowCommand = new RelayCommand(p => { if (int.TryParse(p as string, out var filter)) { _filter = filter; Fill(); } });
        Fill();
    }

    private readonly DateOnly _today;
    public PetStatus Status { get; }
    public string Title => Localizer.Format("pets.bond.title", Status.Name);
    public string TotalText => Localizer.Format("pets.bond.total", Number(_record.Bond));
    public string Gained { get; }
    public string Lost { get; }
    public string Room { get; }
    public RelayCommand ShowCommand { get; }
    public bool ShowsAll => _filter == 0;
    public bool ShowsGains => _filter == 1;
    public bool ShowsLosses => _filter == 2;
    public IReadOnlyList<BondDay> Days { get; private set; } = Array.Empty<BondDay>();
    public bool IsEmpty => Days.Count == 0;
    public IReadOnlyList<BondRuleLine> Gains { get; } = Rules(1);
    public IReadOnlyList<BondRuleLine> Losses { get; } = Rules(-1);
    public string RulesNote => Localizer.Format("pets.bond.rulesNote", PetCare.MostBondADay, PetCare.MostLossADay);

    private static List<BondRuleLine> Rules(int sign) => PetCare.Rules.Where(r => Math.Sign(r.Value.By) == sign).Select(r => new BondRuleLine(r.Key, r.Value)).OrderByDescending(r => Math.Abs(r.Rule.By)).ToList();
    private static string Number(double value) => value.ToString("0.##", CultureInfo.GetCultureInfo(Localizer.Current));

    private void Fill()
    {
        Days = _record.Bonds.Where(b => _filter == 0 || b.By > 0 == (_filter == 1)).Reverse().GroupBy(b => DateOnly.FromDateTime(b.At)).Select(g =>
        {
            var sum = Math.Round(g.Sum(b => b.By), 2);
            return new BondDay(Label(g.Key), sum == 0 ? "±0" : PetStatus.Signed(sum), sum >= 0, g.Select(b => new BondLine(b)).ToList());
        }).ToList();
        foreach (var name in new[] { nameof(Days), nameof(IsEmpty), nameof(ShowsAll), nameof(ShowsGains), nameof(ShowsLosses) }) OnPropertyChanged(name);
    }

    private string Label(DateOnly day)
        => day == _today ? Localizer.T("pets.bond.today") : day == _today.AddDays(-1) ? Localizer.T("pets.bond.yesterday") : day.ToString("M", CultureInfo.GetCultureInfo(Localizer.Current));
}
