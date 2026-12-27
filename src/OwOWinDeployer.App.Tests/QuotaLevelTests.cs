using System.Globalization;
using OwOWinDeployer.App.Services.Net;
using OwOWinDeployer.App.ViewModels.Tools;
using Xunit;

namespace OwOWinDeployer.App.Tests;

[Collection("Language")]
public class QuotaLevelTests
{
    [Theory]
    [InlineData(0, QuotaLevel.Critical)]
    [InlineData(19, QuotaLevel.Critical)]
    [InlineData(20, QuotaLevel.Low)]
    [InlineData(50, QuotaLevel.Low)]
    [InlineData(51, QuotaLevel.Plenty)]
    [InlineData(100, QuotaLevel.Plenty)]
    public void Level_ChangesAtTheBoundaries_ForLimitsAndBalances(int left, QuotaLevel expected)
    {
        Assert.Equal(expected, QuotaLevels.Of(left));
        Assert.Equal(expected, new QuotaMeterViewModel(new QuotaWindow("5 h", 100 - left, "")).Level);
        Assert.Equal(expected, new QuotaMeterViewModel(new QuotaBalance("$", left), 100).Level);
    }

    [Theory]
    [InlineData(null)]
    [InlineData(double.NaN)]
    [InlineData(double.PositiveInfinity)]
    public void Level_OfNothingKnown_IsUnknown(double? left) => Assert.Equal(QuotaLevel.Unknown, QuotaLevels.Of(left));

    [Fact]
    public void Level_NeverContradictsTheShownNumber()
    {
        for (var tenths = 0; tenths <= 1000; tenths++)
        {
            var meter = new QuotaMeterViewModel(new QuotaBalance("$", tenths / 10m), 100);
            var shown = meter.PercentText.TrimEnd('%') switch { "<1" => 0, ">99" => 100, var s => int.Parse(s, CultureInfo.CurrentCulture) };
            Assert.Equal((meter.PercentText, QuotaLevels.Of(shown)), (meter.PercentText, meter.Level));
        }
    }

    [Fact]
    public void Limit_WithoutAPercentage_IsUnknown_NeitherFullNorUsedUp()
    {
        var report = AgentQuota.ParseCodex("""{"id":2,"result":{"rateLimits":{"primary":{"windowDurationMins":300,"resetsAt":1800376193},"secondary":{"usedPercent":100,"windowDurationMins":10080}}}}""");
        var meters = report.Windows.Select(w => new QuotaMeterViewModel(w)).ToList();
        Assert.Equal(new[] { QuotaLevel.Unknown, QuotaLevel.Critical }, meters.Select(m => m.Level));
        Assert.Equal("—", meters[0].PercentText);
        Assert.Equal("0%", meters[1].PercentText);
        Assert.NotEqual("", new QuotaMeterViewModel(new QuotaWindow("5 h", null, "")).Detail);   // no empty tooltip
    }

    [Fact]
    public void Balance_WithNothingEverSeen_IsUsedUp()
        => Assert.Equal(QuotaLevel.Critical, new QuotaMeterViewModel(new QuotaBalance("¥", 0), 0).Level);
}
