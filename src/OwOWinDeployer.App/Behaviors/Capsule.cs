using System.Windows;
using System.Windows.Controls;

namespace OwOWinDeployer.App.Behaviors;

/// <summary>Rounds a Border to half its height, up to <see cref="Max"/>. A radius that is simply too large does not do
/// this in WPF: it scales the corners and draws an ellipse.</summary>
public static class Capsule
{
    private const double Max = 20;

    public static readonly DependencyProperty IsOnProperty = DependencyProperty.RegisterAttached(
        "IsOn", typeof(bool), typeof(Capsule), new PropertyMetadata(false, OnChanged));
    public static void SetIsOn(DependencyObject d, bool value) => d.SetValue(IsOnProperty, value);
    public static bool GetIsOn(DependencyObject d) => (bool)d.GetValue(IsOnProperty);

    private static void OnChanged(DependencyObject d, DependencyPropertyChangedEventArgs e)
    {
        if (d is not Border border) return;
        border.SizeChanged -= Round;
        if ((bool)e.NewValue) border.SizeChanged += Round;
    }

    private static void Round(object sender, SizeChangedEventArgs e)
        => ((Border)sender).CornerRadius = new CornerRadius(Math.Min(Max, Math.Min(e.NewSize.Height, e.NewSize.Width) / 2));
}
