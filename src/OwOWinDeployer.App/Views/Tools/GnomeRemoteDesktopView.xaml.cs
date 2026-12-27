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
        if (_vm != null) { _vm.PasswordCleared -= ClearPassword; _vm.FieldsRejected -= ShowFields; }
        _vm = DataContext as GnomeRemoteDesktopViewModel;
        if (_vm != null) { _vm.PasswordCleared += ClearPassword; _vm.FieldsRejected += ShowFields; }
        ClearPassword();
    }

    // All checked fields are at the top of the form.
    private void ShowFields() => FormScroll.ScrollToTop();

    private void ClearPassword() => PasswordBox.Password = "";

    private void PasswordBox_PasswordChanged(object sender, RoutedEventArgs e)
    {
        if (DataContext is ViewModels.Tools.GnomeRemoteDesktopViewModel vm)
            vm.Password = PasswordBox.Password;
    }
}
