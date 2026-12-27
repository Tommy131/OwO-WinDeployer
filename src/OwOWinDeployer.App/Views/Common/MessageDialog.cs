using System.Windows;
using System.Windows.Controls;
using System.Windows.Media;
using OwOWinDeployer.Core.I18n;

namespace OwOWinDeployer.App.Views.Common;

/// <summary>
/// Drop-in themed replacement for <see cref="MessageBox"/>. WPF's <c>MessageBox</c> renders its
/// Yes/No/Cancel/OK buttons in the OS UI language, which breaks i18n; this dialog draws the buttons itself
/// with localized captions (<c>common.ok/cancel/yes/no</c>) and matches the app theme.
///
/// Optional <c>confirmText</c> names the action on the confirming button instead of OK / Yes.
/// Anything that deletes, overwrites or ends something uses <see cref="Dialogs.ConfirmDanger"/>: there Enter means "no".
/// Same call shape and return type as <c>MessageBox.Show(body, title, buttons, icon)</c> so call sites only
/// swap the type name. Lives in namespace <c>OwOWinDeployer.App</c> so both ViewModels and Views resolve
/// <c>Dialogs.Show</c> with no extra using.
/// </summary>
public static class Dialogs
{
    public static MessageBoxResult Show(string body, string title,
        MessageBoxButton buttons = MessageBoxButton.OK, MessageBoxImage icon = MessageBoxImage.None, string? confirmText = null)
    {
        // Must run on the UI thread; marshal if a caller is on a worker thread.
        var disp = Application.Current?.Dispatcher;
        if (disp != null && !disp.CheckAccess())
            return disp.Invoke(() => Show(body, title, buttons, icon, confirmText));

        // Default result when closed via Esc / the title-bar X.
        var closed = buttons is MessageBoxButton.OK ? MessageBoxResult.OK
                   : buttons is MessageBoxButton.YesNo ? MessageBoxResult.No
                   : MessageBoxResult.Cancel;
        var specs = ButtonSpecs(buttons, confirmText).ToList();
        var picked = Choose(body, title, icon, specs.Select(s => s.Choice).ToArray());
        return picked < 0 ? closed : specs[picked].Result;
    }

    /// <summary>Asks before something that is hard to undo. The confirming button says what happens (<paramref name="action"/>),
    /// and Enter, Esc and closing the window all leave everything as it is.</summary>
    public static bool ConfirmDanger(string body, string title, string action, MessageBoxImage icon = MessageBoxImage.Warning)
        => Choose(body, title, icon,
            new DialogChoice(action, IsDanger: true),
            new DialogChoice(Localizer.T("common.cancel"), IsDefault: true, IsCancel: true)) == 0;

    /// <summary>The index of the pressed button; -1 when the window was closed.</summary>
    public static int Choose(string body, string title, MessageBoxImage icon, params DialogChoice[] choices)
    {
        var disp = Application.Current?.Dispatcher;
        if (disp != null && !disp.CheckAccess())
            return disp.Invoke(() => Choose(body, title, icon, choices));

        var dlg = new MessageDialogWindow(body, title, icon, choices);
        if (Application.Current?.MainWindow is { } mw && !ReferenceEquals(mw, dlg) && mw.IsLoaded)
            dlg.Owner = mw;
        dlg.ShowDialog();
        return dlg.Picked;
    }

    // In left-to-right order.
    private static IEnumerable<(DialogChoice Choice, MessageBoxResult Result)> ButtonSpecs(MessageBoxButton b, string? confirmText)
    {
        string ok = confirmText ?? Localizer.T("common.ok"), cancel = Localizer.T("common.cancel"),
               yes = confirmText ?? Localizer.T("common.yes"), no = Localizer.T("common.no");
        return b switch
        {
            MessageBoxButton.OKCancel => new[]
            {
                (new DialogChoice(ok, IsDefault: true), MessageBoxResult.OK),
                (new DialogChoice(cancel, IsCancel: true), MessageBoxResult.Cancel),
            },
            MessageBoxButton.YesNo => new[]
            {
                (new DialogChoice(yes, IsDefault: true), MessageBoxResult.Yes),
                (new DialogChoice(no, IsCancel: true), MessageBoxResult.No),
            },
            MessageBoxButton.YesNoCancel => new[]
            {
                (new DialogChoice(yes, IsDefault: true), MessageBoxResult.Yes),
                (new DialogChoice(no), MessageBoxResult.No),
                (new DialogChoice(cancel, IsCancel: true), MessageBoxResult.Cancel),
            },
            _ => new[] { (new DialogChoice(ok, IsDefault: true, IsCancel: true), MessageBoxResult.OK) },
        };
    }
}

/// <summary>A button of <see cref="Dialogs.Choose"/>. Enter presses the default one, Esc the cancelling one.</summary>
public sealed record DialogChoice(string Caption, bool IsDefault = false, bool IsCancel = false, bool IsDanger = false, bool IsPrimary = false);

