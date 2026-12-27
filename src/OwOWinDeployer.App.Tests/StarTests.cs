using System.Net;
using System.Net.Http;
using OwOWinDeployer.App.Services.Infra;
using OwOWinDeployer.App.Services.Software;
using Xunit;

namespace OwOWinDeployer.App.Tests;

public class StarTests
{
    private static readonly DateTime Now = new(2026, 12, 27, 20, 0, 0);

    [Fact]
    public void AsksAfterADayOrTwo_ThenEveryFewDays()
    {
        for (var seed = 0; seed < 200; seed++)
        {
            var random = new Random(seed);
            var s = new AppSettings();
            Assert.False(StarReminder.IsDue(s, Now));
            Assert.True(StarReminder.Prepare(s, Now, random));
            foreach (var (from, to) in new[] { (1, 2), (2, 5), (2, 5), (2, 5) })
            {
                Assert.InRange((s.StarAskAt!.Value - Now).TotalDays, from, to);
                Assert.False(StarReminder.IsDue(s, Now.AddDays(from - 0.1)));
                Assert.True(StarReminder.IsDue(s, Now.AddDays(to)));
                StarReminder.Asked(s, Now, random);
            }
        }
    }

    [Fact]
    public void TheDayStays_WhenTheAppIsStartedAgain()
    {
        var s = new AppSettings();
        StarReminder.Prepare(s, Now, new Random(1));
        var day = s.StarAskAt;
        Assert.False(StarReminder.Prepare(s, Now.AddDays(40), new Random(2)));   // long overdue: still due, not put off
        Assert.Equal(day, s.StarAskAt);
        Assert.True(StarReminder.Prepare(s, Now.AddYears(-5), new Random(3)));   // the clock was wrong before
    }

    [Fact]
    public void ASettledAnswer_IsNeverAskedAgain()
    {
        var s = new AppSettings { StarSettled = true, StarAskAt = Now.AddDays(-1) };
        Assert.False(StarReminder.IsDue(s, Now));
        Assert.False(StarReminder.Prepare(s, Now, new Random(1)));
    }

    [Theory]
    [InlineData("octocat", "octocat")]
    [InlineData("  @Octo-Cat ", "Octo-Cat")]
    [InlineData("https://github.com/octocat/", "octocat")]
    [InlineData("github.com/octocat", "octocat")]
    [InlineData("someone_corp", "someone_corp")]
    [InlineData("", null)]
    [InlineData(null, null)]
    [InlineData("a@example.com", null)]
    [InlineData("-octocat", null)]
    [InlineData("octo/cat", null)]
    [InlineData("octocat?x=1", null)]
    public void UserName_IsReadFromWhatWasTyped(string? typed, string? user) => Assert.Equal(user, StarCheck.UserIn(typed));

    private static string Star(long id, string at) => $$"""{"starred_at":"{{at}}","repo":{"id":{{id}},"full_name":"some/name"} }""";
    private static string Page(params string[] stars) => "[" + string.Join(",", stars) + "]";
    private static string Full(string at) => Page(Enumerable.Repeat(Star(5, at), 100).ToArray());

    private static async Task<(StarAnswer Answer, int Asked)> Ask(params (HttpStatusCode, string)[] replies)
    {
        var asked = 0;
        var answer = await StarCheck.AskAsync("octocat", url =>
        {
            Assert.StartsWith("https://api.github.com/users/octocat/starred?", url);
            Assert.EndsWith($"&page={asked + 1}", url);
            return Task.FromResult(replies[asked++]);
        });
        return (answer, asked);
    }

    [Fact]
    public async Task TheStar_IsFound_AlsoOnALaterPage()
    {
        Assert.Equal((StarAnswer.Starred, 1), await Ask((HttpStatusCode.OK, Page(Star(5, "2026-12-01T00:00:00Z"), Star(1276616637, "2026-11-01T00:00:00Z")))));
        Assert.Equal((StarAnswer.Starred, 2), await Ask((HttpStatusCode.OK, Full("2026-12-01T00:00:00Z")), (HttpStatusCode.OK, Page(Star(1276616637, "2026-11-01T00:00:00Z")))));
    }

    [Fact]
    public async Task StarsOlderThanTheProject_AreNotRead()
        => Assert.Equal((StarAnswer.NotStarred, 1), await Ask((HttpStatusCode.OK, Full("2025-01-01T00:00:00Z"))));

    [Theory]
    [InlineData(HttpStatusCode.OK, "[]", StarAnswer.NothingVisible)]
    [InlineData(HttpStatusCode.NotFound, "{}", StarAnswer.NoSuchUser)]
    [InlineData(HttpStatusCode.Forbidden, "{}", StarAnswer.TooMany)]
    [InlineData(HttpStatusCode.TooManyRequests, "{}", StarAnswer.TooMany)]
    [InlineData(HttpStatusCode.Unauthorized, "{}", StarAnswer.Unreachable)]
    [InlineData(HttpStatusCode.OK, "<html>", StarAnswer.Unreachable)]
    [InlineData(HttpStatusCode.OK, "{}", StarAnswer.Unreachable)]
    public async Task OtherReplies_AreNotTakenForAnAnswer(HttpStatusCode status, string body, StarAnswer expected)
        => Assert.Equal(expected, (await Ask((status, body))).Answer);

    [Fact]
    public async Task NoNetwork_IsNotTakenForANo()
        => Assert.Equal(StarAnswer.Unreachable, await StarCheck.AskAsync("octocat", _ => throw new HttpRequestException()));
}
