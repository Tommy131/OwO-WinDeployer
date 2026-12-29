using System.Collections.Specialized;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Input;
using System.Windows.Media;
using OwOWinDeployer.App.Services.Link.Files;
using OwOWinDeployer.App.ViewModels.Link.Files;
using OwOWinDeployer.Core.I18n;

namespace OwOWinDeployer.App.Views.Ftp;

/// <summary>One side of the FTP page: tabs, path, file list. Handles the mouse and keyboard gestures; what they
/// mean is decided by the view-models.</summary>
public partial class FtpPaneView : UserControl
{
    private static readonly string RowsFormat = typeof(FtpDrag).FullName!;
    // Rows copied with Ctrl+C on a server. Files copied from this computer go through the Windows clipboard.
    private static FtpDrag? _copied;

    private Point _pressedAt;
    private FtpRowVm? _pressed;       // row under the button, while a drag may still start
    private bool _collapseOnRelease;  // pressed inside a multi-selection: keep it until we know it is no drag
    private FtpRowVm? _dropRow;
    private FtpRowVm? _menuRow;       // row the menu was opened on; null for the empty area

    public FtpPaneView()
    {
        InitializeComponent();
        Files.ContextMenu!.Opened += (_, _) =>
        {
            ExplorerItem.CommandParameter = _menuRow is { IsUp: false } row ? row : null;
            var peer = Side?.IsLocal == true && _menuRow is { IsUp: false }
                ? DeviceFiles.AllowedPeer(MyDevices.Shared.Hub) : null;
            SendToDeviceItem.Visibility = peer == null ? Visibility.Collapsed : Visibility.Visible;
            SendToDeviceItem.Header = Localizer.Format("deviceFiles.sendTo", peer?.Name is { Length: > 0 } name
                ? name : Localizer.T("devices.unnamed"));
        };
        Files.ContextMenuOpening += (_, e) => { if (e.CursorLeft < 0) _menuRow = RowAt(e.OriginalSource); };   // menu key, Shift+F10
        SiteList.Opened += site => Run(Side?.Workspace.ConnectSiteCommand, site);
    }

    private FtpSideViewModel? Side => DataContext as FtpSideViewModel;

    private async void SendToDevice(object sender, RoutedEventArgs e)
    {
        if (Side is not { IsLocal: true } side || _menuRow is not { IsUp: false } row) return;
        try
        {
            var hub = MyDevices.Shared.Hub;
            if (hub?.FileTransfers is not { } service || DeviceFiles.AllowedPeer(hub) is not { } peer) return;
            var paths = DeviceSendPaths(row, Files.SelectedItems.OfType<FtpRowVm>());
            var error = await FileTransfersViewModel.QueueAsync(service, peer.Fingerprint, paths);
            Bubble.Tell(error == null, Localizer.T(error ?? "deviceFiles.queued"), "deviceFiles.send");
        }
        catch (Exception) { Bubble.Failed(Localizer.T("deviceFiles.failed"), "deviceFiles.send"); }
    }

    internal static string[] DeviceSendPaths(FtpRowVm clicked, IEnumerable<FtpRowVm> selection)
    {
        var selected = selection.Where(item => !item.IsUp).ToArray();
        return selected.Contains(clicked) ? selected.Select(item => item.Path).ToArray() : [clicked.Path];
    }

    // ── selection and opening ────────────────────────────────────────────────
    private void Files_SelectionChanged(object sender, SelectionChangedEventArgs e)
        => Side?.Pane?.SetSelection(Files.SelectedItems.OfType<FtpRowVm>());

    private void Files_MouseDoubleClick(object sender, MouseButtonEventArgs e)
    {
        if (e.ChangedButton != MouseButton.Left || RowAt(e.OriginalSource) is not { } row) return;
        _pressed = null;
        Run(Side?.OpenCommand, row);
    }

    // Explorer-style: right-clicking inside the selection keeps it, elsewhere selects just that row.
    private void Files_PreviewMouseRightButtonDown(object sender, MouseButtonEventArgs e)
    {
        _menuRow = RowAt(e.OriginalSource);   // a long press comes here too
        if (_menuRow is { } row && !Files.SelectedItems.Contains(row)) Files.SelectedItem = row;
    }

