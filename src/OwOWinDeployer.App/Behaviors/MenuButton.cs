using System.Windows;
using System.Windows.Controls;
using System.Windows.Controls.Primitives;

namespace OwOWinDeployer.App.Behaviors;

/// <summary>A button that opens its context menu below itself on a left click. The menu gets the DataContext of the
/// button; commands of the page are reached through the Tag of the button (PlacementTarget.Tag).</summary>
public static class MenuButton
{
    public static readonly DependencyProperty IsOnProperty = DependencyProperty.RegisterAttached(
        "IsOn", typeof(bool), typeof(MenuButton), new PropertyMetadata(false, OnChanged));
    public static void SetIsOn(DependencyObject d, bool value) => d.SetValue(IsOnProperty, value);
    public static bool GetIsOn(DependencyObject d) => (bool)d.GetValue(IsOnProperty);

    private static void OnChanged(DependencyObject d, DependencyPropertyChangedEventArgs e)
    {
        if (d is not Button button) return;
        button.Click -= Open;
        if ((bool)e.NewValue) button.Click += Open;
    }

    /// <summary>In the Clear look the menu has a transparent margin for its shadow, which must not count (device pixels).</summary>
    private static double ShadowAtRight(ContextMenu menu)
        => (menu.Template?.LoadContent() as FrameworkElement)?.Margin.Right * System.Windows.Media.VisualTreeHelper.GetDpi(menu).DpiScaleX ?? 0;

    private static void Open(object sender, RoutedEventArgs e)
    {
        if (sender is not Button { ContextMenu: { } menu } button) return;
        menu.DataContext = button.DataContext;
        menu.PlacementTarget = button;
        // At the right side of the window the menu ends where the button ends, instead of reaching out of the window.
        var window = Window.GetWindow(button);
        var atRight = window != null && button.TranslatePoint(new Point(button.ActualWidth / 2, 0), window).X > window.ActualWidth * 0.6;
        menu.Placement = atRight ? PlacementMode.Custom : PlacementMode.Bottom;
        menu.CustomPopupPlacementCallback = (popup, target, _) => [new(new Point(target.Width - popup.Width + ShadowAtRight(menu), target.Height), PopupPrimaryAxis.Horizontal)];
        menu.IsOpen = true;
    }
}
