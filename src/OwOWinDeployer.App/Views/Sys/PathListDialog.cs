using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Windows;
using System.Windows.Automation;
using System.Windows.Controls;
using System.Windows.Media;
using Microsoft.Win32;
using OwOWinDeployer.Core.I18n;
using OwOWinDeployer.Core.Util;

namespace OwOWinDeployer.App.Views.Sys;

/// <summary>Edits a variable that lists folders, one per line, and points out the ones that are missing or there twice.</summary>
public sealed class PathListDialog : Window
{
    private readonly List<string> _paths;
    private readonly StackPanel _list = new();

    public string Value => string.Join(';', _paths.Select(p => p.Trim()).Where(p => p.Length > 0));

    public PathListDialog(string name, string value)
    {
        _paths = EnvPath.Split(value).ToList();
        Title = name;
        Width = 680;
        SizeToContent = SizeToContent.Height;
        MaxHeight = 640;
        WindowStartupLocation = WindowStartupLocation.CenterOwner;
        ResizeMode = ResizeMode.NoResize;
        Background = Brush("PageBg");

        var root = new DockPanel { Margin = new Thickness(20, 18, 20, 18) };
        var hint = new TextBlock { Text = Localizer.T("env.list.hint"), FontSize = 13, Foreground = Brush("TextSecondary"), TextWrapping = TextWrapping.Wrap, Margin = new Thickness(0, 0, 0, 10) };
        DockPanel.SetDock(hint, Dock.Top);
        root.Children.Add(hint);

        var buttons = new DockPanel { Margin = new Thickness(0, 14, 0, 0), LastChildFill = false };
        DockPanel.SetDock(buttons, Dock.Bottom);
        var add = Button(Localizer.T("env.list.add"), "MiniButton", Add);
        var cancel = Button(Localizer.T("common.cancel"), "MiniButton", () => DialogResult = false);
        var ok = Button(Localizer.T("common.ok"), "PrimaryButton", () => DialogResult = true);
        ok.IsDefault = true;
        cancel.IsCancel = true;
        cancel.Margin = new Thickness(8, 0, 0, 0);
        DockPanel.SetDock(cancel, Dock.Right);
        DockPanel.SetDock(ok, Dock.Right);
        buttons.Children.Add(add);
        buttons.Children.Add(cancel);
        buttons.Children.Add(ok);
        root.Children.Add(buttons);

        root.Children.Add(new ScrollViewer { Content = _list, VerticalScrollBarVisibility = ScrollBarVisibility.Auto, Padding = new Thickness(0, 0, 8, 0) });
        Content = root;
        Fill();
        SourceInitialized += (_, _) => ThemeManager.ApplyTitleBar(this);
    }

    /// <summary>The i18n key of what is wrong with a line; null when nothing is.</summary>
    internal static string? Problem(IReadOnlyList<string> paths, int index)
    {
        static string Plain(string p) => Environment.ExpandEnvironmentVariables(p.Trim().Trim('"')).TrimEnd('\\', '/');
        var path = Plain(paths[index]);
        if (path.Length == 0) return null;
        if (paths.Take(index).Any(p => Plain(p).Equals(path, StringComparison.OrdinalIgnoreCase))) return "env.list.twice";
        return Directory.Exists(path) ? null : "env.list.missing";
    }

    private void Add()
    {
        var dlg = new OpenFolderDialog { Title = Localizer.T("env.list.add") };
        if (dlg.ShowDialog(this) != true) return;
        _paths.Add(dlg.FolderName);
        Fill();
    }

    private void Fill()
    {
        _list.Children.Clear();
        var marks = new List<TextBlock>();
        void Mark()
        {
            for (var i = 0; i < marks.Count; i++) marks[i].Text = Problem(_paths, i) is { } key ? Localizer.T(key) : "";
        }

        for (var i = 0; i < _paths.Count; i++)
        {
            var at = i;
            var row = new Grid { Margin = new Thickness(0, 0, 0, 6) };
            foreach (var width in new[] { new GridLength(1, GridUnitType.Star), new GridLength(72), GridLength.Auto, GridLength.Auto, GridLength.Auto })
                row.ColumnDefinitions.Add(new ColumnDefinition { Width = width });

            var box = new TextBox { Text = _paths[at], FontSize = 12.5, Padding = new Thickness(8, 5, 8, 5) };
            AutomationProperties.SetName(box, Localizer.Format("env.list.line", at + 1));
            box.TextChanged += (_, _) => { _paths[at] = box.Text; Mark(); };
            row.Children.Add(box);

            var mark = new TextBlock { FontSize = 12, Foreground = Brush("WarnFg"), VerticalAlignment = VerticalAlignment.Center, Margin = new Thickness(8, 0, 0, 0) };
            AutomationProperties.SetLiveSetting(mark, AutomationLiveSetting.Polite);
            Grid.SetColumn(mark, 1);
            row.Children.Add(mark);
            marks.Add(mark);

            Place(row, 2, IconButton("\uE70E", "env.list.up", at > 0, () => Move(at, at - 1)));
            Place(row, 3, IconButton("\uE70D", "env.list.down", at < _paths.Count - 1, () => Move(at, at + 1)));
            Place(row, 4, IconButton("\uE74D", "common.delete", true, () => { _paths.RemoveAt(at); Fill(); }));
            _list.Children.Add(row);
        }
        Mark();
    }

    private void Move(int from, int to)
    {
        (_paths[from], _paths[to]) = (_paths[to], _paths[from]);
        Fill();
    }

    private static void Place(Grid row, int column, UIElement element) { Grid.SetColumn(element, column); row.Children.Add(element); }

    private static Button IconButton(string glyph, string key, bool enabled, Action click)
    {
        var button = Button(new TextBlock { Text = glyph, FontFamily = Skin.IconFont, FontSize = 12 }, "MiniButton", click);
        button.Width = 32;
        button.Height = 30;
        button.Padding = new Thickness(0);
        button.Margin = new Thickness(4, 0, 0, 0);
        button.IsEnabled = enabled;
        button.ToolTip = Localizer.T(key);
        AutomationProperties.SetName(button, Localizer.T(key));
        return button;
    }

    private static Button Button(object content, string style, Action click)
    {
        var button = new Button { Content = content, MinWidth = content is string ? 84 : 0 };
        if (Application.Current.TryFindResource(style) is Style s) button.Style = s;
        button.Click += (_, _) => click();
        return button;
    }

    private static Brush Brush(string key) => Application.Current.TryFindResource(key) as Brush ?? Brushes.Gray;
}
