using OwOWinDeployer.Core.I18n;
using OwOWinDeployer.Core.Net;

namespace OwOWinDeployer.App.ViewModels.Net;

/// <summary>One group in the left column. Its selection state is derived from the page, so it holds a reference back.</summary>
public sealed class HostsGroupRow : ObservableObject
{
    private readonly HostsViewModel _owner;
    public HostsGroup Model { get; }

    public HostsGroupRow(HostsGroup model, HostsViewModel owner)
    {
        Model = model;
        _owner = owner;
        ToggleCommand = new RelayCommand(_ => { Model.Enabled = !Model.Enabled; Refresh(); _owner.OnRowToggled(); });
    }

    public RelayCommand ToggleCommand { get; }

    public string Name => Model.Name;
    public string Count => Localizer.Format("hosts.groupCount", Model.Entries.Count);
    public bool Enabled => Model.Enabled;
    public string SwitchText => Localizer.T(Model.Enabled ? "common.disable" : "common.enable");
    public bool IsSelected => _owner.SelectedGroupId == Model.Id;

    public void Refresh()
    {
        OnPropertyChanged(nameof(Name));
        OnPropertyChanged(nameof(Count));
        OnPropertyChanged(nameof(Enabled));
        OnPropertyChanged(nameof(SwitchText));
        OnPropertyChanged(nameof(IsSelected));
    }
}

/// <summary>One mapping in the list.</summary>
public sealed class HostsEntryRow : ObservableObject
{
    public HostsGroup Group { get; }
    public HostsEntry Entry { get; }

    private readonly bool _conflict;
    public HostsEntryRow(HostsGroup group, HostsEntry entry, bool conflict)
    {
        Group = group;
        Entry = entry;
        _conflict = conflict;
    }

    public string Address => Entry.Address;
    public string Host => Entry.Host;
    public string Note => Entry.Note.Length > 0 ? Entry.Note : Localizer.T("hosts.note.empty");
    public bool HasNote => Entry.Note.Length > 0;
    public string GroupName => Group.Name;
    public bool Enabled => Entry.Enabled;
    public string SwitchText => Localizer.T(Entry.Enabled ? "common.disable" : "common.enable");
    public bool Active => Entry.Enabled && Group.Enabled;
    public bool Conflict => _conflict && Active;

    public void Refresh() => RaiseAllPropertiesChanged();
}
