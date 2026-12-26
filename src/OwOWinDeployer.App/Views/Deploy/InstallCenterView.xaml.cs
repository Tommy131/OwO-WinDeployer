using System.Windows;
using System.Windows.Controls;
using System.Windows.Controls.Primitives;
using System.Windows.Media;
using System.Windows.Threading;
using OwOWinDeployer.App.ViewModels;
using OwOWinDeployer.Core.I18n;

namespace OwOWinDeployer.App.Views.Deploy;

public partial class InstallCenterView : UserControl
{
    // The narrowest tile plus its right margin; the list's side padding and scroll bar take the rest. Tiles share the line.
    private const double TileSlot = 198, SideSpace = 38;

    private bool _ready;
    private bool _unloading;

    public InstallCenterView()
    {
        InitializeComponent();
        Loaded += OnLoaded;
        Unloaded += (_, _) => _unloading = true;
    }

    // Rows are attached only after the page and its cover have been painted, so switching here is immediate.
    private void OnLoaded(object sender, RoutedEventArgs e)
    {
        _unloading = false;
        Dispatcher.BeginInvoke(new Action(() =>
        {
            if (DataContext is InstallCenterViewModel vm)
            {
                var offset = vm.ScrollOffset;
                FitColumns(vm);
                List.SetBinding(ItemsControl.ItemsSourceProperty, nameof(InstallCenterViewModel.Rows));
                List.UpdateLayout();
                // Row heights off screen are estimates; a second pass lands where the first one measured.
                Scroller?.ScrollToVerticalOffset(offset);
                List.UpdateLayout();
                Scroller?.ScrollToVerticalOffset(offset);
            }
            _ready = true;
            Overlay.Visibility = Visibility.Collapsed;
        }), DispatcherPriority.Background);
    }

    private ScrollViewer? Scroller
        => List.Template?.FindName("Scroller", List) as ScrollViewer;

    private void FitColumns(InstallCenterViewModel vm)
    {
        if (List.ActualWidth > 0) vm.Columns = Math.Max(1, (int)((List.ActualWidth - SideSpace) / TileSlot));
    }

    private void List_SizeChanged(object sender, SizeChangedEventArgs e)
    {
        if (!_ready || !e.WidthChanged || DataContext is not InstallCenterViewModel vm) return;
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

    /// <summary>A tool that is a menu opens it on a left click, below itself.</summary>
    private void Menu_Click(object sender, RoutedEventArgs e)
    {
        if (sender is not Button { ContextMenu: { } menu } button) return;
        menu.DataContext = DataContext;
        if (ReferenceEquals(button, QuickSelect)) FillPresets(menu);
        menu.PlacementTarget = button;
        menu.Placement = PlacementMode.Bottom;
        menu.IsOpen = true;
    }

    private void FillPresets(ContextMenu menu)
    {
        if (DataContext is not InstallCenterViewModel vm) return;
        foreach (var old in menu.Items.OfType<MenuItem>().Where(m => m.Tag is string).ToList()) menu.Items.Remove(old);
        var at = menu.Items.IndexOf(PresetsAfter);
        foreach (var name in vm.Profiles)
            menu.Items.Insert(++at, new MenuItem
            {
                Style = TryFindResource("ThemedMenuItem") as Style, Tag = name, Header = Localizer.Format("install.applyPreset", name),
                Icon = new TextBlock { Text = "\uE8F1", FontFamily = Skin.IconFont, FontSize = 14, Foreground = TryFindResource("TextSecondary") as Brush },
                Command = vm.ApplyProfileCommand, CommandParameter = name,
            });
    }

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
