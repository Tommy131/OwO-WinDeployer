using System.IO;
using System.Windows;
using System.Windows.Controls;
using OwOWinDeployer.App.Services.Ftp;
using OwOWinDeployer.Core.I18n;

namespace OwOWinDeployer.App.Views.Ftp;

/// <summary>Compact inline editor for extra mounted directories (alias + real folder + read-only toggle),
/// shared between <see cref="FtpUserDialog"/> and <see cref="FtpGroupDialog"/>.</summary>
internal sealed class FtpMountsEditor
{
    private readonly List<FtpMount> _mounts;
    private readonly Func<string> _getHome;
    private readonly StackPanel _list = new();
    private readonly TextBox _aliasBox;
    private readonly TextBox _pathBox;
    private readonly CheckBox _readOnly = new() { Content = Localizer.T("ftp.mount.readOnly"), Margin = new Thickness(0, 6, 0, 0), VerticalAlignment = VerticalAlignment.Center };
    private readonly TextBlock _hint = new() { FontSize = 11.5, TextWrapping = TextWrapping.Wrap, Margin = new Thickness(0, 4, 0, 0) };

    public FtpMountsEditor(IReadOnlyList<FtpMount>? existing, Func<string> getHome)
    {
        _mounts = (existing ?? Array.Empty<FtpMount>())
            .Select(m => new FtpMount { Alias = m.Alias, Path = m.Path, ReadOnly = m.ReadOnly })
            .ToList();
        _getHome = getHome;
        _aliasBox = FtpUserDialog.Tb("");
        _pathBox = FtpUserDialog.Tb("");
    }

    public UIElement Build()
    {
        var panel = new StackPanel { Margin = new Thickness(0, 8, 0, 0) };
        panel.Children.Add(FtpUserDialog.Label(Localizer.T("ftp.mount.title")));
        panel.Children.Add(_list);

        var row = new Grid { Margin = new Thickness(0, 4, 0, 0) };
        row.ColumnDefinitions.Add(new ColumnDefinition { Width = new GridLength(110) });
        row.ColumnDefinitions.Add(new ColumnDefinition { Width = new GridLength(1, GridUnitType.Star) });
        row.ColumnDefinitions.Add(new ColumnDefinition { Width = GridLength.Auto });
        row.ColumnDefinitions.Add(new ColumnDefinition { Width = GridLength.Auto });

        _aliasBox.Margin = new Thickness(0, 0, 6, 0);
        _aliasBox.ToolTip = Localizer.T("ftp.mount.aliasPlaceholder");
        Grid.SetColumn(_aliasBox, 0);

        _pathBox.Margin = new Thickness(0, 0, 6, 0);
        Grid.SetColumn(_pathBox, 1);

        var browse = new Button { Content = Localizer.T("ftp.config.browse"), MinWidth = 56, Margin = new Thickness(0, 0, 6, 0) };
        if (Application.Current.TryFindResource("MiniButton") is Style ms) browse.Style = ms;
        browse.Click += (_, _) =>
        {
            var d = new Microsoft.Win32.OpenFolderDialog { Title = Localizer.T("ftp.mount.pickTitle") };
            if (d.ShowDialog() == true)
            {
                _pathBox.Text = d.FolderName;
                if (string.IsNullOrWhiteSpace(_aliasBox.Text))
                    _aliasBox.Text = Path.GetFileName(d.FolderName.TrimEnd('\\', '/'));
            }
        };
        Grid.SetColumn(browse, 2);

        var add = new Button { Content = Localizer.T("common.add"), MinWidth = 56 };
        if (Application.Current.TryFindResource("MiniButton") is Style ms2) add.Style = ms2;
        add.Click += (_, _) => AddCurrent();
        Grid.SetColumn(add, 3);

        row.Children.Add(_aliasBox);
        row.Children.Add(_pathBox);
        row.Children.Add(browse);
        row.Children.Add(add);

        panel.Children.Add(row);
        panel.Children.Add(_readOnly);
        _hint.Foreground = FtpUserDialog.Brush("WarnFg");
        panel.Children.Add(_hint);
        RefreshList();
        return panel;
    }

    private void AddCurrent()
    {
        var alias = _aliasBox.Text.Trim().Trim('/', '\\');
        var path = _pathBox.Text.Trim();
        if (alias.Length == 0 || alias.Contains('/') || alias.Contains('\\') || alias is "." or "..")
        {
            _hint.Text = Localizer.T("ftp.mount.badAlias");
            return;
        }
        if (string.IsNullOrEmpty(path))
        {
            _hint.Text = Localizer.T("ftp.mount.needPath");
            return;
        }
        if (_mounts.Any(m => m.Alias.Equals(alias, StringComparison.OrdinalIgnoreCase)))
        {
            _hint.Text = Localizer.Format("ftp.mount.dupAlias", alias);
            return;
        }
        _mounts.Add(new FtpMount { Alias = alias, Path = path, ReadOnly = _readOnly.IsChecked == true });

        var warnings = new List<string>();
        if (!Directory.Exists(path)) warnings.Add(Localizer.Format("ftp.mount.missingDir", path));
        var home = _getHome().Trim();
        if (home.Length > 0 && Directory.Exists(Path.Combine(home, alias)))
            warnings.Add(Localizer.Format("ftp.mount.shadowsDir", alias));
        _hint.Text = string.Join(" ", warnings);

        _aliasBox.Text = "";
        _pathBox.Text = "";
        _readOnly.IsChecked = false;
        RefreshList();
    }

    private void RefreshList()
    {
        _list.Children.Clear();
        foreach (var m in _mounts)
        {
            var captured = m;
            var line = new DockPanel { Margin = new Thickness(0, 2, 0, 2) };
            var del = new Button { Content = Localizer.T("common.delete"), MinWidth = 50, Margin = new Thickness(8, 0, 0, 0) };
            if (Application.Current.TryFindResource("MiniButton") is Style ms) del.Style = ms;
            del.Click += (_, _) => { _mounts.Remove(captured); RefreshList(); };
            DockPanel.SetDock(del, Dock.Right);
            line.Children.Add(del);

            var missing = !Directory.Exists(m.Path) ? " " + Localizer.T("ftp.mount.missingTag") : "";
            var ro = m.ReadOnly ? " [" + Localizer.T("ftp.mount.readOnlyShort") + "]" : "";
            line.Children.Add(new TextBlock
            {
                Text = $"/{m.Alias} → {m.Path}{ro}{missing}",
                FontSize = 12,
                Foreground = Directory.Exists(m.Path) ? FtpUserDialog.Brush("TextSecondary") : FtpUserDialog.Brush("WarnFg"),
                VerticalAlignment = VerticalAlignment.Center,
                TextTrimming = TextTrimming.CharacterEllipsis,
                ToolTip = m.Path,
            });
            _list.Children.Add(line);
        }
    }

    public List<FtpMount> Get() => _mounts.Select(m => new FtpMount { Alias = m.Alias, Path = m.Path, ReadOnly = m.ReadOnly }).ToList();
}
