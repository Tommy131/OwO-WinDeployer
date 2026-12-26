using System.Windows;
using System.Windows.Controls;
using System.Windows.Media;
using OwOWinDeployer.App.Services;
using OwOWinDeployer.Core.I18n;
using OwOWinDeployer.Core.Net;

namespace OwOWinDeployer.App.Views.Net;

/// <summary>What the mapping dialog hands back. The page applies it; the dialog only collects and checks it.</summary>
public sealed record HostsEntryDraft(string GroupId, string Address, string Host, string Note, bool Enabled);

/// <summary>Add or edit one mapping. Checks the address, hostname and note before it closes, and says what is wrong
/// next to the field instead of closing.</summary>
public static class HostsEntryDialog
{
    public static HostsEntryDraft? Ask(HostsEntry? existing, IReadOnlyList<HostsGroup> groups, string groupId)
    {
        var dlg = new HostsEntryWindow(existing, groups, groupId) { Owner = Application.Current?.MainWindow };
        return dlg.ShowDialog() == true ? dlg.Draft : null;
    }
}

internal sealed class HostsEntryWindow : Window
{
    private readonly List<HostsGroup> _groups;
    private readonly TextBox _address;
    private readonly TextBox _host;
    private readonly TextBox _note;
    private readonly ComboBox _group;
    private readonly CheckBox _enabled;
    private readonly TextBlock _addressError;
    private readonly TextBlock _hostError;
    private readonly TextBlock _noteError;

    public HostsEntryDraft? Draft { get; private set; }

    public HostsEntryWindow(HostsEntry? existing, IReadOnlyList<HostsGroup> groups, string groupId)
    {
        _groups = groups.ToList();
        Title = Localizer.T(existing == null ? "hosts.dlg.entry.add" : "hosts.dlg.entry.edit");
        Width = 460;
        SizeToContent = SizeToContent.Height;
        WindowStartupLocation = WindowStartupLocation.CenterOwner;
        ResizeMode = ResizeMode.NoResize;
        Background = Brush("PageBg");

        var root = new StackPanel { Margin = new Thickness(22, 18, 22, 18) };

        root.Children.Add(Label("hosts.dlg.field.group"));
        _group = new ComboBox { Margin = new Thickness(0, 4, 0, 12), Height = 32 };
        System.Windows.Automation.AutomationProperties.SetName(_group, Localizer.T("hosts.dlg.field.group"));
        foreach (var g in _groups) _group.Items.Add(new ComboBoxItem { Content = g.Name, Tag = g.Id });
        SelectGroup(groupId);
        root.Children.Add(_group);

        root.Children.Add(Label("hosts.dlg.field.address"));
        _address = Box(existing?.Address ?? "");
        System.Windows.Automation.AutomationProperties.SetName(_address, Localizer.T("hosts.dlg.field.address"));
        root.Children.Add(_address);
        _addressError = ErrorLine();
        root.Children.Add(_addressError);

        root.Children.Add(Label("hosts.dlg.field.host"));
        _host = Box(existing?.Host ?? "");
        System.Windows.Automation.AutomationProperties.SetName(_host, Localizer.T("hosts.dlg.field.host"));
        root.Children.Add(_host);
        _hostError = ErrorLine();
        root.Children.Add(_hostError);

        root.Children.Add(Label("hosts.dlg.field.note"));
        _note = Box(existing?.Note ?? "");
        System.Windows.Automation.AutomationProperties.SetName(_note, Localizer.T("hosts.dlg.field.note"));
        root.Children.Add(_note);
        _noteError = ErrorLine();
        root.Children.Add(_noteError);

        _enabled = new CheckBox
        {
            Content = Localizer.T("hosts.dlg.field.enabled"),
            IsChecked = existing?.Enabled ?? true,
            Margin = new Thickness(0, 12, 0, 0),
            Foreground = Brush("TextPrimary"),
        };
        root.Children.Add(_enabled);

        root.Children.Add(Buttons(Save, Localizer.T("common.save")));
        Content = root;
        Loaded += (_, _) => { _address.Focus(); _address.SelectAll(); };
        SourceInitialized += (_, _) => ThemeManager.ApplyTitleBar(this);
    }

    private void Save()
    {
        var errors = HostsRules.CheckEntry(_address.Text, _host.Text, _note.Text);
        Show(_addressError, errors, HostsField.Address);
        Show(_hostError, errors, HostsField.Host);
        Show(_noteError, errors, HostsField.Note);
        if (errors.Count > 0 || _group.SelectedItem is not ComboBoxItem item || item.Tag is not string id) return;

        Draft = new HostsEntryDraft(id, _address.Text.Trim(), _host.Text.Trim(), _note.Text.Trim(), _enabled.IsChecked == true);
        DialogResult = true;
    }

