using System.Globalization;
using OwOWinDeployer.App.Services.Infra;
using OwOWinDeployer.Core.Engine;
using OwOWinDeployer.Core.I18n;
using Xunit;

namespace OwOWinDeployer.App.Tests;

public class DisplayCultureTests
{
    [Theory]
    [InlineData("de", "zh-CN", "1.234,5")]
    [InlineData("en", "de-DE", "1,234.5")]
    [InlineData("zh", "de-DE", "1,234.5")]
    [InlineData("de", "de-CH", null)]   // the user's own settings in that language stay
    public void Numbers_FollowTheLanguageOfTheApp(string language, string system, string? expected)
    {
        var windows = CultureInfo.GetCultureInfo(system);
        var culture = DisplayCulture.For(language, windows);
        if (expected == null) Assert.Same(windows, culture);
        else Assert.Equal(expected, 1234.5.ToString("#,0.0", culture));
    }

    /// <summary>What goes into the program's files must not depend on it.</summary>
    [Fact]
    public void TheSoftwareList_KeepsAPointInItsCsv()
    {
        var before = CultureInfo.CurrentCulture;
        try
        {
            CultureInfo.CurrentCulture = CultureInfo.GetCultureInfo("de-DE");
            var csv = Inventory.ToCsv([new InstalledProgram("a", null, null, null, 1536)]);
            Assert.Contains("1.5", csv);
            Assert.DoesNotContain("1,5", csv);
        }
        finally { CultureInfo.CurrentCulture = before; }
    }
}
