using OwOWinDeployer.Core.I18n;
using OwOWinDeployer.Core.Models;

namespace OwOWinDeployer.App.ViewModels.Fleet;

/// <summary>What a status chip means. Each comes with words and a glyph; the colour is never the only sign.</summary>
public enum FleetTone { Neutral, Info, Running, Attention, Failed }

/// <summary>One software entry of a plan or run, shared by both sides.</summary>
/// <param name="running">A run is under way: what is still to install is waiting for its turn.</param>
public sealed class FleetItemRow(FleetItem item, bool running = false)
{
    public string Name => item.Name;
    private FleetItemStatus Shown => running && item.Status == FleetItemStatus.ToInstall ? FleetItemStatus.Pending : item.Status;
    public string Status => Localizer.T("fleet.item." + Shown);
    public FleetTone Tone => item.Status switch
    {
        FleetItemStatus.Failed => FleetTone.Failed,
        FleetItemStatus.Blocked => FleetTone.Attention,
        FleetItemStatus.Installing => FleetTone.Running,
        FleetItemStatus.Ok => FleetTone.Info,
        _ => FleetTone.Neutral,
    };
    public string Glyph => Shown switch
    {
        FleetItemStatus.Ok or FleetItemStatus.Installed => "\uE73E",
        FleetItemStatus.Failed => "\uE711",
        FleetItemStatus.Blocked => "\uE7BA",
        FleetItemStatus.Installing or FleetItemStatus.ToInstall => "\uE896",
        FleetItemStatus.Skipped => "\uE738",
        _ => "\uE823",
    };
    /// <summary>What needs a look comes first.</summary>
    public int Order => item.Status switch
    {
        FleetItemStatus.Failed => 0, FleetItemStatus.Blocked => 1, FleetItemStatus.Installing => 2, _ => 3,
    };

    public string Detail
    {
        get
        {
            var why = item.Message is { } m && m.StartsWith("fleet.why.") ? Localizer.T(m) : item.Message;
            // where it was asked to go: some packages ignore that and use their own place
            var where = item.Location is { } l ? Localizer.Format("fleet.location", l) : null;
            var version = item.Version is { } v ? Localizer.Format("fleet.version", v) : null;
            return string.Join(" · ", new[] { why, version, where }.Where(s => !string.IsNullOrEmpty(s)));
        }
    }
    public bool HasDetail => Detail.Length > 0;
}

/// <summary>One line of the list of what will be sent; the note says why it is there or why it can't be.</summary>
public sealed class FleetPickRow(string name, string note, bool blocked, string? wingetId, string version) : ObservableObject
{
    private const int Parallel = 4;
    private string _version = version;

    public string Name { get; } = name;
    public string Note { get; } = note;
    public bool HasNote => Note.Length > 0;
    public bool Blocked { get; } = blocked;
    /// <summary>The package to ask winget about; null when the version is already known or there is none.</summary>
    public string? WingetId { get; } = wingetId;
    public string Version { get => _version; private set => Set(ref _version, value); }

    /// <summary>Versions picked by hand on the detail page, for everything these ids bring along.</summary>
    public static Dictionary<string, string> ChosenVersions(Catalog catalog, IReadOnlyCollection<string> picked)
        => FleetPolicy.Resolve(catalog, picked).Allowed.Where(i => i.Install.Method == "winget" && !string.IsNullOrEmpty(i.Version))
            .ToDictionary(i => i.Id, i => i.Version!, StringComparer.OrdinalIgnoreCase);

    /// <summary>Everything a deployment would touch: dependencies included, what can't be installed first.</summary>
    public static IReadOnlyList<FleetPickRow> Build(Catalog catalog, IReadOnlyCollection<string> picked)
    {
        var direct = picked.ToHashSet(StringComparer.OrdinalIgnoreCase);
        var versions = ChosenVersions(catalog, picked);
        var (allowed, blocked) = FleetPolicy.Resolve(catalog, picked, versions);
        return blocked.Select(b => new FleetPickRow(b.Name, Localizer.T("fleet.item.Blocked"), true, null, ""))
            .Concat(allowed.Select(i =>
            {
                var chosen = versions.GetValueOrDefault(i.Id);
                var ask = chosen == null && i.Install.Method == "winget" ? i.Install.Id : null;
                var note = string.Join(" · ", new[]
                {
                    direct.Contains(i.Id) ? "" : Localizer.T("fleet.list.dependency"),
                    chosen == null ? "" : Localizer.T("fleet.list.chosen"),
                }.Where(t => t.Length > 0));
                return new FleetPickRow(i.Name, note, false, ask, chosen ?? (ask != null ? "…" : Localizer.T("fleet.list.latest")));
            }))
            .ToList();
    }

    /// <summary>Fill in the newest version of each package, a few at a time.</summary>
    public static async Task LoadVersionsAsync(IReadOnlyList<FleetPickRow> rows, Func<string, Task<IReadOnlyList<string>>> versionsOf, CancellationToken ct)
    {
        using var gate = new SemaphoreSlim(Parallel);
        await Task.WhenAll(rows.Where(r => r.WingetId != null).Select(async row =>
        {
            try { await gate.WaitAsync(ct); } catch (OperationCanceledException) { return; }
            try { row.Version = (await versionsOf(row.WingetId!)).FirstOrDefault() ?? Localizer.T("fleet.list.latest"); }
            finally { gate.Release(); }
        }));
    }
}