    private void Files_PreviewKeyDown(object sender, KeyEventArgs e)
    {
        if (Side is not { Pane: { } pane } side) return;
        var control = Keyboard.Modifiers == ModifierKeys.Control;
        if (Keyboard.Modifiers != ModifierKeys.None && !control) return;
        switch (e.Key)
        {
            case Key.Enter when !control: Run(side.OpenCommand, null); RestoreListFocus(); break;
            case Key.Back when !control: Run(side.UpCommand, null); RestoreListFocus(); break;
            case Key.F2 when !control: Run(side.RenameCommand, null); RestoreListFocus(); break;
            case Key.F5 when !control: Run(side.RefreshCommand, null); RestoreListFocus(); break;
            case Key.Delete when !control: Run(side.DeleteCommand, null); RestoreListFocus(); break;
            case Key.L when control: Run(side.EditPathCommand, null); break;
            case Key.C when control: Copy(pane); break;
            case Key.V when control: Paste(side, pane); break;
            default: return;
        }
        e.Handled = true;
    }

    private void RestoreListFocus()
        => Dispatcher.BeginInvoke(new Action(() => { if (Files.IsVisible && !PathBox.IsVisible) Files.Focus(); }),
            System.Windows.Threading.DispatcherPriority.Background);

    private static void Run(ICommand? command, object? parameter)
    {
        if (command?.CanExecute(parameter) == true) command.Execute(parameter);
    }

    private static void Copy(FtpPaneViewModel pane)
    {
        if (pane.Selection.Count == 0) return;
        try
        {
            if (pane.IsRemote)
            {
                _copied = new FtpDrag(pane, pane.Selection);
                Clipboard.SetText(string.Join(Environment.NewLine, pane.Selection.Select(x => x.Path)));
            }
            else
            {
                var files = new StringCollection();
                files.AddRange(pane.Selection.Select(x => x.Path).ToArray());
                Clipboard.SetFileDropList(files);
            }
        }
        catch (System.Runtime.InteropServices.ExternalException) { /* another program holds the clipboard */ }
    }

    private static void Paste(FtpSideViewModel side, FtpPaneViewModel pane)
    {
        FtpDrag? drag = null;
        try
        {
            if (Clipboard.ContainsFileDropList()) drag = FtpDrag.FromFiles(Clipboard.GetFileDropList().Cast<string>());
            else if (_copied is { From: { } from } && side.Workspace.Places.Contains(from)) drag = _copied;
        }
        catch (System.Runtime.InteropServices.ExternalException) { return; }
        if (drag != null) _ = side.Workspace.DropAsync(drag, pane, pane.Directory);
    }

    // ── path box ─────────────────────────────────────────────────────────────
    // Keep the current folder in view when the path is longer than the box.
    private void CrumbScroll_ScrollChanged(object sender, ScrollChangedEventArgs e)
    {
        if (e.ExtentWidthChange != 0 || e.ViewportWidthChange != 0) CrumbScroll.ScrollToRightEnd();
    }

    private void PathBox_IsVisibleChanged(object sender, DependencyPropertyChangedEventArgs e)
    {
        if (PathBox.IsVisible) Dispatcher.BeginInvoke(() => { PathBox.Focus(); PathBox.SelectAll(); });
    }

    private void PathBox_KeyDown(object sender, KeyEventArgs e)
    {
        if (e.Key == Key.Enter) Side?.ApplyPathCommand.Execute(null);
        else if (e.Key == Key.Escape) Side?.CancelPathCommand.Execute(null);
        else return;
        e.Handled = true;
        Files.Focus();
    }

    private void PathBox_LostFocus(object sender, KeyboardFocusChangedEventArgs e)
    {
        if (Side?.EditingPath == true) Side.CancelPathCommand.Execute(null);
    }

    // ── dragging out ─────────────────────────────────────────────────────────
    private void Files_PreviewMouseLeftButtonDown(object sender, MouseButtonEventArgs e)
    {
        _pressed = RowAt(e.OriginalSource) is { IsUp: false } row ? row : null;
        _pressedAt = e.GetPosition(this);
        _collapseOnRelease = false;
        if (_pressed == null || e.ClickCount > 1 || Keyboard.Modifiers != ModifierKeys.None) return;
        // The grid would reduce the selection to this row right away, which makes dragging several impossible.
        if (Files.SelectedItems.Count > 1 && Files.SelectedItems.Contains(_pressed))
        {
            _collapseOnRelease = true;
            Files.Focus();
            e.Handled = true;
        }
    }

