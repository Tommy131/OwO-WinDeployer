using System.Windows;
using System.Windows.Controls;
using OwOWinDeployer.App.ViewModels;

namespace OwOWinDeployer.App.Views.Ftp;

public partial class FtpClientView : UserControl
{
    private FtpClientViewModel? _vm;

    public FtpClientView()
    {
        InitializeComponent();
        // PasswordBox can't bind; push changes into the VM.
        PwBox.PasswordChanged += (_, _) => { if (DataContext is FtpClientViewModel vm) vm.Password = PwBox.Password; };
        LogBox.TextChanged += (_, _) => LogBox.ScrollToEnd();
        DataContextChanged += OnDataContextChanged;
    }

    private void OnDataContextChanged(object sender, DependencyPropertyChangedEventArgs e)
    {
        if (_vm != null) _vm.PasswordFilled -= OnPasswordFilled;
        _vm = DataContext as FtpClientViewModel;
        if (_vm != null) _vm.PasswordFilled += OnPasswordFilled;
    }

    // When a saved profile is loaded, mirror its decrypted password into the PasswordBox.
    private void OnPasswordFilled(string pw) => PwBox.Password = pw;
}
