using OwOWinDeployer.App.Services.Ftp;
using OwOWinDeployer.Core.I18n;
using Xunit;

namespace OwOWinDeployer.App.Tests;

[Collection("Language")]
public class FtpErrorTextTests
{
    [Theory, InlineData(Lang.Zh), InlineData(Lang.De)]
    public void ClientErrors_AreInTheLanguageOfTheApp(string language)
    {
        var before = Localizer.Current;
        try
        {
            Localizer.SetLanguage(language);
            var error = new FtpDestinationExistsException("/a.txt");
            Assert.Equal(Localizer.Format("ftp.error.exists", "/a.txt"), error.Message);
            Assert.DoesNotContain("already exists", error.Message);
            Assert.Equal("/a.txt", error.RemotePath);
        }
        finally { Localizer.SetLanguage(before); }
    }
}