    private void Files_PreviewMouseLeftButtonUp(object sender, MouseButtonEventArgs e)
    {
        if (_collapseOnRelease && _pressed != null) Files.SelectedItem = _pressed;
        _pressed = null;
        _collapseOnRelease = false;
    }

    private void Files_PreviewMouseMove(object sender, MouseEventArgs e)
    {
        if (_pressed == null || e.LeftButton != MouseButtonState.Pressed || Side?.Pane is not { Busy: false } pane) return;
        var moved = e.GetPosition(this) - _pressedAt;
        if (Math.Abs(moved.X) < SystemParameters.MinimumHorizontalDragDistance &&
            Math.Abs(moved.Y) < SystemParameters.MinimumVerticalDragDistance) return;

        var rows = pane.Selection.Contains(_pressed) ? pane.Selection : new[] { _pressed };
        _pressed = null;
        _collapseOnRelease = false;
        var data = new DataObject();
        data.SetData(RowsFormat, new FtpDrag(pane, rows), autoConvert: false);
        // Local rows also carry their paths, so they can be dropped on Explorer or another program.
        if (!pane.IsRemote) data.SetData(DataFormats.FileDrop, rows.Select(x => x.Path).ToArray());
        DragDrop.DoDragDrop(Files, data, DragDropEffects.Copy | DragDropEffects.Move);
        e.Handled = true;
    }

    // ── dropping in ──────────────────────────────────────────────────────────
    private void OnDragOver(object sender, DragEventArgs e)
    {
        e.Handled = true;
        var (drag, folder, row) = Target(e);
        var text = drag == null || Side?.Pane == null ? null : Side.Workspace.DescribeDrop(drag, Side.Pane, folder);
        Mark(text == null ? null : row);
        if (Side != null) Side.DropHint = text ?? "";
        e.Effects = text == null ? DragDropEffects.None
            : ReferenceEquals(drag!.From, Side!.Pane) ? DragDropEffects.Move : DragDropEffects.Copy;
    }

    private void OnDragLeave(object sender, DragEventArgs e)
    {
        // Also raised when moving between children; only a real exit clears the marks.
        var at = e.GetPosition(Frame);
        if (at.X > 0 && at.Y > 0 && at.X < Frame.ActualWidth && at.Y < Frame.ActualHeight) return;
        ClearDrop();
    }

    private void OnDrop(object sender, DragEventArgs e)
    {
        e.Handled = true;
        var (drag, folder, _) = Target(e);
        ClearDrop();
        if (drag == null || Side is not { Pane: { } pane } side) return;
        // Let the source finish its drag before a dialog may open.
        Dispatcher.BeginInvoke(() => { _ = side.Workspace.DropAsync(drag, pane, folder); });
    }

    private (FtpDrag? Drag, string Folder, FtpRowVm? Row) Target(DragEventArgs e)
    {
        if (Side?.Pane is not { Busy: false } pane) return (null, "", null);
        var drag = e.Data.GetData(RowsFormat, false) as FtpDrag;
        if (drag == null && e.Data.GetDataPresent(DataFormats.FileDrop) && e.Data.GetData(DataFormats.FileDrop) is string[] files)
            drag = FtpDrag.FromFiles(files);
        var row = RowAt(e.OriginalSource) is { IsDir: true } folder ? folder : null;
        return (drag, row?.Path ?? pane.Directory, row);
    }

    private void Mark(FtpRowVm? row)
    {
        if (ReferenceEquals(_dropRow, row)) return;
        if (_dropRow != null) _dropRow.IsDropTarget = false;
        _dropRow = row;
        if (row != null) row.IsDropTarget = true;
    }

    private void ClearDrop()
    {
        Mark(null);
        if (Side != null) Side.DropHint = "";
    }

    private static FtpRowVm? RowAt(object source)
    {
        var at = source as DependencyObject;
        while (at is not (null or DataGridRow)) at = at is Visual ? VisualTreeHelper.GetParent(at) : LogicalTreeHelper.GetParent(at);
        return (at as DataGridRow)?.Item as FtpRowVm;
    }
}
