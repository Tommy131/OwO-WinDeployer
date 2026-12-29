using System.Collections.ObjectModel;
using System.Text.RegularExpressions;
using System.Windows;
using OwOWinDeployer.App.Services.Ftp;
using OwOWinDeployer.Core.I18n;

namespace OwOWinDeployer.App.ViewModels.Ftp;

/// <summary>Where a dragged row would land relative to the row under the pointer.</summary>
public enum FtpSiteDrop { None, Before, Into, After }

/// <summary>One line of the list of saved connections: a group heading, or a connection below it.</summary>
public sealed class FtpSiteRow : ObservableObject
{
    public FtpSiteRow(FtpSitesViewModel owner, FtpClientProfile? site, FtpClientGroup? group) { Owner = owner; Site = site; Group = group; }

    public FtpSitesViewModel Owner { get; }
    /// <summary>Null for a heading.</summary>
    public FtpClientProfile? Site { get; }
    /// <summary>The group a heading stands for; null is the heading of the connections without a group.</summary>
    public FtpClientGroup? Group { get; }

    public bool IsHeading => Site == null;
    public bool IsOwnGroup => Group != null;
    public bool IsIndented => Site != null && Owner.HasGroups;
    /// <summary>The group the row belongs to, as stored in <see cref="FtpClientProfile.Group"/>.</summary>
    public string GroupName => Site?.Group ?? Group?.Name ?? "";
    public string Name => Site?.Name ?? Group?.Name ?? Localizer.T("ftp.group.ungrouped");
    public string Summary => Site?.Summary ?? Owner.CountIn(GroupName).ToString();
    public bool IsExpanded => !IsHeading || !Owner.IsCollapsed(Group);
    public string Chevron => IsExpanded ? "\uE70D" : "\uE76C";
    public string AccessibleName => IsHeading ? Localizer.Format("ftp.group.headingName", Name, Summary) : $"{Name}, {Summary}";

    private FtpSiteDrop _drop;
    public FtpSiteDrop Drop { get => _drop; set => Set(ref _drop, value); }
}

/// <summary>The saved connections in their groups: order, moving, copying, and what is stored of it.</summary>
public sealed class FtpSitesViewModel : LocalizedObject
{
    private readonly List<FtpClientProfile> _sites = FtpClientStore.Load();
    private readonly List<FtpClientGroup> _groups = FtpClientStore.LoadGroups();
    private readonly Dictionary<object, FtpSiteRow> _rows = new(ReferenceEqualityComparer.Instance);
    private static readonly object NoGroup = new();
    private bool _ungroupedCollapsed;   // not stored: it would hide connections nobody has sorted yet

    public FtpSitesViewModel(FtpClientViewModel workspace)
    {
        Workspace = workspace;
        // A group can be missing when its file was lost; the connections still know it.
        foreach (var name in _sites.Select(x => x.Group).Where(x => x.Length > 0 && FindGroup(x) == null).Distinct(StringComparer.OrdinalIgnoreCase).ToList())
            _groups.Add(new FtpClientGroup { Name = name });

        CloneCommand = new RelayCommand(p => { if (SiteOf(p) is { } site) Picked?.Invoke(Clone(site)); }, p => SiteOf(p) != null);
        NewGroupCommand = new RelayCommand(_ => AddGroup());
        RenameGroupCommand = new RelayCommand(p => { if (p is FtpSiteRow { Group: { } group }) RenameGroup(group); }, p => p is FtpSiteRow { IsOwnGroup: true });
        DeleteGroupCommand = new RelayCommand(p => { if (p is FtpSiteRow { Group: { } group }) DeleteGroup(group); }, p => p is FtpSiteRow { IsOwnGroup: true });
        ShowRows();
    }

    public FtpClientViewModel Workspace { get; }
    public IReadOnlyList<FtpClientProfile> All => _sites;
    public IReadOnlyList<FtpClientGroup> Groups => _groups;
    public bool HasGroups => _groups.Count > 0;
    public ObservableCollection<FtpSiteRow> Rows { get; } = new();

    /// <summary>Something was stored: connections, their groups or their order.</summary>
    public event Action? Changed;
    /// <summary>A connection was just created from another one and should be shown for editing.</summary>
    public event Action<FtpClientProfile>? Picked;
    /// <summary>Outcome or error for the user; true means failed.</summary>
    public event Action<string, bool, string>? Reported;

    public RelayCommand CloneCommand { get; }
    public RelayCommand NewGroupCommand { get; }
    public RelayCommand RenameGroupCommand { get; }
    public RelayCommand DeleteGroupCommand { get; }

