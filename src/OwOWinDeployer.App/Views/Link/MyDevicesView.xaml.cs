using System.Windows.Controls;

namespace OwOWinDeployer.App.Views.Link;

public partial class MyDevicesView : UserControl
{
    public MyDevicesView()
    {
        InitializeComponent();
        Loaded += (_, _) => (DataContext as ViewModels.Link.MyDevicesViewModel)?.ShowPage();
        Unloaded += (_, _) => (DataContext as ViewModels.Link.MyDevicesViewModel)?.HidePage();
    }
}
