using System.IO;
using System.Windows;
using System.Windows.Media.Imaging;
using OwOWinDeployer.Core.I18n;

namespace OwOWinDeployer.App.Views.Shell;

/// <summary>Edits the nickname and picture shown in the sidebar.</summary>
public partial class ProfileDialog : Window
{
    private BitmapSource? _picture;
    private string _shownName = "";
    private bool _pictureEdited;

    public ProfileDialog()
    {
        InitializeComponent();
        Account.Text = $"{UserProfile.WindowsUser} · {UserProfile.Computer}";
        UserProfile.Changed += RefreshProfile;
        Closed += (_, _) => UserProfile.Changed -= RefreshProfile;
        RefreshProfile();
        SourceInitialized += (_, _) => ThemeManager.ApplyTitleBar(this);
        ContentRendered += (_, _) => { NameBox.Focus(); NameBox.SelectAll(); };
    }

    private void RefreshProfile()
    {
        var (name, picture) = UserProfile.Store.Profile;
        if (!_pictureEdited) _picture = picture;
        if (NameBox.Text == _shownName) NameBox.Text = name ?? "";
        _shownName = name ?? "";
        Preview();
    }

    private void Preview()
    {
        Face.Picture = _picture;
        Face.Person = UserProfile.Clean(NameBox.Text) ?? UserProfile.WindowsUser;
        ClearButton.Visibility = _picture == null ? Visibility.Collapsed : Visibility.Visible;
    }

    private void NameBox_TextChanged(object sender, System.Windows.Controls.TextChangedEventArgs e) { if (IsInitialized) Preview(); }

    private void Choose_Click(object sender, RoutedEventArgs e)
    {
        var picker = new Microsoft.Win32.OpenFileDialog { Title = Localizer.T("profile.choose"), Filter = Localizer.T("profile.filter") + "|*.png;*.jpg;*.jpeg;*.bmp;*.gif;*.tif;*.tiff;*.webp" };
        if (picker.ShowDialog(this) != true) return;
        try
        {
            _picture = UserProfile.Load(picker.FileName);
            _pictureEdited = true;
            Problem.Visibility = Visibility.Collapsed;
            Preview();
        }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException or NotSupportedException or ArgumentException or OverflowException or System.Runtime.InteropServices.COMException)
        {
            Say(Localizer.T("profile.noPicture"));
        }
    }

    private void Clear_Click(object sender, RoutedEventArgs e)
    {
        _picture = null;
        _pictureEdited = true;
        Preview();
        ChooseButton.Focus();
    }

    private void Save_Click(object sender, RoutedEventArgs e)
    {
        var editName = NameBox.Text != _shownName;
        if (editName && !ProfileStore.IsValidName(UserProfile.Clean(NameBox.Text)))
        {
            Say(Localizer.T("profile.invalidName"));
            return;
        }
        try { UserProfile.Save(NameBox.Text, _picture, editName, _pictureEdited); DialogResult = true; }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException) { Say(Localizer.Format("profile.saveFailed", ex.Message)); }
    }

    private void Say(string text) { Problem.Text = text; Problem.Visibility = Visibility.Visible; }
}
