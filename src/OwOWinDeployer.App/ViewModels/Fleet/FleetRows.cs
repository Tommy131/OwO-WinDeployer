using OwOWinDeployer.Core.Engine;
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

    /// <summary>The managed computer's reason, in the user's language where it is one of ours.</summary>
    public static string Why(FleetItem item) => item.Message is { } m && m.StartsWith("fleet.why.") ? Localizer.T(m) : WingetErrors.Explain(item.Message);

    public string Detail
    {
        get
        {
            var why = Why(item);
            // where it was asked to go: some packages ignore that and use their own place
            var where = item.Location is { } l ? Localizer.Format("fleet.location", l) : null;
            var version = item.Version is { } v ? Localizer.Format("fleet.version", v) : null;
            return string.Join(" · ", new[] { why, version, where }.Where(s => !string.IsNullOrEmpty(s)));
        }
    }
    public bool HasDetail => Detail.Length > 0;
}

/// <summary>One line of the list of what will be sent; the note says why it is there or why it can't be.</summary>
public sealed class FleetPickRow(string id, string name, string note, bool blocked, string? wingetId, string version) : ObservableObject
{
    private const int Parallel = 4;
    private string _version = version;
    private bool _keep = true;
    private bool _needed = true;

    public string Id { get; } = id;
    public string Name { get; } = name;
    /// <summary>Left out by hand but still wanted by something else: it is installed all the same.</summary>
    public string Note => _needed && !_keep ? Localizer.T("fleet.list.dependency") : note;
    public bool HasNote => Note.Length > 0;
    public bool Blocked { get; } = blocked;
    /// <summary>The package to ask winget about; null when the version is already known or there is none.</summary>
    public string? WingetId { get; } = wingetId;
    public string Version { get => _version; private set => Set(ref _version, value); }

    /// <summary>Set for software ticked in the Install Center; what only comes along as a dependency can't be dropped.</summary>
    public Action<bool>? OnKeep { get; set; }
    public bool CanDrop => OnKeep != null;
    public bool Keep { get => CanDrop ? _keep : _needed; set { if (CanDrop && Set(ref _keep, value)) OnKeep!(value); } }

    /// <summary>Still part of the deployment after something in the list was ticked or unticked.</summary>
    public bool Needed { get => _needed; set { _needed = value; OnPropertyChanged(string.Empty); } }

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
        return blocked.Select(b => new FleetPickRow(b.Id, b.Name, Localizer.T("fleet.item.Blocked"), true, null, ""))
            .Concat(allowed.Select(i =>
            {
                var chosen = versions.GetValueOrDefault(i.Id);
                var ask = chosen == null && i.Install.Method == "winget" ? i.Install.Id : null;
                var note = string.Join(" · ", new[]
                {
                    direct.Contains(i.Id) ? "" : Localizer.T("fleet.list.dependency"),
                    chosen == null ? "" : Localizer.T("fleet.list.chosen"),
                }.Where(t => t.Length > 0));
                return new FleetPickRow(i.Id, i.Name, note, false, ask, chosen ?? (ask != null ? "…" : Localizer.T("fleet.list.latest")));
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

/// <summary>One of the six boxes of a pairing code.</summary>
public sealed record FleetCodeCell(string Digit, bool IsNext, bool GapAfter)
{
    public static IReadOnlyList<FleetCodeCell> Of(string code, bool typing = false)
        => Enumerable.Range(0, 6).Select(i => new FleetCodeCell(i < code.Length ? code[i].ToString() : "", typing && i == code.Length, i == 2)).ToList();
}

/// <summary>One computer in the controller's list.</summary>
public sealed class FleetDeviceRow : ObservableObject
{
    private readonly Action _selectionChanged;
    private readonly Action<FleetDeviceRow>? _codeComplete;
    private bool _selected = true;
    private bool _problem;
    private string _code = "";
    private string _notice = "";
    private string _programs = "";

    public FleetDeviceRow(FleetDevice device, Action selectionChanged, Action<FleetDeviceRow>? codeComplete = null)
    {
        Device = device;
        _selectionChanged = selectionChanged;
        _codeComplete = codeComplete;
    }

    public FleetDevice Device { get; }
    /// <summary>Install root and permission choice of the latest deployment, for the report.</summary>
    public string? RootNote { get; set; }

    public bool Selected
    {
        get => _selected;
        set { if (Set(ref _selected, value)) { OnPropertyChanged(nameof(Checked)); _selectionChanged(); } }
    }
    /// <summary>The tick as shown: a computer that isn't paired can't be picked.</summary>
    public bool Checked { get => Paired && _selected; set => Selected = value; }

    /// <summary>Digits only, so a code pasted as "123 456" works. The sixth digit sends it.</summary>
    public string Code
    {
        get => _code;
        set
        {
            var digits = string.Concat(value.Where(char.IsAsciiDigit).Take(6));
            if (!Set(ref _code, digits)) return;
            OnPropertyChanged(nameof(CodeCells));
            if (digits.Length == 6) _codeComplete?.Invoke(this);
        }
    }
    public IReadOnlyList<FleetCodeCell> CodeCells => FleetCodeCell.Of(_code, typing: true);

    public string Notice
    {
        get => _notice;
        set { _problem = false; if (Set(ref _notice, value)) OnPropertyChanged(string.Empty); }
    }
    /// <summary>A notice the user has to act on; it also marks the computer in the list.</summary>
    public void Fail(string text) { Notice = text; _problem = true; OnPropertyChanged(string.Empty); }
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
        : _problem ? ("fleet.state.notDone", FleetTone.Attention, "\uE7BA")
        : Finished && (Progress.Failed > 0 || Device.Error != null) ? ("fleet.state.failed", FleetTone.Failed, "\uE711")
        : Finished ? ("fleet.state.done", FleetTone.Info, "\uE73E")
        : ("fleet.state.ready", FleetTone.Info, "\uE73E");

    public string StateText => Localizer.T(State.Key);
    public FleetTone Tone => State.Tone;
    public string StateGlyph => State.Glyph;
    public bool NeedsAttention => Tone is FleetTone.Attention or FleetTone.Failed;

    /// <summary>What to do with a computer that has nothing to show yet.</summary>
    public string HintText => Localizer.T(Device.Stale ? "fleet.detail.stale"
        : !Device.Online ? "fleet.detail.offline"
        : Device.Paired ? "fleet.detail.ready"
        : Device.PairingOpen ? "fleet.detail.pair" : "fleet.detail.closed");

    public bool CanPair => Device is { Online: true, Paired: false, Stale: false, PairingOpen: true };
    public bool Paired => Device.Paired;
    public bool NotPaired => !Device.Paired;
    public bool Ready => Device is { Paired: true, Online: true };

    public string Activity => Device.Error is { } e ? (e.StartsWith("fleet.") ? Localizer.T(e) : e) : Device.Activity ?? "";
    public bool HasActivity => Activity.Length > 0;

    public bool HasItems => Device.Items.Count > 0;
    public bool NoItems => !HasItems;
    public bool HasRun => HasItems && Device.RunId != null;
    public double Percent => Progress.Percent;
    public string Summary => HasRun ? Progress.RunText : Progress.PlanText;
    public IReadOnlyList<FleetItemRow> Items => Device.Items.Select(i => new FleetItemRow(i, Device.Running)).OrderBy(r => r.Order).ToList();
}
