using System.Windows.Controls;

namespace OwOWinDeployer.App.Views.Ftp;

public partial class FtpClientView : UserControl
{
    public FtpClientView()
    {
        InitializeComponent();
        LogBox.TextChanged += (_, _) => LogBox.ScrollToEnd();
    }
}
