using System.Runtime.InteropServices;
using System.Windows;
using System.Windows.Interop;

namespace OwOWinDeployer.App.Views.Common;

internal static class ModalWindow
{
    internal static int OwnerIndex(IReadOnlyList<(bool Visible, bool Minimized, bool Active)> windows, int main)
    {
        for (var i = 0; i < windows.Count; i++)
            if (windows[i] is (true, false, true)) return i;
        return main >= 0 && main < windows.Count && windows[main] is (true, false, _) ? main : -1;
    }

    private static Window? Owner(Window? dialog)
    {
        var app = Application.Current;
        // Panels and desktop widgets close when they lose the focus and would take the dialog with them.
        var windows = app.Windows.OfType<Window>().Where(w => w != dialog && (w == app.MainWindow || w.ShowInTaskbar || w.Owner != null)).ToArray();
        var index = OwnerIndex(windows.Select(w => (w.IsVisible, w.WindowState == WindowState.Minimized, w.IsActive)).ToArray(),
            Array.IndexOf(windows, app.MainWindow));
        return index < 0 ? null : windows[index];
    }

    /// <summary>The window the user is working in: the active one, else the main window, even from the tray.</summary>
    internal static Window? InUse() => Owner(null) ?? Application.Current.MainWindow;

    internal static bool? Show(Microsoft.Win32.CommonDialog dialog)
        => Owner(null) is { } owner ? dialog.ShowDialog(owner) : dialog.ShowDialog();

    internal static bool? Show(Window dialog)
    {
        Prepare(dialog);
        return dialog.ShowDialog();
    }

    internal static void Prepare(Window dialog)
    {
        dialog.Owner = Owner(dialog);
        if (dialog.Owner?.IsActive != true)
        {
            dialog.ShowActivated = true;
            dialog.Topmost = true;
            if (dialog.Owner == null)
            {
                dialog.ShowInTaskbar = true;
                var screen = System.Windows.Forms.Screen.FromPoint(System.Windows.Forms.Cursor.Position).WorkingArea;
                var area = new Rect(screen.X, screen.Y, screen.Width, screen.Height);
                dialog.WindowStartupLocation = WindowStartupLocation.Manual;
                dialog.SourceInitialized += (_, _) => DesktopWindow.Enter(dialog, area);
                dialog.ContentRendered += (_, _) => DesktopWindow.MoveMiddleTo(dialog,
                    new Point(area.Left + area.Width / 2, area.Top + area.Height / 2));
            }
            dialog.ContentRendered += (_, _) =>
            {
                var hwnd = new WindowInteropHelper(dialog).Handle;
                if (!dialog.Activate() && !SetForegroundWindow(hwnd))
                {
                    var flash = new Flash { Size = (uint)Marshal.SizeOf<Flash>(), Handle = hwnd, Flags = 3, Count = 3 };
                    FlashWindowEx(ref flash);
                }
            };
        }
    }

    [DllImport("user32.dll")] private static extern bool SetForegroundWindow(nint window);
    [StructLayout(LayoutKind.Sequential)]
    private struct Flash { public uint Size; public nint Handle; public uint Flags, Count, Timeout; }
    [DllImport("user32.dll")] private static extern bool FlashWindowEx(ref Flash flash);
}
