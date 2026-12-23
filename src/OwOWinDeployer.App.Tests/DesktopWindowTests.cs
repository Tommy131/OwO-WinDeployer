using System.Windows;
using OwOWinDeployer.App.Services.Infra;
using Xunit;

namespace OwOWinDeployer.App.Tests;

public class DesktopWindowTests
{
    private static readonly Thickness Header = new(200, 50, -40, -40);

    private static DesktopMonitor Monitor(double x, double scale, Rect before, bool main = false)
        => new(new Rect(x, 0, 2560, 1440), new Rect(x, 0, 2560, 1392), scale, main, before);

    /// <summary>The main monitor at 100 %, the one to the right of it at 125 %: earlier versions saw 2048 x 1152 there.</summary>
    private static readonly DesktopMonitor[] Mixed = [Monitor(0, 1, new Rect(0, 0, 2560, 1440), main: true), Monitor(2560, 1.25, new Rect(2560, 0, 2048, 1152))];

    [Theory]
    [InlineData(100, 200, 100, 200)]          // on the main monitor nothing changes
    [InlineData(2560, 0, 2560, 0)]
    [InlineData(3560, 1000, 3810, 1250)]
    [InlineData(4600, 1100, 5110, 1375)]
    [InlineData(-30, 200, -30, 200)]          // a little over the edge
    [InlineData(4700, 1200, 5235, 1500)]
    public void APlaceSavedByAnEarlierVersion_IsStillTheSamePlace(double x, double y, double nowX, double nowY)
        => Assert.Equal(new Point(nowX, nowY), DesktopMonitor.FromBefore(new Point(x, y), Mixed));

    [Fact]
    public void WithoutScaling_SavedPlacesAreScreenPixels()
    {
        DesktopMonitor[] plain = [Monitor(0, 1, new Rect(0, 0, 2560, 1440), main: true), Monitor(2560, 1, new Rect(2560, 0, 2560, 1440))];
        foreach (var p in new[] { new Point(7, 9), new Point(2560, 0), new Point(5000, 1300), new Point(-100, -20) }) Assert.Equal(p, DesktopMonitor.FromBefore(p, plain));
    }

    [Theory]
    [InlineData(3810, 1250, true)]
    [InlineData(5069, 700, true)]
    [InlineData(5071, 700, false)]            // less than 40 units, 50 pixels, would be left
    [InlineData(6400, 1250, false)]           // where 1.25 times the old position is
    [InlineData(2311, 700, true)]             // 200 units, 250 pixels, over the left edge
    [InlineData(2309, 700, false)]
    public void Holds_CountsInTheUnitsOfTheMonitor(double x, double y, bool holds) => Assert.Equal(holds, Mixed[1].Holds(new Point(x, y), Header));

    [Fact]
    public void Monitors_FindsTheMainOne_AndEveryOneHasASize()
    {
        var monitors = DesktopWindow.Monitors();
        Assert.Single(monitors, m => m.IsMain);
        Assert.All(monitors, m => Assert.True(m.Scale >= 1 && m.Bounds.Width > 0 && m.Before.Width > 0));
    }

    [Fact]
    public void TheApp_AsksForItsOwnScalingOnEveryMonitor_AndNotForAdministratorRights()
    {
        var manifest = System.Text.Encoding.UTF8.GetString(File.ReadAllBytes(Path.ChangeExtension(typeof(DesktopWindow).Assembly.Location, ".exe")));
        Assert.Contains("PerMonitorV2, PerMonitor</dpiAwareness>", manifest);
        Assert.Contains("level=\"asInvoker\"", manifest);
    }
}
