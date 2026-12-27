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

    private static string Here([CallerFilePath] string path = "") => path;
}
