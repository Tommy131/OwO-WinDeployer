using System.Windows.Input;
using OwOWinDeployer.App.Services.Link.Input;
using OwOWinDeployer.App.Views.Link;
using Xunit;

namespace OwOWinDeployer.App.Tests;

public sealed class ScreenArrangementTests
{
    [Theory]
    [InlineData(-2, 1, InputEdge.Left)]
    [InlineData(2, -1, InputEdge.Right)]
    [InlineData(1, -2, InputEdge.Top)]
    [InlineData(-1, 2, InputEdge.Bottom)]
    [InlineData(-1, 1, InputEdge.Left)]
    public void ReleaseCommitsTheLastPreview(double x, double y, InputEdge expected)
    {
        var drag = new ScreenArrangement();
        drag.Preview(-x, -y, 2, 2);
        Assert.Equal(expected, drag.Preview(x, y, 2, 2));
        Assert.Equal<InputEdge?>(expected, drag.Finish(drop: true));
        Assert.Null(drag.Candidate);
    }

    [Fact]
    public void SnapUsesDistanceToTheScreenSlotForRectangularScreens()
    {
        var drag = new ScreenArrangement();
        Assert.Equal(InputEdge.Right, drag.Preview(100, 55, 110, 60));
        Assert.Equal(InputEdge.Top, drag.Preview(25, -55, 110, 60));
    }

    [Theory]
    [InlineData(Key.Left, InputEdge.Left)]
    [InlineData(Key.Right, InputEdge.Right)]
    [InlineData(Key.Up, InputEdge.Top)]
    [InlineData(Key.Down, InputEdge.Bottom)]
    [InlineData(Key.Tab, null)]
    [InlineData(Key.Escape, null)]
    public void ArrowKeysChooseAnEdge(Key key, InputEdge? expected)
        => Assert.Equal(expected, ScreenArrangement.Arrow(key));

    [Fact]
    public void EscapeDiscardsPreviewAndKeepsTheOriginalEdge()
    {
        var edge = InputEdge.Right;
        var drag = new ScreenArrangement();
        Assert.Equal(InputEdge.Top, drag.Preview(0, -1, 2, 2));
        edge = drag.Finish(drop: false) ?? edge;
        Assert.Equal(InputEdge.Right, edge);
        Assert.Null(drag.Candidate);
        Assert.Null(drag.Finish(drop: true));
    }
}
