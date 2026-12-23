using System.ComponentModel;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Media;
using System.Windows.Media.Animation;

namespace OwOWinDeployer.App.Behaviors;

/// <summary>Lets the content of a ContentControl rise into place when it changes. Off in the classic look, and when
/// Windows is set to show no animations.</summary>
public static class PageMotion
{
    public static readonly DependencyProperty IsOnProperty = DependencyProperty.RegisterAttached(
        "IsOn", typeof(bool), typeof(PageMotion), new PropertyMetadata(false));
    public static void SetIsOn(DependencyObject d, bool value) => d.SetValue(IsOnProperty, value);
    public static bool GetIsOn(DependencyObject d) => (bool)d.GetValue(IsOnProperty);

    public static void Watch(ContentControl host)
    {
        var shift = new TranslateTransform();
        host.RenderTransform = shift;
        DependencyPropertyDescriptor.FromProperty(ContentControl.ContentProperty, typeof(ContentControl)).AddValueChanged(host, (_, _) =>
        {
            if (!GetIsOn(host) || !host.IsLoaded || !SystemParameters.ClientAreaAnimation) return;
            var ease = new CubicEase { EasingMode = EasingMode.EaseOut };
            // Stop, not HoldEnd: text on a layer that is still animated stays blurred.
            host.BeginAnimation(UIElement.OpacityProperty, new DoubleAnimation(0, 1, TimeSpan.FromMilliseconds(160)) { FillBehavior = FillBehavior.Stop });
            shift.BeginAnimation(TranslateTransform.YProperty, new DoubleAnimation(10, 0, TimeSpan.FromMilliseconds(220)) { EasingFunction = ease, FillBehavior = FillBehavior.Stop });
        });
    }
}
