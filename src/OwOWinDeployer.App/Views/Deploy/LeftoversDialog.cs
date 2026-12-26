using System.Collections.Generic;
using System.Linq;
using System.Windows;
using System.Windows.Automation;
using System.Windows.Controls;
using System.Windows.Media;
using OwOWinDeployer.Core.I18n;

namespace OwOWinDeployer.App.Views.Deploy;

/// <summary>Folders a program left behind. Nothing is ticked beforehand, and Enter closes the window.</summary>
public sealed class LeftoversDialog : Window
{
    public IReadOnlyList<JunkEntry> Chosen { get; private set; } = new List<JunkEntry>();

    public LeftoversDialog(string program, IReadOnlyList<JunkEntry> found)
    {
        Title = Localizer.T("ops.leftover.title");
        Width = 560;
        SizeToContent = SizeToContent.Height;
        WindowStartupLocation = WindowStartupLocation.CenterOwner;
        ResizeMode = ResizeMode.NoResize;
        Background = Brush("PageBg");

        var root = new StackPanel { Margin = new Thickness(22, 20, 22, 18) };
        root.Children.Add(new TextBlock
        {
            Text = Localizer.Format("ops.leftover.body", program),
            TextWrapping = TextWrapping.Wrap, FontSize = 13.5, Foreground = Brush("TextPrimary"), Margin = new Thickness(0, 0, 0, 12),
        });

        var remove = new Button { Content = Localizer.T("common.toRecycleBin"), MinWidth = 84, Margin = new Thickness(8, 0, 0, 0), IsEnabled = false };
        var close = new Button { Content = Localizer.T("ops.leftover.keep"), MinWidth = 84, Margin = new Thickness(8, 0, 0, 0), IsDefault = true, IsCancel = true };
        if (Application.Current.TryFindResource("DangerButton") is Style danger) remove.Style = danger;
        if (Application.Current.TryFindResource("MiniButton") is Style mini) close.Style = mini;

        var boxes = new List<(CheckBox Box, JunkEntry Entry)>();
        var list = new StackPanel();
        foreach (var entry in found)
        {
            var line = Localizer.Format("ops.leftover.line", entry.Path, entry.SizeText);
            var box = new CheckBox
            {
                Content = new TextBlock { Text = line, TextWrapping = TextWrapping.Wrap, FontSize = 12.5, Foreground = Brush("TextPrimary") },
                Margin = new Thickness(0, 4, 0, 4),
            };
            AutomationProperties.SetName(box, line);
            box.Click += (_, _) => remove.IsEnabled = boxes.Any(b => b.Box.IsChecked == true);
            boxes.Add((box, entry));
            list.Children.Add(box);
        }
        root.Children.Add(new ScrollViewer { Content = list, MaxHeight = 320, VerticalScrollBarVisibility = ScrollBarVisibility.Auto });

        remove.Click += (_, _) => { Chosen = boxes.Where(b => b.Box.IsChecked == true).Select(b => b.Entry).ToList(); DialogResult = true; };
        var row = new StackPanel { Orientation = Orientation.Horizontal, HorizontalAlignment = HorizontalAlignment.Right, Margin = new Thickness(0, 18, 0, 0) };
        row.Children.Add(remove);
        row.Children.Add(close);
        root.Children.Add(row);

        Content = root;
        Loaded += (_, _) => close.Focus();
        SourceInitialized += (_, _) => ThemeManager.ApplyTitleBar(this);
    }

    private static Brush Brush(string key) => Application.Current.TryFindResource(key) as Brush ?? Brushes.Gray;
}