    private static FtpClientProfile? SiteOf(object? parameter) => parameter as FtpClientProfile ?? (parameter as FtpSiteRow)?.Site;
    private static bool Same(string a, string b) => a.Equals(b, StringComparison.OrdinalIgnoreCase);
    private FtpClientGroup? FindGroup(string name) => _groups.FirstOrDefault(x => Same(x.Name, name));
    internal int CountIn(string group) => _sites.Count(x => Same(x.Group, group));
    internal bool IsCollapsed(FtpClientGroup? group) => group?.Collapsed ?? _ungroupedCollapsed;

    // ── rows ─────────────────────────────────────────────────────────────────
    /// <summary>Bring <see cref="Rows"/> in line with the data, keeping unchanged rows so the selection survives.</summary>
    private void ShowRows()
    {
        var wanted = new List<FtpSiteRow>();
        if (HasGroups) wanted.Add(RowOf(null, null));
        if (!HasGroups || !_ungroupedCollapsed) wanted.AddRange(_sites.Where(x => x.Group.Length == 0).Select(x => RowOf(x, null)));
        foreach (var group in _groups)
        {
            wanted.Add(RowOf(null, group));
            if (!group.Collapsed) wanted.AddRange(_sites.Where(x => Same(x.Group, group.Name)).Select(x => RowOf(x, null)));
        }

        for (var i = 0; i < wanted.Count; i++)
        {
            var at = Rows.IndexOf(wanted[i]);
            if (at < 0) Rows.Insert(i, wanted[i]); else if (at != i) Rows.Move(at, i);
        }
        while (Rows.Count > wanted.Count) Rows.RemoveAt(Rows.Count - 1);
        foreach (var row in Rows) row.RaiseAllPropertiesChanged();
    }

    private FtpSiteRow RowOf(FtpClientProfile? site, FtpClientGroup? group)
    {
        var key = (object?)site ?? group ?? NoGroup;
        if (!_rows.TryGetValue(key, out var row)) _rows[key] = row = new FtpSiteRow(this, site, group);
        return row;
    }

    public FtpSiteRow? RowOf(FtpClientProfile? site) => site == null ? null : Rows.FirstOrDefault(x => ReferenceEquals(x.Site, site));

    public void Toggle(FtpSiteRow heading)
    {
        if (!heading.IsHeading) return;
        if (heading.Group is { } group) group.Collapsed = !group.Collapsed; else _ungroupedCollapsed = !_ungroupedCollapsed;
        FtpClientStore.SaveGroups(_groups);
        ShowRows();
    }

    private bool Store()
    {
        var saved = FtpClientStore.Save(_sites);
        FtpClientStore.SaveGroups(_groups);
        RefreshSites();
        return saved;
    }

    private void RefreshSites()
    {
        foreach (var gone in _rows.Keys.Where(x => x is FtpClientProfile p && !_sites.Contains(p) || x is FtpClientGroup g && !_groups.Contains(g)).ToList()) _rows.Remove(gone);
        ShowRows();
        Changed?.Invoke();
    }

    /// <summary>Store a connection in place of <paramref name="replaced"/>, or at the end.</summary>
    public bool Save(FtpClientProfile site, FtpClientProfile? replaced, FtpClientProfile? duplicate = null)
    {
        var updated = _sites.Where(p => !ReferenceEquals(p, duplicate)).ToList();
        var at = replaced == null ? -1 : updated.IndexOf(replaced);
        if (at >= 0) updated[at] = site; else updated.Add(site);
        return SaveSites(updated);
    }

    public bool Remove(FtpClientProfile site) => SaveSites(_sites.Where(p => !ReferenceEquals(p, site)).ToList());

    private bool SaveSites(List<FtpClientProfile> updated)
    {
        if (!FtpClientStore.Save(updated)) return false;
        _sites.Clear();
        _sites.AddRange(updated);
        RefreshSites();
        return true;
    }

    /// <summary>Copy a connection with its login, placed behind its earlier copies: "web", "web (2)", "web (3)".</summary>
    public FtpClientProfile Clone(FtpClientProfile site)
    {
        var family = BaseName(site.Name);
        var last = _sites.FindLastIndex(x => Same(x.Group, site.Group) && Same(BaseName(x.Name), family));
        return Insert(CopyOf(site), last + 1);
    }

    private FtpClientProfile CopyOf(FtpClientProfile site)
    {
        var copy = site.Copy();
        var family = BaseName(site.Name);
        for (var i = 2; _sites.Any(x => Same(x.Name, copy.Name)); i++) copy.Name = $"{family} ({i})";
        return copy;
    }

