using System.Runtime.CompilerServices;
using System.Windows;
using System.Windows.Controls;
using OwOWinDeployer.App.Behaviors;
using OwOWinDeployer.App.Views.Pet;
using Xunit;

namespace OwOWinDeployer.App.Tests;

public class TouchTests
{
    private static readonly string AppDir = Path.GetFullPath(Path.Combine(Path.GetDirectoryName(Here())!, "..", "OwOWinDeployer.App"));
    private static string Here([CallerFilePath] string path = "") => path;
    private static string Source(string file) => File.ReadAllText(Path.Combine(AppDir, file));

    [Theory]
    [InlineData(3, 100, TouchGestures.Press.Tap)]
    [InlineData(3, 700, TouchGestures.Press.LongPress)]
    [InlineData(30, 100, TouchGestures.Press.Drag)]
    [InlineData(30, 900, TouchGestures.Press.Drag)]
    public void APress_IsATapADragOrALongPress(double farthest, int ms, TouchGestures.Press expected)
        => Assert.Equal(expected, TouchGestures.Judge(farthest, TimeSpan.FromMilliseconds(ms)));

    [Theory]
    [InlineData(3, 2, TouchGestures.OnPet.Undecided)]
    [InlineData(14, 5, TouchGestures.OnPet.Stroke)]
    [InlineData(-14, -5, TouchGestures.OnPet.Stroke)]
    [InlineData(4, -14, TouchGestures.OnPet.Lift)]
    [InlineData(-3, 20, TouchGestures.OnPet.Lift)]
    public void OnThePet_TheFirstWayDecides(double x, double y, TouchGestures.OnPet expected)
        => Assert.Equal(expected, TouchGestures.Judge(new Vector(x, y)));

    [Fact]
    public void AStrokingFinger_IsNoticedByTheSameWatchAsAMouse()
    {
        var watch = new StrokeWatch();
        var at = new Point(80, 70);
        var now = new DateTime(2026, 12, 27, 12, 0, 0, DateTimeKind.Utc);
        var stroked = false;
        foreach (var x in new[] { 92, 110, 130, 110, 90, 70, 90, 110, 130 })
            stroked |= watch.Move(at with { X = x }, now = now.AddMilliseconds(60));
        Assert.True(stroked);
        Assert.Equal(TouchGestures.OnPet.Stroke, TouchGestures.Judge(new Point(92, 71) - at));
    }

    [Fact]
    public void ASmallButton_ReactsWithinAFingersSize_AndTheNearerOfTwoWins()
    {
        Rect[] two = [new(0, 0, 28, 26), new(34, 0, 28, 26)];
        Assert.Equal(0, TouchGestures.Pick(new Point(14, 34), two));    // 22 below its middle
        Assert.Equal(-1, TouchGestures.Pick(new Point(14, 36), two));
        Assert.Equal(0, TouchGestures.Pick(new Point(30, 10), two));    // the gap: nearer to the first
        Assert.Equal(1, TouchGestures.Pick(new Point(32, 10), two));
        Assert.Equal(-1, TouchGestures.Pick(new Point(200, 10), two));
    }

    [Fact]
    public void AScrollingArea_OnlyTakesTheFingerWhereItCanGo()
    {
        Assert.Equal(PanningMode.None, TouchGestures.Panning(0, 0));
        Assert.Equal(PanningMode.VerticalOnly, TouchGestures.Panning(0, 5));
        Assert.Equal(PanningMode.HorizontalOnly, TouchGestures.Panning(5, 0));
        Assert.Equal(PanningMode.Both, TouchGestures.Panning(5, 5));
    }

    /// <summary>The style in App.xaml says the same as the decision above.</summary>
    [Fact]
    public void TheScrollStyle_FollowsThePanningDecision()
    {
        var style = Source("App.xaml");
        style = style[style.IndexOf("<Style TargetType=\"ScrollViewer\">", StringComparison.Ordinal)..];
        style = style[..style.IndexOf("CardIconButton", StringComparison.Ordinal)];
        Assert.Contains("<Setter Property=\"PanningMode\" Value=\"Both\" />", style);
        Assert.Contains("<Trigger Property=\"ScrollableWidth\" Value=\"0\"><Setter Property=\"PanningMode\" Value=\"VerticalOnly\" />", style);
        Assert.Contains("<Trigger Property=\"ScrollableHeight\" Value=\"0\"><Setter Property=\"PanningMode\" Value=\"HorizontalOnly\" />", style);
        Assert.Contains("<Setter Property=\"PanningMode\" Value=\"None\" />", style);
    }

    [Theory]
    [InlineData(30, 0, 100, 300, 30)]     // the inner list is at its top, the page moves back
    [InlineData(50, 30, 10, 300, 10)]     // only what is new, only as far as there is room
    [InlineData(-30, 0, 100, 300, -30)]
    [InlineData(-30, 0, 290, 300, -10)]
    [InlineData(30, 0, 0, 300, 0)]
    public void TheAreaAround_TakesOverAtTheEnd(double overshoot, double taken, double offset, double scrollable, double expected)
        => Assert.Equal(expected, TouchGestures.HandOver(overshoot, taken, offset, scrollable));

    [Fact]
    public void AFieldUnderTheKeyboard_IsMovedUp()
    {
        Assert.Equal(0, TouchGestures.Covered(fieldBottom: 500, screenBottom: 1000, keyboardHeight: 0));
        Assert.Equal(0, TouchGestures.Covered(600, 1000, 350));
        Assert.Equal(58, TouchGestures.Covered(700, 1000, 350));
    }

    /// <summary>With a mouse nothing is taller than before: the row height is 0 until a finger has been used.</summary>
    [Fact]
    public void ForTheMouse_NoRowIsRaised()
    {
        foreach (var skin in new[] { "Skins/Classic.xaml", "Skins/Clear.xaml" })
            Assert.Contains("<sys:Double x:Key=\"Touch.Row\">0</sys:Double>", Source(skin));
        Sta.Run(() =>
        {
            foreach (Control row in new Control[] { new ListBoxItem(), new MenuItem(), new ComboBoxItem() }) Assert.Equal(0, row.MinHeight);
            Assert.Equal(0, new DataGrid().MinRowHeight);
        });
    }
}
