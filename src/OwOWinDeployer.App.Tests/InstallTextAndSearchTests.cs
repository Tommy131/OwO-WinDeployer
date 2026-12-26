using OwOWinDeployer.App.Services.Infra;
using OwOWinDeployer.App.ViewModels.Deploy;
using OwOWinDeployer.App.ViewModels.Shell;
using OwOWinDeployer.Core.Engine;
using OwOWinDeployer.Core.I18n;
using OwOWinDeployer.Core.Models;
using Xunit;

namespace OwOWinDeployer.App.Tests;

[Collection("Language")]
public class InstallTextAndSearchTests
{
    [Fact]
    public void ProgressPage_FollowsTheLanguage_AlsoForResultsAndReasons()
    {
        var before = Localizer.Current;
        RunHistory.Clear();
        try
        {
            Localizer.SetLanguage(Lang.Zh);
            var page = new ProgressViewModel();
            page.BeginRun(RunOps.Install, 2);
            var row = page.Enqueue("a", "A", "winget", RunOps.Install);
            page.Start(row);
            page.Done(row, StepStatus.Failed, Localizer.T("ops.result.cancelled"));
            var free = page.Enqueue("b", "B", "exe", RunOps.Install);
            page.Done(free, StepStatus.Failed, "installer said no");
            page.EndRun();

            Localizer.SetLanguage(Lang.En);

            Assert.Equal(Localizer.Format("progress.doneSummaryFailed", 0, 2, 0), page.Overall);
            Assert.Equal(Localizer.T("ops.result.cancelled"), row.Reason);
            Assert.Equal(Localizer.T("verb.install"), row.Verb);
            Assert.Equal("installer said no", free.Reason);
            Assert.Equal(Localizer.T("ops.result.cancelled"), new ProgressViewModel().Items[0].Reason);
        }
        finally
        {
            Localizer.SetLanguage(before);
            RunHistory.Clear();
        }
    }

    [Theory]
    [InlineData("tools", true, UsageLevel.Basic, true)]
    [InlineData("tools", false, UsageLevel.Basic, false)]
    [InlineData("tools", false, UsageLevel.Standard, true)]
    public void EverydayTools_AreListedAtEveryLevel(string category, bool everyday, UsageLevel level, bool shown)
        => Assert.Equal(shown, UsageLevels.Shows(level, new CatalogItem { Category = category, Everyday = everyday }));

    [Fact]
    public void Search_OffersMatchesOfAHigherLevelOnRequest()
    {
        var search = new GlobalSearchViewModel(() => new[]
        {
            new SearchEntry(SearchKind.App, "Docker", "", "", "", () => { }) { HiddenAt = UsageLevel.Full },
        });
        search.Open();
        search.Query = "dock";

        Assert.Empty(search.Results);
        Assert.True(search.HasMore);
        Assert.False(search.HasNothing);
        Assert.Contains(Localizer.T("usage.full.name"), search.MoreText);

        search.RunCommand.Execute(null);   // Enter
        Assert.Single(search.Results);
        Assert.False(search.HasMore);

        search.Query = "docker";
        Assert.Empty(search.Results);
    }

    [Fact]
    public void DetailPage_ShowsTagsInTheOrderOfTheLists()
    {
        var xaml = File.ReadAllText(Path.Combine(Views(), "Deploy", "DetailView.xaml"));
        var at = new[] { "ShowUpdateBadge", "CanStop, Converter", "{Binding StatusText}", "{Binding Method}" }
            .Select(x => xaml.IndexOf(x, StringComparison.Ordinal)).ToArray();
        Assert.All(at, i => Assert.True(i >= 0));
        Assert.Equal(at.Order(), at);
    }

    private static string Views([System.Runtime.CompilerServices.CallerFilePath] string path = "")
        => Path.Combine(Path.GetDirectoryName(path)!, "..", "OwOWinDeployer.App", "Views");
}
