using System.Collections.ObjectModel;
using System.Diagnostics;
using System.IO;
using System.Windows;
using OwOWinDeployer.App.Services;
using OwOWinDeployer.App.Views.Net;
using OwOWinDeployer.Core.I18n;
using OwOWinDeployer.Core.Net;

namespace OwOWinDeployer.App.ViewModels.Net;

/// <summary>The hosts page: read the system hosts file, edit its mappings in groups, and write it back.</summary>
public sealed class HostsViewModel : LocalizedObject
{
    private readonly string _path;
    private readonly string _backupDir;
    private readonly HostsNotes _notes;
    private HostsDocument _doc = new();
    private string _snapshot = "";
    private DateTime _loadedAt = DateTime.MinValue;

    public ObservableCollection<HostsGroupRow> Groups { get; } = new();
    public ObservableCollection<HostsEntryRow> Entries { get; } = new();

    public RelayCommand ReloadCommand { get; }
    public RelayCommand WriteCommand { get; }
    public RelayCommand FlushCommand { get; }
    public RelayCommand AddEntryCommand { get; }
    public RelayCommand AddGroupCommand { get; }
    public RelayCommand BackupsCommand { get; }
    public RelayCommand OpenFileCommand { get; }
    public RelayCommand ShowAllCommand { get; }
    public RelayCommand SelectGroupCommand { get; }
    public RelayCommand RenameGroupCommand { get; }
    public RelayCommand DeleteGroupCommand { get; }
    public RelayCommand MoveGroupCommand { get; }
    public RelayCommand ToggleEntryCommand { get; }
    public RelayCommand EditEntryCommand { get; }
    public RelayCommand DeleteEntryCommand { get; }
    public RelayCommand MoveEntryUpCommand { get; }
    public RelayCommand MoveEntryDownCommand { get; }

    public HostsViewModel() : this(HostsFile.SystemPath, Path.Combine(AppPaths.DataRoot, "hosts-backups")) { }

    /// <param name="path">The hosts file to manage. Tests pass a temp file; the page uses the system file.</param>
    public HostsViewModel(string path, string backupDir)
    {
        _path = path;
        _backupDir = backupDir;
        _notes = new HostsNotes(Path.Combine(Path.GetDirectoryName(backupDir)!, "hosts-notes.json"));
        ReloadCommand = new RelayCommand(_ => Reload(confirm: true));
        WriteCommand = new RelayCommand(_ => _ = WriteAsync(), _ => !IsBusy);
        FlushCommand = new RelayCommand(_ => _ = FlushAsync());
        AddEntryCommand = new RelayCommand(_ => AddEntry());
        AddGroupCommand = new RelayCommand(_ => AddGroup());
        BackupsCommand = new RelayCommand(_ => OpenBackups());
        OpenFileCommand = new RelayCommand(_ => OpenFile());
        ShowAllCommand = new RelayCommand(_ => SelectedGroupId = null);
        SelectGroupCommand = new RelayCommand(p => { if (p is HostsGroupRow g) SelectedGroupId = g.Model.Id; });
        RenameGroupCommand = new RelayCommand(_ => RenameGroup());
        DeleteGroupCommand = new RelayCommand(_ => DeleteGroup());
        MoveGroupCommand = new RelayCommand(p => MoveGroup(p as string == "down" ? 1 : -1));
        ToggleEntryCommand = new RelayCommand(p => { if (p is HostsEntryRow r) { r.Entry.Enabled = !r.Entry.Enabled; OnRowToggled(); } });
        EditEntryCommand = new RelayCommand(p => { if (p is HostsEntryRow r) EditEntry(r); });
        DeleteEntryCommand = new RelayCommand(p => { if (p is HostsEntryRow r) DeleteEntry(r); });
        MoveEntryUpCommand = new RelayCommand(p => { if (p is HostsEntryRow r) MoveEntry(r, -1); });
        MoveEntryDownCommand = new RelayCommand(p => { if (p is HostsEntryRow r) MoveEntry(r, 1); });
        Load(announce: false);
    }

    public string FilePath => _path;
    public bool IsAdmin => AppInfo.IsAdministrator;

    private bool _missing;
    public bool FileMissing { get => _missing; private set => Set(ref _missing, value); }

    private string? _loadError;
    public string? LoadError { get => _loadError; private set => Set(ref _loadError, value); }
    public bool HasLoadError => _loadError != null;

    private bool _external;
    public bool ExternalChanged { get => _external; private set => Set(ref _external, value); }

