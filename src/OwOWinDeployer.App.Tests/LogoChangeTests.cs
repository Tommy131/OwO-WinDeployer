using System.Runtime.CompilerServices;
using System.Text.RegularExpressions;
using OwOWinDeployer.App.Services.Infra;
using OwOWinDeployer.App.Views.Common;
using Xunit;

namespace OwOWinDeployer.App.Tests;

public class LogoChangeTests
{
    private static readonly string Root = Path.GetFullPath(Path.Combine(Path.GetDirectoryName(Here())!, "..", ".."));

    [Fact]
    public void TheNewLogo_IsIntroducedOnce_AndOnlyToThoseWhoKnowTheOldOne()
    {
        var settings = new AppSettings();
        Assert.False(LogoChangeView.ShouldShow(settings, firstRun: true));
        Assert.True(LogoChangeView.ShouldShow(settings, firstRun: false));
        settings.LogoChangeSeen = true;
        Assert.False(LogoChangeView.ShouldShow(settings, firstRun: false));
    }

    /// <summary>The introduction draws the logo itself, so that its parts can move. It must be the same logo.</summary>
    [Fact]
    public void TheIntroduction_DrawsTheRealLogo()
    {
        var svg = File.ReadAllText(Path.Combine(Root, "assets", "branding", "app-icon.svg"));
        var view = File.ReadAllText(Path.Combine(Root, "src", "OwOWinDeployer.App", "Views", "Common", "LogoChangeView.xaml"));
        var outlines = Regex.Matches(svg, "<path d=\"([^\"]+)\"").Select(m => m.Groups[1].Value).ToList();
        Assert.NotEmpty(outlines);
        Assert.All(outlines, o => Assert.Contains(o, view));
        Assert.All(Regex.Matches(svg, "#[0-9A-Fa-f]{6}").Select(m => m.Value.ToUpperInvariant()), c => Assert.Contains(c, view.ToUpperInvariant()));
    }

    [Fact]
    public void TheIcon_HasEverySizeWindowsAsksFor()
    {
        var icon = File.ReadAllBytes(Path.Combine(Root, "src", "OwOWinDeployer.App", "app.ico"));
        var sizes = Enumerable.Range(0, BitConverter.ToUInt16(icon, 4)).Select(i => icon[6 + 16 * i] is 0 ? 256 : icon[6 + 16 * i]).ToList();
        Assert.Equal(new[] { 16, 20, 24, 32, 40, 48, 64, 128, 256 }, sizes);
    }

    private static string Here([CallerFilePath] string path = "") => path;
}
