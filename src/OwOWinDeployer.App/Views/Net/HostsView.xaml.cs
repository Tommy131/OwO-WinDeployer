using System.Windows.Controls;
using OwOWinDeployer.App.ViewModels.Net;

namespace OwOWinDeployer.App.Views.Net;

public partial class HostsView : UserControl
{
    public HostsView()
    {
        InitializeComponent();
        // The page is built once and kept, so a hosts file edited in another program is only noticed
        // when the user comes back to this page.
        Loaded += (_, _) => { if (DataContext is HostsViewModel vm) vm.CheckExternal(); };
    }
}