    private string? _selectedGroupId;
    /// <summary>Null shows every group.</summary>
    public string? SelectedGroupId
    {
        get => _selectedGroupId;
        set { if (Set(ref _selectedGroupId, value)) { OnPropertyChanged(nameof(HasSelectedGroup)); OnPropertyChanged(nameof(ShowAll)); RebuildEntries(); } }
    }
    public bool HasSelectedGroup => Selected != null;
    public string SelectedName => Selected?.Name ?? Localizer.T("hosts.allGroups");
    public string EmptyTitle => Localizer.T(HasSearch ? "hosts.empty.search" : HasSelectedGroup ? "hosts.empty.group" : "hosts.empty.title");
    public bool HasNoEntries => Entries.Count == 0;
    public bool SelectedGroupOff => Selected is { Enabled: false };
    public bool ShowAll => _selectedGroupId == null;

    private string _search = "";
    public string Search
    {
        get => _search;
        set { if (Set(ref _search, value)) RebuildEntries(); }
    }
    public bool HasSearch => _search.Trim().Length > 0;

    private bool _dirty;
    public bool IsDirty { get => _dirty; private set => Set(ref _dirty, value); }

    private bool _outdated;
    /// <summary>The file still has notes behind its mappings, from an earlier version, which can break them.</summary>
    public bool Outdated { get => _outdated; private set => Set(ref _outdated, value); }

    private bool _busy;
    public bool IsBusy { get => _busy; private set => Set(ref _busy, value); }

    private bool _denied;
    /// <summary>The last write was refused at the elevation prompt. Edits are still on the page.</summary>
    public bool PermissionDenied { get => _denied; private set => Set(ref _denied, value); }

    private string _status = "";
    public string Status { get => _status; private set => Set(ref _status, value); }

    public string Summary => Localizer.Format("hosts.summary",
        _doc.Groups.Count, _doc.Entries.Count(), _doc.Groups.Where(g => g.Enabled).SelectMany(g => g.Entries).Count(e => e.Enabled));

    public string EmptyText => HasSearch ? "" : Localizer.T("hosts.empty.body");

    private HostsGroup? Selected => _doc.Groups.FirstOrDefault(g => g.Id == _selectedGroupId);

    /// <summary>Called when the page becomes visible, so a hosts file edited elsewhere is noticed.</summary>
    public void CheckExternal()
    {
        try
        {
            ExternalChanged = File.Exists(_path) && File.GetLastWriteTimeUtc(_path) > _loadedAt.AddSeconds(1);
        }
        catch { ExternalChanged = false; }
    }

    private void Load(bool announce)
    {
        var (doc, created, error) = HostsFile.Read(_path, Localizer.T("hosts.group.imported"));
        _doc = doc;
        _notes.Attach(doc);
        _notes.Save(doc);
        _snapshot = HostsText.Render(doc);
        Outdated = doc.Outdated;
        FileMissing = created;
        LoadError = error == null ? null : Localizer.Format("hosts.banner.loadFail", error);
        OnPropertyChanged(nameof(HasLoadError));
        ExternalChanged = false;
        try { _loadedAt = File.Exists(_path) ? File.GetLastWriteTimeUtc(_path) : DateTime.UtcNow; }
        catch { _loadedAt = DateTime.UtcNow; }
        if (_selectedGroupId != null && Selected == null) _selectedGroupId = null;
        IsDirty = false;
        PermissionDenied = false;
        RebuildGroups();
        Status = "";
        if (announce) Bubble.Tell(error == null, LoadError ?? Localizer.T("hosts.status.reloaded"), "hosts.reload");
    }

    private void Reload(bool confirm)
    {
        if (confirm && IsDirty
            && !Dialogs.ConfirmDanger(Localizer.T("hosts.confirm.reload"), Localizer.T("hosts.reload"), Localizer.T("env.discard.action"))) return;
        Load(announce: true);
    }

