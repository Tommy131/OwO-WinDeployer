using System.Windows;

namespace OwOWinDeployer.App.Behaviors;

/// <summary>A button that is often disabled and should then fade instead of turning into a grey block, such as "forward"
/// in the side bar. Read by the button template of the classic look; the clear look fades every disabled button.</summary>
public static class Quiet
{
    public static readonly DependencyProperty WhenDisabledProperty = DependencyProperty.RegisterAttached(
        "WhenDisabled", typeof(bool), typeof(Quiet), new PropertyMetadata(false));
    public static void SetWhenDisabled(DependencyObject d, bool value) => d.SetValue(WhenDisabledProperty, value);
    public static bool GetWhenDisabled(DependencyObject d) => (bool)d.GetValue(WhenDisabledProperty);
}
