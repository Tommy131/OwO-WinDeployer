using System.Windows;
using System.Windows.Controls;
using System.Windows.Documents;
using OwOWinDeployer.App.ViewModels.Shell;
using OwOWinDeployer.App.Views.Common;
using OwOWinDeployer.Core.I18n;
using Xunit;

namespace OwOWinDeployer.App.Tests;

[Collection("Language")]
public class FirstRunTests
{
    private static IEnumerable<string> Words(object node)
    {
        if (node is TextBlock text) yield return text.Inlines.Count > 0 ? string.Concat(text.Inlines.Select(i => new TextRange(i.ContentStart, i.ContentEnd).Text)) : text.Text;
        if (node is Button { Content: string caption }) yield return caption;
        if (node is DependencyObject parent)
            foreach (var child in LogicalTreeHelper.GetChildren(parent))
                foreach (var word in Words(child))
                    yield return word;
    }

    private static T Find<T>(object node) where T : DependencyObject
        => node as T ?? LogicalTreeHelper.GetChildren((DependencyObject)node).OfType<DependencyObject>().Select(Find<T>).FirstOrDefault(x => x != null)!;

    [Fact]
    public void TheWelcome_IsInTheChosenLanguage_Throughout() => Sta.Run(() =>
    {
        var before = Localizer.Current;
        try
        {
            Localizer.SetLanguage(Lang.Zh);
            var dialog = new WelcomeDialog(firstRun: true);
            var chinese = Words(dialog).ToList();
            foreach (var (language, index) in new[] { (Lang.En, 1), (Lang.De, 2) })
            {
                Find<ComboBox>(dialog).SelectedIndex = index;
                Assert.Equal(language, Localizer.Current);
                Assert.Equal(Words(new WelcomeDialog(firstRun: true)), Words(dialog));
                Assert.Contains(Localizer.T("welcome.about"), Words(dialog));
                Assert.DoesNotContain(chinese[^1], Words(dialog));
            }
        }
        finally { Localizer.SetLanguage(before); }
    });

    [Fact]
    public void TheRail_IsOpenForTheTour_AndGoesBackAfterwards()
    {
        var saved = new List<bool>();
        var rail = new NavRail(preferCollapsed: true, saved.Add);
        rail.HoldOpen(true);
        Assert.False(rail.IsCollapsed);
        rail.OnWindowWidth(NavRail.AutoCollapseBelow - 1);
        Assert.False(rail.IsCollapsed);
        rail.HoldOpen(false);
        Assert.True(rail.IsCollapsed);
        rail.OnWindowWidth(NavRail.AutoCollapseBelow + 1);
        Assert.True(rail.IsCollapsed);
        Assert.Empty(saved);
    }
}
