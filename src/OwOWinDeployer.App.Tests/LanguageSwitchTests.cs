using OwOWinDeployer.App.ViewModels.Shell;
using OwOWinDeployer.Core.I18n;
using Xunit;

namespace OwOWinDeployer.App.Tests;

/// <summary>Tests that switch the process-wide language share this collection, so they never overlap.</summary>
[Collection("Language")]
public class LanguageSwitchTests
{
    [Fact]
    public void UsageLevelName_FollowsTheLanguage()
    {
        var before = Localizer.Current;
        try
        {
            Localizer.SetLanguage(Lang.Zh);
            using var settings = new SettingsViewModel();
            var shown = settings.LevelName;
            settings.PropertyChanged += (_, e) => { if (e.PropertyName == nameof(SettingsViewModel.LevelName)) shown = settings.LevelName; };

            foreach (var language in new[] { Lang.En, Lang.De, Lang.Zh })
            {
                var previous = shown;
                Localizer.SetLanguage(language);
                Assert.NotEqual(previous, shown);
                Assert.Equal(settings.LevelName, shown);
            }
        }
        finally { Localizer.SetLanguage(before); }
    }
}
