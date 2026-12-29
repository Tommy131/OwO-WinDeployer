using System.Windows;
using System.Windows.Controls;
using System.Windows.Media;
using OwOWinDeployer.App.Behaviors;
using OwOWinDeployer.App.Services.Ftp;
using OwOWinDeployer.Core.I18n;

namespace OwOWinDeployer.App.Views.Ftp;

/// <summary>Add / edit an FTP user: name, password (PBKDF2 at OK time), group, home directory, per-command
/// permissions (or inherit from the group), enabled flag and a per-user connection cap.</summary>
public sealed class FtpUserDialog : Window
{
    private readonly FtpUser? _existing;
    private readonly HashSet<string> _otherNames;
    private readonly TextBox _name;
    private readonly PasswordBox _pw = new() { FontSize = 13, Padding = new Thickness(8, 6, 8, 6) };
    private readonly ComboBox _group = new();
    private readonly TextBox _home;
    private readonly CheckBox _useGroup = new() { Content = Localizer.T("ftp.user.useGroupPerms"), Margin = new Thickness(0, 8, 0, 0) };
    private readonly CheckBox _enabled = new() { Content = Localizer.T("ftp.user.enabled"), Margin = new Thickness(0, 8, 0, 0), IsChecked = true };
    private readonly TextBox _maxConn;
    private readonly FtpPermPanel _perms = new();
    private readonly FtpMountsEditor _mounts;

    public FtpUser? Result { get; private set; }

    public FtpUserDialog(FtpUser? existing, IReadOnlyList<FtpGroup> groups, IReadOnlyList<string>? otherNames = null,
        Func<List<FtpMount>, bool>? persistMounts = null)
    {
        _existing = existing;
        _otherNames = new HashSet<string>(otherNames ?? Array.Empty<string>(), StringComparer.OrdinalIgnoreCase);
        Title = existing == null ? Localizer.T("ftp.user.addTitle") : Localizer.Format("ftp.user.editTitle", existing.Name);
        Width = 560;
        SizeToContent = SizeToContent.Height;
        WindowStartupLocation = WindowStartupLocation.CenterOwner;
        ResizeMode = ResizeMode.NoResize;
        Background = Brush("PageBg");

        _name = Tb(existing?.Name ?? "");
        _home = Tb(existing?.Home ?? "");
        _mounts = new FtpMountsEditor(existing?.Mounts, () => _home.Text, persistMounts);
        _maxConn = Tb((existing?.MaxConnections ?? 0).ToString());
        InputFilter.SetMode(_maxConn, "digits");   // per-user connection cap: digits only

        var none = new ComboBoxItem();
        none.SetResourceReference(ContentControl.ContentProperty, "S.ftp.user.groupNone");
        _group.Items.Add(none);
        foreach (var group in groups) _group.Items.Add(new ComboBoxItem { Content = group.Name, Tag = group });
        _group.SelectedItem = _group.Items.Cast<ComboBoxItem>().FirstOrDefault(item =>
            item.Tag is FtpGroup group && group.Name == existing?.Group) ?? none;
        StyleCombo(_group);

        var root = new StackPanel { Margin = new Thickness(20) };
        root.Children.Add(Label(Localizer.T("ftp.user.nameLabel")));
        root.Children.Add(_name);
        root.Children.Add(Label(existing == null ? Localizer.T("ftp.user.passwordLabel") : Localizer.T("ftp.user.passwordLabelKeep")));
        StylePw(_pw);
        root.Children.Add(_pw);
        root.Children.Add(Label(Localizer.T("ftp.user.groupLabel")));
        root.Children.Add(_group);

        root.Children.Add(Label(Localizer.T("ftp.user.homeLabel")));
        var homeRow = new DockPanel();
        var browse = MiniBtn(Localizer.T("ftp.config.browse"));
        browse.Click += (_, _) => { var d = new Microsoft.Win32.OpenFolderDialog { Title = Localizer.T("ftp.user.homePickTitle") }; if (d.ShowDialog() == true) _home.Text = d.FolderName; };
        DockPanel.SetDock(browse, Dock.Right);
        browse.Margin = new Thickness(8, 0, 0, 0);
        homeRow.Children.Add(browse);
        homeRow.Children.Add(_home);
        root.Children.Add(homeRow);

        root.Children.Add(_useGroup);
        _useGroup.IsChecked = existing?.UseGroupPermissions ?? true;
        root.Children.Add(_perms.Build(segmented: true));
        _perms.Set(existing?.Permissions ?? FtpPerm.ReadOnly);
        _useGroup.Checked += (_, _) => UpdatePermEnabled();
        _useGroup.Unchecked += (_, _) => UpdatePermEnabled();
        _group.SelectionChanged += (_, _) => UpdatePermEnabled();

        var capRow = new DockPanel { Margin = new Thickness(0, 10, 0, 0) };
        var capLabel = new TextBlock { Text = Localizer.T("ftp.user.capLabel"), FontSize = 12, Foreground = Brush("TextTertiary"), VerticalAlignment = VerticalAlignment.Center };
        _maxConn.Width = 80;
        DockPanel.SetDock(_maxConn, Dock.Right);
        capRow.Children.Add(_maxConn);
        capRow.Children.Add(capLabel);
        root.Children.Add(capRow);

        _enabled.IsChecked = existing?.Enabled ?? true;
        root.Children.Add(_enabled);
        root.Children.Add(_mounts.Build());

        UpdatePermEnabled();
        System.Windows.Automation.AutomationProperties.SetName(_name, Localizer.T("ftp.user.nameLabel"));
        System.Windows.Automation.AutomationProperties.SetName(_pw, Localizer.T("ftp.user.passwordLabel"));
        System.Windows.Automation.AutomationProperties.SetName(_group, Localizer.T("ftp.user.groupLabel"));
        System.Windows.Automation.AutomationProperties.SetName(_home, Localizer.T("ftp.user.homeLabel"));
        System.Windows.Automation.AutomationProperties.SetName(_maxConn, Localizer.T("ftp.user.capLabel"));
        Content = ScrollLayout(root, Buttons("common.save"));
        SourceInitialized += (_, _) =>
        {
            ThemeManager.ApplyTitleBar(this);
            MaxHeight = DesktopWindow.WorkAreaSize(Owner ?? this).Height;
        };
    }

