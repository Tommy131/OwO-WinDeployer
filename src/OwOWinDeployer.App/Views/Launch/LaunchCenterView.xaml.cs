using System.Windows.Controls;
using OwOWinDeployer.App.ViewModels.Launch;

namespace OwOWinDeployer.App.Views.Launch;

public partial class LaunchCenterView : UserControl
{
    public LaunchCenterView()
    {
        InitializeComponent();
        Loaded += (_, _) => (DataContext as LaunchCenterViewModel)?.CheckTargets();
    }
}
