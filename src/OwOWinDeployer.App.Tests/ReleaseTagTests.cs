using OwOWinDeployer.App.Services.Software;
using Xunit;

namespace OwOWinDeployer.App.Tests;

public class ReleaseTagTests
{
    [Theory]
    [InlineData("v2.1.0", "2.0.9", true)]
    [InlineData("release-3.0", "2.9.1", true)]
    [InlineData("v2.1.0", "2.1.0.0", false)]
    [InlineData("v2.0.0", "2.1.0", false)]
    [InlineData("nightly", "1.0", false)]
    [InlineData("v1.0", "", false)]
    public void Newer_NeedsAVersionOnBothSides(string tag, string installed, bool newer)
        => Assert.Equal(newer, UpdateChecker.IsNewerRelease(tag, installed));
}
