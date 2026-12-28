using OwOWinDeployer.App.Services.Infra;
using OwOWinDeployer.App.ViewModels.Sys;
using Xunit;

namespace OwOWinDeployer.App.Tests;

public class OverviewTests
{
    [Fact]
    public void Programs_AreAddedUp_AndSortedByUse()
    {
        var rows = new[] { ("chrome", 10.0), ("Chrome", 15.0), ("code", 20.0), ("idle", 0.0), ("a", 1.0), ("b", 2.0), ("c", 3.0), ("d", 4.0) };
        var top = HardwareDetailViewModel.Rank(rows, memory: false);
        Assert.Equal(new[] { "chrome", "code", "d", "c", "b" }, top.Select(t => t.Label));
        Assert.Equal(25.0.ToString("0.0") + "%", top[0].Value);
    }

    [Theory]
    [InlineData("hansk", "H")]
    [InlineData(" 陈小明", "陈")]
    [InlineData("👩‍💻 dev", "👩‍💻")]
    [InlineData("  ", "?")]
    public void Picture_WithoutAFile_ShowsTheFirstLetter(string name, string expected)
        => Assert.Equal(expected, UserProfile.Initial(name));

    [Fact]
    public void Colour_BelongsToTheName_AndCarriesWhiteLetters()
    {
        Assert.Equal(UserProfile.Tint("hansk"), UserProfile.Tint(" hansk "));
        foreach (var (from, to) in UserProfile.Tints)
            foreach (var colour in new[] { from, to })
                Assert.True(White(colour) >= 4.5, $"{colour}: {White(colour):0.00}");
    }

    [Fact]
    public void Nickname_IsTrimmed_AndCutWithoutBreakingACharacter()
    {
        Assert.Null(UserProfile.Clean("   "));
        Assert.Equal("小明", UserProfile.Clean(" 小明 "));
        Assert.Equal(string.Concat(Enumerable.Repeat("👩‍💻", UserProfile.LongestName)), UserProfile.Clean(string.Concat(Enumerable.Repeat("👩‍💻", 30))));
    }

    private static double White(string hex)
    {
        double Part(int at) { var v = Convert.ToInt32(hex.Substring(at, 2), 16) / 255.0; return v <= 0.03928 ? v / 12.92 : Math.Pow((v + 0.055) / 1.055, 2.4); }
        return 1.05 / (0.2126 * Part(1) + 0.7152 * Part(3) + 0.0722 * Part(5) + 0.05);
    }

    /// <summary>The page shows these while the slow query still runs.</summary>
    [Fact]
    public void FixedDisks_HoldTheSystemDrive()
    {
        var system = System.IO.Path.GetPathRoot(Environment.SystemDirectory)!.TrimEnd('\\');
        var disk = Assert.Single(OwOWinDeployer.App.Services.Sys.SystemInfo.FixedDisks(), d => d.Drive == system);
        Assert.InRange(disk.FreeBytes, 1, disk.SizeBytes);
    }
}