    private void UpdatePermEnabled()
    {
        var group = SelectedGroup;
        _useGroup.Visibility = group == null ? Visibility.Collapsed : Visibility.Visible;
        _perms.SetEnabled(group == null || _useGroup.IsChecked != true);
        _mounts.ShowInherited(group?.Mounts ?? []);
    }

    private FtpGroup? SelectedGroup => (_group.SelectedItem as ComboBoxItem)?.Tag as FtpGroup;

    private void OnOk()
    {
        var name = _name.Text.Trim();
        if (name.Length == 0) { Warn(Localizer.T("ftp.user.nameRequired")); return; }
        if (_otherNames.Contains(name)) { Warn(Localizer.T("ftp.user.addDuplicate")); _name.Focus(); _name.SelectAll(); return; }
        var grp = SelectedGroup?.Name;
        var home = _home.Text.Trim();
        if (home.Length == 0 && grp == null) { Warn(Localizer.T("ftp.user.homeRequired")); return; }
        var pw = _pw.Password;
        if (_existing == null && pw.Length == 0) { Warn(Localizer.T("ftp.user.passwordRequired")); return; }
        int.TryParse(_maxConn.Text.Trim(), out var maxConn);

        if (!_mounts.Finish()) return;

        var u = new FtpUser
        {
            Name = name,
            Group = grp,
            Home = home,
            UseGroupPermissions = _useGroup.IsChecked == true,
            Permissions = _perms.Get(),
            Enabled = _enabled.IsChecked == true,
            MaxConnections = Math.Max(0, maxConn),
            Mounts = _mounts.Get(),
        };
        if (pw.Length > 0) (u.PasswordHash, u.PasswordSalt) = FtpPassword.Create(pw);
        else if (_existing != null) { u.PasswordHash = _existing.PasswordHash; u.PasswordSalt = _existing.PasswordSalt; }

        Result = u;
        DialogResult = true;
    }

