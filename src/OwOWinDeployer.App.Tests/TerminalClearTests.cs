using OwOWinDeployer.App.Services.Terminal;
using Xunit;

namespace OwOWinDeployer.App.Tests;

/// <summary>"Clear" keeps what is being typed and sends nothing to the shell.</summary>
public class TerminalClearTests
{
    private static VtScreen Screen(string output)
    {
        var screen = new VtScreen(20, 5);
        screen.Feed(output);
        return screen;
    }

    private static string[] Lines(VtScreen screen, int scroll = 0)
    {
        var f = screen.Snapshot(scroll);
        return Enumerable.Range(0, f.Rows).Select(r => new string(f.Cells.Skip(r * f.Cols).Take(f.Cols).Select(c => c.Ch).ToArray()).TrimEnd()).ToArray();
    }

    private static (int, int) Cursor(VtScreen screen) => (screen.Snapshot(0).CursorX, screen.Snapshot(0).CursorY);

    [Theory]
    [InlineData("C:\\work>del *.t")]     // cmd
    [InlineData("PS C:\\> Remove-It")]   // PowerShell
    [InlineData("me@box:~$ rm -r ")]     // bash
    public void TheHalfTypedLine_MovesToTheTop(string typed)
    {
        var screen = Screen("one\r\ntwo\r\nthree\r\n" + typed);
        var at = Cursor(screen).Item1;
        screen.ClearKeepingInput();
        Assert.Equal(new[] { typed.TrimEnd(), "", "", "", "" }, Lines(screen));
        Assert.Equal((at, 0), Cursor(screen));
        Assert.Equal(0, screen.Snapshot(0).Scrollback);
    }

    [Fact]
    public void ScrollbackGoes()
    {
        var screen = Screen(string.Concat(Enumerable.Range(1, 30).Select(i => $"line {i}\r\n")) + "PS> dir");
        screen.ClearKeepingInput();
        Assert.Equal(new[] { "PS> dir", "", "", "", "" }, Lines(screen, scroll: 100));
    }

    [Theory]
    [InlineData("old\r\nPS> 0123456789012345678", "PS> 0123456789012345", "678")]   // wrapped
    [InlineData("old\r\nPS> foreach {\r\n>> x", "PS> foreach {", ">> x")]            // continued
    public void AllLinesOfTheCommandStay(string output, string first, string second)
    {
        var screen = Screen(output);
        screen.ClearKeepingInput();
        Assert.Equal(new[] { first, second }, Lines(screen).Take(2));
    }

    /// <summary>The pseudo-console still counts from where the line was: what it addresses by row number has to land on it.</summary>
    [Fact]
    public void LaterOutput_StaysInStep_WithThePseudoConsole()
    {
        var screen = Screen("a\r\nb\r\nc\r\nPS> ");
        screen.ClearKeepingInput();
        screen.Feed("\x1b[4;5Hdir");   // row 4 of the pseudo-console
        Assert.Equal("PS> dir", Lines(screen)[0]);
        screen.Feed("\r\nfile\r\nPS> ");
        Assert.Equal(new[] { "PS> dir", "file", "PS>", "", "" }, Lines(screen));
        screen.Feed("x\r\ny\r\nz\r\nw");
        Assert.Equal(new[] { "file", "PS> x", "y", "z", "w" }, Lines(screen));
        Assert.Equal(new[] { "PS> dir", "file", "PS> x", "y", "z" }, Lines(screen, scroll: 1));
    }

    [Fact]
    public void WhenTheProgramPaintsTheTopAgain_ItIsShown()
    {
        var screen = Screen("a\r\nb\r\nPS> ");
        screen.ClearKeepingInput();
        screen.Feed("\x1b[1;1Hnew");
        Assert.Equal(new[] { "new", "", "PS>" }, Lines(screen).Take(3));
    }

    [Fact]
    public void TheClearButton_SendsNothing()
    {
        var source = File.ReadAllText(Path.Combine(SourceTree.App, "ViewModels", "Terminal", "TerminalSessionViewModel.cs"));
        var command = source[source.IndexOf("ClearCommand = new", StringComparison.Ordinal)..source.IndexOf("RestartCommand = new", StringComparison.Ordinal)];
        Assert.Contains("ClearKeepingInput()", command);
        Assert.DoesNotContain("Write(", command);
        Assert.DoesNotContain("Send(", command);
    }
}