    private async Task WriteAsync()
    {
        var invalid = _doc.Entries.Count(e => HostsRules.CheckEntry(e.Address, e.Host, e.Note).Count > 0);
        if (invalid > 0)
        {
            Status = Localizer.Format("hosts.err.invalid", invalid);
            return;
        }
        var active = _doc.Groups.Where(g => g.Enabled).SelectMany(g => g.Entries).Count(e => e.Enabled);
        var question = Localizer.Format("hosts.confirm.write", active);
        if (!IsAdmin) question += "\n\n" + Localizer.T("hosts.confirm.elevate");
        if (Dialogs.Show(question, Localizer.T("hosts.confirm.writeTitle"),
                MessageBoxButton.YesNo, MessageBoxImage.Warning) != MessageBoxResult.Yes) return;

        PermissionDenied = false;
        Status = "";
        IsBusy = true;
        HostsWriteResult result;
        // Off the UI thread: this waits for the UAC prompt. The page is disabled meanwhile, so _doc stays put.
        try { result = await Task.Run(() => HostsFile.Write(_doc, _path, _backupDir, requireAdmin: true)); }
        finally { IsBusy = false; }
        switch (result.Status)
        {
            case HostsWriteStatus.Written:
                _doc.Managed = true;
                _snapshot = HostsText.Render(_doc);
                _doc.Outdated = Outdated = false;
                _notes.Save(_doc, prune: true);
                IsDirty = false;
                FileMissing = false;
                ExternalChanged = false;
                try { _loadedAt = File.GetLastWriteTimeUtc(_path); } catch { /* status still reports the write */ }
                AuditLog.Action($"写入系统 hosts：生效 {active} 条，分组 {_doc.Groups.Count} 个");
                _ = FlushAsync(afterWrite: true);
                break;
            case HostsWriteStatus.Unchanged:
                IsDirty = false;
                Bubble.Done(Localizer.T("hosts.status.unchanged"), "hosts.write");
                break;
            case HostsWriteStatus.NeedsAdmin:
                Status = "";
                PermissionDenied = true;
                break;
            default:
                Bubble.Failed(Localizer.Format("hosts.status.failed", result.Detail ?? ""), "hosts.write");
                break;
        }
    }

    /// <summary>After a write the result includes both the write and the cache flush.</summary>
    internal static string FlushStatusKey(bool ok, bool afterWrite)
        => afterWrite ? ok ? "hosts.status.writtenFlushed" : "hosts.status.writtenFlushFailed"
            : ok ? "hosts.status.flushed" : "hosts.status.flushFailed";

    private bool _dnsRestartAdvised;
    public bool DnsRestartAdvised { get => _dnsRestartAdvised; private set => Set(ref _dnsRestartAdvised, value); }

    private async Task FlushAsync(bool afterWrite = false)
    {
        IsBusy = true;
        var ok = await HostsFile.FlushDnsAsync();
        IsBusy = false;
        Bubble.Tell(ok, Localizer.T(FlushStatusKey(ok, afterWrite)), afterWrite ? "hosts.write" : "hosts.flush");
        DnsRestartAdvised = !ok;
    }

    private void AddEntry()
    {
        var group = Selected ?? _doc.Groups.FirstOrDefault() ?? EnsureGroup(Localizer.T("hosts.group.default"));
        var draft = HostsEntryDialog.Ask(null, _doc.Groups, group.Id);
        if (draft == null) return;
        var target = _doc.Groups.First(g => g.Id == draft.GroupId);
        target.Entries.Add(new HostsEntry { Address = draft.Address, Host = draft.Host, Note = draft.Note, Enabled = draft.Enabled });
        Touch(rebuildGroups: true);
    }

    private void EditEntry(HostsEntryRow row)
    {
        var draft = HostsEntryDialog.Ask(row.Entry, _doc.Groups, row.Group.Id);
        if (draft == null) return;
        row.Entry.Address = draft.Address;
        row.Entry.Host = draft.Host;
        row.Entry.Note = draft.Note;
        row.Entry.Enabled = draft.Enabled;
        if (draft.GroupId != row.Group.Id)
        {
            row.Group.Entries.Remove(row.Entry);
            _doc.Groups.First(g => g.Id == draft.GroupId).Entries.Add(row.Entry);
        }
        Touch(rebuildGroups: true);
    }

    private void DeleteEntry(HostsEntryRow row)
    {
        if (!Dialogs.ConfirmDanger(Localizer.Format("hosts.confirm.deleteEntry", row.Host), Localizer.T("common.delete"), Localizer.T("common.delete"))) return;
        row.Group.Entries.Remove(row.Entry);
        Touch(rebuildGroups: true);
    }

    private void MoveEntry(HostsEntryRow row, int delta)
    {
        var list = row.Group.Entries;
        var at = list.IndexOf(row.Entry);
        var to = at + delta;
        if (at < 0 || to < 0 || to >= list.Count) return;
        (list[at], list[to]) = (list[to], list[at]);
        Touch(rebuildGroups: false);
    }

    private void AddGroup()
    {
        var name = HostsGroupDialog.Ask(null);
        if (name == null) return;
        var group = EnsureGroup(name);
        SelectedGroupId = group.Id;
        Touch(rebuildGroups: true);
    }

    private void RenameGroup()
    {
        var group = Selected;
        if (group == null) return;
        var name = HostsGroupDialog.Ask(group.Name);
        if (name == null) return;
        group.Name = name;
        Touch(rebuildGroups: true);
    }

