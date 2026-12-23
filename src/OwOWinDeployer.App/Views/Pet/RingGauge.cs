using System.Windows;
using System.Windows.Media;
using System.Windows.Media.Animation;

namespace OwOWinDeployer.App.Views.Pet;

/// <summary>A value from 0 to 100 as a ring that closes. Used in the template of a progress bar, which tells it to screen readers.</summary>
public sealed class RingGauge : FrameworkElement
{
    private static FrameworkPropertyMetadata Redraws(object? value) => new(value, FrameworkPropertyMetadataOptions.AffectsRender);
    public static readonly DependencyProperty ValueProperty = DependencyProperty.Register(nameof(Value), typeof(double), typeof(RingGauge), new PropertyMetadata(0.0, (d, e) => ((RingGauge)d).MoveTo((double)e.NewValue)));
    private static readonly DependencyProperty ShownProperty = DependencyProperty.Register("Shown", typeof(double), typeof(RingGauge), Redraws(0.0));
    public static readonly DependencyProperty FillProperty = DependencyProperty.Register(nameof(Fill), typeof(Brush), typeof(RingGauge), Redraws(null));
    public static readonly DependencyProperty TrackProperty = DependencyProperty.Register(nameof(Track), typeof(Brush), typeof(RingGauge), Redraws(null));
    public static readonly DependencyProperty ThicknessProperty = DependencyProperty.Register(nameof(Thickness), typeof(double), typeof(RingGauge), Redraws(7.0));

    public double Value { get => (double)GetValue(ValueProperty); set => SetValue(ValueProperty, value); }
    public Brush? Fill { get => (Brush?)GetValue(FillProperty); set => SetValue(FillProperty, value); }
    public Brush? Track { get => (Brush?)GetValue(TrackProperty); set => SetValue(TrackProperty, value); }
    public double Thickness { get => (double)GetValue(ThicknessProperty); set => SetValue(ThicknessProperty, value); }

    private void MoveTo(double value)
    {
        if (!SystemParameters.ClientAreaAnimation || !IsLoaded) { BeginAnimation(ShownProperty, null); SetValue(ShownProperty, value); return; }
        BeginAnimation(ShownProperty, new DoubleAnimation(value, TimeSpan.FromMilliseconds(450)) { EasingFunction = new CubicEase { EasingMode = EasingMode.EaseOut } });
    }

    protected override void OnRender(DrawingContext drawing)
    {
        var radius = (Math.Min(ActualWidth, ActualHeight) - Thickness) / 2;
        if (radius <= 0) return;
        var middle = new Point(ActualWidth / 2, ActualHeight / 2);
        drawing.DrawEllipse(null, new Pen(Track, Thickness), middle, radius, radius);
        var share = Math.Clamp((double)GetValue(ShownProperty) / 100, 0, 1);
        if (share <= 0) return;
        var pen = new Pen(Fill, Thickness) { StartLineCap = PenLineCap.Round, EndLineCap = PenLineCap.Round };
        if (share > 0.995) { drawing.DrawEllipse(null, pen, middle, radius, radius); return; }
        var angle = 2 * Math.PI * share;
        var arc = new StreamGeometry();
        using (var c = arc.Open())
        {
            c.BeginFigure(new Point(middle.X, middle.Y - radius), false, false);
            c.ArcTo(new Point(middle.X + radius * Math.Sin(angle), middle.Y - radius * Math.Cos(angle)), new Size(radius, radius), 0, share > 0.5, SweepDirection.Clockwise, true, false);
        }
        drawing.DrawGeometry(null, pen, arc);
    }
}
