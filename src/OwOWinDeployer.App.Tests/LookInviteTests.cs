using OwOWinDeployer.App.Services.Infra;
using OwOWinDeployer.App.ViewModels.Shell;
using Xunit;

namespace OwOWinDeployer.App.Tests;

[Collection("Language")]
public class LookInviteTests
{
    [Theory]
    [InlineData(null, false, false, true)]        // came from an earlier version
    [InlineData("classic", false, false, true)]
    [InlineData(null, false, true, false)]        // a new installation
    [InlineData(null, true, false, false)]        // was asked before, whatever the answer was
    [InlineData("clear", false, false, false)]    // found it alone
    public void OnlyUsersOfTheOldLook_AreInvited_Once(string? look, bool seen, bool firstRun, bool invited)
        => Assert.Equal(invited, LookTrialViewModel.ShouldInvite(new AppSettings { UiStyle = look, LookInviteSeen = seen }, firstRun));

    [Fact]
    public void Trial_EndsWithEitherAnswer()
    {
        using var settings = new SettingsViewModel();
        try
        {
            var trial = new LookTrialViewModel(settings, new TourViewModel(_ => { }));
            Assert.False(trial.IsActive);

            trial.Start();
            Assert.True(trial.IsActive && settings.IsLookClear);
            trial.KeepCommand.Execute(null);
            Assert.False(trial.IsActive);
            Assert.True(settings.IsLookClear);

            trial.Start();
            trial.RevertCommand.Execute(null);
            Assert.False(trial.IsActive);
            Assert.True(settings.IsLookClassic);

            // Going back in the settings is an answer too.
            trial.Start();
            settings.IsLookClassic = true;
            Assert.False(trial.IsActive);
        }
        finally { settings.IsLookClassic = true; }
    }
}
