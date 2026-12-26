using System.Globalization;
using System.Text.RegularExpressions;
using OwOWinDeployer.App.ViewModels;
using OwOWinDeployer.App.ViewModels.Shell;
using OwOWinDeployer.Core.I18n;
using Xunit;

namespace OwOWinDeployer.App.Tests;

/// <summary>Everyday German words find their page, and every page is found by its German name.</summary>
[Collection("Language")]
public class SearchWordsTests
{
    // Every page of the sidebar, as the source lists them.
    private static readonly string[] Pages = Regex.Matches(File.ReadAllText(Path.Combine(SourceTree.App, "ViewModels", "MainViewModel.cs")), @"""(nav\.\w+)""")
        .Select(m => m.Groups[1].Value).Distinct().ToArray();

    private static List<string> Search(string query)
    {
        var entries = Pages.Select(key => new SearchEntry(SearchKind.Page, Localizer.T(key), "", "", $"{key} {MainViewModel.PageSearchKeywords(key)}", () => { }) { Key = key });
        return SearchRanking.Rank(entries, query, 40).Select(e => e.Key).ToList();
    }

    [Theory]
    [InlineData("deinstallieren", "nav.installCenter")]
    [InlineData("Systemstart", "nav.startup")]
    [InlineData("aufräumen", "nav.diskClean")]
    [InlineData("Speicherplatz", "nav.diskClean")]
    [InlineData("Aufgabenmanager", "nav.processes")]
    [InlineData("Dunkelmodus", "nav.settings")]
    [InlineData("Temperatur", "nav.systemOverview")]
    [InlineData("Pfad", "nav.envVars")]
    [InlineData("reparieren", "nav.maintenance")]
    [InlineData("sperren", "nav.hosts")]
    [InlineData("Sicherung", "nav.backup")]
    [InlineData("Haustier", "nav.pets")]
    public void GermanWords_FindTheirPage(string word, string page)
    {
        var before = Localizer.Current;
        try
        {
            Localizer.SetLanguage(Lang.De);
            Assert.Contains(page, Search(word));
        }
        finally { Localizer.SetLanguage(before); }
    }

    [Fact]
    public void EveryPage_IsFoundByItsGermanName()
    {
        var before = Localizer.Current;
        try
        {
            Localizer.SetLanguage(Lang.De);
            Assert.True(Pages.Length > 20);
            foreach (var page in Pages.Where(Localizer.Has))
                Assert.Contains(page, Search(Localizer.T(page)));
        }
        finally { Localizer.SetLanguage(before); }
    }

    [Theory]
    [InlineData("tools", "7zip", "entpacken")]
    [InlineData("office", "any", "Tabellen")]
    public void GermanWords_FindSoftware(string category, string id, string word)
        => Assert.True(CultureInfo.InvariantCulture.CompareInfo.IndexOf(MainViewModel.AppSearchKeywords(category, id), word, CompareOptions.IgnoreCase) >= 0);
}
