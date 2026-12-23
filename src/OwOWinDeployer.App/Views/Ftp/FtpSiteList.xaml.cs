using System.Windows;
using System.Windows.Controls;
using System.Windows.Input;
using System.Windows.Media;
using OwOWinDeployer.App.Services.Ftp;

namespace OwOWinDeployer.App.Views.Ftp;

/// <summary>The saved connections in their groups, for the connection dialog and the empty pane. Dragging moves a
/// connection to another group or place, with Ctrl it copies it. The view-model decides what is possible.</summary>
public partial class FtpSiteList : UserControl
{
    private static readonly string RowFormat = typeof(FtpSiteRow).FullName!;
    private const double ScrollEdge = 24;

    public static readonly DependencyProperty SelectedSiteProperty = DependencyProperty.Register(nameof(SelectedSite), typeof(FtpClientProfile),
        typeof(FtpSiteList), new FrameworkPropertyMetadata(null, FrameworkPropertyMetadataOptions.BindsTwoWayByDefault, (d, _) => ((FtpSiteList)d).ShowSelection()));
    public static readonly DependencyProperty DropHintProperty = DependencyProperty.Register(nameof(DropHint), typeof(string), typeof(FtpSiteList), new PropertyMetadata(""));

    private Point _pressedAt;
    private FtpSiteRow? _pressed;   // row under the button, while a drag may still start
    private FtpSiteRow? _marked;

    public FtpSiteList()
    {
        InitializeComponent();
        // A row that comes back when its group is opened again is selected again.
        List.ItemContainerGenerator.ItemsChanged += (_, _) => Dispatcher.BeginInvoke(ShowSelection);
    }

    /// <summary>The connection being edited. Headings never change it, and it stays when its group is closed.</summary>
    public FtpClientProfile? SelectedSite { get => (FtpClientProfile?)GetValue(SelectedSiteProperty); set => SetValue(SelectedSiteProperty, value); }

    /// <summary>What letting go right now would do; empty while nothing is dragged over the list.</summary>
    public string DropHint { get => (string)GetValue(DropHintProperty); set => SetValue(DropHintProperty, value); }

    /// <summary>One click opens a connection instead of selecting it.</summary>
    public bool OpensOnClick { get; set; }

    /// <summary>The user wants to connect.</summary>
    public event Action<FtpClientProfile>? Opened;

    private FtpSitesViewModel? Sites => (DataContext as FtpClientViewModel)?.Sites;

    private void ShowSelection()
    {
        if (OpensOnClick || List.SelectedItem is FtpSiteRow { IsHeading: true } && List.IsKeyboardFocusWithin) return;
        List.SelectedItem = Sites?.RowOf(SelectedSite);
    }

    private void OnSelectionChanged(object sender, SelectionChangedEventArgs e)
    {
        if (List.SelectedItem is FtpSiteRow { Site: { } site }) SelectedSite = site;
    }

    // ── keyboard and clicks ──────────────────────────────────────────────────
    private void OnKey(object sender, KeyEventArgs e)
    {
        if (Sites is not { } sites || List.SelectedItem is not FtpSiteRow row) return;
        var control = Keyboard.Modifiers == ModifierKeys.Control;
        if (Keyboard.Modifiers != ModifierKeys.None && !control) return;
        switch (e.Key)
        {
            case Key.D when control && !row.IsHeading: Run(sites.CloneCommand, row); break;
            case Key.Enter or Key.Space when !control && row.IsHeading: sites.Toggle(row); break;
            case Key.Left when !control && row is { IsHeading: true, IsExpanded: true }: sites.Toggle(row); break;
            case Key.Right when !control && row is { IsHeading: true, IsExpanded: false }: sites.Toggle(row); break;
            case Key.Enter when !control: Opened?.Invoke(row.Site!); break;
            case Key.F2 when !control && row.IsHeading: Run(sites.RenameGroupCommand, row); break;
            case Key.Delete when !control: if (row.IsHeading) Run(sites.DeleteGroupCommand, row); else Run(sites.Workspace.DeleteProfileCommand, row.Site); break;
            default: return;
        }
        e.Handled = true;
    }

    private static void Run(ICommand command, object? parameter) { if (command.CanExecute(parameter)) command.Execute(parameter); }

    private void OnDoubleClick(object sender, MouseButtonEventArgs e)
    {
        if (!OpensOnClick && e.ChangedButton == MouseButton.Left && RowAt(e.OriginalSource) is { Site: { } site }) Opened?.Invoke(site);
    }

    private void OnPress(object sender, MouseButtonEventArgs e)
    {
        _pressed = RowAt(e.OriginalSource);
        _pressedAt = e.GetPosition(this);
        // A click on a heading opens or closes it; selecting it would only distract from the connection shown.
        if (_pressed?.IsHeading == true || OpensOnClick) e.Handled = _pressed != null;
    }

