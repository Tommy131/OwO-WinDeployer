using System.Runtime.InteropServices;
using System.Windows;
using System.Windows.Interop;
using System.Windows.Media;

namespace OwOWinDeployer.App.Services.Infra;

/// <summary>A monitor in screen pixels.</summary>
/// <param name="Scale">Screen pixels per WPF unit, such as 1.25.</param>
/// <param name="Before">The same monitor in the units of versions up to 1.6.2, which knew only the scaling of the main one.</param>
public sealed record DesktopMonitor(Rect Bounds, Rect Work, double Scale, bool IsMain, Rect Before)
{
    /// <param name="mayStickOut">In WPF units: how far the top left corner of a window may be outside of each edge. Negative keeps it inside.</param>
    public bool Holds(Point corner, Thickness mayStickOut)
        => corner.X > Bounds.Left - mayStickOut.Left * Scale && corner.X < Bounds.Right + mayStickOut.Right * Scale
        && corner.Y > Bounds.Top - mayStickOut.Top * Scale && corner.Y < Bounds.Bottom + mayStickOut.Bottom * Scale;

    /// <summary>Where a position saved by a version up to 1.6.2 is now.</summary>
    public static Point FromBefore(Point old, IReadOnlyList<DesktopMonitor> monitors)
    {
        var at = monitors.MinBy(m => Distance(m.Before, old))!;
        return at.Bounds.TopLeft + (old - at.Before.TopLeft) * (at.Bounds.Width / at.Before.Width);
    }

    private static double Distance(Rect area, Point p)
        => new Vector(Math.Max(0, Math.Max(area.Left - p.X, p.X - area.Right)), Math.Max(0, Math.Max(area.Top - p.Y, p.Y - area.Bottom))).Length;
}

/// <summary>Win32 details shared by the widgets and the windows of the pet. Positions are in screen pixels: the units of
/// WPF depend on the monitor a window is on, so they cannot tell where on the desktop something is.</summary>
public static class DesktopWindow
{
    /// <summary>Not in Alt+Tab, never takes the focus, and optionally lets clicks through.</summary>
    public static void KeepInBackground(Window window, bool clickThrough)
    {
        const int exStyle = -20, transparent = 0x20, toolWindow = 0x80, noActivate = 0x08000000;
        var hwnd = Handle(window);
        if (hwnd == IntPtr.Zero) return;
        var style = GetWindowLong(hwnd, exStyle) | toolWindow | noActivate;
        SetWindowLong(hwnd, exStyle, clickThrough ? style | transparent : style & ~transparent);
    }

    /// <summary>Screen pixels per WPF unit in this window.</summary>
    public static double ScaleOf(Window window) => VisualTreeHelper.GetDpi(window).DpiScaleX;

    /// <summary>The top left corner.</summary>
    public static Point Position(Window window) => Bounds(window).TopLeft;

    public static Rect Bounds(Window window) => GetWindowRect(Handle(window), out var r) ? r.ToRect() : default;

    public static ScreenSpot Spot(Window window) { var at = Position(window); return new((int)at.X, (int)at.Y); }

    /// <summary>Move both directions at once.</summary>
    public static void MoveTo(Window window, Point corner)
    {
        const uint noSize = 1, noZOrder = 4, noActivate = 0x10;
        SetWindowPos(Handle(window), IntPtr.Zero, (int)Math.Round(corner.X), (int)Math.Round(corner.Y), 0, 0, noSize | noZOrder | noActivate);
    }

    /// <summary>Move by the middle, which decides the monitor a window belongs to. Moved by another point, a window that gets
    /// another size at the border between two monitors could fall back to the first one, and so on with every move.</summary>
    public static void MoveMiddleTo(Window window, Point middle)
    {
        var size = Bounds(window).Size;
        MoveTo(window, Corner());
        if (Bounds(window).Size is var now && now != size) { size = now; MoveTo(window, Corner()); }

        Point Corner() => new(middle.X - size.Width / 2, middle.Y - size.Height / 2);
    }

    /// <summary>Put a new window on the monitor with this area, so that it has the scaling of that monitor from the start.</summary>
    public static void Enter(Window window, Rect area) => MoveTo(window, new Point(area.Left + area.Width / 4, area.Top + area.Height / 4));