internal sealed class MessageDialogWindow : Window
{
    public int Picked { get; private set; } = -1;

    public MessageDialogWindow(string body, string title, MessageBoxImage icon, IReadOnlyList<DialogChoice> choices)
    {
        Title = title;
        Width = 460;
        SizeToContent = SizeToContent.Height;
        WindowStartupLocation = WindowStartupLocation.CenterOwner;
        ResizeMode = ResizeMode.NoResize;
        Background = Brush("PageBg");
        var root = new StackPanel { Margin = new Thickness(22, 20, 22, 18) };

        // icon + body row
        var top = new Grid();
        top.ColumnDefinitions.Add(new ColumnDefinition { Width = GridLength.Auto });
        top.ColumnDefinitions.Add(new ColumnDefinition { Width = new GridLength(1, GridUnitType.Star) });
        var (glyphCode, brushKey) = IconGlyph(icon);
        if (glyphCode != 0)
        {
            var ic = new TextBlock
            {
                Text = ((char)glyphCode).ToString(),
                FontFamily = Skin.IconFont,
                FontSize = 22,
                Foreground = Brush(brushKey),
                VerticalAlignment = VerticalAlignment.Top,
                Margin = new Thickness(0, 1, 12, 0),
            };
            Grid.SetColumn(ic, 0);
            top.Children.Add(ic);
        }
        var text = new TextBlock
        {
            Text = body,
            TextWrapping = TextWrapping.Wrap,
            FontSize = 13.5,
            Foreground = Brush("TextPrimary"),
            VerticalAlignment = VerticalAlignment.Center,
        };
        var scroll = new ScrollViewer { Content = text, MaxHeight = 420, VerticalScrollBarVisibility = ScrollBarVisibility.Auto, Focusable = false };
        Grid.SetColumn(scroll, 1);
        top.Children.Add(scroll);
        root.Children.Add(top);

        // button row (right-aligned)
        var row = new StackPanel
        {
            Orientation = Orientation.Horizontal,
            HorizontalAlignment = HorizontalAlignment.Right,
            Margin = new Thickness(0, 20, 0, 0),
        };
        for (var i = 0; i < choices.Count; i++)
        {
            var choice = choices[i];
            var b = new Button { Content = choice.Caption, MinWidth = 84, Margin = new Thickness(8, 0, 0, 0), IsDefault = choice.IsDefault, IsCancel = choice.IsCancel };
            var styleKey = choice.IsDanger ? "DangerButton" : choice.IsPrimary || choice.IsDefault && (!choice.IsCancel || choices.Count == 1) ? "PrimaryButton" : "MiniButton";
            if (Application.Current.TryFindResource(styleKey) is Style st) b.Style = st;
            if (choice.IsDanger) PaintDanger(b, choice.Caption, Brush("FailFg"), Brush("OnFail"));
            var picked = i;
            b.Click += (_, _) => { Picked = picked; DialogResult = true; };
            // Otherwise the focus stays on the window and a screen reader or the space bar finds nothing.
            if (choice.IsDefault) Loaded += (_, _) => b.Focus();
            row.Children.Add(b);
        }
        root.Children.Add(row);
        // Long captions (three buttons in German) need more than the usual width; the frame of the window takes some of it.
        row.Measure(new Size(double.PositiveInfinity, double.PositiveInfinity));
        Width = Math.Max(Width, Math.Ceiling(row.DesiredSize.Width) + 64);

        Content = root;
        SourceInitialized += (_, _) => ThemeManager.ApplyTitleBar(this);
    }

    /// <summary>Fills the button with the danger colour. The words get their colour themselves: the app-wide TextBlock
    /// style would otherwise paint a plain string in the colour of body text.</summary>
    internal static void PaintDanger(Button button, string caption, Brush fill, Brush text)
    {
        button.Background = button.BorderBrush = fill;
        button.Foreground = text;
        button.Content = new TextBlock { Text = caption, Foreground = text };
        System.Windows.Automation.AutomationProperties.SetName(button, caption);
    }

    // Segoe MDL2 Assets glyph code-point + theme brush key per icon (0 = no icon column).
    private static (int, string) IconGlyph(MessageBoxImage icon) => icon switch
    {
        MessageBoxImage.Warning => (0xE7BA, "WarnFg"),        // Warning
        MessageBoxImage.Error => (0xEA39, "FailFg"),          // ErrorBadge
        MessageBoxImage.Question => (0xE9CE, "Accent"),       // Unknown
        MessageBoxImage.Information => (0xE946, "Accent"),    // Info
        _ => (0, "TextPrimary"),
    };

    private static Brush Brush(string key) => Application.Current.TryFindResource(key) as Brush ?? Brushes.Gray;
}
