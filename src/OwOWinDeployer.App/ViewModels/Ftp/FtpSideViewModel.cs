using System.IO;
using System.Windows;
using OwOWinDeployer.Core.I18n;

namespace OwOWinDeployer.App.ViewModels.Ftp;

/// <summary>One half of the FTP page: shows any open place and offers the actions for it.</summary>
public sealed class FtpSideViewModel : LocalizedObject
{
    // Opening one of these runs it, so a double-click on a server's file asks first.
    private static readonly HashSet<string> Runnable = new(StringComparer.OrdinalIgnoreCase)
    {
        ".exe", ".com", ".scr", ".pif", ".bat", ".cmd", ".ps1", ".psm1", ".vbs", ".vbe", ".js", ".jse", ".wsf", ".wsh", ".hta",
        ".msi", ".msp", ".msix", ".appx", ".appinstaller", ".lnk", ".url", ".reg", ".jar", ".cpl", ".msc", ".chm", ".inf", ".application",
    };

    public FtpSideViewModel(FtpClientViewModel workspace, bool isLeft)
    {
        Workspace = workspace;
        IsLeft = isLeft;
        UpCommand = new RelayCommand(_ => _ = Pane!.UpAsync(), _ => Ready);
        RefreshCommand = new RelayCommand(_ => _ = Pane!.RefreshAsync(), _ => Ready);
        OpenCommand = new RelayCommand(p => _ = OpenAsync(p as FtpRowVm ?? Pane!.Selected!), p => Ready && (p is FtpRowVm || Pane!.Selected != null));
        ShowInExplorerCommand = new RelayCommand(p => (Pane as FtpLocalPaneViewModel)?.ShowInExplorer(p as FtpRowVm), _ => Ready && IsLocal);
        NewFolderCommand = new RelayCommand(_ => NewFolder(), _ => Ready && Pane!.Directory.Length > 0);
        RenameCommand = new RelayCommand(_ => Rename(), _ => Ready && Pane!.Selection is [{ CanRename: true }]);
        DeleteCommand = new RelayCommand(_ => Delete(), _ => Ready && Pane!.Selection.Count > 0 && Pane.Selection.All(x => x.CanDelete));
        SendCommand = new RelayCommand(_ => _ = SendAsync(), _ => CanSend);
        AddFilesCommand = new RelayCommand(_ => AddFiles(), _ => Ready && Pane!.IsRemote);
        PickFolderCommand = new RelayCommand(_ => PickFolder(), _ => Ready && !Pane!.IsRemote);
        CrumbCommand = new RelayCommand(p => { if (p is FtpCrumb c) _ = Pane!.NavigateAsync(c.Path); }, _ => Ready);
        EditPathCommand = new RelayCommand(_ => EditingPath = true, _ => Ready);
        ApplyPathCommand = new RelayCommand(_ => { EditingPath = false; _ = Pane?.NavigateAsync(Pane.PathText); });
        CancelPathCommand = new RelayCommand(_ => { EditingPath = false; if (Pane != null) Pane.PathText = Pane.Directory; });
        ConnectCommand = new RelayCommand(_ => workspace.ShowConnectForm(this));
    }

    public FtpClientViewModel Workspace { get; }
    public bool IsLeft { get; }

    private FtpPaneViewModel? _pane;
    /// <summary>The place shown here. Choosing the one on the other side swaps the two.</summary>
    public FtpPaneViewModel? Pane
    {
        get => _pane;
        set
        {
            var previous = _pane;
            if (!Set(ref _pane, value)) return;
            EditingPath = false;
            if (value != null && ReferenceEquals(Other.Pane, value)) Other.Pane = previous;
            OnPropertyChanged(string.Empty);
        }
    }

    public FtpSideViewModel Other => IsLeft ? Workspace.Right : Workspace.Left;
    public bool HasPane => Pane != null;
    public bool IsRemote => Pane?.IsRemote == true;
    public bool IsLocal => Pane?.IsRemote == false;
    public string EmptyText => Localizer.T(IsRemote ? "ftp.pane.emptyRemote" : "ftp.pane.emptyLocal");
    public string SendText => Localizer.T(IsLeft ? "ftp.pane.sendRight" : "ftp.pane.sendLeft");
    private bool Ready => Pane is { Busy: false };
    private bool CanSend => Ready && Other.Pane is { Directory.Length: > 0 } && Pane!.Selection.Count > 0 && Pane.Selection.All(x => x.CanRead);