    private void DeleteGroup()
    {
        var group = Selected;
        if (group == null) return;
        if (!Dialogs.ConfirmDanger(Localizer.Format("hosts.confirm.deleteGroup", group.Name, group.Entries.Count), Localizer.T("common.delete"), Localizer.T("common.delete"))) return;
        _doc.Groups.Remove(group);
        SelectedGroupId = null;
        Touch(rebuildGroups: true);
    }

    private void MoveGroup(int delta)
    {
        var group = Selected;
        if (group == null) return;
        var at = _doc.Groups.IndexOf(group);
        var to = at + delta;
        if (at < 0 || to < 0 || to >= _doc.Groups.Count) return;
        (_doc.Groups[at], _doc.Groups[to]) = (_doc.Groups[to], _doc.Groups[at]);
        Touch(rebuildGroups: true);
    }

    private void OpenBackups()
    {
        var path = HostsBackupDialog.Ask(_backupDir);
        if (path == null) return;
        var (doc, error) = HostsFile.ReadBackup(path, Localizer.T("hosts.group.imported"));
        if (doc == null) { Bubble.Failed(Localizer.Format("hosts.banner.loadFail", error ?? ""), "hosts.restore"); return; }
        _doc = doc;
        _notes.Attach(doc);
        SelectedGroupId = null;
        Touch(rebuildGroups: true);
        Status = "";
        Bubble.Done(Localizer.T("hosts.status.restored"), "hosts.restore");
    }

    private void OpenFile()
    {
        try
        {
            Process.Start(new ProcessStartInfo("notepad.exe", "\"" + _path + "\"") { UseShellExecute = true });
            Bubble.Done(Localizer.T("hosts.status.opened"), "hosts.open");
        }
        catch (Exception ex) { Bubble.Failed(Localizer.Format("hosts.status.openFailed", ex.Message), "hosts.open"); }
    }

    private HostsGroup EnsureGroup(string name)
    {
        var group = new HostsGroup { Name = name };
        _doc.Groups.Add(group);
        return group;
    }

    /// <summary>Re-render, recompute the unsaved flag, and rebuild the rows the page binds to.</summary>
    private void Touch(bool rebuildGroups)
    {
        _notes.Save(_doc);
        IsDirty = !HostsText.Same(_snapshot, HostsText.Render(_doc));
        if (rebuildGroups) RebuildGroups();
        else RebuildEntries();
    }

    private void RebuildGroups()
    {
        Groups.Clear();
        foreach (var g in _doc.Groups) Groups.Add(new HostsGroupRow(g, this));
        OnPropertyChanged(nameof(ShowAll));
        OnPropertyChanged(nameof(Summary));
        RebuildEntries();
    }

    private void RebuildEntries()
    {
        var dupes = HostsRules.DuplicateIds(_doc);
        var query = _search.Trim();
        Entries.Clear();
        foreach (var g in _doc.Groups)
        {
            if (query.Length == 0 && _selectedGroupId != null && g.Id != _selectedGroupId) continue;
            foreach (var e in g.Entries)
            {
                if (query.Length > 0 && !Matches(g, e, query)) continue;
                Entries.Add(new HostsEntryRow(g, e, dupes.Contains(e.Id)));
            }
        }
        OnPropertyChanged(nameof(HasSelectedGroup));
        OnPropertyChanged(nameof(SelectedGroupOff));
        OnPropertyChanged(nameof(EmptyTitle));
        OnPropertyChanged(nameof(EmptyText));
        OnPropertyChanged(nameof(HasNoEntries));
        OnPropertyChanged(nameof(SelectedName));
        OnPropertyChanged(nameof(HasSearch));
        OnPropertyChanged(nameof(Summary));
        foreach (var row in Groups) row.Refresh();
    }

    private static bool Matches(HostsGroup group, HostsEntry entry, string query)
        => entry.Address.Contains(query, StringComparison.OrdinalIgnoreCase)
           || entry.Host.Contains(query, StringComparison.OrdinalIgnoreCase)
           || entry.Note.Contains(query, StringComparison.OrdinalIgnoreCase)
           || group.Name.Contains(query, StringComparison.OrdinalIgnoreCase);

    /// <summary>The enable switch on a row changed. Recompute what is active and what clashes.</summary>
    internal void OnRowToggled() => Touch(rebuildGroups: false);

    protected override void OnCultureChanged()
    {
        base.OnCultureChanged();
        OnPropertyChanged(nameof(Summary));
        OnPropertyChanged(nameof(EmptyTitle));
        OnPropertyChanged(nameof(EmptyText));
        OnPropertyChanged(nameof(SelectedName));
        foreach (var row in Groups) row.Refresh();
        foreach (var row in Entries) row.Refresh();
    }
}

