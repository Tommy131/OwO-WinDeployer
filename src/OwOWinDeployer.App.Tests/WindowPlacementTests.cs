using System.Windows;
using OwOWinDeployer.App.Services.Infra;
using Xunit;

namespace OwOWinDeployer.App.Tests;

public class WindowPlacementTests
{
    private static readonly Size Smallest = new(820, 560);
    private static readonly DesktopMonitor[] OneScreen =
        [new(new Rect(0, 0, 1920, 1080), new Rect(0, 0, 1920, 1040), 1, true, new Rect(0, 0, 1920, 1080))];

    [Fact]
    public void ASavedWindow_ComesBack()
        => Assert.Equal((new Size(1200, 800), new Point(100, 50)), WindowPlacement.Fit(1200, 800, new(100, 50), Smallest, OneScreen));

    [Theory]
    [InlineData(3000, 100)]     // the second screen is gone
    [InlineData(-2000, 100)]
    [InlineData(100, -400)]     // the title bar above the screen
    [InlineData(100, 1030)]
    public void APlaceOutsideTheScreens_IsNotTakenOver(int x, int y)
    {
        var (size, corner) = WindowPlacement.Fit(1000, 700, new(x, y), Smallest, OneScreen);
        Assert.Equal(new Size(1000, 700), size);
        Assert.Null(corner);
    }

    [Fact]
    public void TheSize_StaysWithinTheLimits()
    {
        Assert.Equal(new Size(1440, 1040), WindowPlacement.Fit(2500, 2000, null, Smallest, OneScreen).Size);
        Assert.Equal(Smallest, WindowPlacement.Fit(10, 10, null, Smallest, OneScreen).Size);
        Assert.Null(WindowPlacement.Fit(null, null, null, Smallest, OneScreen).Size);
    }
}
