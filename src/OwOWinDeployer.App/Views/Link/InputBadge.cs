using System.Windows;
using System.Windows.Automation;
using System.Windows.Controls;
using System.Windows.Media;
using System.Windows.Threading;
using OwOWinDeployer.App.Services.Link.Input;
using OwOWinDeployer.Core.I18n;

namespace OwOWinDeployer.App.Views.Link;

internal sealed class InputBadge : IDisposable
{
    private readonly DispatcherTimer _timer = new() { Interval = TimeSpan.FromSeconds(3) };
    private InputStatus _status = new(InputRole.Local, "", null);
    private Window? _window;
    private TextBlock? _label;

    public InputBadge()
    {
        _timer.Tick += (_, _) =>
        {
            _timer.Stop();
            if (_status.Role == InputRole.Local) _window?.Hide();
            else if (_label != null) _label.FontSize = 12;
        };
        Localizer.CultureChanged += CultureChanged;
    }

    public static string Text(InputStatus status) => status.Message is { } message ? Localizer.T(message)
        : status.Role == InputRole.Local ? ""
        : Localizer.Format(status.Role == InputRole.Sending ? "input.sending" : "input.receiving",
            status.Peer.Length == 0 ? Localizer.T("devices.unnamed") : status.Peer);

    public void Update(InputStatus status)
    {
        _status = status;
        _timer.Stop();
        if (Text(status).Length == 0) { _window?.Hide(); return; }
        if (_window == null) CreateWindow();
        if (_label == null || _window == null) return;
        _label.FontSize = status.Role == InputRole.Receiving ? 16 : 12;
        _label.Text = Text(status);
        _window.Show();
        var area = DesktopWindow.WorkArea(_window);
        DesktopWindow.MoveMiddleTo(_window, new Point(area.Left + area.Width / 2, area.Top + 35 * DesktopWindow.ScaleOf(_window)));
        _timer.Start();
    }

    private void CreateWindow()
    {
        _label = new TextBlock { TextWrapping = TextWrapping.Wrap, MaxWidth = 440 };
        _label.SetResourceReference(TextBlock.ForegroundProperty, "TextPrimary");
        AutomationProperties.SetLiveSetting(_label, AutomationLiveSetting.Polite);
        var card = new Border { Child = _label, Padding = new Thickness(12, 6, 12, 6) };
        card.SetResourceReference(FrameworkElement.StyleProperty, "PopupCard");
        _window = new Window
        {
            Content = card, AllowsTransparency = true, Background = Brushes.Transparent, WindowStyle = WindowStyle.None,
            ResizeMode = ResizeMode.NoResize, ShowInTaskbar = false, ShowActivated = false,
            Topmost = true, SizeToContent = SizeToContent.WidthAndHeight, Focusable = false,
        };
        _window.SourceInitialized += (_, _) => DesktopWindow.KeepInBackground(_window, clickThrough: true);
    }

    private void CultureChanged()
    {
        if (_label is { } label) label.Dispatcher.BeginInvoke(() => label.Text = Text(_status));
    }

    public void Dispose()
    {
        Localizer.CultureChanged -= CultureChanged;
        _timer.Stop();
        _window?.Close();
        _window = null;
    }
}