    /// <summary>Back to where the user left it. The monitor it was on may be gone or arranged differently; then to the standard place.</summary>
    /// <param name="mayStickOut">See <see cref="DesktopMonitor.Holds"/>.</param>
    /// <param name="standard">The standard place on the main monitor.</param>
    public static void Restore(Window window, ScreenSpot? saved, double? leftBefore, double? topBefore, Thickness mayStickOut, Func<DesktopMonitor, Point> standard)
    {
        var monitors = Monitors();
        if (monitors.Count == 0) return;
        Point? place = saved is { } s ? new Point(s.X, s.Y)
            : leftBefore is { } left && topBefore is { } top ? DesktopMonitor.FromBefore(new Point(left, top), monitors) : null;
        var to = place is { } p && monitors.Any(m => m.Holds(p, mayStickOut)) ? p : standard(monitors.FirstOrDefault(m => m.IsMain) ?? monitors[0]);
        Settle(window, to);
    }

    /// <summary>Move, perhaps to another monitor.</summary>
    public static void Settle(Window window, Point corner)
    {
        var before = Bounds(window).Size;
        MoveTo(window, corner);
        // On a monitor with another scaling the window got another size, and Windows may have moved it for that.
        if (Bounds(window).Size != before) MoveTo(window, corner);
    }

    /// <summary>The part of the window's monitor that is not covered by the taskbar.</summary>
    public static Rect WorkArea(Window window) => Info(MonitorFromWindow(Handle(window), 2)) is { } info ? info.Work.ToRect() : SystemParameters.WorkArea;

    /// <summary>The size of that part in WPF units.</summary>
    public static Size WorkAreaSize(Window window)
    {
        var (area, scale) = (WorkArea(window), ScaleOf(window));
        return new Size(area.Width / scale, area.Height / scale);
    }

    public static IReadOnlyList<DesktopMonitor> Monitors()
    {
        var handles = new List<IntPtr>();
        EnumDisplayMonitors(IntPtr.Zero, IntPtr.Zero, (monitor, _, _, _) => { handles.Add(monitor); return true; }, IntPtr.Zero);
        var now = handles.Select(Info).ToList();
        // Seen as a program that knows only the scaling of the main monitor.
        var context = SetThreadDpiAwarenessContext(-2);
        var before = handles.Select(Info).ToList();
        SetThreadDpiAwarenessContext(context);
        var mainScale = GetDpiForSystem() / 96.0;

        var monitors = new List<DesktopMonitor>();
        for (var i = 0; i < handles.Count; i++)
        {
            if (now[i] is not { } info || before[i] is not { } old) continue;
            var scale = GetDpiForMonitor(handles[i], 0, out var dpi, out _) == 0 ? dpi / 96.0 : 1;
            var units = old.Monitor.ToRect();
            units.Scale(1 / mainScale, 1 / mainScale);
            monitors.Add(new(info.Monitor.ToRect(), info.Work.ToRect(), scale, (info.Flags & 1) != 0, units));
        }
        return monitors;
    }

    private static IntPtr Handle(Window window) => new WindowInteropHelper(window).Handle;

    private static MonitorInfo? Info(IntPtr monitor)
    {
        var info = new MonitorInfo { Size = Marshal.SizeOf<MonitorInfo>() };
        return GetMonitorInfo(monitor, ref info) ? info : null;
    }

    [StructLayout(LayoutKind.Sequential)]
    private struct Edges
    {
        public int Left, Top, Right, Bottom;
        public readonly Rect ToRect() => new(Left, Top, Right - Left, Bottom - Top);
    }

    [StructLayout(LayoutKind.Sequential)] private struct MonitorInfo { public int Size; public Edges Monitor, Work; public uint Flags; }

    private delegate bool MonitorCallback(IntPtr monitor, IntPtr dc, IntPtr area, IntPtr data);

    [DllImport("user32.dll", SetLastError = true)] private static extern int GetWindowLong(IntPtr hwnd, int index);
    [DllImport("user32.dll", SetLastError = true)] private static extern int SetWindowLong(IntPtr hwnd, int index, int value);
    [DllImport("user32.dll")] private static extern bool SetWindowPos(IntPtr hwnd, IntPtr after, int x, int y, int width, int height, uint flags);
    [DllImport("user32.dll")] private static extern bool GetWindowRect(IntPtr hwnd, out Edges edges);
    [DllImport("user32.dll")] private static extern IntPtr MonitorFromWindow(IntPtr hwnd, uint fallback);
    [DllImport("user32.dll")] private static extern bool GetMonitorInfo(IntPtr monitor, ref MonitorInfo info);
    [DllImport("user32.dll")] private static extern bool EnumDisplayMonitors(IntPtr dc, IntPtr clip, MonitorCallback callback, IntPtr data);
    [DllImport("user32.dll")] private static extern IntPtr SetThreadDpiAwarenessContext(IntPtr context);
    [DllImport("user32.dll")] private static extern uint GetDpiForSystem();
    [DllImport("shcore.dll")] private static extern int GetDpiForMonitor(IntPtr monitor, int type, out uint x, out uint y);
}
