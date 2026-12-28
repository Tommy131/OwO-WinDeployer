using System.Windows;
using System.Windows.Controls;

namespace OwOWinDeployer.App.Views.Link;

public partial class MyDevicesView : UserControl
{
    public MyDevicesView()
    {
        InitializeComponent();
        Loaded += (_, _) => (DataContext as ViewModels.Link.MyDevicesViewModel)?.ShowPage();
        Unloaded += (_, _) => (DataContext as ViewModels.Link.MyDevicesViewModel)?.HidePage();
        Sharing.SizeChanged += (_, e) =>
        {
            if (!e.WidthChanged) return;
            var wide = e.NewSize.Width >= 760;
            Gap.Width = new GridLength(wide ? 12 : 0);
            Second.Width = wide ? new GridLength(1, GridUnitType.Star) : new GridLength(0);
            Grid.SetColumn(InputSettings, wide ? 2 : 0);
            Grid.SetRow(InputSettings, wide ? 0 : 1);
            InputSettings.Margin = new Thickness(0, wide ? 0 : 12, 0, 0);
        };
    }
}
