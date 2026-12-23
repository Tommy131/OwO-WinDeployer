using OwOWinDeployer.App.Views.Common;
using Xunit;

namespace OwOWinDeployer.App.Tests;

public class FillGridTests
{
    [Theory]
    [InlineData(1000, 4, 4)]
    [InlineData(700, 4, 2)]     // three would fit, and leave one alone in the last row
    [InlineData(300, 4, 1)]
    [InlineData(2400, 4, 4)]    // never more columns than tiles
    [InlineData(1000, 1, 1)]
    [InlineData(1000, 5, 4)]    // no number of columns avoids the gap: as many as fit
    [InlineData(1000, 6, 3)]
    public void Columns_FillTheWidth_WithoutAGapInTheLastRow_WherePossible(double width, int tiles, int columns)
        => Assert.Equal(columns, FillGrid.Columns(width, tiles, minTile: 220, gap: 12));
}
