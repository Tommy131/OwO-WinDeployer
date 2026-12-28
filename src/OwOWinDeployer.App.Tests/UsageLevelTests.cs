using System.Runtime.CompilerServices;
using System.Text.RegularExpressions;
using OwOWinDeployer.App.Services.Infra;
using OwOWinDeployer.App.ViewModels;
using OwOWinDeployer.App.ViewModels.Shell;
using OwOWinDeployer.Core.I18n;
using Xunit;

namespace OwOWinDeployer.App.Tests;

[Collection("Language")]
public class UsageLevelTests
{
    [Theory]
    [InlineData(null, false, null, null)]                  // first run: ask
    [InlineData(null, false, "1.5.0", UsageLevel.Basic)]   // upgraded, developer mode off
    [InlineData(null, true, "1.5.0", UsageLevel.Full)]     // upgraded, developer mode on
    [InlineData(null, true, null, UsageLevel.Full)]        // developer mode from before the welcome dialog
    [InlineData("standard", true, "1.5.0", null)]          // already chosen
    [InlineData("nonsense", false, "1.5.0", UsageLevel.Basic)]
    public void Upgrades_KeepWhatTheyShowed(string? stored, bool developer, string? welcomed, UsageLevel? expected)
        => Assert.Equal(expected, UsageLevels.FromEarlierVersion(
            new AppSettings { UsageLevel = stored, DeveloperMode = developer, LastWelcomedVersion = welcomed }));

    [Theory]
    [InlineData("office", UsageLevel.Basic)]
    [InlineData("system", UsageLevel.Basic)]
    [InlineData("browser", UsageLevel.Basic)]
    [InlineData("tools", UsageLevel.Standard)]
    [InlineData("dev", UsageLevel.Full)]
    [InlineData("added-later", UsageLevel.Full)]           // a new category is not shown to everyone by accident
    public void Categories_HaveALevel(string category, UsageLevel level)
        => Assert.Equal(level, UsageLevels.OfCategory(category));

    [Fact]
    public void EveryPageAboveBasic_SaysWhatItIsForAndWhatCanGoWrong()
    {
        var shell = File.ReadAllText(Path.Combine(Path.GetDirectoryName(Here())!, "..", "OwOWinDeployer.App", "ViewModels", "MainViewModel.cs"));
        var keys = Regex.Matches(shell, @"Items\.Add\(new\(.*UsageLevel\.(?:Standard|Full).*pageKey: ""nav\.(\w+)""")
            .Select(m => m.Groups[1].Value).ToList();
        Assert.NotEmpty(keys);
        Assert.All(keys.SelectMany(k => new[] { $"usage.gate.{k}.use", $"usage.gate.{k}.risk" }), k => Assert.True(Localizer.Has(k), k));
    }

    [Fact]
    public void Tour_TurnsPagesBothWays_AndEndsAfterTheLast()
    {
        var opened = new List<object>();
        var tour = new TourViewModel(opened.Add);
        var first = new NavItemViewModel("", "nav.installCenter", "install");
        var second = new NavItemViewModel("", "nav.settings", "settings");
        Assert.False(tour.IsActive);

        tour.Start(new[] { new TourStep(first, "usage.tour.install"), new TourStep(second, "usage.tour.settings") });
        Assert.False(tour.BackCommand.CanExecute(null));
        tour.NextCommand.Execute(null);
        tour.BackCommand.Execute(null);
        tour.NextCommand.Execute(null);
        Assert.Equal("2 / 2", tour.Position);
        tour.NextCommand.Execute(null);

        Assert.False(tour.IsActive);
        Assert.Equal(new object[] { "install", "settings", "install", "settings" }, opened);
    }

    [Fact]
    public void Tour_FollowsTheUser_AndEndsWhereTheWorkBegins()
    {
        var opened = new List<object>();
        var tour = new TourViewModel(opened.Add, "home");
        TourStep Step(string page) => new(new NavItemViewModel("", "nav.settings", page), "usage.tour." + page);
        tour.Start(new[] { Step("install"), Step("overview"), Step("config") });

        tour.Follow("config");                    // picked in the side bar
        Assert.Equal("3 / 3", tour.Position);
        Assert.Equal("usage.tour.config", tour.BodyKey);
        tour.NextCommand.Execute(null);
        Assert.False(tour.IsActive);
        Assert.Equal("home", opened[^1]);

        tour.Start(new[] { Step("install"), Step("overview") });
        tour.Follow("somewhere else");
        Assert.False(tour.IsActive);
        Assert.Equal("install", opened[^1]);      // left where the user went
    }

    [Theory]
    [InlineData(700, 20, 100, 34)]     // a button top right
    [InlineData(10, 300, 200, 34)]     // a page in the side bar
    [InlineData(10, 560, 200, 34)]     // the last one in it
    [InlineData(300, 560, 400, 34)]    // at the bottom of the page
    public void TourCard_StaysWhole_AndBesideWhatItIsAbout(double x, double y, double w, double h)
    {
        var target = new System.Windows.Rect(x, y, w, h);
        var card = new System.Windows.Rect(OwOWinDeployer.App.Views.Shell.TourOverlay.Place(target, new(320, 160), new(820, 600)), new System.Windows.Size(320, 160));
        Assert.True(new System.Windows.Rect(0, 0, 820, 600).Contains(card));
        Assert.False(card.IntersectsWith(target));
    }

    [Fact]
    public void OtherPowerPlans_LeaveOutTheOnesWithACard()
    {
        OwOWinDeployer.App.Services.Sys.PowerPlan Plan(string guid) => new(guid, guid, false);
        var others = OwOWinDeployer.App.ViewModels.Sys.PowerViewModel.Others(new[] { Plan("AA"), Plan("bb"), Plan("cc") }, new[] { "aa", "BB", "dd" });
        Assert.Equal("cc", Assert.Single(others).Guid);
    }

    [Fact]
    public void EveryLevel_HasThreeExamples()
        => Assert.All(Enum.GetValues<UsageLevel>(), l => Assert.Equal(3, new OwOWinDeployer.App.Views.Common.UsageCard(l).Examples.Count));

    private static string Here([CallerFilePath] string path = "") => path;
}
