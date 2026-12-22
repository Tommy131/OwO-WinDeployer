using System.IO;
using OwOWinDeployer.App.Services.Ftp;
using OwOWinDeployer.Core.I18n;

namespace OwOWinDeployer.App.ViewModels.Ftp;

/// <summary>One file or folder in a pane, on this computer or on a server.</summary>
public sealed class FtpRowVm : ObservableObject
{
    public FtpRowVm(string path, FtpRemoteEntry entry) { Path = path; Entry = entry; Name = entry.Name; IsDir = entry.IsDir; Size = entry.Size; Modified = entry.Modified; }

    public FtpRowVm(FileSystemInfo info)
    {
        Path = info.FullName;
        Name = info.Name;
        IsDir = info is DirectoryInfo;
        try { Size = info is FileInfo f ? f.Length : 0; Modified = info.LastWriteTime; } catch { /* listed but unreadable */ }
    }

    private FtpRowVm(string path) { Path = path; Name = ".."; IsDir = true; IsUp = true; }
    public static FtpRowVm Up(string parent) => new(parent);

    /// <summary>Full path on its own side.</summary>
    public string Path { get; }
    public string Name { get; }
    public bool IsDir { get; }
    public bool IsUp { get; }
    public long Size { get; }
    public DateTime? Modified { get; }
    /// <summary>The server's entry; null for local rows.</summary>
    public FtpRemoteEntry? Entry { get; }

    public string Icon => IsUp ? "\uE74A" : IsDir ? "\uE8B7" : "\uE8A5";
    public string TypeText => IsUp ? Localizer.T("ftp.client.typeUp") : IsDir ? Localizer.T("ftp.client.typeDir") : Localizer.T("ftp.client.typeFile");
    public string SizeText => IsDir ? "" : Human(Size);
    public string ModifiedText => Modified?.ToString("yyyy-MM-dd HH:mm") ?? "";
    public string AccessibleName => $"{Name}, {TypeText} {SizeText}".TrimEnd();

    // From the MLSD `perm` fact. A server that reports none is assumed to allow everything.
    private bool HasPerm(char c) => Entry == null || Entry.Perm.Length == 0 || Entry.Perm.Contains(c);
    public bool CanRead => !IsUp && (IsDir ? HasPerm('e') || HasPerm('l') : HasPerm('r'));
    public bool CanRename => !IsUp && HasPerm('f');
    public bool CanDelete => !IsUp && HasPerm('d');

    private bool _dropTarget;
    /// <summary>Something is being dragged over this folder and can be dropped into it.</summary>
    public bool IsDropTarget { get => _dropTarget; set => Set(ref _dropTarget, value); }

    internal static string Human(long b) => b >= 1024L * 1024 * 1024 ? $"{b / 1024.0 / 1024 / 1024:0.0} GB"
        : b >= 1024 * 1024 ? $"{b / 1024.0 / 1024:0.0} MB" : b >= 1024 ? $"{b / 1024.0:0.0} KB" : $"{b} B";
}
