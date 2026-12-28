using System.Windows;
using System.Windows.Automation;
using System.Windows.Controls;
using System.Windows.Controls.Primitives;
using System.Windows.Input;

namespace OwOWinDeployer.App.Views.Common;

/// <summary>
/// The small question mark beside a hard word: one sentence that explains it, on hover, on a click or tap, and with the
/// keyboard. Escape or leaving it closes it. What can lose data stays written on the page; it does not belong in here.
/// </summary>
public sealed class HelpTip : Button
{
    public static readonly DependencyProperty TextProperty = DependencyProperty.Register(nameof(Text), typeof(string), typeof(HelpTip),
        new PropertyMetadata("", (d, e) => ((HelpTip)d).Tell((string?)e.NewValue ?? "")));

    private readonly ToolTip _tip = new() { Placement = PlacementMode.Top, StaysOpen = true };
    private readonly TextBlock _words = new() { TextWrapping = TextWrapping.Wrap, MaxWidth = 280, FontSize = 12 };

    public string Text { get => (string)GetValue(TextProperty); set => SetValue(TextProperty, value); }

    public HelpTip()
    {
        SetResourceReference(StyleProperty, "HelpTipButton");
        _tip.Content = _words;
        _tip.PlacementTarget = this;
        ToolTip = _tip;
        ToolTipService.SetInitialShowDelay(this, 150);
        ToolTipService.SetPlacement(this, PlacementMode.Top);
        ToolTipService.SetShowDuration(this, 60_000);
        LostKeyboardFocus += (_, _) => _tip.IsOpen = false;
        MouseLeave += (_, _) => _tip.IsOpen = false;
        Unloaded += (_, _) => _tip.IsOpen = false;
    }

    protected override void OnClick()
    {
        base.OnClick();
        _tip.IsOpen = !_tip.IsOpen || IsMouseOver;
    }

    protected override void OnPreviewKeyDown(KeyEventArgs e)
    {
        if (e.Key == Key.Escape && _tip.IsOpen) { _tip.IsOpen = false; e.Handled = true; }
        base.OnPreviewKeyDown(e);
    }

    private void Tell(string text)
    {
        _words.Text = text;
        AutomationProperties.SetName(this, text);
    }
}
