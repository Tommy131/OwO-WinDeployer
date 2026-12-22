using System.Diagnostics;
using System.IO;
using Microsoft.Win32;

namespace OwOWinDeployer.App.Services.Net;

/// <summary>mstsc only honors <c>usbdevicestoredirect</c> when RemoteFX USB redirection is allowed by policy.</summary>
public static class UsbRedirectionPolicy
{
    public enum Mode { Disabled, AdminsOnly, Everyone }

    private const string KeyPath = @"SOFTWARE\Policies\Microsoft\Windows NT\Terminal Services\Client";
    private const string ValueName = "fUsbRedirectionEnableMode";

    public static Mode Read()
    {
        try
        {
            using var key = Registry.LocalMachine.OpenSubKey(KeyPath);
            return key?.GetValue(ValueName) switch
            {
                int value when value >= 2 => Mode.Everyone,
                1 => Mode.AdminsOnly,
                _ => Mode.Disabled,
            };
        }
        catch { return Mode.Disabled; }
    }

    public static bool IsAvailableForCurrentUser()
    {
        var mode = Read();
        if (mode == Mode.Everyone) return true;
        return mode == Mode.AdminsOnly && OwOWinDeployer.App.AppInfo.IsAdministrator;
    }

    /// <summary>Allow administrators and standard users to redirect selected USB devices. Returns the reg.exe
    /// exit code, or 0 when this process can write the policy itself.</summary>
    public static int EnableForEveryone()
    {
        if (OwOWinDeployer.App.AppInfo.IsAdministrator)
        {
            using var key = Registry.LocalMachine.CreateSubKey(KeyPath);
            key.SetValue(ValueName, 2, RegistryValueKind.DWord);
            return 0;
        }

        var reg = Path.Combine(Environment.SystemDirectory, "reg.exe");
        using var process = Process.Start(new ProcessStartInfo
        {
            FileName = reg,
            Arguments = "add \"HKLM\\" + KeyPath + "\" /v " + ValueName + " /t REG_DWORD /d 2 /f",
            UseShellExecute = true,
            Verb = "runas",
            WindowStyle = ProcessWindowStyle.Hidden,
        }) ?? throw new InvalidOperationException("Unable to start an elevated registry update.");
        if (!process.WaitForExit(20000))
        {
            try { process.Kill(entireProcessTree: true); } catch { /* the elevated process may already have exited */ }
            return -1;
        }
        return process.ExitCode;
    }
}
