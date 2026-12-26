using System.Windows;
using System.Windows.Controls;
using System.Windows.Media;
using System.Windows.Shapes;
using System.Windows.Threading;

namespace OwOWinDeployer.App.Views.Pet;

/// <summary>What the pet says, above its head. Lives in a canvas and disappears after the time it takes to read.</summary>
public sealed class SpeechBubble : StackPanel
{
    private readonly TextBlock _words = new() { FontSize = 13, MaxWidth = 190, TextWrapping = TextWrapping.Wrap, TextAlignment = TextAlignment.Center };
    private readonly Path _tail = new() { Data = Geometry.Parse("M 0,0 L 7,10 L 14,0"), HorizontalAlignment = HorizontalAlignment.Left };
    private readonly DispatcherTimer _hush = new();

    public SpeechBubble()
    {
        IsHitTestVisible = false;
        Visibility = Visibility.Collapsed;
        var body = new Border { BorderThickness = new Thickness(1), CornerRadius = Skin.Radius(12), Padding = new Thickness(10, 6, 10, 6), Child = _words };
        body.SetResourceReference(Border.BackgroundProperty, "CardBg");
        body.SetResourceReference(Border.BorderBrushProperty, "BorderStrong");
        _words.SetResourceReference(TextBlock.ForegroundProperty, "TextPrimary");
        _tail.SetResourceReference(Shape.FillProperty, "CardBg");
        _tail.SetResourceReference(Shape.StrokeProperty, "BorderStrong");
        Children.Add(body);
        Children.Add(_tail);
        _hush.Tick += (_, _) => { Hush(); Finished?.Invoke(); };
    }

    /// <summary>The words were there long enough to be read; not raised when they were cut off.</summary>
    public event Action? Finished;

    /// <summary>The tail points at <paramref name="head"/>; the bubble stays between 0 and <paramref name="width"/>, and below <paramref name="top"/>.</summary>
    public void Say(string words, Point head, double width, double top = double.NegativeInfinity, double linger = 0)
    {
        if (words.Length == 0) return;
        _words.Text = words;
        Visibility = Visibility.Visible;
        _words.InvalidateMeasure();
        InvalidateMeasure();
        Measure(new Size(double.PositiveInfinity, double.PositiveInfinity));
        var x = Math.Clamp(head.X - DesiredSize.Width / 2, 0, Math.Max(0, width - DesiredSize.Width));
        Canvas.SetLeft(this, x);
        Canvas.SetTop(this, Math.Max(top, head.Y - DesiredSize.Height));
        _tail.Margin = new Thickness(Math.Clamp(head.X - x - 7, 12, Math.Max(12, DesiredSize.Width - 26)), -1, 0, 0);
        _hush.Stop();
        _hush.Interval = TimeSpan.FromMilliseconds(1800 + 60 * words.Length + 1000 * linger);
        _hush.Start();
    }

    public void Hush() { _hush.Stop(); Visibility = Visibility.Collapsed; }
}
