using OwOWinDeployer.Core.Backup;
using OwOWinDeployer.Core.I18n;

namespace OwOWinDeployer.App.ViewModels.Deploy;

/// <summary>Something that can be backed up: a program found on this machine, or one of the user's own picks.</summary>
public sealed class BackupPickRow : ObservableObject
{
    public required Collected Found { get; init; }
    public required string Group { get; init; }
    public required bool IncludeSecrets { get; init; }
    public Action? Changed { get; init; }

    public string Name => Found.Name;
    public bool IsCustom => Found.Custom is not null;
    public bool IsFolder => Found.Custom?.IsFolder == true;

    private bool _isChecked;
    public bool IsChecked { get => _isChecked; set { if (Set(ref _isChecked, value)) Changed?.Invoke(); } }

    public IReadOnlyList<string> Paths => Found.Files.Where(f => IncludeSecrets || !f.Sensitive).Select(f => f.Path)
        .Concat(Found.Sections.Select(s => s.File))
        .Concat(Found.Links.Select(l => $"{l.Path} → {l.Target}"))
        .ToList();

    public string Summary
    {
        get
        {
            var files = Found.Files.Count(f => IncludeSecrets || !f.Sensitive) + Found.Sections.Count;
            var text = Localizer.Format("backup.row.files", files, BackupViewModel.Size(Found.Size(IncludeSecrets)));
            if (Found.Links.Count > 0) text += " · " + Localizer.Format("backup.row.links", Found.Links.Count);
            var held = IncludeSecrets ? 0 : Found.Files.Count(f => f.Sensitive);
            if (held > 0) text += " · " + Localizer.Format("backup.row.keysLeft", held);
            return Paths.Count == 0 && Found.Custom is not null ? Localizer.T("backup.row.missing") : text;
        }
    }
}

public sealed class BackupArchiveRow
{
    public required string File { get; init; }
    public required string Title { get; init; }
    public required string Detail { get; init; }
}

public sealed class RestoreRow : ObservableObject
{
    public required RestoreItem Item { get; init; }
    public required string Name { get; init; }
    public Action? Changed { get; init; }

    public string Path => Item.Link is null ? Item.Target ?? Item.StoredPath : $"{Item.Target} → {Item.LinkTarget}";
    public string State => Item.Status.ToString();
    public string StateText => Localizer.T("backup.state." + Item.Status);
    public bool CanCheck => Item.CanRestore;
    public bool NeedsLocation => Item.Status == RestoreStatus.NeedsLocation;

    public string Note => Item.Autorun ? Localizer.T("backup.note.autorun")
        : Item.MissingSecrets > 0 ? Localizer.Format("backup.note.secrets", Item.MissingSecrets)
        : Item.Link is not null ? Localizer.T("backup.note.link")
        : Item.File?.Keys is { } keys ? Localizer.Format("backup.note.section", string.Join(", ", keys))
        : "";

    public bool IsChecked
    {
        get => Item.Selected;
        set { if (Item.Selected == value) return; Item.Selected = value; OnPropertyChanged(); Changed?.Invoke(); }
    }
}
