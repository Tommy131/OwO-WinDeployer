using System.Runtime.InteropServices;

namespace OwOWinDeployer.App.Services.Sys;

/// <summary>Whether the user is at the computer and may be disturbed. Windows only tells how long ago the last input
/// was, not what it was.</summary>
public static class UserPresence
{
    public static TimeSpan Idle
    {
        get
        {
            var info = new LastInput { Size = 8 };
            return GetLastInputInfo(ref info) ? TimeSpan.FromMilliseconds(unchecked((uint)Environment.TickCount - info.Time)) : TimeSpan.Zero;
        }
    }

    /// <summary>False during full-screen videos, games and presentations, and while the screen is locked.</summary>
    public static bool MayDisturb => SHQueryUserNotificationState(out var state) != 0 || state >= 5;

    internal static bool FullScreenActivity => SHQueryUserNotificationState(out var state) == 0 && state is 3 or 4;

    /// <summary>The mouse pointer in screen pixels.</summary>
    public static System.Windows.Point? Pointer => GetCursorPos(out var p) ? new System.Windows.Point(p.X, p.Y) : null;

    private struct LastInput { public uint Size, Time; }
    private struct ScreenPoint { public int X, Y; }

    [DllImport("user32.dll")] private static extern bool GetLastInputInfo(ref LastInput info);
    [DllImport("user32.dll")] private static extern bool GetCursorPos(out ScreenPoint point);
    [DllImport("shell32.dll")] private static extern int SHQueryUserNotificationState(out int state);
}
