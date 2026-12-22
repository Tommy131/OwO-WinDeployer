using System.Windows;
using System.Windows.Controls;
using OwOWinDeployer.App.Services.Ftp;
using OwOWinDeployer.Core.I18n;

namespace OwOWinDeployer.App.Views.Ftp;

/// <summary>Lists the files that already exist at the destination and asks once for all of them.</summary>
public sealed class FtpConflictDialog : Window
{
    private const int MaxShown = 200;
    private FtpConflictChoice _choice = FtpConflictChoice.Cancel;

    public static FtpConflictChoice Ask(IReadOnlyList<string> paths)
    {
        var dialog = new FtpConflictDialog(paths) { Owner = Application.Current?.MainWindow };
        dialog.ShowDialog();
        return dialog._choice;
    }

    internal FtpConflictDialog(IReadOnlyList<string> paths)
    {
        Title = Localizer.T("ftp.conflict.title");
        Width = 560;
        SizeToContent = SizeToContent.Height;
        WindowStartupLocation = WindowStartupLocation.CenterOwner;
        ResizeMode = ResizeMode.NoResize;
        SetResourceReference(BackgroundProperty, "PageBg");

        var root = new StackPanel { Margin = new Thickness(24, 20, 24, 20) };
        var text = new TextBlock { Text = Localizer.Format("ftp.conflict.body", paths.Count), TextWrapping = TextWrapping.Wrap, FontSize = 14 };
        text.SetResourceReference(TextBlock.ForegroundProperty, "TextPrimary");
        root.Children.Add(text);

        var names = string.Join("\n", paths.Take(MaxShown)) + (paths.Count > MaxShown ? "\n…" : "");
        var list = new TextBox
        {
            Text = names, IsReadOnly = true, MaxHeight = 180, Margin = new Thickness(0, 12, 0, 16), Padding = new Thickness(8),
            FontSize = 12, VerticalScrollBarVisibility = ScrollBarVisibility.Auto, HorizontalScrollBarVisibility = ScrollBarVisibility.Auto,
        };
        list.SetResourceReference(BackgroundProperty, "CardBg");
        list.SetResourceReference(ForegroundProperty, "TextSecondary");
        list.SetResourceReference(BorderBrushProperty, "BorderSoft");
        System.Windows.Automation.AutomationProperties.SetName(list, Title);
        root.Children.Add(list);

        var buttons = new WrapPanel { HorizontalAlignment = HorizontalAlignment.Right };
        buttons.Children.Add(Button("ftp.conflict.overwrite", FtpConflictChoice.Overwrite, "DangerButton"));
        buttons.Children.Add(Button("ftp.conflict.skip", FtpConflictChoice.Skip, "MiniButton"));
        buttons.Children.Add(Button("common.cancel", FtpConflictChoice.Cancel, "MiniButton"));
        // The safe answer is the default: Enter never destroys a file.
        buttons.Children.Add(Button("ftp.conflict.keepBoth", FtpConflictChoice.KeepBoth, "PrimaryButton"));
        root.Children.Add(buttons);
        Content = root;
        SourceInitialized += (_, _) => ThemeManager.ApplyTitleBar(this);
    }

    private Button Button(string key, FtpConflictChoice choice, string style)
    {
        var button = new Button
        {
            Content = Localizer.T(key), MinWidth = 84, Margin = new Thickness(8, 0, 0, 0),
            IsDefault = choice == FtpConflictChoice.KeepBoth, IsCancel = choice == FtpConflictChoice.Cancel,
        };
        button.SetResourceReference(StyleProperty, style);
        button.Click += (_, _) => { _choice = choice; DialogResult = true; };
        return button;
    }
}
