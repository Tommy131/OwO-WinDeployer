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

    /// <summary>The radius a small label asks for. It gets less when that is more than half its height; use this in place
    /// of CornerRadius where the skins ask for more than the label is high.</summary>
    public static readonly DependencyProperty UpToProperty = DependencyProperty.RegisterAttached(
        "UpTo", typeof(CornerRadius), typeof(Capsule), new PropertyMetadata(default(CornerRadius), OnUpTo));
    public static void SetUpTo(DependencyObject d, CornerRadius value) => d.SetValue(UpToProperty, value);
    public static CornerRadius GetUpTo(DependencyObject d) => (CornerRadius)d.GetValue(UpToProperty);

    private static void OnUpTo(DependencyObject d, DependencyPropertyChangedEventArgs e)
    {
        if (d is not Border border) return;
        border.SizeChanged -= Fit;
        border.SizeChanged += Fit;
        Fit(border);
    }

    private static void Fit(object sender, SizeChangedEventArgs e) => Fit((Border)sender);

    private static void Fit(Border border)
        => border.CornerRadius = new CornerRadius(Math.Min(GetUpTo(border).TopLeft, Math.Min(border.ActualHeight, border.ActualWidth) / 2));

    private static void OnChanged(DependencyObject d, DependencyPropertyChangedEventArgs e)
    {
        if (d is not Border border) return;
        border.SizeChanged -= Round;
        if ((bool)e.NewValue) border.SizeChanged += Round;
    }

    private static void Round(object sender, SizeChangedEventArgs e)
        => ((Border)sender).CornerRadius = new CornerRadius(Math.Min(Max, Math.Min(e.NewSize.Height, e.NewSize.Width) / 2));
}
