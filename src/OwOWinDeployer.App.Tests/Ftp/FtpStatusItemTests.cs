using OwOWinDeployer.App.Services.Infra;
using System.Windows;
using OwOWinDeployer.App.Services.Ftp;
using OwOWinDeployer.App.ViewModels;
using OwOWinDeployer.App.ViewModels.Ftp;
using OwOWinDeployer.App.ViewModels.Shell;
using OwOWinDeployer.Core.I18n;
using Xunit;

namespace OwOWinDeployer.App.Tests.Ftp;

[Collection("Operation feedback")]
public class FtpStatusItemTests
{
    private static readonly RelayCommand Open = new(_ => { });

    private static FtpSessionViewModel Session(string name, string host = "files.example.com", string password = "do-not-show")
    {
        var connection = new FtpConnectionSnapshot(host, 21, "explicit", "anna", password, name);
        return new FtpSessionViewModel(FtpRemoteClients.Create(connection), connection, _ => { });
    }

    [Fact]
    public void WithoutAConnection_NothingIsShown() => Assert.Null(StatusBarViewModel.ConnectedServers(Array.Empty<FtpSessionViewModel>(), Open));

    [Theory]
    [InlineData("zh")]
    [InlineData("en")]
    [InlineData("de")]
    public void OneConnection_IsNamed_AndTheTipTellsWhereItGoes_ButNoPassword(string language)
    {
        var before = Localizer.Current;
        try
        {
            Localizer.SetLanguage(language);
            var item = StatusBarViewModel.ConnectedServers(new[] { Session("Backup") }, Open)!;
            Assert.Contains("Backup", item.Text);
            Assert.Equal(StatusTone.Ok, item.Tone);
            Assert.Contains("anna@files.example.com:21", item.Tip);
            Assert.DoesNotContain("do-not-show", item.Tip + item.Text);
            Assert.DoesNotContain("shell.status", item.Tip + item.Text);
        }
        finally { Localizer.SetLanguage(before); }
    }

    [Fact]
    public void SeveralConnections_AreCounted_AndEachIsInTheTip()
    {
        var item = StatusBarViewModel.ConnectedServers(new[] { Session("Backup"), Session("Website", "www.example.com") }, Open)!;
        Assert.Contains("2", item.Text);
        Assert.Contains("Backup", item.Tip);
        Assert.Contains("www.example.com", item.Tip);
    }

    [Fact]
    public void ALostConnection_IsAWarning_UntilItIsBack()
    {
        var sessions = new[] { Session("Backup"), Session("Website") };
        sessions[1].IsLost = true;
        var item = StatusBarViewModel.ConnectedServers(sessions, Open)!;
        Assert.Equal(StatusTone.Warn, item.Tone);
        Assert.Contains("Website", item.Text);
        Assert.Contains(Localizer.T("shell.status.ftpLostTip"), item.Tip);
        sessions[1].IsLost = false;
        Assert.Equal(StatusTone.Ok, StatusBarViewModel.ConnectedServers(sessions, Open)!.Tone);
    }

    [Fact]
    public void AConnectionWithoutAName_ShowsItsAddressOnce()
    {
        var item = StatusBarViewModel.ConnectedServers(new[] { Session("anna@files.example.com:21") }, Open)!;
        Assert.Contains("anna@files.example.com:21", item.Text);
        Assert.Single(item.Tip.Split('\n'), line => line.Contains("files.example.com"));
    }

    [Fact]
    public async Task WhenTheServerIsBack_TheSuccessReplacesTheFailure()
    {
        using var site = new FtpTestSite();
        var client = new FtpClientViewModel { Mode = "none", Host = "127.0.0.1", Port = site.Port, UserName = "tester", Password = "secret" };
        var bubbles = new List<BubbleItem>();
        Bubble.Shown = bubbles.Add;
        try
        {
            Assert.True(await client.ConnectAsync(), client.FormNote);
            var session = client.Sessions.Single();
            var since = session.ConnectedAt;
            var config = site.Server.Config;
            site.Server.Stop();
            await session.RefreshAsync();
            Assert.True(session.IsLost);
            var failed = Assert.Single(bubbles, b => b.Key == $"ftp.client.connection.{session.Id}");
            Assert.True(failed.Failed);
            site.Server.Start(config);
            await session.RefreshAsync();
            Assert.False(session.IsLost);
            var reconnected = bubbles.Last(b => b.Key == failed.Key);
            Assert.False(reconnected.Failed);
            Assert.Contains(session.Title, reconnected.Text);
            Assert.True(session.ConnectedAt > since);
        }
        finally { Bubble.Shown = null; client.Shutdown(); }
    }

    [Fact]
    public void TheClient_TellsWhenAConnectionComesAndGoes()
    {
        var client = new FtpClientViewModel();
        var told = 0;
        client.PropertyChanged += (_, e) => { if (e.PropertyName == nameof(client.Sessions)) told++; };
        var session = Session("Backup");
        client.Places.Add(session);
        client.Places.Remove(session);
        Assert.Equal(2, told);
        client.Shutdown();
    }
}
