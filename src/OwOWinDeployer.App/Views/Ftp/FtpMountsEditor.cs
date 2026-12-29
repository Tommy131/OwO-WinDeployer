using System.IO;
using System.Windows;
using System.Windows.Automation;
using System.Windows.Controls;
using OwOWinDeployer.App.Behaviors;
using OwOWinDeployer.App.Services.Ftp;
using OwOWinDeployer.Core.I18n;

namespace OwOWinDeployer.App.Views.Ftp;

internal sealed class FtpMountsEditor(
    IReadOnlyList<FtpMount>? existing, Func<string> getHome, Func<List<FtpMount>, bool>? persist = null)
{
    private readonly Grid _heading = Mapping(showArrow: false);
    private readonly StackPanel _list = new();
    private readonly StackPanel _inherited = new();
    private readonly Dictionary<Border, FtpMount> _saved = new();
    private readonly Dictionary<Border, Func<bool>> _pending = new();
    private IReadOnlyList<FtpMount> _groupMounts = [];
    private int _nextOrder;

    public UIElement Build()
    {
        var panel = new StackPanel { Margin = new Thickness(0, 8, 0, 0) };
        panel.Children.Add(FtpUserDialog.Label(Localizer.T("ftp.mount.title")));
        Place(_heading, Caption("ftp.mount.aliasColumn"), 0);
        Place(_heading, Caption("ftp.mount.pathColumn"), 2);
        _heading.Margin = new Thickness(13, 0, 9, 0);   // in line with what stands in the cards
        panel.Children.Add(_heading);
        panel.Children.Add(_list);
        panel.Children.Add(_inherited);
        var browse = FtpUserDialog.Button("ftp.mount.addFolder", "MiniButton");
        browse.SetResourceReference(AutomationProperties.NameProperty, "S.ftp.mount.addFolder");
        var addLabel = new TextBlock { VerticalAlignment = VerticalAlignment.Center };
        addLabel.SetResourceReference(TextBlock.TextProperty, "S.ftp.mount.addFolder");
        var addContent = new StackPanel { Orientation = Orientation.Horizontal };
        addContent.Children.Add(Glyph("\uE710"));
        addLabel.Margin = new Thickness(8, 0, 0, 0);
        addContent.Children.Add(addLabel);
        browse.Content = addContent;
        browse.Margin = new Thickness(0, 8, 0, 0);
        browse.HorizontalAlignment = HorizontalAlignment.Left;
        browse.Click += (_, _) =>
        {
            if (Pick(browse) is not { } path) return;
            var name = Path.GetFileName(Path.TrimEndingDirectorySeparator(path));
            if (AliasError(name) != null) name = "mount";
            var alias = name;
            for (var n = 2; Taken(alias) || _groupMounts.Any(m =>
                SameAlias(m.Alias, alias)); n++) alias = $"{name}-{n}";
            AddRow(new FtpMount { Alias = alias, Path = path }, saved: false);
        };
        panel.Children.Add(browse);
        foreach (var mount in existing ?? []) AddRow(mount, saved: true);
        UpdateHeading();
        if (persist != null) panel.Children.Add(FtpUserDialog.Label(Localizer.T("ftp.mount.autoSave")));
        return panel;
    }

    public void ShowInherited(IReadOnlyList<FtpMount> mounts)
    {
        _groupMounts = mounts;
        _inherited.Children.Clear();
        foreach (var mount in mounts.DistinctBy(m => FtpServerConfig.NormalizeMountAlias(m.Alias), StringComparer.OrdinalIgnoreCase)
                     .Where(m => !Taken(m.Alias)))
        {
            var row = new StackPanel();
            var map = Mapping();
            Place(map, PathLabel($"/{mount.Alias}"), 0);
            Place(map, PathLabel(mount.Path), 2);
            row.Children.Add(map);
            var labels = new WrapPanel();
            labels.Children.Add(Caption("ftp.mount.fromGroup"));
            if (mount.ReadOnly) labels.Children.Add(Caption("ftp.mount.readOnlyShort"));
            row.Children.Add(labels);
            _inherited.Children.Add(Group(row));
        }
        UpdateHeading();
    }

    private void AddRow(FtpMount original, bool saved)
    {
        var order = _nextOrder++;
        var key = $"ftp.mount.{order}";
        var parts = new StackPanel();
        var row = Group(parts);
        row.Tag = order;
        var map = Mapping();
        var nameBox = new DockPanel();
        nameBox.Children.Add(new TextBlock { Text = "/", Margin = new Thickness(0, 0, 4, 0), VerticalAlignment = VerticalAlignment.Center });
        var alias = FtpUserDialog.Tb(original.Alias);
        alias.SetResourceReference(AutomationProperties.NameProperty, "S.ftp.mount.aliasColumn");
        nameBox.Children.Add(alias);
        Place(map, nameBox, 0);

        var retry = FtpUserDialog.Button("ftp.mount.reselect", "MiniButton");
        retry.Content = Glyph("\uE8B7");
        retry.SetResourceReference(AutomationProperties.NameProperty, "S.ftp.mount.reselect");
        retry.SetResourceReference(FrameworkElement.ToolTipProperty, "S.ftp.mount.reselect");
        retry.Height = retry.Width = 28;
        retry.Padding = new Thickness(0);
        retry.VerticalAlignment = VerticalAlignment.Center;
        retry.Margin = new Thickness(8, 0, 0, 0);
        DockPanel.SetDock(retry, Dock.Right);
        var folder = PathLabel(original.Path);
        var readOnly = new CheckBox { IsChecked = original.ReadOnly, Margin = new Thickness(12, 0, 0, 0), VerticalAlignment = VerticalAlignment.Center };
        readOnly.SetResourceReference(FrameworkElement.StyleProperty, "SettingSwitch");
        readOnly.SetResourceReference(ContentControl.ContentProperty, "S.ftp.mount.readOnlyShort");
        DockPanel.SetDock(readOnly, Dock.Right);
        var delete = FtpUserDialog.Button("common.delete", "DangerButton");
        delete.Content = Glyph("\uE74D");
        delete.SetResourceReference(AutomationProperties.NameProperty, "S.common.delete");
        delete.SetResourceReference(FrameworkElement.ToolTipProperty, "S.common.delete");
        delete.Height = delete.Width = 28;
        delete.Padding = new Thickness(0);
        delete.VerticalAlignment = VerticalAlignment.Center;
        delete.Margin = new Thickness(8, 0, 0, 0);
        DockPanel.SetDock(delete, Dock.Right);
        var pathBox = new DockPanel();
        foreach (var part in new UIElement[] { delete, readOnly, retry, folder }) pathBox.Children.Add(part);
        Place(map, pathBox, 2);

        var status = FtpUserDialog.Label("");
        status.Margin = new Thickness(0, 4, 0, 0);
        status.Visibility = Visibility.Collapsed;
        AutomationProperties.SetLiveSetting(status, AutomationLiveSetting.Polite);
        parts.Children.Add(map);
        parts.Children.Add(status);
        _list.Children.Add(row);
        UpdateHeading();
        if (saved) _saved.Add(row, original);
        var path = original.Path;

        void Report(string? error)
        {
            var home = getHome().Trim();
            var name = alias.Text.Trim();
            status.Text = error ?? (home.Length > 0 && AliasError(name) == null && Directory.Exists(Path.Combine(home, name))
                ? Localizer.Format("ftp.mount.shadowsDir", name) : "");
            status.Visibility = status.Text.Length == 0 ? Visibility.Collapsed : Visibility.Visible;
            status.SetResourceReference(TextBlock.ForegroundProperty, error == null ? "WarnFg" : "FailFg");
        }

        bool Apply()
        {
            var name = alias.Text.Trim();
            var error = AliasError(name) ?? (Taken(name, row)
                ? Localizer.Format("ftp.mount.dupAlias", name) : FolderError(path));
            if (error == null)
            {
                var old = _saved.GetValueOrDefault(row);
                if (old == null || old.Alias != name || old.Path != path || old.ReadOnly != readOnly.IsChecked)
                {
                    if (Save(row, new FtpMount { Alias = name, Path = path, ReadOnly = readOnly.IsChecked == true }))
                        Bubble.Done(Localizer.T(old == null ? "ftp.mount.added" : "ftp.mount.saved"), key);
                    else
                        error = Localizer.T("ftp.config.errSave");
                }
            }

            Report(error);
            if (error != null)
            {
                _pending[row] = Apply;
                return false;
            }
            alias.Text = name;
            _pending.Remove(row);
            return true;
        }

        alias.TextChanged += (_, _) => _pending[row] = Apply;
        alias.LostFocus += (_, _) => { if (_pending.ContainsKey(row)) Apply(); };
        readOnly.Click += (_, _) => Apply();
        retry.Click += (_, _) =>
        {
            if (Pick(retry) is not { } picked) return;
            folder.Path = path = picked;
            Apply();
        };

        delete.Click += (_, _) =>
        {
            var removed = _saved.GetValueOrDefault(row);
            var name = removed?.Alias ?? alias.Text.Trim();
            if (removed != null && !Save(row, null)) { Report(Localizer.T("ftp.config.errSave")); return; }
            _pending.Remove(row);
            _list.Children.Remove(row);
            UpdateHeading();

            void Undo()
            {
                if (removed != null)
                {
                    var error = Taken(removed.Alias) ? Localizer.Format("ftp.mount.dupAlias", removed.Alias)
                        : Save(row, removed) ? null : Localizer.T("ftp.config.errSave");
                    if (error != null) { Bubble.Failed(error, key, Localizer.T("common.undo"), Undo); return; }

                    alias.Text = removed.Alias;
                    folder.Path = path = removed.Path;
                    readOnly.IsChecked = removed.ReadOnly;
                    _pending.Remove(row);
                }
                else
                {
                    _pending[row] = Apply;
                }
                var index = _list.Children.Cast<Border>().Count(item => RowOrder(item) < order);
                _list.Children.Insert(index, row);
                UpdateHeading();
                Report(AliasError(alias.Text.Trim()) ?? FolderError(path));
                Bubble.Done(Localizer.Format("ftp.mount.restored", name), key);
            }

            Bubble.Done(Localizer.Format("ftp.mount.removed", name), key, Localizer.T("common.undo"), Undo);
        };

        if (saved) Report(FolderError(path));
        else Apply();
    }

    /// <summary>One folder and what belongs to it, set apart from the next.</summary>
    private static Border Group(UIElement content)
    {
        var card = new Border { Child = content, Padding = new Thickness(12, 7, 8, 7), Margin = new Thickness(0, 3, 0, 3) };
        card.SetResourceReference(FrameworkElement.StyleProperty, "Card");
        return card;
    }

    private static Grid Mapping(bool showArrow = true)
    {
        var grid = new Grid();
        grid.ColumnDefinitions.Add(new ColumnDefinition { Width = new GridLength(120) });
        grid.ColumnDefinitions.Add(new ColumnDefinition { Width = new GridLength(28) });
        grid.ColumnDefinitions.Add(new ColumnDefinition { Width = new GridLength(1, GridUnitType.Star) });
        if (showArrow)
        {
            var arrow = new TextBlock
            {
                Text = "\u2192", HorizontalAlignment = HorizontalAlignment.Center, VerticalAlignment = VerticalAlignment.Center,
            };
            Place(grid, arrow, 1);
        }
        return grid;
    }

    private void UpdateHeading()
    {
        _heading.Visibility = _list.Children.Count + _inherited.Children.Count == 0 ? Visibility.Collapsed : Visibility.Visible;
    }

    private static void Place(Grid grid, UIElement element, int column)
    {
        Grid.SetColumn(element, column);
        grid.Children.Add(element);
    }

    private static TextBlock Glyph(string glyph)
    {
        var block = new TextBlock { Text = glyph, VerticalAlignment = VerticalAlignment.Center };
        block.SetResourceReference(TextBlock.FontFamilyProperty, "IconFont");
        return block;
    }

    private static TextBlock Caption(string key)
    {
        var text = FtpUserDialog.Label("");
        text.Margin = new Thickness(0, 2, 8, 2);
        text.SetResourceReference(TextBlock.TextProperty, $"S.{key}");
        return text;
    }

    private static PathTextBlock PathLabel(string path)
    {
        var label = new PathTextBlock { Path = path, VerticalAlignment = VerticalAlignment.Center };
        label.SetResourceReference(Control.FontFamilyProperty, "MonoFont");
        return label;
    }

    private static int RowOrder(Border row) => (int)row.Tag;

    private bool Save(Border row, FtpMount? mount)
    {
        var updated = _saved.Where(pair => pair.Key != row);
        if (mount != null) updated = updated.Append(new(row, mount));
        if (persist?.Invoke(updated.OrderBy(pair => RowOrder(pair.Key)).Select(pair => pair.Value).ToList()) == false) return false;
        if (mount == null) _saved.Remove(row);
        else _saved[row] = mount;
        ShowInherited(_groupMounts);
        return true;
    }

    private bool Taken(string alias, Border? except = null) =>
        _saved.Any(pair => pair.Key != except && SameAlias(pair.Value.Alias, alias));

    private static bool SameAlias(string left, string right) => string.Equals(
        FtpServerConfig.NormalizeMountAlias(left), FtpServerConfig.NormalizeMountAlias(right), StringComparison.OrdinalIgnoreCase);

    internal static string? AliasError(string alias) =>
        alias.Length == 0 || alias is "." or ".." || alias.IndexOfAny(Path.GetInvalidFileNameChars()) >= 0
            ? Localizer.T("ftp.mount.badAlias") : null;

    private static string? FolderError(string path)
    {
        try
        {
            using var entries = Directory.EnumerateFileSystemEntries(path).GetEnumerator();
            entries.MoveNext();
            return null;
        }
        catch (UnauthorizedAccessException) { return Localizer.T("ftp.mount.denied"); }
        catch (Exception e) when (e is IOException or ArgumentException or NotSupportedException)
        { return Localizer.Format("ftp.mount.missingDir", path); }
    }

    private static string? Pick(FrameworkElement owner)
    {
        var dialog = new Microsoft.Win32.OpenFolderDialog { Title = Localizer.T("ftp.mount.pickTitle") };
        return dialog.ShowDialog(Window.GetWindow(owner)) == true ? dialog.FolderName : null;
    }

    public bool Finish() => _pending.Values.ToArray().All(apply => apply());
    public List<FtpMount> Get() => _saved.OrderBy(pair => RowOrder(pair.Key)).Select(pair => pair.Value).ToList();
}
