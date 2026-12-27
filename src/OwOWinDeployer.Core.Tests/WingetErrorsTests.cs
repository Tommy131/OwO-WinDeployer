using OwOWinDeployer.Core.Engine;
using OwOWinDeployer.Core.I18n;
using Xunit;

namespace OwOWinDeployer.Core.Tests;

public class WingetErrorsTests
{
    [Theory]
    [InlineData("winget exit -1978335189", "noUpdate", "0x8A15002B")]
    [InlineData("winget exit -1978335224", "download", "0x8A150008")]
    [InlineData("winget exit -2147012889", "offline", "0x80072EE7")]
    [InlineData("winget exit -1978335209", "noVersion", "0x8A150017")]
    [InlineData("winget exit -1978335212", "noPackage", "0x8A150014")]
    [InlineData("winget exit -1978334971", "disk", "0x8A150105")]
    [InlineData("winget exit -2147024891", "unknown", "0x80070005")]   // not one of winget's own
    [InlineData("winget exit 1603", "unknown", "1603")]                 // an installer's own code
    public void ACodeBecomesWords_AndStaysFindable(string message, string key, string code)
    {
        var text = WingetErrors.Explain(message);
        Assert.Contains(Localizer.T("engine.winget." + key), text);
        Assert.Contains(code, text);
    }

    [Theory]
    [InlineData("git exit 1")]
    [InlineData("winget exit code unclear")]
    [InlineData("Access denied")]
    public void OtherMessagesStayAsTheyAre(string message) => Assert.Equal(message, WingetErrors.Explain(message));

    [Theory]
    [InlineData(-1978335189, null, StepStatus.Skipped)]    // no applicable update
    [InlineData(-1978335135, null, StepStatus.Skipped)]    // already installed
    [InlineData(-1978334962, null, StepStatus.Skipped)]    // a higher version is installed
    [InlineData(-1978335189, "2.40.1", StepStatus.Failed)] // the version there may not be the one asked for
    [InlineData(-1978335224, null, StepStatus.Failed)]     // download failed
    [InlineData(1638, null, StepStatus.Failed)]            // not winget's own code: don't guess
    public void AlreadyThereIsNoFailure_UnlessAVersionWasAskedFor(int code, string? version, StepStatus expected)
        => Assert.Equal(expected, WingetErrors.Outcome(code, version).Status);

    [Fact]
    public void NothingStaysNothing() => Assert.Equal("", WingetErrors.Explain(null));

    [Fact]
    public void EveryKnownCodeHasATextInEveryLanguage()
    {
        foreach (var lang in new[] { "zh", "en", "de" })
        {
            using var stream = typeof(Localizer).Assembly.GetManifestResourceNames().Where(n => n.Contains($".{lang}.") && n.EndsWith("engine.json"))
                .Select(typeof(Localizer).Assembly.GetManifestResourceStream).Single()!;
            using var json = System.Text.Json.JsonDocument.Parse(stream);
            foreach (var key in WingetErrors.Known.Values.Append("unknown").Append("after").Append("withCode").Distinct())
                Assert.True(json.RootElement.TryGetProperty("engine.winget." + key, out _), $"{lang}: engine.winget.{key}");
        }
    }
}
