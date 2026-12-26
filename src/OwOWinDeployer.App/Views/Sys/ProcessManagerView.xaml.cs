using System.Windows;
using System.Windows.Controls;
using System.Windows.Controls.Primitives;
using OwOWinDeployer.App.ViewModels;

namespace OwOWinDeployer.App.Views.Sys;

public partial class ProcessManagerView : UserControl
{
    public ProcessManagerView()
    {
        InitializeComponent();
        Loaded += (_, _) => (DataContext as ProcessManagerViewModel)?.StartLive();
        Unloaded += (_, _) => (DataContext as ProcessManagerViewModel)?.StopLive();
    }

    private void List_MouseEnter(object sender, System.Windows.Input.MouseEventArgs e) => Hold(true);
    private void List_MouseLeave(object sender, System.Windows.Input.MouseEventArgs e) => Hold(false);

    private void Hold(bool hold)
    {
        if (DataContext is ProcessManagerViewModel vm) vm.HoldOrder = hold;
    }

    private void GroupMenu_Click(object sender, RoutedEventArgs e)
    {
        if (sender is not Button { ContextMenu: { } menu } button) return;
        foreach (MenuItem item in menu.Items)
        {
            item.Command = (DataContext as ProcessManagerViewModel)?.EndAllCommand;
            item.CommandParameter = button.DataContext;
        }
        menu.PlacementTarget = button;
        menu.Placement = PlacementMode.Bottom;
        menu.IsOpen = true;
    }
}
