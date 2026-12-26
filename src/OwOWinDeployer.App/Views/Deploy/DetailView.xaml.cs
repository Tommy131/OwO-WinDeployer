using System.Windows;
using System.Windows.Controls;
using System.Windows.Controls.Primitives;
using OwOWinDeployer.App.ViewModels;

namespace OwOWinDeployer.App.Views.Deploy;

public partial class DetailView : UserControl
{
    public DetailView()
    {
        InitializeComponent();
        Loaded += (_, _) => (DataContext as DetailViewModel)?.StartRunningWatch();
        Unloaded += (_, _) => (DataContext as DetailViewModel)?.StopRunningWatch();
    }

    private void MoreMenu_Click(object sender, RoutedEventArgs e)
    {
        if (sender is not Button { ContextMenu: { } menu } button) return;
        menu.DataContext = DataContext;
        menu.PlacementTarget = button;
        menu.Placement = PlacementMode.Bottom;
        menu.IsOpen = true;
    }
}