/// <summary>Counts of a list of entries.</summary>
public readonly record struct FleetProgress(int Total, int Done, int Failed, int Blocked, int ToInstall, int Installed)
{
    public static FleetProgress Of(IReadOnlyList<FleetItem> items)
    {
        int Count(params FleetItemStatus[] of) => items.Count(i => of.Contains(i.Status));
        return new(items.Count,
            Count(FleetItemStatus.Installed, FleetItemStatus.Ok, FleetItemStatus.Skipped, FleetItemStatus.Failed, FleetItemStatus.Blocked),
            Count(FleetItemStatus.Failed), Count(FleetItemStatus.Blocked), Count(FleetItemStatus.ToInstall), Count(FleetItemStatus.Installed));
    }

    public double Percent => Total == 0 ? 0 : Done * 100.0 / Total;

    public string RunText => string.Join(" · ", new[]
    {
        Localizer.Format("fleet.progress", Done, Total),
        Failed > 0 ? Localizer.Format("fleet.progress.failed", Failed) : "",
        Blocked > 0 ? Localizer.Format("fleet.progress.blocked", Blocked) : "",
    }.Where(s => s.Length > 0));

    public string PlanText => Localizer.Format("fleet.plan.summary", ToInstall, Installed, Blocked);
}

/// <summary>One computer in the controller's list.</summary>
public sealed class FleetDeviceRow : ObservableObject
{
    private readonly Action _selectionChanged;
    private bool _selected = true;
    private bool? _detailsOpen;
    private string _code = "";
    private string _notice = "";
    private string _programs = "";

    public FleetDeviceRow(FleetDevice device, Action selectionChanged)
    {
        Device = device;
        _selectionChanged = selectionChanged;
        ToggleDetailsCommand = new RelayCommand(_ => { _detailsOpen = !DetailsOpen; OnPropertyChanged(string.Empty); });
    }

    public FleetDevice Device { get; }
    public RelayCommand ToggleDetailsCommand { get; }
    /// <summary>Install root and permission choice of the latest deployment, for the report.</summary>
    public string? RootNote { get; set; }

    public bool Selected
    {
        get => _selected;
        set { if (Set(ref _selected, value)) { OnPropertyChanged(nameof(Checked)); _selectionChanged(); } }
    }
    /// <summary>The tick as shown: a computer that isn't paired can't be picked.</summary>
    public bool Checked { get => Paired && _selected; set => Selected = value; }

    public string Code { get => _code; set => Set(ref _code, value); }
    public string Notice { get => _notice; set { if (Set(ref _notice, value)) OnPropertyChanged(nameof(HasNotice)); } }
    public bool HasNotice => Notice.Length > 0;
    public string Programs { get => _programs; set { if (Set(ref _programs, value)) OnPropertyChanged(nameof(HasPrograms)); } }
    public bool HasPrograms => Programs.Length > 0;

    public string Name => Device.Name;
    public string About => string.Join(" · ", new[]
    {
        Device.Address, Device.Os.Length > 0 ? "Windows " + Device.Os : "",
        Device.FreeBytes > 0 ? Localizer.Format("fleet.free", Device.FreeBytes / (1024L * 1024 * 1024)) : "",
        Device.WingetAvailable ? "" : Localizer.T("fleet.noWinget"),
    }.Where(s => s.Length > 0));
    public bool HasAbout => About.Length > 0;

    private FleetProgress Progress => FleetProgress.Of(Device.Items);
    private bool Finished => Device.RunId != null && !Device.Running && Device.Items.Count > 0;

    private (string Key, FleetTone Tone, string Glyph) State =>
        Device.Stale ? ("fleet.state.stale", FleetTone.Attention, "\uE7BA")
        : !Device.Online ? ("fleet.state.offline", FleetTone.Neutral, "\uE8CD")
        : !Device.Paired ? (Device.PairingOpen ? ("fleet.state.unpaired", FleetTone.Attention, "\uE72E") : ("fleet.state.closed", FleetTone.Neutral, "\uE72E"))
        : Device.Running ? ("fleet.state.running", FleetTone.Running, "\uE896")
        : Finished && (Progress.Failed > 0 || Device.Error != null) ? ("fleet.state.failed", FleetTone.Failed, "\uE711")
        : Finished ? ("fleet.state.done", FleetTone.Info, "\uE73E")
        : ("fleet.state.ready", FleetTone.Info, "\uE73E");

    public string StateText => Localizer.T(State.Key);
    public FleetTone Tone => State.Tone;
    public string StateGlyph => State.Glyph;

    public bool CanPair => Device is { Online: true, Paired: false, Stale: false, PairingOpen: true };
    public bool Paired => Device.Paired;
    public bool NotPaired => !Device.Paired;
    public bool Ready => Device is { Paired: true, Online: true };

    public string Activity => Device.Error is { } e ? (e.StartsWith("fleet.") ? Localizer.T(e) : e) : Device.Activity ?? "";
    public bool HasActivity => Activity.Length > 0;

    public bool HasItems => Device.Items.Count > 0;
    public bool HasRun => HasItems && Device.RunId != null;
    public double Percent => Progress.Percent;
    public string Summary => HasRun ? Progress.RunText : Progress.PlanText;
    public IReadOnlyList<FleetItemRow> Items => Device.Items.Select(i => new FleetItemRow(i, Device.Running)).OrderBy(r => r.Order).ToList();
    /// <summary>Open by itself while something is happening or needs a look; the user's choice wins.</summary>
    public bool DetailsOpen => HasItems && (_detailsOpen ?? (Device.Running || !HasRun || Progress.Failed + Progress.Blocked > 0));
    public string DetailsText => Localizer.T(DetailsOpen ? "fleet.details.hide" : "fleet.details.show");
}
