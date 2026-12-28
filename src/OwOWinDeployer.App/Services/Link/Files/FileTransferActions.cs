using System.Diagnostics;
using System.IO;
using OwOWinDeployer.Core.I18n;

namespace OwOWinDeployer.App.Services.Link.Files;

internal static class FileTransferActions
{
    internal static void OpenFolder(string? folder)
    {
        if (folder == null) return;
        try
        {
            using var guard = new FilePaths.DirectoryGuard(folder, create: false);
            Process.Start(new ProcessStartInfo(folder) { UseShellExecute = true });
        }
        catch (Exception ex) when (FilePaths.IsPathError(ex) || ex is System.ComponentModel.Win32Exception) { }
    }

    internal static void NotifyReceipt(FileJob job)
        => ToastService.TryShow(Localizer.T("deviceFiles.received"), job.Name,
            clicked: () => OpenFolder(job.Folder), action: Localizer.T("deviceFiles.openFolder"));
}
