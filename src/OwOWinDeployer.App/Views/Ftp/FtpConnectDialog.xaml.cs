using System.IO;
using System.Windows;
using OwOWinDeployer.Core.I18n;

namespace OwOWinDeployer.App.Views.Ftp;

/// <summary>Opens, creates, saves and deletes connections, so the page keeps its whole height for the files.
/// Closing it while connecting cancels the attempt.</summary>
public partial class FtpConnectDialog : Window
{
    private readonly FtpClientViewModel _vm;
    private bool _closed;

    public FtpConnectDialog(FtpClientViewModel vm)
    {
        InitializeComponent();
        DataContext = _vm = vm;
        // PasswordBox can't bind: push changes into the VM, and take over what a saved connection fills in.
        PwBox.Password = vm.Password;
        PwBox.PasswordChanged += (_, _) => vm.Password = PwBox.Password;
        vm.PasswordFilled += OnPasswordFilled;
        SiteList.Opened += site => _ = ConnectAsync();
        Loaded += (_, _) => FocusFirstGap();
        Closed += (_, _) =>
        {
            _closed = true;
            vm.PasswordFilled -= OnPasswordFilled;
            vm.CancelConnect();
        };
        SourceInitialized += (_, _) => ThemeManager.ApplyTitleBar(this);
    }

    private void OnPasswordFilled(string password) => PwBox.Password = password;

    private void FocusFirstGap()
    {
        if (_vm.Host.Length == 0) HostBox.Focus(); else PwBox.Focus();
    }

    private void OnNew(object sender, RoutedEventArgs e) => HostBox.Focus();

    private void OnConnect(object sender, RoutedEventArgs e) => _ = ConnectAsync();

    private async Task ConnectAsync()
    {
        if (await _vm.ConnectAsync() && !_closed) DialogResult = true;
    }

    private void OnBrowseKey(object sender, RoutedEventArgs e)
    {
        var keys = Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.UserProfile), ".ssh");
        var dialog = new Microsoft.Win32.OpenFileDialog
        {
            Title = Localizer.T("ftp.client.keyFile"),
            InitialDirectory = Directory.Exists(keys) ? keys : "",
        };
        if (dialog.ShowDialog(this) == true) _vm.KeyPath = dialog.FileName;
    }
}
