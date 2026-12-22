using OwOWinDeployer.Core.Engine;
using OwOWinDeployer.Core.Models;
using Xunit;

namespace OwOWinDeployer.Core.Tests;

public class WingetPackagesTests
{
    // Shaped like real zh-CN output: localized headings, blank lines from the redirected console, a Store row,
    // a rough installed version, and a second table for packages that must be named explicitly.
    private const string Output = """
        名称                    ID                      版本          可用          源

        -----------------------------------------------------------------------------

        Google Chrome           Google.Chrome.EXE       159.0.8154.1  159.0.8154.2  winget

        Node.js                 OpenJS.NodeJS.24        24.15.0       24.22.3       winget

        OBS Studio              XPFFH613W8V6LV          32.1.2        33.0.1        msstore

        Unity Hub 3.14.0        Unity.UnityHub          < 3.21.0      4.0.4         winget

        Typora 1.9              appmakes.Typora         1.9.0         1.14.18       winget

        4 升级可用。

        以下程序包有可用的升级，但需要显式目标才能进行升级：

        名称                    ID                      版本          可用          源

        -----------------------------------------------------------------------------

        Miniconda3 (Python 3.13) Anaconda.Miniconda3    py313_26.3.2  py314_26.10.0 winget
        """;

    private static CatalogItem Item(string name, string method, string? id = null) =>
        new() { Id = name, Name = name, Install = new InstallSpec { Method = method, Id = id } };

    private static readonly IReadOnlyList<WingetUpgrade> Rows = WingetPackages.ParseUpgrades(Output);

    [Fact]
    public void Parse_ReadsBothTables_AndSkipsSentences()
    {
        Assert.Equal(6, Rows.Count);
        Assert.Equal(new WingetUpgrade("Unity Hub 3.14.0", "Unity.UnityHub", "< 3.21.0", "4.0.4", "winget"), Rows[3]);
        Assert.Equal("Anaconda.Miniconda3", Rows[5].Id);
        Assert.Empty(WingetPackages.ParseUpgrades("找不到与输入条件匹配的已安装程序包。"));
    }

    [Theory]
    [InlineData("Google.Chrome", "Google.Chrome.EXE", true)]
    [InlineData("OpenJS.NodeJS", "OpenJS.NodeJS.24", true)]
    [InlineData("OpenJS.NodeJS", "OpenJS.NodeJS.LTS", false)]              // another product line
    [InlineData("JetBrains.PyCharm", "JetBrains.PyCharm.Community", false)] // another edition
    [InlineData("Git.Git", "Git.GitLFS", false)]
    public void Variants_AreOnlyInstallerOrVersionSuffixes(string wanted, string installed, bool same)
        => Assert.Equal(same, WingetPackages.IsSamePackage(wanted, installed));

    [Fact]
    public void Match_UsesTheInstalledId()
        => Assert.Equal("Google.Chrome.EXE", Assert.Single(WingetPackages.Match(Item("Google Chrome", "winget", "Google.Chrome"), Rows)).Id);

    [Fact]
    public void Match_FindsAStoreInstallByName()
    {
        var hit = Assert.Single(WingetPackages.Match(Item("OBS Studio", "winget", "OBSProject.OBSStudio"), Rows));
        Assert.Equal(("XPFFH613W8V6LV", "msstore"), (hit.Id, hit.Source));
    }

    [Fact]
    public void Match_ByNameCoversItemsOutsideWinget_ButNotWingetRowsOfWingetItems()
    {
        Assert.Equal("appmakes.Typora", Assert.Single(WingetPackages.Match(Item("Typora", "manual"), Rows)).Id);
        Assert.Empty(WingetPackages.Match(Item("Typora", "winget", "Somebody.Else"), Rows));
        Assert.Empty(WingetPackages.Match(Item("Typora", "portable"), Rows));
        Assert.Empty(WingetPackages.Match(Item("Unity", "manual"), Rows));
    }

    [Fact]
    public void Match_TakesAKnownWingetIdFromTheDetectRule()
    {
        var item = Item("Editor", "github-release");
        item.Detect = new DetectSpec { WingetId = "appmakes.Typora" };
        Assert.Equal("1.14.18", Assert.Single(WingetPackages.Match(item, Rows)).Available);
        Assert.True(!Updater.CanUpdate(item));
        item.PendingUpgrades = WingetPackages.Match(item, Rows);
        Assert.True(Updater.CanUpdate(item));
    }
}
