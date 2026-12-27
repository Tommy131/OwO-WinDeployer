using System.Windows.Media;
using OwOWinDeployer.App.Views.Terminal;
using Xunit;

namespace OwOWinDeployer.App.Tests;

/// <summary>#78: terminal text on a light ground.</summary>
public class TerminalColorTests
{
    [Theory]
    [InlineData(0xCDCD00)]
    [InlineData(0xFFFF55)]
    [InlineData(0xE5E5E5)]
    [InlineData(0xFFFFFF)]
    [InlineData(0x55FF55)]
    [InlineData(0x55FFFF)]
    public void TerminalText_CanBeReadOnALightGround_InTheSameHue(int rgb)
    {
        var (text, white) = (Color.FromRgb((byte)(rgb >> 16), (byte)(rgb >> 8), (byte)rgb), Color.FromRgb(0xFB, 0xFB, 0xFA));
        var found = TerminalSurface.Readable(text, white);
        Assert.True(Contrast(found, white) >= 4.5, $"{found}");
        Assert.Equal(new[] { text.R == text.G, text.G == text.B, text.R >= text.B }, new[] { found.R == found.G, found.G == found.B, found.R >= found.B });
        // Dark themes keep the colours as they are.
        Assert.Equal(text, TerminalSurface.Readable(text, Color.FromRgb(0x1E, 0x1E, 0x1E)));
    }

    [Fact]
    public void TerminalText_ThatIsReadable_IsLeftAlone_AndWhiteIsNot()
    {
        Assert.Equal(Colors.Black, TerminalSurface.Readable(Colors.Black, Colors.White));
        // White text on a white card is no secret either.
        Assert.True(Contrast(TerminalSurface.Readable(Colors.White, Colors.White), Colors.White) >= 4.5);
    }

    private static double Contrast(Color a, Color b)
    {
        static double Part(byte v) { var x = v / 255.0; return x <= 0.04045 ? x / 12.92 : Math.Pow((x + 0.055) / 1.055, 2.4); }
        static double Luminance(Color c) => 0.2126 * Part(c.R) + 0.7152 * Part(c.G) + 0.0722 * Part(c.B);
        double x = Luminance(a), y = Luminance(b);
        return (Math.Max(x, y) + 0.05) / (Math.Min(x, y) + 0.05);
    }
}