    private void SelectGroup(string groupId)
    {
        foreach (var item in _group.Items.OfType<ComboBoxItem>())
            if (item.Tag as string == groupId) { _group.SelectedItem = item; return; }
        if (_group.Items.Count > 0) _group.SelectedIndex = 0;
    }

    private static void Show(TextBlock target, IReadOnlyList<HostsFieldError> errors, HostsField field)
    {
        var index = errors.ToList().FindIndex(e => e.Field == field);
        target.Text = index < 0 ? "" : Describe(errors[index].Issue);
        target.Visibility = target.Text.Length == 0 ? Visibility.Collapsed : Visibility.Visible;
    }

    internal static string Describe(HostsIssue issue) => issue switch
    {
        HostsIssue.Empty => Localizer.T("hosts.err.empty"),
        HostsIssue.TooLong => Localizer.T("hosts.err.tooLong"),
        HostsIssue.BadAddress => Localizer.T("hosts.err.badAddress"),
        HostsIssue.BadHost => Localizer.T("hosts.err.badHost"),
        _ => Localizer.T("hosts.err.newline"),
    };

    private static TextBlock Label(string key) => new()
    {
        Text = Localizer.T(key), FontSize = 12, Foreground = Brush("TextSecondary"),
    };

    private static TextBox Box(string text) => new()
    {
        Text = text, FontSize = 13.5, Padding = new Thickness(8, 6, 8, 6), Margin = new Thickness(0, 4, 0, 0),
        Background = Brush("CardBg"), Foreground = Brush("TextPrimary"), BorderBrush = Brush("BorderStrong"),
    };

    private static TextBlock ErrorLine() => new()
    {
        FontSize = 11.5, Foreground = Brush("FailFg"), Margin = new Thickness(2, 3, 0, 8),
        Visibility = Visibility.Collapsed, TextWrapping = TextWrapping.Wrap,
    };

    private StackPanel Buttons(Action onOk, string okText)
    {
        var row = new StackPanel
        {
            Orientation = Orientation.Horizontal, HorizontalAlignment = HorizontalAlignment.Right,
            Margin = new Thickness(0, 16, 0, 0),
        };
        var ok = new Button { Content = okText, MinWidth = 88, Margin = new Thickness(0, 0, 8, 0), IsDefault = true };
        var cancel = new Button { Content = Localizer.T("common.cancel"), MinWidth = 72, IsCancel = true };
        if (Application.Current.TryFindResource("PrimaryButton") is Style okStyle) ok.Style = okStyle;
        if (Application.Current.TryFindResource("MiniButton") is Style cancelStyle) cancel.Style = cancelStyle;
        ok.Click += (_, _) => onOk();
        cancel.Click += (_, _) => DialogResult = false;
        row.Children.Add(ok);
        row.Children.Add(cancel);
        return row;
    }

    private static Brush Brush(string key) => Application.Current.TryFindResource(key) as Brush ?? Brushes.Gray;
}

/// <summary>Ask for a group name. Rejects an empty name, a line break, and a name past the length limit.</summary>
public static class HostsGroupDialog
{
    public static string? Ask(string? current)
    {
        var dlg = new HostsGroupWindow(current) { Owner = Application.Current?.MainWindow };
        return dlg.ShowDialog() == true ? dlg.GroupName : null;
    }
}

internal sealed class HostsGroupWindow : Window
{
    private readonly TextBox _box;
    private readonly TextBlock _error;
    public string? GroupName { get; private set; }

    public HostsGroupWindow(string? current)
    {
        Title = Localizer.T(current == null ? "hosts.dlg.group.add" : "hosts.dlg.group.rename");
        Width = 420;
        SizeToContent = SizeToContent.Height;
        WindowStartupLocation = WindowStartupLocation.CenterOwner;
        ResizeMode = ResizeMode.NoResize;
        Background = HostsEntryWindowBrush();

        var root = new StackPanel { Margin = new Thickness(22, 18, 22, 18) };
        root.Children.Add(new TextBlock
        {
            Text = Localizer.T("hosts.dlg.group.prompt"), FontSize = 12,
            Foreground = AppBrush("TextSecondary"),
        });
        _box = new TextBox
        {
            Text = current ?? "", FontSize = 13.5, Padding = new Thickness(8, 6, 8, 6), Margin = new Thickness(0, 4, 0, 0),
            Background = AppBrush("CardBg"), Foreground = AppBrush("TextPrimary"), BorderBrush = AppBrush("BorderStrong"),
        };
        System.Windows.Automation.AutomationProperties.SetName(_box, Localizer.T("hosts.dlg.group.prompt"));
        root.Children.Add(_box);
        _error = new TextBlock
        {
            FontSize = 11.5, Foreground = AppBrush("FailFg"), Margin = new Thickness(2, 3, 0, 0),
            Visibility = Visibility.Collapsed,
        };
        root.Children.Add(_error);

        var row = new StackPanel
        {
            Orientation = Orientation.Horizontal, HorizontalAlignment = HorizontalAlignment.Right,
            Margin = new Thickness(0, 16, 0, 0),
        };
        var ok = new Button { Content = Localizer.T("common.save"), MinWidth = 88, Margin = new Thickness(0, 0, 8, 0), IsDefault = true };
        var cancel = new Button { Content = Localizer.T("common.cancel"), MinWidth = 72, IsCancel = true };
        if (Application.Current.TryFindResource("PrimaryButton") is Style okStyle) ok.Style = okStyle;
        if (Application.Current.TryFindResource("MiniButton") is Style cancelStyle) cancel.Style = cancelStyle;
        ok.Click += (_, _) => Save();
        cancel.Click += (_, _) => DialogResult = false;
        row.Children.Add(ok);
        row.Children.Add(cancel);
        root.Children.Add(row);

        Content = root;
        Loaded += (_, _) => { _box.Focus(); _box.SelectAll(); };
        SourceInitialized += (_, _) => ThemeManager.ApplyTitleBar(this);
    }

