using System.Windows;
using System.Windows.Controls;

namespace OwOWinDeployer.App.Behaviors;

/// <summary>Attached behavior: a read-only console <see cref="TextBox"/> that keeps scrolling to the end as new
/// output lines are appended. Set <c>b:AutoScroll.ToEnd="True"</c> on the TextBox.</summary>
public static class AutoScroll
{
    public static readonly DependencyProperty ToEndProperty = DependencyProperty.RegisterAttached(
        "ToEnd", typeof(bool), typeof(AutoScroll), new PropertyMetadata(false, OnChanged));

    public static void SetToEnd(DependencyObject o, bool value) => o.SetValue(ToEndProperty, value);
    public static bool GetToEnd(DependencyObject o) => (bool)o.GetValue(ToEndProperty);

    private static void OnChanged(DependencyObject d, DependencyPropertyChangedEventArgs e)
    {
        if (d is not TextBox tb) return;
        if ((bool)e.NewValue) tb.TextChanged += OnTextChanged;
        else tb.TextChanged -= OnTextChanged;
    }

    private static void OnTextChanged(object sender, TextChangedEventArgs e)
    {
        if (sender is TextBox tb) tb.ScrollToEnd();
    }
}
