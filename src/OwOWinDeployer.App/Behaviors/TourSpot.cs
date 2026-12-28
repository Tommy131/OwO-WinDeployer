using System.Windows;

namespace OwOWinDeployer.App.Behaviors;

/// <summary>Marks what a step of the tour is about; the key is the one of its text. Without a mark the step points at the page in the side bar.</summary>
public static class TourSpot
{
    public static readonly DependencyProperty KeyProperty = DependencyProperty.RegisterAttached("Key", typeof(string), typeof(TourSpot), new PropertyMetadata(null));
    public static void SetKey(DependencyObject d, string? value) => d.SetValue(KeyProperty, value);
    public static string? GetKey(DependencyObject d) => (string?)d.GetValue(KeyProperty);
}
