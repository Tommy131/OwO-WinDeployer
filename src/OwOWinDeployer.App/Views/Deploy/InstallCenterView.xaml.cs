using System.Windows;
using System.Windows.Automation;
using System.Windows.Controls;
using System.Windows.Controls.Primitives;
using System.Windows.Data;
using System.Windows.Input;
using System.Windows.Media;
using System.Windows.Threading;
using OwOWinDeployer.App.ViewModels;
using OwOWinDeployer.Core.I18n;

namespace OwOWinDeployer.App.Views.Deploy;

public partial class InstallCenterView : UserControl
{
    // The list reserves the 11 DIP theme scroll bar so the tiles stay aligned with the toolbar.
    private const double TileSlot = 198, ScrollBarWidth = 11;

    private bool _ready;
    private bool _unloading;

    public InstallCenterView()
    {
        InitializeComponent();
        Loaded += OnLoaded;
        Unloaded += (_, _) =>
        {
            _unloading = true;
            BindingOperations.ClearBinding(List, ItemsControl.ItemsSourceProperty);
            Overlay.Visibility = Visibility.Visible;
        };
    }

    // Rows are attached only after the page and its cover have been painted, so switching here is immediate.
    private void OnLoaded(object sender, RoutedEventArgs e)
    {
        _unloading = false;
        _ready = false;
        Dispatcher.BeginInvoke(DispatcherPriority.Background, new Action(AttachRows));
    }

    private void AttachRows()
    {
        if (_ready || _unloading || List.ActualWidth <= 0 || DataContext is not InstallCenterViewModel vm) return;
        var offset = vm.ScrollOffset;
        FitColumns(vm);
        List.SetBinding(ItemsControl.ItemsSourceProperty, nameof(InstallCenterViewModel.Rows));
        List.UpdateLayout();
        // Row heights off screen are estimates; a second pass lands where the first one measured.
        Scroller?.ScrollToVerticalOffset(offset);
        List.UpdateLayout();
        Scroller?.ScrollToVerticalOffset(offset);
        _ready = true;
        Overlay.Visibility = Visibility.Collapsed;
    }

    private ScrollViewer? Scroller
        => List.Template?.FindName("Scroller", List) as ScrollViewer;

    private void FitColumns(InstallCenterViewModel vm)
    {
        if (List.ActualWidth > 0) vm.Columns = ColumnsFor(List.ActualWidth);
    }

    internal static int ColumnsFor(double listWidth) => Math.Max(1, (int)((listWidth - ScrollBarWidth + 10) / TileSlot));

    private void List_SizeChanged(object sender, SizeChangedEventArgs e)
    {
        if (!e.WidthChanged || _unloading || DataContext is not InstallCenterViewModel vm) return;
        if (!_ready)
        {
            if (IsLoaded) Dispatcher.BeginInvoke(DispatcherPriority.Background, new Action(AttachRows));
            return;
        }
        var offset = vm.ScrollOffset;
        FitColumns(vm);
        Scroller?.ScrollToVerticalOffset(offset);
    }

    // Save only genuine user scrolls — not the initial 0-offset on (re)load, nor the teardown reset.
    private void List_ScrollChanged(object sender, ScrollChangedEventArgs e)
    {
        if (!_ready || _unloading) return;
        if (DataContext is InstallCenterViewModel vm) vm.ScrollOffset = e.VerticalOffset;
    }

    private void Toolbar_LayoutUpdated(object? sender, EventArgs e)
    {
        if (Toolbar.ActualWidth <= 0) return;
        var wrap = Toolbar.ActualWidth < ToolbarFilters.DesiredSize.Width + ToolbarActions.DesiredSize.Width + 152;
        if (wrap == (Grid.GetRow(ToolbarActions) == 1)) return;

        Grid.SetRow(ToolbarActions, wrap ? 1 : 0);
        Grid.SetColumn(ToolbarActions, wrap ? 0 : 1);
        Grid.SetColumnSpan(ToolbarActions, wrap ? 2 : 1);
        Grid.SetColumnSpan(ToolbarLeft, wrap ? 2 : 1);
        ToolbarActions.Margin = new Thickness(0, wrap ? 8 : 0, 0, 0);
        ToolbarLeft.Margin = new Thickness(0, 0, wrap ? 0 : 8, 0);
    }

