using OwOWinDeployer.App.Services.Terminal;
using OwOWinDeployer.App.Views.Terminal;
using Xunit;

namespace OwOWinDeployer.App.Tests;

/// <summary>Where the input method opens: the cell of the terminal cursor.</summary>
public class TerminalImeTests
{
    private static (int, int) Place(VtScreen screen, int scroll = 0, int viewCols = 20, int viewRows = 5)
        => TerminalSurface.CursorPlace(screen.Snapshot(scroll), scroll, viewCols, viewRows);

    private static VtScreen Screen(string output)
    {
        var screen = new VtScreen(20, 5);
        screen.Feed(output);
        return screen;
    }

    [Fact]
    public void FollowsTheCursor() => Assert.Equal((4, 1), Place(Screen("one\r\nPS> ")));

    [Fact]
    public void CountsAWideCharacterAsTwoColumns() => Assert.Equal((5, 0), Place(Screen("中文a")));

    [Fact]
    public void OnTheSecondHalfOfAWideCharacter_TakesTheFirst() => Assert.Equal((0, 0), Place(Screen("中\x1b[D")));

    [Fact]
    public void StaysWithTheCursor_WhileAProgramHidesIt() => Assert.Equal((2, 0), Place(Screen("ab\x1b[?25l")));

    /// <summary>Lines 0–6 on a screen of 5 rows: two lines of history, and the cursor on row 2 after moving up.</summary>
    [Theory]
    [InlineData(0, 2)]
    [InlineData(1, 3)]
    [InlineData(2, 4)]
    [InlineData(5, 4)]   // the wheel goes a little past the history
    public void MovesDownWithTheText_WhileScrolledBack(int scroll, int row)
        => Assert.Equal((1, row), Place(Screen("0\r\n1\r\n2\r\n3\r\n4\r\n5\r\n6\x1b[2A"), scroll));

    [Fact]
    public void ScrolledPastTheCursor_StaysOnTheLastRow()
        => Assert.Equal((1, 4), Place(Screen("0\r\n1\r\n2\r\n3\r\n4\r\n5\r\n6"), scroll: 2));

    /// <summary>The screen keeps its old size until the program behind it has been resized.</summary>
    [Fact]
    public void StaysInsideASmallerView() => Assert.Equal((9, 2), Place(Screen("\x1b[5;20H"), viewCols: 10, viewRows: 3));

    [Fact]
    public void StaysInsideTheGrid_AfterAPositionSavedOnAWiderScreen()
    {
        var screen = Screen("\x1b[5;20H\x1b" + "7");
        screen.Resize(10, 3);
        screen.Feed("\x1b" + "8");
        Assert.Equal((9, 2), Place(screen));
    }
}
