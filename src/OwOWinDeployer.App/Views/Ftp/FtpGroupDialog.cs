using System.Windows;
using System.Windows.Controls;
using OwOWinDeployer.App.Services.Ftp;
using OwOWinDeployer.Core.I18n;

namespace OwOWinDeployer.App.Views.Ftp;

/// <summary>Add / edit a user group: name, an optional default home for members, a description, and the
/// permission set members inherit when they opt in.</summary>
public sealed class FtpGroupDialog : Window
{
    private readonly HashSet<string> _otherNames;
    private readonly TextBox _name;
    private readonly TextBox _home;
    private readonly TextBox _desc;
    private readonly FtpPermPanel _perms = new();
    private readonly FtpMountsEditor _mounts;

    public FtpGroup? Result { get; private set; }

    public FtpGroupDialog(FtpGroup? existing, IReadOnlyList<string>? otherNames = null,
        Func<List<FtpMount>, bool>? persistMounts = null)
    {
        _otherNames = new HashSet<string>(otherNames ?? Array.Empty<string>(), StringComparer.OrdinalIgnoreCase);
        Title = existing == null ? Localizer.T("ftp.group.addTitle") : Localizer.Format("ftp.group.editTitle", existing.Name);
        Width = 560;
        SizeToContent = SizeToContent.Height;
        WindowStartupLocation = WindowStartupLocation.CenterOwner;
        ResizeMode = ResizeMode.NoResize;
        Background = FtpUserDialog.Brush("PageBg");

        _name = FtpUserDialog.Tb(existing?.Name ?? "");
        _home = FtpUserDialog.Tb(existing?.Home ?? "");
        _desc = FtpUserDialog.Tb(existing?.Description ?? "");
        _mounts = new FtpMountsEditor(existing?.Mounts, () => _home.Text, persistMounts);

        var root = new StackPanel { Margin = new Thickness(20) };
        root.Children.Add(FtpUserDialog.Label(Localizer.T("ftp.group.nameLabel")));
        root.Children.Add(_name);
        root.Children.Add(FtpUserDialog.Label(Localizer.T("ftp.group.homeLabel")));
        var homeRow = new DockPanel();
        var browse = new Button { Content = Localizer.T("ftp.config.browse"), MinWidth = 64, Margin = new Thickness(8, 0, 0, 0) };
        if (Application.Current.TryFindResource("MiniButton") is Style ms) browse.Style = ms;
        browse.Click += (_, _) => { var d = new Microsoft.Win32.OpenFolderDialog { Title = Localizer.T("ftp.group.homePickTitle") }; if (d.ShowDialog() == true) _home.Text = d.FolderName; };
        DockPanel.SetDock(browse, Dock.Right);
        homeRow.Children.Add(browse);
        homeRow.Children.Add(_home);
        root.Children.Add(homeRow);
        root.Children.Add(FtpUserDialog.Label(Localizer.T("ftp.group.descLabel")));
        root.Children.Add(_desc);

        root.Children.Add(_perms.Build());
        _perms.Set(existing?.Permissions ?? FtpPerm.ReadOnly);
        root.Children.Add(_mounts.Build());

        var buttons = new StackPanel { Orientation = Orientation.Horizontal, HorizontalAlignment = HorizontalAlignment.Right, Margin = new Thickness(0, 18, 0, 0) };
        var ok = new Button { Content = existing == null ? Localizer.T("common.add") : Localizer.T("common.save"), MinWidth = 88, Margin = new Thickness(0, 0, 8, 0), IsDefault = true };
        var cancel = new Button { Content = Localizer.T("common.cancel"), MinWidth = 72, IsCancel = true };
        if (Application.Current.TryFindResource("PrimaryButton") is Style okS) ok.Style = okS;
        if (Application.Current.TryFindResource("MiniButton") is Style caS) cancel.Style = caS;
        ok.Click += (_, _) => OnOk();
        cancel.Click += (_, _) => DialogResult = false;
        buttons.Children.Add(ok);
        buttons.Children.Add(cancel);
        Content = FtpUserDialog.ScrollLayout(root, buttons);
        SourceInitialized += (_, _) =>
        {
            ThemeManager.ApplyTitleBar(this);
            MaxHeight = DesktopWindow.WorkAreaSize(Owner ?? this).Height;
        };
    }

    private void OnOk()
    {
        var name = _name.Text.Trim();
        if (name.Length == 0) { Dialogs.Show(Localizer.T("ftp.group.nameRequired"), Title, MessageBoxButton.OK, MessageBoxImage.Warning); return; }
        if (_otherNames.Contains(name)) { Dialogs.Show(Localizer.T("ftp.group.addDuplicate"), Title, MessageBoxButton.OK, MessageBoxImage.Warning); _name.Focus(); _name.SelectAll(); return; }
        if (!_mounts.Finish()) return;
        Result = new FtpGroup
        {
            Name = name,
            Home = _home.Text.Trim().Length == 0 ? null : _home.Text.Trim(),
            Description = _desc.Text.Trim().Length == 0 ? null : _desc.Text.Trim(),
            Permissions = _perms.Get(),
            Mounts = _mounts.Get(),
        };
        DialogResult = true;
    }
}