    private void Category_Click(object sender, RoutedEventArgs e)
    {
        if (sender is not Button { DataContext: CategoryFilterViewModel category }
            || DataContext is not InstallCenterViewModel vm) return;
        FilterButton.IsChecked = false;
        if (vm.RevealCategory(category) is { } group && List.Items.IndexOf(group) is >= 0 and var index)
            FocusRow(index, 0, alignTop: true);
        else
            FilterButton.Focus();
    }

    private void List_PreviewKeyDown(object sender, KeyEventArgs e)
    {
        if (DataContext is not InstallCenterViewModel vm || e.OriginalSource is not DependencyObject source
            || ItemsControl.ContainerFromElement(List, source) is not ListBoxItem row) return;
        var index = List.ItemContainerGenerator.IndexFromContainer(row);
        if (index < 0 || index >= vm.Rows.Count) return;
        var check = source as CheckBox;
        var column = check == null ? 0 : Array.IndexOf(Descendants<CheckBox>(row).ToArray(), check);
        if (column < 0) return;

        if (e.Key == Key.Enter && Keyboard.Modifiers == ModifierKeys.None)
        {
            if (check?.DataContext is AppItemViewModel item) vm.OpenDetailCommand.Execute(item);
            else if (vm.Rows[index] is CategoryGroupViewModel group) group.IsExpanded = !group.IsExpanded;
            else return;
            e.Handled = true;
            return;
        }

        var modifiers = Keyboard.Modifiers;
        if (modifiers != ModifierKeys.None && (e.Key != Key.Tab || modifiers != ModifierKeys.Shift)) return;
        if (NavigationTarget(vm.Rows, index, column, e.Key, modifiers == ModifierKeys.Shift) is { } target)
        {
            e.Handled = true;
            FocusRow(target.Row, target.Column);
        }
        else if (e.Key is Key.Left or Key.Right or Key.Up or Key.Down) e.Handled = true;
    }

    internal static (int Row, int Column)? NavigationTarget(IReadOnlyList<object> rows, int row, int column, Key key, bool back)
    {
        if (key is Key.Up or Key.Down)
        {
            var step = key == Key.Up ? -1 : 1;
            for (var next = row + step; next >= 0 && next < rows.Count; next += step)
                if (rows[next] is not CategoryGroupViewModel)
                    return (next, Math.Min(column, LastColumn(rows[next])));
            return null;
        }

        if (key is not (Key.Tab or Key.Left or Key.Right)) return null;
        var direction = key == Key.Left || (key == Key.Tab && back) ? -1 : 1;
        var nextColumn = column + direction;
        if (nextColumn >= 0 && nextColumn <= LastColumn(rows[row])) return (row, nextColumn);
        for (var next = row + direction; next >= 0 && next < rows.Count; next += direction)
            if (key == Key.Tab || rows[next] is not CategoryGroupViewModel)
                return (next, direction < 0 ? LastColumn(rows[next]) : 0);
        return null;
    }

    private static int LastColumn(object row) => row is CardRow cards ? cards.Items.Count - 1 : 0;

