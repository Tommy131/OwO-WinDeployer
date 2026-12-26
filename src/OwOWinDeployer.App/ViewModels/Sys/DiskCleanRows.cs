using System.Collections.ObjectModel;
using System.IO;
using OwOWinDeployer.Core.DiskClean;
using OwOWinDeployer.Core.I18n;

namespace OwOWinDeployer.App.ViewModels.Sys;

public sealed class DriveRow
{
    public required string Name { get; init; }
    public required long Total { get; init; }
    public required long Free { get; init; }
    public double UsedPercent => Total > 0 ? (Total - Free) * 100.0 / Total : 0;
    public bool Low => Total > 0 && Free * 10 < Total;
    public string FreeText => Localizer.Format("clean.drive.free", DiskCleanViewModel.Size(Free), DiskCleanViewModel.Size(Total));
}

/// <summary>A selectable line with a size, shared by both tabs.</summary>
public abstract class CleanRow : ObservableObject
{
    public long Bytes { get; protected init; }
    public string SizeText => DiskCleanViewModel.Size(Bytes);

    private bool _selected;
    public bool IsSelected
    {
        get => _selected;
        set { if (Set(ref _selected, value && CanSelect)) SelectionChanged?.Invoke(); }
    }
    public virtual bool CanSelect => true;
    public event Action? SelectionChanged;
}

public sealed class CacheRow : CleanRow
{
    /// <summary>Null for the Recycle Bin, which the shell empties rather than the engine.</summary>
    public CacheItem? Item { get; }
    public string Id { get; }
    public CacheGroup Group { get; }
    public CacheSafety Safety { get; }

    public CacheRow(CacheItem item, long bytes)
        : this(item.Id, item.Group, item.Safety, bytes, item.NeedsAdmin) => Item = item;

    public CacheRow(string id, CacheGroup group, CacheSafety safety, long bytes, bool needsAdmin = false)
    {
        Id = id;
        Group = group;
        Safety = safety;
        Bytes = bytes;
        IsSelected = safety == CacheSafety.Safe && (AppInfo.IsAdministrator || !needsAdmin);
    }

    public string Name => Localizer.T($"clean.item.{Id}.name");
    public string Description => Localizer.T($"clean.item.{Id}.desc");
    public string Paths => Item == null ? "" : string.Join(Environment.NewLine, Item.Paths.Where(Directory.Exists));
    public string SafetyText => Localizer.T($"clean.safety.{Safety.ToString().ToLowerInvariant()}");
    public bool IsSafe => Safety == CacheSafety.Safe;
    public bool IsRedownload => Safety == CacheSafety.Redownload;
    public bool IsPersonal => Safety == CacheSafety.Personal;
    public bool NeedsAdmin => Item?.NeedsAdmin == true;
}

public sealed class CacheGroupRow(CacheGroup group) : ObservableObject
{
    public CacheGroup Group { get; } = group;
    public ObservableCollection<CacheRow> Rows { get; } = new();
    public string Title => Localizer.T($"clean.group.{Group.ToString().ToLowerInvariant()}");
    public string SizeText => DiskCleanViewModel.Size(Rows.Sum(r => r.Bytes));
}

public sealed class ArtifactRow : CleanRow
{
    public ProjectArtifact Artifact { get; }

    public ArtifactRow(ProjectArtifact artifact)
    {
        Artifact = artifact;
        Bytes = artifact.Bytes;
    }

    public string Path => Artifact.Path;
    public override bool CanSelect => Artifact.Block == ArtifactBlock.None;
    public string KindText => Localizer.T($"clean.kind.{Artifact.Kind.ToString().ToLowerInvariant()}");
    public int IdleDays => Math.Max(0, (int)(DateTime.UtcNow - Artifact.LastActiveUtc).TotalDays);
    public string IdleText => IdleDays == 0 ? Localizer.T("clean.project.activeToday") : Localizer.Format("clean.project.idle", IdleDays);
    public bool Blocked => !CanSelect;
    public string BlockText => Blocked ? Localizer.T($"clean.block.{Artifact.Block.ToString().ToLowerInvariant()}") : "";
}