    // ── shared UI helpers ────────────────────────────────────────────────────
    internal static DockPanel ScrollLayout(StackPanel body, StackPanel buttons)
    {
        var margin = body.Margin;
        var layout = new DockPanel { Margin = new Thickness(margin.Left - 4, margin.Top - 4, margin.Right - 4, margin.Bottom) };
        body.Margin = new Thickness(4);
        buttons.Margin = new Thickness(4, buttons.Margin.Top - 4, 4, buttons.Margin.Bottom);
        DockPanel.SetDock(buttons, Dock.Bottom);
        layout.Children.Add(buttons);
        layout.Children.Add(new ScrollViewer
        {
            Content = body, VerticalScrollBarVisibility = ScrollBarVisibility.Auto,
            HorizontalScrollBarVisibility = ScrollBarVisibility.Disabled, Focusable = false,
        });
        return layout;
    }

    private StackPanel Buttons(string okKey)
    {
        var buttons = new StackPanel { Orientation = Orientation.Horizontal, HorizontalAlignment = HorizontalAlignment.Right, Margin = new Thickness(0, 18, 0, 0) };
        var ok = Button(okKey, "PrimaryButton");
        ok.MinWidth = 88;
        ok.Margin = new Thickness(0, 0, 8, 0);
        ok.IsDefault = true;
        var cancel = new Button { Content = Localizer.T("common.cancel"), MinWidth = 72, IsCancel = true };
        if (Application.Current.TryFindResource("MiniButton") is Style caS) cancel.Style = caS;
        ok.Click += (_, _) => OnOk();
        cancel.Click += (_, _) => DialogResult = false;
        buttons.Children.Add(ok);
        buttons.Children.Add(cancel);
        return buttons;
    }

    private void Warn(string m) => Dialogs.Show(m, Title, MessageBoxButton.OK, MessageBoxImage.Warning);

    internal static Button Button(string key, string style)
    {
        var button = new Button();
        button.SetResourceReference(FrameworkElement.StyleProperty, style);
        button.SetResourceReference(ContentControl.ContentProperty, $"S.{key}");
        return button;
    }

    private static Button MiniBtn(string text)
    {
        var b = new Button { Content = text, MinWidth = 64 };
        if (Application.Current.TryFindResource("MiniButton") is Style s) b.Style = s;
        return b;
    }

    internal static TextBox Tb(string text)
    {
        var box = new TextBox { Text = text, Padding = new Thickness(8, 6, 8, 6), Margin = new Thickness(0, 0, 0, 2) };
        box.SetResourceReference(Control.BackgroundProperty, "CardBg");
        box.SetResourceReference(Control.ForegroundProperty, "TextPrimary");
        box.SetResourceReference(Control.BorderBrushProperty, "FieldEdge");
        return box;
    }

    private static void StylePw(PasswordBox p)
    {
        p.Background = Brush("CardBg"); p.Foreground = Brush("TextPrimary"); p.BorderBrush = Brush("FieldEdge");
        p.Margin = new Thickness(0, 0, 0, 2);
    }

    private static void StyleCombo(ComboBox c) { c.FontSize = 13; c.Margin = new Thickness(0, 0, 0, 2); }

    internal static TextBlock Label(string text)
    {
        var label = new TextBlock { Text = text, Margin = new Thickness(0, 10, 0, 4), TextWrapping = TextWrapping.Wrap };
        label.SetResourceReference(TextBlock.ForegroundProperty, "TextTertiary");
        return label;
    }

    internal static Brush Brush(string key) => Application.Current.TryFindResource(key) as Brush ?? Brushes.Gray;
}