    private void OnRelease(object sender, MouseButtonEventArgs e)
    {
        var row = _pressed;
        _pressed = null;
        if (row == null || !ReferenceEquals(row, RowAt(e.OriginalSource))) return;
        if (row.IsHeading) Sites?.Toggle(row);
        else if (OpensOnClick) Opened?.Invoke(row.Site!);
    }

    // ── dragging ─────────────────────────────────────────────────────────────
    private void OnMove(object sender, MouseEventArgs e)
    {
        if (_pressed is not { } row || e.LeftButton != MouseButtonState.Pressed || row is { IsHeading: true, IsOwnGroup: false }) return;
        var moved = e.GetPosition(this) - _pressedAt;
        if (Math.Abs(moved.X) < SystemParameters.MinimumHorizontalDragDistance &&
            Math.Abs(moved.Y) < SystemParameters.MinimumVerticalDragDistance) return;
        _pressed = null;
        List.ReleaseMouseCapture();
        var data = new DataObject();
        data.SetData(RowFormat, row, autoConvert: false);
        DragDrop.DoDragDrop(List, data, DragDropEffects.Copy | DragDropEffects.Move);
        Mark(null, FtpSiteDrop.None, "");
        e.Handled = true;
    }

    private void OnDragOver(object sender, DragEventArgs e)
    {
        if (Dragged(e) is not { } moved) return;   // files on their way to the pane
        e.Handled = true;
        ScrollNearEdge(e);
        var copy = IsCopy(e);
        var (target, place) = TargetAt(e, moved);
        var text = target == null ? null : Sites?.DescribeDrop(moved, target, copy);
        Mark(text == null ? null : target, place, text ?? "");
        e.Effects = text == null ? DragDropEffects.None : copy && !moved.IsHeading ? DragDropEffects.Copy : DragDropEffects.Move;
    }

    private void OnDragLeave(object sender, DragEventArgs e)
    {
        // Also raised when moving between rows; only a real exit clears the marks.
        var at = e.GetPosition(List);
        if (at.X <= 0 || at.Y <= 0 || at.X >= List.ActualWidth || at.Y >= List.ActualHeight) Mark(null, FtpSiteDrop.None, "");
    }

    private void OnDrop(object sender, DragEventArgs e)
    {
        if (Dragged(e) is not { } moved) return;
        e.Handled = true;
        var (target, place) = TargetAt(e, moved);
        Mark(null, FtpSiteDrop.None, "");
        if (target != null) Sites?.Drop(moved, target, place == FtpSiteDrop.After, IsCopy(e));
    }

    private static FtpSiteRow? Dragged(DragEventArgs e) => e.Data.GetData(RowFormat, false) as FtpSiteRow;
    private static bool IsCopy(DragEventArgs e) => e.KeyStates.HasFlag(DragDropKeyStates.ControlKey);

    private (FtpSiteRow? Row, FtpSiteDrop Place) TargetAt(DragEventArgs e, FtpSiteRow moved)
    {
        if (RowAt(e.OriginalSource) is not { } row || List.ItemContainerGenerator.ContainerFromItem(row) is not ListBoxItem item) return (null, FtpSiteDrop.None);
        if (row.IsHeading && !moved.IsHeading) return (row, FtpSiteDrop.Into);
        return (row, e.GetPosition(item).Y < item.ActualHeight / 2 ? FtpSiteDrop.Before : FtpSiteDrop.After);
    }

    private void Mark(FtpSiteRow? row, FtpSiteDrop place, string hint)
    {
        if (!ReferenceEquals(_marked, row) && _marked != null) _marked.Drop = FtpSiteDrop.None;
        _marked = row;
        if (row != null) row.Drop = place;
        DropHint = hint;
    }

    // The mouse wheel does nothing during a drag, so rows out of view could not be reached otherwise.
    private void ScrollNearEdge(DragEventArgs e)
    {
        DependencyObject? at = this;
        while (at is not (null or ScrollViewer)) at = VisualTreeHelper.GetParent(at);
        if (at is not ScrollViewer view) return;
        var y = e.GetPosition(view).Y;
        if (y < ScrollEdge) view.LineUp(); else if (y > view.ActualHeight - ScrollEdge) view.LineDown();
    }

    private static FtpSiteRow? RowAt(object source)
    {
        var at = source as DependencyObject;
        while (at is not (null or ListBoxItem)) at = at is Visual ? VisualTreeHelper.GetParent(at) : LogicalTreeHelper.GetParent(at);
        return (at as ListBoxItem)?.DataContext as FtpSiteRow;
    }
}
