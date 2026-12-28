// ============================================================================
//  OwO! Win Deployer — Community Edition
//  Copyright (C) 2026 HanskiJay (GitHub: Tommy131) <hanskijay@owoblog.com>
// ============================================================================
using System.Windows;
using System.Windows.Controls;
using System.Windows.Media;
using OwOWinDeployer.Core.I18n;

namespace OwOWinDeployer.App.Views.Common;

/// <summary>Shown once after the app updates (or on first run): what the app is, in a sentence, and that it is the free
/// <b>Community Edition</b> for personal use. The full disclaimer, the links and the ways to support it are on 关于.</summary>
public sealed class WelcomeDialog : Window
{
    /// <param name="newLogo">Begin with the change from the old icon to the new one.</param>
    public WelcomeDialog(bool firstRun, bool newLogo = false)
    {
        Width = 560;
        SizeToContent = SizeToContent.Height;
        WindowStartupLocation = WindowStartupLocation.CenterOwner;
        ResizeMode = ResizeMode.NoResize;
        Background = B("PageBg");
        // On a small screen the buttons stay within reach.
        MaxHeight = SystemParameters.WorkArea.Height - 40;
        Build(firstRun, newLogo);
        SourceInitialized += (_, _) => ThemeManager.ApplyTitleBar(this);
    }

    /// <summary>Everything that has words; made again when the language is switched here.</summary>
    private void Build(bool firstRun, bool newLogo)
    {
        Title = Localizer.T("welcome.title");
        var root = new StackPanel { Margin = new Thickness(22, 20, 22, 18) };

        // App name + edition badge + quick language switcher on first run
        var header = new DockPanel();
        var titleText = new TextBlock
        {
            Text = firstRun ? Localizer.Format("welcome.firstRun", AppInfo.Name)
                            : Localizer.Format("welcome.updated", AppInfo.Name, AppInfo.Version),
            FontSize = 16, FontWeight = FontWeights.SemiBold, Foreground = B("TextPrimary"), VerticalAlignment = VerticalAlignment.Center,
            TextWrapping = TextWrapping.Wrap,
        };
        if (firstRun)
        {
            var langBox = new ComboBox { MinWidth = 100, VerticalAlignment = VerticalAlignment.Center, Margin = new Thickness(12, 0, 0, 0) };
            System.Windows.Automation.AutomationProperties.SetName(langBox, Localizer.T("settings.lang.title"));
            var langs = new (string Code, string Label)[] { ("zh", "中文"), ("en", "English"), ("de", "Deutsch") };
            foreach (var (code, label) in langs)
                langBox.Items.Add(new ComboBoxItem { Content = label, Tag = code });
            var cur = Localizer.Current;
            langBox.SelectedIndex = Math.Max(0, Array.FindIndex(langs, l => cur.StartsWith(l.Code, StringComparison.OrdinalIgnoreCase)));
            langBox.SelectionChanged += (_, _) =>
            {
                if (langBox.SelectedItem is ComboBoxItem { Tag: string code } && !Localizer.Current.StartsWith(code, StringComparison.OrdinalIgnoreCase))
                {
                    LocalizationManager.SetLanguage(code);
                    var s = SettingsStore.Load();
                    s.Language = code;
                    SettingsStore.Save(s);
                    Build(firstRun, newLogo);
                }
            };
            DockPanel.SetDock(langBox, Dock.Right);
            header.Children.Add(langBox);
        }

        var titleRow = new StackPanel { Orientation = Orientation.Horizontal };
        titleRow.Children.Add(new TextBlock { Text = "🎉", FontSize = 18, Margin = new Thickness(0, 0, 8, 0), VerticalAlignment = VerticalAlignment.Center });
        titleRow.Children.Add(titleText);
        header.Children.Add(titleRow);
        root.Children.Add(header);
        if (newLogo) root.Children.Add(new LogoChangeView { Margin = new Thickness(0, 14, 0, 0) });

        root.Children.Add(new TextBlock
        {
            Text = Localizer.T("welcome.about"), FontSize = 13, Foreground = B("TextPrimary"),
            TextWrapping = TextWrapping.Wrap, LineHeight = 20, Margin = new Thickness(0, 12, 0, 0),
        });
        root.Children.Add(new TextBlock
        {
            Text = Localizer.T("welcome.notice"), FontSize = 12, Foreground = B("TextSecondary"),
            TextWrapping = TextWrapping.Wrap, LineHeight = 18, Margin = new Thickness(0, 12, 0, 0),
        });

        var ok = new Button { Content = Localizer.T(firstRun ? "welcome.btn.start" : "welcome.btn.ok"), MinWidth = 110, IsDefault = true, IsCancel = true, HorizontalAlignment = HorizontalAlignment.Right, Margin = new Thickness(0, 20, 0, 0) };
        if (Application.Current?.TryFindResource("PrimaryButton") is Style ps) ok.Style = ps;
        ok.Click += (_, _) => { DialogResult = true; };
        root.Children.Add(ok);

        Content = new ScrollViewer { Content = root, VerticalScrollBarVisibility = ScrollBarVisibility.Auto, Focusable = false };
    }

    private static Brush B(string key) => Application.Current?.TryFindResource(key) as Brush ?? Brushes.Gray;
}
