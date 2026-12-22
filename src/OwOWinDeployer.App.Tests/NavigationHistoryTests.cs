using OwOWinDeployer.App.ViewModels.Shell;
using Xunit;

namespace OwOWinDeployer.App.Tests;

public class NavigationHistoryTests
{
    private static bool All(object _) => true;

    [Fact]
    public void BackThenForward_ReturnsToTheSamePages()
    {
        var h = Visited("a", "b", "c");
        Assert.Equal("b", h.Move(-1, All));
        h.Visit("b");   // the shell reports the page it just showed
        Assert.Equal("a", h.Move(-1, All));
        Assert.False(h.CanMove(-1, All));
        Assert.Equal("b", h.Move(1, All));
        Assert.Equal("c", h.Move(1, All));
        Assert.Null(h.Move(1, All));
    }

    [Fact]
    public void VisitAfterBack_DropsForwardEntries()
    {
        var h = Visited("a", "b", "c");
        h.Move(-1, All);
        h.Visit("d");
        Assert.False(h.CanMove(1, All));
        Assert.Equal("b", h.Move(-1, All));
    }

    [Fact]
    public void UnavailablePages_AreSkipped()
    {
        var h = Visited("a", "hidden", "c");
        Assert.Equal("a", h.Move(-1, x => !Equals(x, "hidden")));
        Assert.False(h.CanMove(-1, All));
    }

    private static NavigationHistory Visited(params string[] pages)
    {
        var h = new NavigationHistory();
        foreach (var p in pages) h.Visit(p);
        return h;
    }
}