    private FtpClientProfile Insert(FtpClientProfile copy, int at)
    {
        _sites.Insert(at, copy);
        var saved = Store();
        if (saved) AuditLog.Action($"FTP 连接克隆：{copy.Name}");
        Reported?.Invoke(saved ? Localizer.Format("ftp.client.cloned", copy.Name) : Localizer.T("ftp.config.errSave"),
            !saved, "ftp.sites.clone");
        return copy;
    }

    private static string BaseName(string name) => Regex.Replace(name, @"\s*\(\d+\)$", "") is { Length: > 0 } family ? family : name;

    // ── dragging ─────────────────────────────────────────────────────────────
    /// <summary>What dropping would do, or null when nothing can happen there.</summary>
    public string? DescribeDrop(FtpSiteRow moved, FtpSiteRow target, bool copy)
    {
        if (moved.IsHeading)
            return moved.IsOwnGroup && !Same(moved.GroupName, target.GroupName) ? Localizer.T("ftp.group.dropOrder") : null;
        if (copy) return Localizer.Format("ftp.group.dropCopy", GroupTitle(target.GroupName));
        if (!Same(moved.GroupName, target.GroupName)) return Localizer.Format("ftp.group.dropMove", GroupTitle(target.GroupName));
        return target.IsHeading || ReferenceEquals(moved, target) ? null : Localizer.T("ftp.group.dropSort");
    }

    private static string GroupTitle(string name) => name.Length > 0 ? name : Localizer.T("ftp.group.ungrouped");

    /// <summary>Drop a row on another one: a connection goes into that group, before or after a connection there.
    /// A group changes its place among the groups.</summary>
    public void Drop(FtpSiteRow moved, FtpSiteRow target, bool after, bool copy)
    {
        if (DescribeDrop(moved, target, copy) == null) return;
        if (moved.Group is { } group)
        {
            _groups.Remove(group);
            var place = FindGroup(target.GroupName) is { } neighbour ? _groups.IndexOf(neighbour) + (after ? 1 : 0) : 0;
            _groups.Insert(place, group);
            Store();
            return;
        }

        var site = moved.Site!;
        var landing = target.GroupName;   // read first: a target in the moved group may change with it
        if (copy) site = CopyOf(site); else _sites.Remove(site);
        site.Group = landing;
        var at = target.Site == null ? _sites.Count : _sites.IndexOf(target.Site) + (after ? 1 : 0);
        if (copy) { Insert(site, at); return; }
        _sites.Insert(at, site);
        Store();
    }

    // ── groups ───────────────────────────────────────────────────────────────
    /// <summary>Asks for the name of a group; receives the title and the current name.</summary>
    public Func<string, string, string?> AskGroupName { get; set; } = (title, current) =>
    {
        var dialog = new InputDialog(title, Localizer.T("ftp.group.namePrompt"), current, current)
        {
        };
        return ModalWindow.Show(dialog) == true ? dialog.Value : null;
    };

    /// <summary>Asks before a group with connections is dissolved; receives its name and their number.</summary>
    public Func<string, int, bool> ConfirmDeleteGroup { get; set; } = (name, count) =>
        Dialogs.ConfirmDanger(Localizer.Format("ftp.group.dissolveConfirm", name, count), Localizer.T("ftp.group.dissolve"), Localizer.T("common.delete"));

    private bool IsFree(string name, FtpClientGroup? self)
    {
        if (FindGroup(name) is not { } taken || ReferenceEquals(taken, self)) return true;
        Reported?.Invoke(Localizer.Format("ftp.group.nameTaken", name), true, "ftp.sites.group");
        return false;
    }

    private void AddGroup()
    {
        if (AskGroupName(Localizer.T("ftp.group.create"), "")?.Trim() is not { Length: > 0 } name || !IsFree(name, null)) return;
        _groups.Add(new FtpClientGroup { Name = name });
        Store();
    }

    private void RenameGroup(FtpClientGroup group)
    {
        if (AskGroupName(Localizer.T("ftp.group.rename"), group.Name)?.Trim() is not { Length: > 0 } name || !IsFree(name, group)) return;
        foreach (var site in _sites.Where(x => Same(x.Group, group.Name))) site.Group = name;
        group.Name = name;
        Store();
    }

    /// <summary>The connections stay and are then without a group.</summary>
    private void DeleteGroup(FtpClientGroup group)
    {
        var count = CountIn(group.Name);
        if (count > 0 && !ConfirmDeleteGroup(group.Name, count)) return;
        foreach (var site in _sites.Where(x => Same(x.Group, group.Name))) site.Group = "";
        _groups.Remove(group);
        Store();
    }

    protected override void OnCultureChanged()
    {
        base.OnCultureChanged();
        foreach (var row in Rows) row.RaiseAllPropertiesChanged();
    }
}
