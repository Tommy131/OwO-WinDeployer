using System.Windows.Controls;

namespace OwOWinDeployer.App.Views.Shell;

public partial class AboutView : UserControl
{
    public AboutView()
    {
        InitializeComponent();
        Loaded += (_, _) => AppEvents.Report(AppEvent.AboutOpened);
    }
}
