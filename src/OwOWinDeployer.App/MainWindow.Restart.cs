using System.Diagnostics;
using System.Windows;

namespace OwOWinDeployer.App;

public partial class MainWindow
{
    /// <summary>Closes and starts again, so that what waits for a start takes effect. Asks what an exit asks.</summary>
    public void RestartToApply()
    {
        if (!MayExit() || Environment.ProcessPath is not { Length: > 0 } exe) return;
        try
        {
            // The new process waits until this one has saved everything and gone.
            Process.Start(new ProcessStartInfo(exe, App.ElevatedRestartSwitch) { UseShellExecute = false });
        }
        catch (Exception e) when (e is System.ComponentModel.Win32Exception or InvalidOperationException)
        {
            Dialogs.Show(e.Message, Core.I18n.Localizer.T("backup.title"), MessageBoxButton.OK, MessageBoxImage.Warning);
            return;
        }
        _exiting = true;
        _tray?.Dispose();
        Application.Current.Shutdown();
    }
}
