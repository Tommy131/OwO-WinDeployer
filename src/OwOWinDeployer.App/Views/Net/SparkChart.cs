using System.Windows;
using System.Windows.Media;

namespace OwOWinDeployer.App.Views.Net;

/// <summary>A tiny, axis-less area+line sparkline for the perf-test throughput charts: Y starts at 0, auto-scales to
/// the data's max, curves smoothly with a fading area fill under the line — the WPF equivalent of the reference's
/// fl_chart cards. Data is a <see cref="double"/>[] pushed once per second; the control redraws on change.</summary>
public sealed class SparkChart : FrameworkElement
{
    public static readonly DependencyProperty SeriesProperty = DependencyProperty.Register(
        nameof(Series), typeof(double[]), typeof(SparkChart),
        new FrameworkPropertyMetadata(Array.Empty<double>(), FrameworkPropertyMetadataOptions.AffectsRender));

    public static readonly DependencyProperty StrokeProperty = DependencyProperty.Register(
        nameof(Stroke), typeof(SolidColorBrush), typeof(SparkChart),
        new FrameworkPropertyMetadata(Brushes.Gray, FrameworkPropertyMetadataOptions.AffectsRender, OnStrokeChanged));

    public double[] Series { get => (double[])GetValue(SeriesProperty); set => SetValue(SeriesProperty, value); }
    public SolidColorBrush Stroke { get => (SolidColorBrush)GetValue(StrokeProperty); set => SetValue(StrokeProperty, value); }

    private Pen _pen;
    private LinearGradientBrush _fill;

    public SparkChart()
    {
        IsHitTestVisible = false;
        (_pen, _fill) = BuildBrushes(Stroke.Color);
    }

    private static void OnStrokeChanged(DependencyObject d, DependencyPropertyChangedEventArgs e)
    {
        var c = (SparkChart)d;
        (c._pen, c._fill) = BuildBrushes(((SolidColorBrush?)e.NewValue ?? Brushes.Gray).Color);
    }

    private static (Pen, LinearGradientBrush) BuildBrushes(Color c)
    {
        var stroke = new SolidColorBrush(c); stroke.Freeze();
        var pen = new Pen(stroke, 2.4) { StartLineCap = PenLineCap.Round, EndLineCap = PenLineCap.Round, LineJoin = PenLineJoin.Round };
        pen.Freeze();
        var fill = new LinearGradientBrush { StartPoint = new Point(0, 0), EndPoint = new Point(0, 1) };
        fill.GradientStops.Add(new GradientStop(Color.FromArgb(0x33, c.R, c.G, c.B), 0));
        fill.GradientStops.Add(new GradientStop(Color.FromArgb(0x00, c.R, c.G, c.B), 1));
        fill.Freeze();
        return (pen, fill);
    }

    protected override void OnRender(DrawingContext dc)
    {
        double w = ActualWidth, h = ActualHeight;
        if (w < 4 || h < 4) return;
        var s = Series;
        if (s == null || s.Length < 2) return;

        double max = 0;
        foreach (var v in s) if (v > max) max = v;
        if (max <= 0) max = 1;   // flat line along the bottom when idle

        double Dx(int i) => s.Length == 1 ? 0 : i / (double)(s.Length - 1) * w;
        double Dy(double v) => h - Math.Clamp(v / max, 0, 1) * (h - 3) - 1;

        // Area (closed to the bottom) + the line on top.
        var area = new StreamGeometry();
        using (var ctx = area.Open())
        {
            ctx.BeginFigure(new Point(0, h), true, true);
            ctx.LineTo(new Point(0, Dy(s[0])), true, false);
            for (int i = 1; i < s.Length; i++) ctx.LineTo(new Point(Dx(i), Dy(s[i])), true, false);
            ctx.LineTo(new Point(w, h), true, false);
        }
        area.Freeze();
        dc.DrawGeometry(_fill, null, area);

        var line = new StreamGeometry();
        using (var ctx = line.Open())
        {
            ctx.BeginFigure(new Point(0, Dy(s[0])), false, false);
            for (int i = 1; i < s.Length; i++) ctx.LineTo(new Point(Dx(i), Dy(s[i])), true, false);
        }
        line.Freeze();
        dc.DrawGeometry(null, _pen, line);
    }
}
