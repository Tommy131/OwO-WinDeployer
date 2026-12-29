using System.ComponentModel;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Input;
using Microsoft.Win32;
using OwOWinDeployer.Core.I18n;

namespace OwOWinDeployer.App.Views.Ftp;

public partial class FtpConfigView : UserControl
{
    private Window? _owner;

    public FtpConfigView()
    {
        InitializeComponent();
        DataContextChanged += (_, e) =>
        {
            CertificatePassword.Password = (e.NewValue as FtpConfigViewModel)?.CertPassword ?? "";
            PasswordError.Text = "";
        };
        Loaded += (_, _) =>
        {
            _owner = Window.GetWindow(this);
            if (_owner != null) _owner.Closing += CommitFocusedField;
        };
        Unloaded += (_, _) =>
        {
            if (_owner != null) _owner.Closing -= CommitFocusedField;
            _owner = null;
        };
    }

    private FtpConfigViewModel Config => (FtpConfigViewModel)DataContext;

    private void CommitFocusedField(object? sender, CancelEventArgs e)
    {
        // The title-bar close button can leave logical focus in the editor.
        if (e.Cancel || sender is not Window window ||
            FocusManager.GetFocusedElement(window) is not FrameworkElement field || !IsAncestorOf(field)) return;
        if (field is TextBox box) box.GetBindingExpression(TextBox.TextProperty)?.UpdateSource();
        else if (field == CertificatePassword) CommitPassword();
    }

    private void SavePassword(object sender, RoutedEventArgs e) => CommitPassword();

    private void CommitPassword()
    {
        if (DataContext is not FtpConfigViewModel config) return;
        ShowError(PasswordError, () => config.CertPassword = CertificatePassword.Password);
    }

    private void ClearCertificate(object sender, RoutedEventArgs e) => ShowError(PasswordError, () =>
    {
        Config.ClearCertificate();
        CertificatePassword.Clear();
    });

    private void BrowseCert(object sender, RoutedEventArgs e) => BrowseFile(CertPath, "ftp.config.browseCertTitle", "ftp.config.browseCertFilter");
    private void BrowseKey(object sender, RoutedEventArgs e) => BrowseFile(KeyPath, "ftp.config.browseKeyTitle", "ftp.config.browseKeyFilter");

    private static void BrowseFile(TextBox target, string title, string filter)
    {
        var dialog = new OpenFileDialog { Title = Localizer.T(title), Filter = Localizer.T(filter) };
        if (ModalWindow.Show(dialog) == true) SetPath(target, dialog.FileName);
    }

    private void BrowseAnonymousHome(object sender, RoutedEventArgs e)
    {
        var dialog = new OpenFolderDialog { Title = Localizer.T("ftp.config.anonHome") };
        if (ModalWindow.Show(dialog) == true) SetPath(AnonymousHome, dialog.FolderName);
    }

    private static void SetPath(TextBox target, string path)
    {
        target.SetCurrentValue(TextBox.TextProperty, path);
        target.GetBindingExpression(TextBox.TextProperty)?.UpdateSource();
    }

    private void SettingSwitchClick(object sender, RoutedEventArgs e)
    {
        if (sender is not CheckBox box) return;
        var enabled = box.IsChecked == true;
        if (box == AllowAnonymous)
            ShowError(AllowAnonymousError, () => Config.AllowAnonymous = enabled);
        else if (box == RequireTls)
            ShowError(RequireTlsError, () => Config.RequireTls = enabled);
        else
            ShowError(AnonAllowUploadError, () => Config.AnonAllowUpload = enabled);
        box.GetBindingExpression(CheckBox.IsCheckedProperty)?.UpdateTarget();
    }

    private void UserSwitchClick(object sender, RoutedEventArgs e)
    {
        if (sender is not CheckBox { DataContext: FtpUserRow row } box) return;
        var saved = Config.SetUserEnabled(row, box.IsChecked == true);
        Bubble.Tell(saved, saved ? Localizer.Format("ftp.config.savedNote", Localizer.Format("ftp.config.userEdited", row.Name))
            : Localizer.T("ftp.config.errSave"), $"ftp.user.enabled.{row.Name}");
        box.GetBindingExpression(CheckBox.IsCheckedProperty)?.UpdateTarget();
    }

    private static void ShowError(TextBlock status, Action action)
    {
        try { action(); status.Text = ""; }
        catch (ArgumentException ex) { status.Text = ex.Message; }
    }
}