    private void FocusRow(int index, int column, bool alignTop = false)
    {
        // A virtual row has no focus targets until ScrollIntoView and layout realize its container.
        if (List.ItemContainerGenerator.Status != GeneratorStatus.ContainersGenerated) List.UpdateLayout();
        List.ScrollIntoView(List.Items[index]);
        List.UpdateLayout();
        if (List.ItemContainerGenerator.ContainerFromIndex(index) is not ListBoxItem row) return;
        var expander = Descendants<Expander>(row).FirstOrDefault();
        if (expander != null)
            Descendants<ToggleButton>(expander).FirstOrDefault()?.Focus();
        else
            Descendants<CheckBox>(row).ElementAtOrDefault(column)?.Focus();

        if (alignTop && Scroller is { } scroller
            && scroller.Template?.FindName("PART_ScrollContentPresenter", scroller) is ScrollContentPresenter viewport)
            scroller.ScrollToVerticalOffset(scroller.VerticalOffset + row.TranslatePoint(new Point(), viewport).Y);
    }

    private static IEnumerable<T> Descendants<T>(DependencyObject root) where T : DependencyObject
    {
        for (var i = 0; i < VisualTreeHelper.GetChildrenCount(root); i++)
        {
            var child = VisualTreeHelper.GetChild(root, i);
            if (child is T match) yield return match;
            foreach (var nested in Descendants<T>(child)) yield return nested;
        }
    }

    /// <summary>A tool that is a menu opens it on a left click, below itself.</summary>
    private void Menu_Click(object sender, RoutedEventArgs e)
    {
        if (sender is not Button { ContextMenu: { } menu } button) return;
        menu.DataContext = DataContext;
        menu.PlacementTarget = button;
        menu.Placement = PlacementMode.Bottom;
        menu.IsOpen = true;
    }

    private void MoreMenu_Opened(object sender, RoutedEventArgs e)
    {
        if (sender is not ContextMenu menu || DataContext is not InstallCenterViewModel vm) return;
        foreach (var old in menu.Items.OfType<MenuItem>().Where(m => m.Tag is string).ToList()) menu.Items.Remove(old);
        var at = menu.Items.IndexOf(PresetsAfter);
        var names = vm.VisibleProfiles.ToArray();
        PresetsAfter.Visibility = PresetsEnd.Visibility = names.Length > 0 ? Visibility.Visible : Visibility.Collapsed;
        foreach (var name in names)
        {
            var builtIn = InstallCenterViewModel.IsBuiltInProfile(name);
            var title = builtIn ? Localizer.T($"install.profile.{name}.title") : Localizer.Format("install.applyPreset", name);
            var description = builtIn ? Localizer.T($"install.profile.{name}.hint") : null;
            var entry = new MenuItem
            {
                Style = TryFindResource("ThemedMenuItem") as Style, Tag = name, Header = description == null ? title :
                    new TextBlock { Text = $"{title}\n{description}", TextWrapping = TextWrapping.Wrap, MaxWidth = 300 },
                ToolTip = description,
                Icon = new TextBlock { Text = "\uE8F1", FontFamily = Skin.IconFont, FontSize = 14, Foreground = TryFindResource("TextSecondary") as Brush },
                Command = vm.ApplyProfileCommand, CommandParameter = name,
            };
            AutomationProperties.SetName(entry, title);
            if (description != null) AutomationProperties.SetHelpText(entry, description);
            menu.Items.Insert(++at, entry);
        }
    }

    private void FilterPopup_Opened(object? sender, EventArgs e) => FilterAllButton.Focus();

    private void FilterPopup_PreviewKeyDown(object sender, System.Windows.Input.KeyEventArgs e)
    {
        if (e.Key == System.Windows.Input.Key.Escape)
        {
            FilterButton.IsChecked = false;
            FilterButton.Focus();
            e.Handled = true;
        }
    }

    private void SetPath_Click(object sender, RoutedEventArgs e)
    {
        if (DataContext is not InstallCenterViewModel vm) return;
        var dlg = new Microsoft.Win32.OpenFolderDialog { Title = OwOWinDeployer.Core.I18n.Localizer.T("install.pickRoot") };
        if (dlg.ShowDialog() == true) vm.SetPathForSelected(dlg.FolderName);
    }
}
