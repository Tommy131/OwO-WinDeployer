using System.Windows.Controls;
using System.Windows.Threading;

namespace OwOWinDeployer.App.Views.Tools;

public partial class PetsView : UserControl
{
    public PetsView()
    {
        InitializeComponent();
        var listen = new DispatcherTimer { Interval = TimeSpan.FromSeconds(1) };
        listen.Tick += (_, _) => Listen();
        Loaded += (_, _) => { Listen(); listen.Start(); };
        Unloaded += (_, _) => listen.Stop();
    }

    private void Listen() => (DataContext as PetsViewModel)?.Listen();
}
