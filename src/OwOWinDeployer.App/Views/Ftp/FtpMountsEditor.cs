using System.IO;
using System.Windows;
using System.Windows.Automation;
using System.Windows.Controls;
using OwOWinDeployer.App.Services.Ftp;
using OwOWinDeployer.Core.I18n;

namespace OwOWinDeployer.App.Views.Ftp;

internal sealed class FtpMountsEditor(
    IReadOnlyList<FtpMount>? existing, Func<string> getHome, Func<List<FtpMount>, bool>? persist = null)
{
    private readonly StackPanel _list = new();
    private readonly StackPanel _inherited = new();
    private readonly Dictionary<StackPanel, FtpMount> _saved = new();
    private readonly Dictionary<StackPanel, Func<bool>> _pending = new();
    private IReadOnlyList<FtpMount> _groupMounts = [];

    public UIElement Build()
    {
        var panel = new StackPanel { Margin = new Thickness(0, 8, 0, 0) };
        panel.Children.Add(FtpUserDialog.Label(Localizer.T("ftp.mount.title")));
        panel.Children.Add(_list);
        panel.Children.Add(_inherited);
        var browse = FtpUserDialog.Button("ftp.config.browse", "MiniButton");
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
            var mode = mount.ReadOnly ? $" · {Localizer.T("ftp.mount.readOnlyShort")}" : "";
            _inherited.Children.Add(FtpUserDialog.Label($"/{mount.Alias} → {mount.Path}{mode} · {Localizer.T("ftp.mount.fromGroup")}"));
        }
    }

    private void AddRow(FtpMount original, bool saved)
    {
        var row = new StackPanel { Margin = new Thickness(0, 4, 0, 6) };
        var controls = new DockPanel();
        var delete = FtpUserDialog.Button("common.delete", "DangerButton");
        var retry = FtpUserDialog.Button("ftp.mount.reselect", "MiniButton");
        var readOnly = new CheckBox { IsChecked = original.ReadOnly, Margin = new Thickness(8, 0, 8, 0) };
        readOnly.SetResourceReference(FrameworkElement.StyleProperty, "SettingSwitch");
        readOnly.SetResourceReference(FrameworkElement.ToolTipProperty, "S.ftp.mount.readOnly");
        readOnly.SetResourceReference(AutomationProperties.NameProperty, "S.ftp.mount.readOnly");
        foreach (var control in new Control[] { delete, retry, readOnly })
        {
            DockPanel.SetDock(control, Dock.Right);
            controls.Children.Add(control);
        }
        var alias = FtpUserDialog.Tb(original.Alias);
        alias.SetResourceReference(AutomationProperties.NameProperty, "S.ftp.mount.aliasPlaceholder");
        controls.Children.Add(alias);
        var folder = FtpUserDialog.Label(original.Path);
        var status = FtpUserDialog.Label("");
        var undo = FtpUserDialog.Button("common.undo", "MiniButton");
        undo.HorizontalAlignment = HorizontalAlignment.Left;
        undo.Visibility = Visibility.Collapsed;
        foreach (var element in new UIElement[] { controls, folder, status, undo }) row.Children.Add(element);
        _list.Children.Add(row);
        if (saved) _saved.Add(row, original);
        var path = original.Path;

        void Report(string? error, bool removed = false)
        {
            if (error != null) status.Text = error;
            else if (removed) status.SetResourceReference(TextBlock.TextProperty, "S.ftp.mount.removed");
            else status.SetResourceReference(TextBlock.TextProperty, !saved ? "S.ftp.mount.added" : "S.ftp.mount.saved");
            status.SetResourceReference(TextBlock.ForegroundProperty, error == null ? "TextSecondary" : "FailFg");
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
                    if (!Save(row, new FtpMount { Alias = name, Path = path, ReadOnly = readOnly.IsChecked == true }))
                        error = Localizer.T("ftp.config.errSave");
                }
            }
            if (error != null)
            {
                _pending[row] = Apply;
                Report(error);
                return false;
            }

            alias.Text = name;
            _pending.Remove(row);
            Report(null);
            var home = getHome().Trim();
            if (home.Length > 0 && Directory.Exists(Path.Combine(home, name)))
                status.Text += " " + Localizer.Format("ftp.mount.shadowsDir", name);
            return true;
        }

        alias.TextChanged += (_, _) => _pending[row] = Apply;
        alias.LostFocus += (_, _) => { if (_pending.ContainsKey(row)) Apply(); };
        readOnly.Click += (_, _) => Apply();
        retry.Click += (_, _) =>
        {
            if (Pick(retry) is not { } picked) return;
            folder.Text = path = picked;
            Apply();
        };

        FtpMount? removed = null;
        delete.Click += (_, _) =>
        {
            removed = _saved.GetValueOrDefault(row);
            if (removed != null && !Save(row, null)) { Report(Localizer.T("ftp.config.errSave")); return; }
            _pending.Remove(row);
            if (removed == null) { _list.Children.Remove(row); return; }
            controls.Visibility = Visibility.Collapsed;
            undo.Visibility = Visibility.Visible;
            folder.Text = $"/{removed.Alias} → {removed.Path}";
            Report(null, removed: true);
        };
        undo.Click += (_, _) =>
        {
            if (removed == null) return;
            var error = Taken(removed.Alias) ? Localizer.Format("ftp.mount.dupAlias", removed.Alias)
                : Save(row, removed) ? null : Localizer.T("ftp.config.errSave");
            if (error != null) { Report(error); return; }
            alias.Text = removed.Alias;
            folder.Text = path = removed.Path;
            readOnly.IsChecked = removed.ReadOnly;
            _pending.Remove(row);
            controls.Visibility = Visibility.Visible;
            undo.Visibility = Visibility.Collapsed;
            Report(FolderError(path));
        };

        if (saved) Report(FolderError(path));
        else Apply();
    }

    private bool Save(StackPanel row, FtpMount? mount)
    {
        var updated = _saved.Where(pair => pair.Key != row).Select(pair => pair.Value).ToList();
        if (mount != null) updated.Add(mount);
        if (persist?.Invoke(updated) == false) return false;
        if (mount == null) _saved.Remove(row);
        else _saved[row] = mount;
        ShowInherited(_groupMounts);
        return true;
    }

    private bool Taken(string alias, StackPanel? except = null) =>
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
    public List<FtpMount> Get() => _saved.Values.ToList();
}
