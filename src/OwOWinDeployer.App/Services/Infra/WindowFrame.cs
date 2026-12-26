using System.Runtime.InteropServices;
using System.Windows;
using System.Windows.Interop;
using System.Windows.Shell;

namespace OwOWinDeployer.App.Services.Infra;

/// <summary>
/// The frame of the main window in each look. Classic keeps the title bar of Windows. Clear draws the page up to the
/// upper edge, with its own caption buttons. Moving, resizing, snapping and the system menu stay with Windows in both.
/// Follows a change of look at once.
///
/// There is no Mica on purpose: it needs glass under the whole window, and through that the caption buttons of Windows
/// show behind ours. It would also make the contrast of text on the page depend on the wallpaper.
/// </summary>
public sealed class WindowFrame
{
    private const double CaptionHeight = 34;
    internal const double MostWidth = 1440;
    private readonly Window _window;
    private readonly FrameworkElement _root, _maximize;
    private IntPtr _handle;

    /// <summary>The pointer is over the maximize button. Windows tracks it as part of the frame, so WPF does not know.</summary>
    public static readonly DependencyProperty IsHotProperty = DependencyProperty.RegisterAttached("IsHot", typeof(bool), typeof(WindowFrame), new PropertyMetadata(false));
    public static bool GetIsHot(DependencyObject d) => (bool)d.GetValue(IsHotProperty);
    public static void SetIsHot(DependencyObject d, bool value) => d.SetValue(IsHotProperty, value);

    public WindowFrame(Window window, FrameworkElement root, FrameworkElement maximize)
    {
        (_window, _root, _maximize) = (window, root, maximize);
        window.SourceInitialized += (_, _) =>
        {
            _handle = new WindowInteropHelper(window).Handle;
            Apply();
        };
        window.StateChanged += (_, _) => FitMaximized();
        window.DpiChanged += (_, _) => FitMaximized();
        ThemeManager.ThemeChanged += Apply;
        window.Closed += (_, _) => ThemeManager.ThemeChanged -= Apply;
    }

    private static bool IsClear => ThemeManager.Style == UiStyle.Clear;

    private void Apply()
    {
        if (_handle == IntPtr.Zero) return;
        WindowChrome.SetWindowChrome(_window, IsClear
            ? new WindowChrome { CaptionHeight = CaptionHeight, ResizeBorderThickness = new Thickness(6), GlassFrameThickness = new Thickness(0, 1, 0, 0), CornerRadius = new CornerRadius(0), UseAeroCaptionButtons = false }
            : null);
        // The hook that was added last is asked first, and WindowChrome adds its own just now.
        var source = HwndSource.FromHwnd(_handle);
        source?.RemoveHook(OnMessage);
        source?.AddHook(OnMessage);
        FitMaximized();
    }

    /// <summary>A maximized window is larger than the screen by its resize frame. Windows cuts that off a title bar of its
    /// own; here it would cut off the page.</summary>
    private void FitMaximized()
    {
        if (!IsClear || _window.WindowState != WindowState.Maximized || _handle == IntPtr.Zero) { _root.Margin = new Thickness(0); return; }
        var dpi = GetDpiForWindow(_handle);
        double padding = GetSystemMetricsForDpi(92, dpi), scale = dpi / 96.0;   // SM_CXPADDEDBORDER
        var x = (GetSystemMetricsForDpi(32, dpi) + padding) / scale;   // SM_CXSIZEFRAME
        var y = (GetSystemMetricsForDpi(33, dpi) + padding) / scale;   // SM_CYSIZEFRAME
        _root.Margin = new Thickness(x, y, x, y);
    }

    /// <summary>Tells Windows which part is the maximize button, so that Windows 11 offers its snap layouts there. In
    /// return the button gets no mouse input from WPF, and hover and click are handled here.</summary>
    private IntPtr OnMessage(IntPtr hwnd, int message, IntPtr wParam, IntPtr lParam, ref bool handled)
    {
        const int Sizing = 0x214;
        if (message == Sizing) return LimitWidth(wParam, lParam, ref handled);
        const int HitTest = 0x84, FrameMove = 0xA0, FrameDown = 0xA1, FrameUp = 0xA2, FrameLeave = 0x2A2, MaxButton = 9;
        if (!IsClear || !_maximize.IsVisible) return IntPtr.Zero;
        switch (message)
        {
            case HitTest when IsOverMaximize(lParam):
                handled = true;
                return MaxButton;
            case FrameMove:
                SetIsHot(_maximize, wParam == MaxButton);
                break;
            case FrameLeave:
                SetIsHot(_maximize, false);
                break;
            case FrameDown when wParam == MaxButton:
                handled = true;   // otherwise Windows draws a button of its own
                break;
            case FrameUp when wParam == MaxButton:
                handled = true;
                SetIsHot(_maximize, false);
                ToggleMaximized(_window);
                break;
        }
        return IntPtr.Zero;
    }

    /// <summary>Pulling an edge stops at a width at which lines and cards still look right. A maximized or snapped window
    /// has the size that Windows gives it.</summary>
    private IntPtr LimitWidth(IntPtr edge, IntPtr rectangle, ref bool handled)
    {
        var r = Marshal.PtrToStructure<Bounds>(rectangle);
        var most = (int)(MostWidth * GetDpiForWindow(_handle) / 96.0);
        if (r.Right - r.Left <= most) return IntPtr.Zero;
        if (edge.ToInt32() is 1 or 4 or 7) r.Left = r.Right - most;   // pulled at the left side
        else r.Right = r.Left + most;
        Marshal.StructureToPtr(r, rectangle, false);
        handled = true;
        return 1;
    }

    [StructLayout(LayoutKind.Sequential)] private struct Bounds { public int Left, Top, Right, Bottom; }

    private bool IsOverMaximize(IntPtr lParam)
    {
        var at = _maximize.PointFromScreen(new Point((short)(lParam.ToInt64() & 0xFFFF), (short)(lParam.ToInt64() >> 16 & 0xFFFF)));
        return at.X >= 0 && at.Y >= 0 && at.X < _maximize.ActualWidth && at.Y < _maximize.ActualHeight;
    }

    public static void ToggleMaximized(Window window)
    {
        if (window.WindowState == WindowState.Maximized) SystemCommands.RestoreWindow(window);
        else SystemCommands.MaximizeWindow(window);
    }

    [DllImport("user32.dll")] private static extern uint GetDpiForWindow(IntPtr hwnd);
    [DllImport("user32.dll")] private static extern int GetSystemMetricsForDpi(int index, uint dpi);
}
