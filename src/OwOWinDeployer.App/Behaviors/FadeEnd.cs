using System.Windows;
using System.Windows.Controls;
using System.Windows.Media;

namespace OwOWinDeployer.App.Behaviors;

/// <summary>Lets the lower end of a ScrollViewer fade while there is more below it, so that a row cut in half does not
/// look like a mistake.</summary>
public static class FadeEnd
{
    private const double Length = 32;

    public static readonly DependencyProperty IsOnProperty = DependencyProperty.RegisterAttached(
        "IsOn", typeof(bool), typeof(FadeEnd), new PropertyMetadata(false, OnChanged));
    public static void SetIsOn(DependencyObject d, bool value) => d.SetValue(IsOnProperty, value);
    public static bool GetIsOn(DependencyObject d) => (bool)d.GetValue(IsOnProperty);

    private static void OnChanged(DependencyObject d, DependencyPropertyChangedEventArgs e)
    {
        if (d is not ScrollViewer viewer) return;
        viewer.ScrollChanged -= Update;
        if ((bool)e.NewValue) viewer.ScrollChanged += Update;
    }

    private static void Update(object sender, ScrollChangedEventArgs e)
    {
        var viewer = (ScrollViewer)sender;
        if (!ReferenceEquals(e.OriginalSource, viewer)) return;
        var height = viewer.ActualHeight;
        viewer.OpacityMask = viewer.VerticalOffset >= viewer.ScrollableHeight - 1 || height <= Length * 2 ? null
            : new LinearGradientBrush(new GradientStopCollection { new(Colors.Black, 0), new(Colors.Black, 1 - Length / height), new(Colors.Transparent, 1) }, new Point(0, 0), new Point(0, height))
              { MappingMode = BrushMappingMode.Absolute };
    }
}
