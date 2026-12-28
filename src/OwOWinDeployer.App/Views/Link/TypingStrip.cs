using System.Runtime.InteropServices;
using System.Windows;
using System.Windows.Automation;
using System.Windows.Controls;
using System.Windows.Media;
using OwOWinDeployer.App.Views.Pet;
using OwOWinDeployer.Core.I18n;

namespace OwOWinDeployer.App.Views.Link;

internal sealed class TypingStrip : IDisposable
{
    private readonly Window _indicator, _bubble, _copyWindow;
    private readonly Button _status;
    private readonly TextBlock _notice = new() { TextWrapping = TextWrapping.Wrap, MaxWidth = 280, Margin = new(6, 3, 6, 3) };
    private readonly TextBlock _title = new() { FontWeight = FontWeights.SemiBold, TextWrapping = TextWrapping.Wrap };
    private readonly TextBlock _text = new() { TextWrapping = TextWrapping.Wrap };
    private readonly ScrollViewer _scroll;
    private string? _visible;

    public TypingStrip(Action pause)
    {
        _status = new Button { Padding = new(8, 3, 8, 3) };
        _status.SetResourceReference(FrameworkElement.StyleProperty, "MiniButton");
        _status.Click += (_, _) => pause();
        var indicator = new StackPanel();
        indicator.Children.Add(_status);
        indicator.Children.Add(_notice);
        // Windows makes no window lower than its limit, so the card must not grow with it.
        var indicatorCard = new Border { Child = indicator, VerticalAlignment = VerticalAlignment.Bottom, HorizontalAlignment = HorizontalAlignment.Right };
        indicatorCard.SetResourceReference(FrameworkElement.StyleProperty, "Card");
        _indicator = Make(indicatorCard, false);
        _scroll = new ScrollViewer { Content = _text, Focusable = false, VerticalScrollBarVisibility = ScrollBarVisibility.Hidden };
        var body = new StackPanel();
        body.Children.Add(_title);
        body.Children.Add(_scroll);
        var card = new Border { Child = body, Padding = new(10), Width = 300 };
        card.SetResourceReference(FrameworkElement.StyleProperty, "Card");
        _bubble = Make(card, true);
        AutomationProperties.SetLiveSetting(_title, AutomationLiveSetting.Polite);
        var copy = new Button { Padding = new(8, 3, 8, 3) };
        copy.SetResourceReference(FrameworkElement.StyleProperty, "MiniButton");
        copy.SetResourceReference(ContentControl.ContentProperty, "S.typingShare.copy");
        copy.Click += (_, _) =>
        {
            if (_visible == null) return;
            Copy(_visible);
        };
        _copyWindow = Make(copy, false);
    }

    internal static void Copy(string text)
    {
        try
        {
            var data = new DataObject(DataFormats.UnicodeText, text);
            data.SetData(ClipboardMonitor.LocalOnlyFormat, new System.IO.MemoryStream([0, 0, 0, 0]));
            Clipboard.SetDataObject(data, true);
        }
        catch (ExternalException) { }
    }

    private static Window Make(UIElement content, bool clickThrough)
    {
        var window = new Window
        {
            Content = content, WindowStyle = WindowStyle.None, ShowActivated = false,
            ShowInTaskbar = false, Topmost = true, AllowsTransparency = true,
            Background = Brushes.Transparent, SizeToContent = SizeToContent.WidthAndHeight,
            ResizeMode = ResizeMode.NoResize,
        };
        window.SetResourceReference(Control.ForegroundProperty, "TextPrimary");
        window.SourceInitialized += (_, _) => DesktopWindow.KeepInBackground(window, clickThrough);
        return window;
    }

    public bool SignVisible => _indicator.IsVisible;

    public void Render(string? status, string? notice, string title, string? text, int size, double opacity,
        KeyWidgetWindow? pet, IReadOnlyList<DesktopMonitor> monitors)
    {
        var withPet = pet?.IsVisible == true;
        var anchor = withPet ? DesktopWindow.Bounds(pet!) : Rect.Empty;
        var monitor = monitors.FirstOrDefault(m => withPet && m.Bounds.Contains(anchor.TopLeft))
            ?? monitors.FirstOrDefault(m => m.IsMain) ?? monitors.FirstOrDefault();
        if (monitor == null) { HideAll(); return; }
        var ground = monitor.Work;
        var scale = monitor.Scale;
        var right = withPet ? anchor.Right : ground.Right - 16 * scale;
        var bottom = withPet ? anchor.Top : ground.Bottom - 16 * scale;
        if (status != null)
        {
            _status.Content = Localizer.T(status);
            _notice.Text = notice ?? "";
            _notice.Visibility = notice == null ? Visibility.Collapsed : Visibility.Visible;
            AutomationProperties.SetHelpText(_status, notice ?? "");
            Place(_indicator, right, bottom, ground);
            bottom = DesktopWindow.Bounds(_indicator).Top - 5 * scale;
        }
        else _indicator.Hide();
        if (text == null) { ClearText(); return; }
        _title.Text = title;
        _bubble.Opacity = SystemParameters.ClientAreaAnimation ? opacity : 1;
        _text.FontSize = size switch { 0 => 12, 2 => 20, _ => 15 };
        _text.LineHeight = Math.Ceiling(_text.FontSize * 1.4);
        _text.LineStackingStrategy = LineStackingStrategy.BlockLineHeight;
        _scroll.Height = _text.LineHeight * 3;
        if (_visible != text)
        {
            _visible = text;
            _text.Text = string.Join("\n", text.Replace("\r\n", "\n").Replace('\r', '\n').Split('\n').TakeLast(3));
            _scroll.UpdateLayout();
            _scroll.ScrollToBottom();
        }
        Place(_bubble, right, bottom, ground);
        var bounds = DesktopWindow.Bounds(_bubble);
        if (UserPresence.Pointer is { } cursor && (bounds.Contains(cursor)
            || _copyWindow.IsVisible && DesktopWindow.Bounds(_copyWindow).Contains(cursor)))
            Place(_copyWindow, bounds.Right, bounds.Top + 30 * scale, ground);
        else _copyWindow.Hide();
    }

    private static void Place(Window window, double right, double bottom, Rect ground)
    {
        if (!window.IsVisible) window.Show();
        var area = DesktopWindow.Bounds(window);
        var x = Math.Max(ground.Left, Math.Min(right, ground.Right) - area.Width);
        var y = Math.Max(ground.Top, Math.Min(bottom, ground.Bottom) - area.Height);
        DesktopWindow.MoveTo(window, new(x, y));
    }

    public void ClearText()
    {
        _visible = null;
        _text.Text = "";
        _title.Text = "";
        _bubble.Hide();
        _copyWindow.Hide();
    }

    public void HideAll() { _indicator.Hide(); ClearText(); }
    public void Dispose() { ClearText(); _indicator.Close(); _bubble.Close(); _copyWindow.Close(); }
}
