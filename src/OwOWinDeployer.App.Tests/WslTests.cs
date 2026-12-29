using OwOWinDeployer.App.Services.Sys;
using Xunit;

namespace OwOWinDeployer.App.Tests;

public class WslTests
{
    [Fact]
    public void ParseList_ReturnsEmpty_WhenNoDistrosAreInstalled()
    {
        const string noDistroOutput =
            "适用于 Linux 的 Windows 子系统没有已安装的分发。\n" +
            "可按照以下说明安装分发来解决此问题:\n\n" +
            "使用 'wsl.exe --list --online' 列出可用的分发\n" +
            "和 'wsl.exe --install <Distro>' 进行安装。";

        // Non-zero exit code (actual wsl.exe behavior when nothing is installed)
        Assert.Empty(Wsl.ParseList(noDistroOutput, exitCode: -1));
        Assert.Empty(Wsl.ParseList(noDistroOutput, exitCode: 1));
        // Even with exit code 0, output without a NAME table header is not a distro list
        Assert.Empty(Wsl.ParseList(noDistroOutput, exitCode: 0));
        Assert.Empty(Wsl.ParseList("", exitCode: 0));
        Assert.Empty(Wsl.ParseList(null, exitCode: 0));
    }

    [Fact]
    public void ParseList_ParsesDefaultAndRegularDistros()
    {
        const string output =
            "  NAME                   STATE           VERSION\r\n" +
            "* Ubuntu-24.04           Running         2\r\n" +
            "  Debian                 Stopped         2\r\n" +
            "  Alpine                 Stopped         1\r\n";

        var list = Wsl.ParseList(output, exitCode: 0);

        Assert.Equal(3, list.Count);
        Assert.Equal(new WslDistro("Ubuntu-24.04", "Running", 2, true), list[0]);
        Assert.Equal(new WslDistro("Debian", "Stopped", 2, false), list[1]);
        Assert.Equal(new WslDistro("Alpine", "Stopped", 1, false), list[2]);
    }

    [Fact]
    public void ParseList_IgnoresPreambleBeforeNameHeader()
    {
        const string output =
            "Some notice line\n" +
            "  NAME      STATE       VERSION\n" +
            "* Ubuntu    Stopped     2\n";

        var list = Wsl.ParseList(output, exitCode: 0);

        var only = Assert.Single(list);
        Assert.Equal(new WslDistro("Ubuntu", "Stopped", 2, true), only);
    }
}
