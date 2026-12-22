using OwOWinDeployer.App.Services.Infra;
using OwOWinDeployer.App.ViewModels.Shell;
using Xunit;

namespace OwOWinDeployer.App.Tests;

public class ShellTests
{
    [Fact]
    public void Rail_RemembersTheChoiceMadeInAWideWindow()
    {
        var saved = new List<bool>();
        var rail = new NavRail(false, saved.Add);
        rail.OnWindowWidth(1000);
        rail.Toggle();
        Assert.True(rail.IsCollapsed);
        Assert.Equal(new[] { true }, saved);
    }

    [Fact]
    public void Rail_NarrowWindow_FoldsWithoutChangingTheChoice()
    {
        var saved = new List<bool>();
        var rail = new NavRail(false, saved.Add);
        rail.OnWindowWidth(830);
        Assert.True(rail.IsCollapsed);
        rail.Toggle();                 // opened just for now
        rail.OnWindowWidth(840);       // still narrow: stays as the user left it
        Assert.False(rail.IsCollapsed);
        rail.OnWindowWidth(1000);
        Assert.False(rail.IsCollapsed);
        rail.OnWindowWidth(830);
        Assert.True(rail.IsCollapsed);
        Assert.Empty(saved);
    }

    [Theory]
    [InlineData("hosts", "Hosts")]                 // title before keyword
    [InlineData("uber", "Über")]                   // accents
    [InlineData("端口", "端口扫描")]
    [InlineData("scan 端口", "端口扫描")]          // words may match different fields
    [InlineData("browser", "Firefox")]             // detail
    public void Search_RanksTheBestMatchFirst(string query, string expected)
        => Assert.Equal(expected, SearchRanking.Rank(Entries, query, 10)[0].Title);

    [Fact]
    public void Search_RequiresEveryWord_AndListsPagesForAnEmptyQuery()
    {
        Assert.Empty(SearchRanking.Rank(Entries, "firefox hosts", 10));
        Assert.All(SearchRanking.Rank(Entries, "  ", 10), e => Assert.Equal(SearchKind.Page, e.Kind));
    }

    [Fact]
    public void Settings_AreOneSharedInstance()
    {
        // The settings page keeps its object for the whole session; writes made elsewhere must not be undone by it.
        var page = SettingsStore.Load();
        SettingsStore.SetFtpTab(2);
        SettingsStore.Save(page);
        Assert.Equal(2, SettingsStore.Load().FtpTab);
    }

    private static readonly SearchEntry[] Entries =
    {
        E(SearchKind.Page, "网络工具", keywords: "nav.networkTools hosts"),
        E(SearchKind.Page, "Hosts"),
        E(SearchKind.Page, "Über"),
        E(SearchKind.Action, "端口扫描", keywords: "port scan"),
        E(SearchKind.App, "Firefox", detail: "Web browser"),
    };

    private static SearchEntry E(SearchKind kind, string title, string detail = "", string keywords = "")
        => new(kind, title, detail, "", keywords, () => { });
}
