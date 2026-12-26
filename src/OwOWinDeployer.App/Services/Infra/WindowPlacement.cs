using System.Windows;

namespace OwOWinDeployer.App.Services.Infra;

/// <summary>The size and place of the main window as the user left it.</summary>
public static class WindowPlacement
{
    /// <summary>How much of the upper edge, in screen pixels, has to be on a screen to get hold of the window again.</summary>
    private const double Reach = 120;

    /// <summary>What can be taken over from a saved window: no size for one never saved, and no corner when its title bar
    /// would not be on any of the present screens (the window then opens in the middle).</summary>
    public static (Size? Size, Point? Corner) Fit(double? width, double? height, ScreenSpot? spot, Size smallest,
        IReadOnlyList<DesktopMonitor> monitors)
    {
        if (width is not > 0 || height is not > 0 || monitors.Count == 0) return (null, null);
        var home = spot == null ? null : monitors.FirstOrDefault(m =>
            spot.Y >= m.Work.Top - 8 && spot.Y < m.Work.Bottom - 40
            && spot.X < m.Work.Right - Reach && spot.X + width.Value * m.Scale > m.Work.Left + Reach);
        var on = home ?? monitors.FirstOrDefault(m => m.IsMain) ?? monitors[0];
        var size = new Size(
            Math.Max(smallest.Width, Math.Min(width.Value, Math.Min(WindowFrame.MostWidth, on.Work.Width / on.Scale))),
            Math.Max(smallest.Height, Math.Min(height.Value, on.Work.Height / on.Scale)));
        return (size, home == null ? null : new Point(spot!.X, spot.Y));
    }

    /// <summary>Call before the window is shown.</summary>
    public static void Restore(Window window)
    {
        var s = SettingsStore.Load();
        var (size, corner) = Fit(s.WindowWidth, s.WindowHeight, s.WindowSpot, new Size(window.MinWidth, window.MinHeight), DesktopWindow.Monitors());
        if (size is not { } fitted) return;
        (window.Width, window.Height) = (fitted.Width, fitted.Height);
        if (corner != null) window.WindowStartupLocation = WindowStartupLocation.Manual;
        var maximized = s.WindowMaximized;
        window.SourceInitialized += (_, _) =>
        {
            if (corner is { } at) DesktopWindow.Settle(window, at);
            if (maximized) window.WindowState = WindowState.Maximized;
        };
    }

    public static void Save(Window window)
    {
        if (!window.IsLoaded) return;
        try
        {
            var s = SettingsStore.Load();
            var normal = window.WindowState == WindowState.Normal;
            // A maximized or minimized window keeps what it goes back to.
            var bounds = normal ? new Rect(0, 0, window.ActualWidth, window.ActualHeight) : window.RestoreBounds;
            if (bounds.IsEmpty) return;
            (s.WindowWidth, s.WindowHeight) = (bounds.Width, bounds.Height);
            if (normal) s.WindowSpot = DesktopWindow.Spot(window);
            if (window.WindowState != WindowState.Minimized) s.WindowMaximized = window.WindowState == WindowState.Maximized;
            SettingsStore.Save(s);
        }
        catch { /* best effort */ }
    }
}