    private void Save()
    {
        var errors = HostsRules.CheckGroupName(_box.Text);
        if (errors.Count > 0)
        {
            _error.Text = HostsEntryWindow.Describe(errors[0].Issue);
            _error.Visibility = Visibility.Visible;
            return;
        }
        GroupName = _box.Text.Trim();
        DialogResult = true;
    }

    private static Brush HostsEntryWindowBrush() => AppBrush("PageBg");
    private static Brush AppBrush(string key) => Application.Current.TryFindResource(key) as Brush ?? Brushes.Gray;
}

/// <summary>Pick one kept copy of the hosts file. Returns its path; the page loads it for review before any write.</summary>
public static class HostsBackupDialog
{
    public static string? Ask(string backupDir)
    {
        var dlg = new HostsBackupWindow(backupDir) { Owner = Application.Current?.MainWindow };
        return dlg.ShowDialog() == true ? dlg.Chosen : null;
    }
}

internal sealed class HostsBackupWindow : Window
{
    private readonly ListBox _list;
    public string? Chosen { get; private set; }

    public HostsBackupWindow(string backupDir)
    {
        Title = Localizer.T("hosts.backup.title");
        Width = 440;
        Height = 420;
        WindowStartupLocation = WindowStartupLocation.CenterOwner;
        ResizeMode = ResizeMode.NoResize;
        Background = Application.Current.TryFindResource("PageBg") as Brush ?? Brushes.Gray;

        var backups = HostsFile.ListBackups(backupDir);
        var root = new DockPanel { Margin = new Thickness(22, 18, 22, 18) };

        var row = new StackPanel
        {
            Orientation = Orientation.Horizontal, HorizontalAlignment = HorizontalAlignment.Right,
            Margin = new Thickness(0, 14, 0, 0),
        };
        DockPanel.SetDock(row, Dock.Bottom);
        var restore = new Button { Content = Localizer.T("hosts.backup.restore"), MinWidth = 120, Margin = new Thickness(0, 0, 8, 0), IsDefault = true };
        var close = new Button { Content = Localizer.T("common.close"), MinWidth = 72, IsCancel = true };
        if (Application.Current.TryFindResource("PrimaryButton") is Style restoreStyle) restore.Style = restoreStyle;
        if (Application.Current.TryFindResource("MiniButton") is Style closeStyle) close.Style = closeStyle;
        restore.Click += (_, _) => Choose();
        close.Click += (_, _) => DialogResult = false;
        row.Children.Add(restore);
        row.Children.Add(close);
        root.Children.Add(row);

        if (backups.Count == 0)
        {
            root.Children.Add(new TextBlock
            {
                Text = Localizer.T("hosts.backup.empty"), TextWrapping = TextWrapping.Wrap, FontSize = 13,
                Foreground = Application.Current.TryFindResource("TextSecondary") as Brush,
            });
        }
        else
        {
            _list = new ListBox { BorderThickness = new Thickness(0) };
            System.Windows.Automation.AutomationProperties.SetName(_list, Localizer.T("hosts.backup.title"));
            foreach (var b in backups)
                _list.Items.Add(new ListBoxItem
                {
                    Content = b.WrittenAt.ToString("yyyy-MM-dd HH:mm:ss") + "   " + (b.Bytes / 1024.0).ToString("0.0") + " KB",
                    Tag = b.Path, Padding = new Thickness(8, 6, 8, 6),
                });
            _list.SelectedIndex = 0;
            _list.MouseDoubleClick += (_, _) => Choose();
            root.Children.Add(_list);
        }
        _list ??= new ListBox();

        Content = root;
        SourceInitialized += (_, _) => ThemeManager.ApplyTitleBar(this);
    }

    private void Choose()
    {
        if (_list.SelectedItem is ListBoxItem item && item.Tag is string path)
        {
            Chosen = path;
            DialogResult = true;
        }
    }
}
