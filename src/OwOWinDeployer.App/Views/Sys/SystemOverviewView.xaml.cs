using System.Windows;
using System.Windows.Controls;
using OwOWinDeployer.App.ViewModels;

namespace OwOWinDeployer.App.Views.Sys;

public partial class SystemOverviewView : UserControl
{
    private const double TwoColumns = 720;

    public SystemOverviewView()
    {
        InitializeComponent();
        Loaded += (_, _) => { (DataContext as SystemOverviewViewModel)?.StartLive(); AppEvents.Report(AppEvent.OverviewOpened); };
        Unloaded += (_, _) => (DataContext as SystemOverviewViewModel)?.StopLive();
        Cards.SizeChanged += (_, e) => { if (e.WidthChanged) Arrange(e.NewSize.Width >= TwoColumns); };
    }

    // Two columns of their own height instead of rows, so that a short card leaves no hole beside a long one.
    private void Arrange(bool two)
    {
        Gap.Width = new GridLength(two ? 16 : 0);
        Second.Width = two ? new GridLength(1, GridUnitType.Star) : new GridLength(0);
        Grid.SetColumn(Right, two ? 2 : 0);
        Grid.SetRow(Right, two ? 0 : 1);
    }
}
