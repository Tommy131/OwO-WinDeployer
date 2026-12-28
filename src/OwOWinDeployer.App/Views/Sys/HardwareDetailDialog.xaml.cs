using System.Windows;

namespace OwOWinDeployer.App.Views.Sys;

public partial class HardwareDetailDialog : Window
{
    public HardwareDetailDialog(HardwareDetailViewModel detail)
    {
        InitializeComponent();
        DataContext = detail;
        SourceInitialized += (_, _) => ThemeManager.ApplyTitleBar(this);
        Loaded += (_, _) => detail.Start();
        Closed += (_, _) => detail.Stop();
    }
}