    private bool _editingPath;
    public bool EditingPath { get => _editingPath; set => Set(ref _editingPath, value); }

    private string _dropHint = "";
    /// <summary>What letting go right now would do; empty while nothing droppable is over this side.</summary>
    public string DropHint { get => _dropHint; set { if (Set(ref _dropHint, value)) OnPropertyChanged(nameof(HasDropHint)); } }
    public bool HasDropHint => _dropHint.Length > 0;

    public RelayCommand UpCommand { get; }
    public RelayCommand RefreshCommand { get; }
    public RelayCommand OpenCommand { get; }
    public RelayCommand ShowInExplorerCommand { get; }
    public RelayCommand NewFolderCommand { get; }
    public RelayCommand RenameCommand { get; }
    public RelayCommand DeleteCommand { get; }
    public RelayCommand SendCommand { get; }
    public RelayCommand AddFilesCommand { get; }
    public RelayCommand PickFolderCommand { get; }
    public RelayCommand CrumbCommand { get; }
    public RelayCommand EditPathCommand { get; }
    public RelayCommand ApplyPathCommand { get; }
    public RelayCommand CancelPathCommand { get; }
    public RelayCommand ConnectCommand { get; }

    private Task SendAsync() => Workspace.DropAsync(new FtpDrag(Pane, Pane!.Selection), Other.Pane!, Other.Pane!.Directory);

    private async Task OpenAsync(FtpRowVm row)
    {
        if (row.IsDir) { await Pane!.NavigateAsync(row.Path); return; }
        if (Pane!.IsRemote && Runnable.Contains(Path.GetExtension(row.Name).TrimEnd()) &&
            !Dialogs.ConfirmDanger(Localizer.Format("ftp.client.openRunnable", row.Name, Pane.Title), Localizer.T("ftp.client.open"), Localizer.T("ftp.client.open"))) return;
        await Workspace.OpenFileAsync(Pane, row);
    }

    private void NewFolder()
    {
        if (Ask("ftp.client.mkdirRemoteTitle", Localizer.T("ftp.client.mkdirRemotePrompt"), Localizer.T("ftp.client.mkdirRemoteDefault")) is { } name)
            _ = Pane!.MakeFolderAsync(name);
    }

    private void Rename()
    {
        var row = Pane!.Selection[0];
        if (Ask("ftp.client.renameTitle", Localizer.Format("ftp.client.renamePrompt", row.Name), row.Name) is { } name && name != row.Name)
            _ = Pane.RenameRowAsync(row, name);
    }

    private static string? Ask(string title, string prompt, string initial)
    {
        var dialog = new InputDialog(Localizer.T(title), prompt, initial, initial) { Owner = Application.Current.MainWindow };
        return dialog.ShowDialog() == true && dialog.Value.Length > 0 ? dialog.Value : null;
    }

    private void Delete()
    {
        var rows = Pane!.Selection;
        var what = rows.Count == 1
            ? $"{rows[0].TypeText} {rows[0].Name}" : Localizer.Format("ftp.pane.itemCount", rows.Count);
        var note = rows.Any(x => x.IsDir) ? Localizer.T("ftp.client.deleteDirNote") : "";
        if (Dialogs.ConfirmDanger(Localizer.Format("ftp.client.deleteConfirm", $"{Pane.Title} · {what}", note), Localizer.T("ftp.client.deleteTitle"), Localizer.T("common.delete")))
            _ = Pane.DeleteRowsAsync(rows);
    }

    private void AddFiles()
    {
        var dialog = new Microsoft.Win32.OpenFileDialog { Multiselect = true, Title = Localizer.T("ftp.pane.addFiles") };
        if (dialog.ShowDialog() == true) _ = Workspace.DropAsync(FtpDrag.FromFiles(dialog.FileNames), Pane!, Pane!.Directory);
    }

    private void PickFolder()
    {
        var dialog = new Microsoft.Win32.OpenFolderDialog { Title = Localizer.T("ftp.client.pickLocalTitle"), InitialDirectory = Pane!.Directory };
        if (dialog.ShowDialog() == true) _ = Pane.NavigateAsync(dialog.FolderName);
    }
}
