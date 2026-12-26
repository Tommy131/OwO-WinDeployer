using System.Globalization;
using System.Windows;
using System.Windows.Automation;
using System.Windows.Controls;
using System.Windows.Media;

namespace OwOWinDeployer.App.Behaviors;

/// <summary>One line that ends in a path (alone or behind a few words). When it does not fit, the middle gives
/// way and the file name stays; the tooltip has the whole text. A control around a <see cref="TextBlock"/>, because
/// that seals its measuring; font and colour are inherited by it.</summary>
public sealed class PathTextBlock : Control
{
    public static readonly DependencyProperty PathProperty = DependencyProperty.Register(nameof(Path), typeof(string), typeof(PathTextBlock),
        new FrameworkPropertyMetadata("", FrameworkPropertyMetadataOptions.AffectsMeasure, OnPathChanged));

    private readonly TextBlock _line = new();

    public PathTextBlock()
    {
        Focusable = false;
        IsTabStop = false;
        AddVisualChild(_line);
        AddLogicalChild(_line);
    }

    public string? Path
    {
        get => (string?)GetValue(PathProperty);
        set => SetValue(PathProperty, value);
    }

    protected override int VisualChildrenCount => 1;
    protected override Visual GetVisualChild(int index) => _line;

    private static void OnPathChanged(DependencyObject d, DependencyPropertyChangedEventArgs e)
    {
        var block = (PathTextBlock)d;
        var path = e.NewValue as string ?? "";
        block.ToolTip = path.Length > 0 ? path : null;
        AutomationProperties.SetName(block._line, path);
    }

    protected override Size MeasureOverride(Size constraint)
    {
        var path = Path ?? "";
        var shown = double.IsInfinity(constraint.Width) ? path : Shorten(path, s => WidthOf(s) <= constraint.Width);
        if (_line.Text != shown) _line.Text = shown;
        _line.Measure(constraint);
        return _line.DesiredSize;
    }

    protected override Size ArrangeOverride(Size arrangeBounds)
    {
        _line.Arrange(new Rect(arrangeBounds));
        return arrangeBounds;
    }

    private double WidthOf(string text)
        => new FormattedText(text, CultureInfo.CurrentUICulture, FlowDirection, new Typeface(FontFamily, FontStyle, FontWeight, FontStretch),
            FontSize, Brushes.Black, VisualTreeHelper.GetDpi(this).PixelsPerDip).WidthIncludingTrailingWhitespace;

    /// <summary>The longest form of <paramref name="text"/> that fits: the start, "…" and the file name; if even
    /// the name is too long, "…" and its end.</summary>
    internal static string Shorten(string text, Func<string, bool> fits)
    {
        if (fits(text)) return text;
        var cut = text.TrimEnd('\\', '/').LastIndexOfAny(['\\', '/']);
        if (cut > 0 && fits("…" + text[cut..]))
            return text[..Longest(cut, n => fits(text[..n] + "…" + text[cut..]))] + "…" + text[cut..];
        var kept = Longest(text.Length - 1, n => fits("…" + text[^n..]));
        return "…" + text[(text.Length - kept)..];
    }

    /// <summary>The largest n from 0 to <paramref name="max"/> that still passes.</summary>
    private static int Longest(int max, Func<int, bool> passes)
    {
        int low = 0, high = max;
        while (low < high)
        {
            var middle = (low + high + 1) / 2;
            if (passes(middle)) low = middle;
            else high = middle - 1;
        }
        return low;
    }
}
