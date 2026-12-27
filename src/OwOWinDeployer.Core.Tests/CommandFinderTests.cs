using System.Text;
using OwOWinDeployer.Core.Util;
using Xunit;

namespace OwOWinDeployer.Core.Tests;

public class CommandFinderTests
{
    /// <summary>What the link of an app holds: the package, the app and the program it starts.</summary>
    private static byte[] Link(string package, string program)
        => [0x1b, 0, 0, 0x80, 0, 0, 0, 0, 3, 0, 0, 0, .. Encoding.Unicode.GetBytes($"{package}\0{package}!App\0{program}\0" + "0\0")];

    [Fact]
    public void Only_the_Python_that_opens_the_Store_is_a_placeholder()
    {
        Assert.True(CommandFinder.LeadsToStore(Link("Microsoft.DesktopAppInstaller_8wekyb3d8bbwe",
            @"C:\Program Files\WindowsApps\Microsoft.DesktopAppInstaller_1.27.0.0_x64__8wekyb3d8bbwe\AppInstallerPythonRedirector.exe")));
        Assert.False(CommandFinder.LeadsToStore(Link("Microsoft.DesktopAppInstaller_8wekyb3d8bbwe",
            @"C:\Program Files\WindowsApps\Microsoft.DesktopAppInstaller_1.27.0.0_x64__8wekyb3d8bbwe\winget.exe")));
        Assert.False(CommandFinder.LeadsToStore(Link("PythonSoftwareFoundation.Python.3.12_qbz5n2kfra8p0",
            @"C:\Program Files\WindowsApps\PythonSoftwareFoundation.Python.3.12_3.12.0.0_x64__qbz5n2kfra8p0\python3.12.exe")));
    }
}
