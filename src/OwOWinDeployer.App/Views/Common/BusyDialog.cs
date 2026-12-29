using System.Windows;
using System.Windows.Automation;
using System.Windows.Controls;
using System.Windows.Documents;
using System.Windows.Media;
using System.Windows.Media.Effects;
using OwOWinDeployer.Core.I18n;

namespace OwOWinDeployer.App.Views.Common;

/// <summary>A small modal, non-closable "please wait" dialog (themed, no title-bar close button, Alt+F4
/// blocked). Use <see cref="RunAsync{T}"/> to run a background operation while it's shown — it opens,
/// runs the work off the UI thread, then closes itself.</summary>
public sealed class BusyDialog : Window
{
    private bool _allowClose;

    private BusyDialog(string title, string message)
    {
        Title = title;
        Width = 488;                        // 440 card + 24 horizontal shadow margin on each side
        SizeToContent = SizeToContent.Height;
        WindowStartupLocation = WindowStartupLocation.CenterOwner;
        ResizeMode = ResizeMode.NoResize;
        WindowStyle = WindowStyle.None;     // no chrome → no close button
        AllowsTransparency = true;
        ShowInTaskbar = false;
        Background = Brushes.Transparent;

        // Block every close path (Alt+F4 / programmatic) until the work is done.
        Closing += (_, e) => { if (!_allowClose) e.Cancel = true; };

        var radius = Skin.Radius(10);
        // Separate shadow layer so text inside the card is never blurred by the effect.
        var root = new Grid { Margin = new Thickness(24, 16, 24, 32) };
        root.Children.Add(new Border
        {
            Background = Brush("CardBg"),
            CornerRadius = radius,
            Effect = new DropShadowEffect
            {
                BlurRadius = 24,
                ShadowDepth = 6,
                Direction = 270,
                Opacity = ThemeManager.IsDark ? 0.45 : 0.22,
                Color = Color.FromRgb(0x14, 0x1E, 0x3C),
            },
        });

        var card = new Border
        {
            Background = Brush("CardBg"),
            BorderBrush = Brush("BorderStrong"),
            BorderThickness = new Thickness(1),
            CornerRadius = radius,
            Padding = new Thickness(22, 20, 22, 20),
        };
        var stack = new StackPanel();

        stack.Children.Add(new TextBlock
        {
            Text = title, FontSize = 15, FontWeight = FontWeights.SemiBold,
            Foreground = Brush("TextPrimary"),
        });
        stack.Children.Add(new TextBlock
        {
            Text = message, FontSize = 13, TextWrapping = TextWrapping.Wrap,
            Foreground = Brush("TextSecondary"), Margin = new Thickness(0, 8, 0, 0),
        });
        var bar = new ProgressBar
        {
            IsIndeterminate = true, Height = 6, Margin = new Thickness(0, 16, 0, 0),
            Background = Brush("TrackBg"), Foreground = Brush("Accent"), BorderThickness = new Thickness(0),
        };
        AutomationProperties.SetName(bar, title);
        stack.Children.Add(bar);
        stack.Children.Add(new TextBlock
        {
            Text = Localizer.T("dialog.busy.warning"), FontSize = 12,
            Foreground = Brush("WarnFg"), Margin = new Thickness(0, 12, 0, 0), TextWrapping = TextWrapping.Wrap,
        });

        card.Child = stack;
        root.Children.Add(card);
        Content = root;
    }

    /// <summary>Show the dialog, run <paramref name="work"/> off the UI thread, then auto-close. Returns the
    /// work's result; re-throws if it failed.</summary>
    public static async Task<T> RunAsync<T>(string title, string message, Func<Task<T>> work)
    {
        var dlg = new BusyDialog(title, message);

        T result = default!;
        System.Exception? error = null;
        dlg.Loaded += async (_, _) =>
        {
            try { result = await work(); }
            catch (System.Exception ex) { error = ex; }
            finally { dlg._allowClose = true; dlg.Close(); }
        };
        ModalWindow.Prepare(dlg);
        AdornerLayer? host = null;
        ScrimAdorner? scrim = null;
        if (dlg.Owner?.Content is UIElement content && AdornerLayer.GetAdornerLayer(content) is { } layer)
        {
            host = layer;
            scrim = new ScrimAdorner(content, Brush("Scrim"));
            host.Add(scrim);
        }
        try { dlg.ShowDialog(); }
        finally { if (host != null && scrim != null) host.Remove(scrim); }
        if (error != null) throw error;
        return result;
    }

    private sealed class ScrimAdorner(UIElement adorned, Brush fill) : Adorner(adorned)
    {
        protected override void OnRender(DrawingContext dc)
            => dc.DrawRectangle(fill, null, new Rect(AdornedElement.RenderSize));
    }

    private static Brush Brush(string key) => Application.Current.TryFindResource(key) as Brush ?? Brushes.Gray;
}
