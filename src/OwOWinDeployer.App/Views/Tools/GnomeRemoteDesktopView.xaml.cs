using System.Windows;
using System.Windows.Controls;

namespace OwOWinDeployer.App.Views.Tools;

public partial class GnomeRemoteDesktopView : UserControl
{
    private GnomeRemoteDesktopViewModel? _vm;

    public GnomeRemoteDesktopView()
    {
        InitializeComponent();
        DataContextChanged += OnDataContextChanged;
        Loaded += (_, _) => (DataContext as GnomeRemoteDesktopViewModel)?.OnPageOpened();
    }

    private void OnDataContextChanged(object sender, DependencyPropertyChangedEventArgs e)
    {
        if (_vm != null) _vm.PasswordCleared -= ClearPassword;
        _vm = DataContext as GnomeRemoteDesktopViewModel;
        if (_vm != null) _vm.PasswordCleared += ClearPassword;
        ClearPassword();
    }

    private void ClearPassword() => PasswordBox.Password = "";

    private void PasswordBox_PasswordChanged(object sender, RoutedEventArgs e)
    {
        if (DataContext is ViewModels.Tools.GnomeRemoteDesktopViewModel vm)
            vm.Password = PasswordBox.Password;
    }
}
