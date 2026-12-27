using System.Windows.Controls;
using OwOWinDeployer.App.ViewModels.Clip;

namespace OwOWinDeployer.App.Views.Clip;

public partial class ClipSyncView : UserControl
{
    public ClipSyncView()
    {
        InitializeComponent();
        Loaded += (_, _) => (DataContext as ClipSyncViewModel)?.Activate();
    }
}
