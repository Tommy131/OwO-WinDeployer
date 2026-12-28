using OwOWinDeployer.App.Services.Infra;
using OwOWinDeployer.App.Services.Net;
using OwOWinDeployer.App.ViewModels.Tools;
using OwOWinDeployer.Core.I18n;
using Xunit;

namespace OwOWinDeployer.App.Tests;

[Collection("Language")]
public class QuotaWatchTests
{
    private static readonly DateTime Now = new(2026, 12, 23, 22, 0, 0);

    private static QuotaMeterViewModel Limit(string label, double left, double hours = 2) => new(new QuotaWindow(label, 100 - left, "", Now.AddHours(hours)));
    private static (string, string, IReadOnlyList<QuotaMeterViewModel>)[] Account(params QuotaMeterViewModel[] meters) => new[] { ("a", "Work", (IReadOnlyList<QuotaMeterViewModel>)meters) };

    [Theory]
    [InlineData("Dec 23, 11:40pm (Europe/Berlin)", "2026-12-23T22:40Z")]
    [InlineData("Dec 27, 2am (Europe/Berlin)", "2026-12-27T01:00Z")]
    [InlineData("Dec 27 at 2am (Europe/Berlin)", "2026-12-27T01:00Z")]
    [InlineData("Jan 2, 12am (Europe/Berlin)", "2027-01-01T23:00Z")]
    [InlineData("11:40pm (Europe/Berlin)", "2026-12-23T22:40Z")]
    [InlineData("3pm (Europe/Berlin)", "2026-12-24T14:00Z")]
    [InlineData("12pm (Asia/Shanghai)", "2026-12-24T04:00Z")]
    [InlineData("Dec 29", null)]            // no time of day
    [InlineData("in a while", null)]
    [InlineData("3pm (Nowhere/Land)", null)]
    [InlineData("13pm (Europe/Berlin)", null)]
    [InlineData("Feb 31, 3pm", null)]
    [InlineData("", null)]
    public void Reset_IsReadExactly_OrNotAtAll(string text, string? expected)
        => Assert.Equal(expected == null ? null : DateTimeOffset.Parse(expected).LocalDateTime, AgentQuota.ParseReset(text, DateTimeOffset.Parse("2026-12-23T21:00Z")));

    [Fact]
    public void TheAnswers_CarryTheMoment()
    {
        var claude = AgentQuota.ParseClaude("""{"result":"Current session: 90% used · resets 11:40pm (Europe/Berlin)\n\nWhat's contributing\n  97%  Start fresh"}""");
        Assert.NotNull(Assert.Single(claude.Windows).ResetsAt);
        var codex = AgentQuota.ParseCodex("""{"id":2,"result":{"rateLimits":{"primary":{"usedPercent":12,"windowDurationMins":300,"resetsAt":1800376193}}}}""");
        Assert.Equal(DateTimeOffset.FromUnixTimeSeconds(1800376193).LocalDateTime, codex.Windows[0].ResetsAt);
    }

    [Fact]
    public void AReset_IsNeverShownInTheWordsOfTheService()
    {
        Assert.Contains("12-29", new QuotaMeterViewModel(new QuotaWindow("w", 40, "Dec 29")).Detail);
        var unclear = new QuotaMeterViewModel(new QuotaWindow("w", 40, "in a while"));
        Assert.Equal("", unclear.Detail);
        Assert.Null(unclear.Tip);
    }

    [Fact]
    public void Accounts_AreGroupedAndFoundByServiceNameOrPlan()
    {
        var quota = new QuotaViewModel();
        quota.Accounts.Clear();
        QuotaAccountViewModel New(QuotaProvider provider, string name, string plan, double used)
        {
            var account = new QuotaAccountViewModel(new QuotaAccount { Provider = provider, Name = name });
            account.Take(new QuotaReport(new[] { new QuotaWindow("5 h", used, "") }, Array.Empty<QuotaBalance>(), plan));
            quota.Accounts.Add(account);
            return account;
        }
        New(QuotaProvider.Codex, "Work", "plus", 58);
        New(QuotaProvider.Claude, "", "max", 10);
        New(QuotaProvider.Codex, "Home", "pro", 20);

        Assert.Equal(new[] { QuotaProvider.Codex, QuotaProvider.Claude }, quota.Groups.Select(g => g.Provider));
        Assert.Equal(2, quota.Groups[0].Accounts.Count);
        Assert.Contains("42%", quota.Groups[0].Summary);

        var codex = quota.Groups[0];
        var wasOpen = codex.IsExpanded;
        try
        {
            codex.IsExpanded = false;
            quota.SearchText = "home";
            Assert.Equal("Home", Assert.Single(Assert.Single(quota.Groups).Accounts).Name);
            Assert.True(codex.IsExpanded);
            codex.IsExpanded = false;                     // only for this search
            quota.SearchText = "MAX";
            Assert.Equal(QuotaProvider.Claude, Assert.Single(quota.Groups).Provider);
            quota.SearchText = "nothing like it";
            Assert.True(quota.HasNoMatch);
            quota.ClearSearchCommand.Execute(null);
            Assert.Equal(2, quota.Groups.Count);
            Assert.False(codex.IsExpanded);
        }
        finally { codex.IsExpanded = wasOpen; }
    }

    [Theory]
    [InlineData(0.2, "1 分钟")]
    [InlineData(59.5, "1 小时")]
    [InlineData(80, "1 小时 20 分钟")]
    [InlineData(1440 * 5, "5 天")]
    [InlineData(1440 * 3 + 185, "3 天 3 小时")]
    public void TimeLeft_IsShort(double minutes, string expected)
    {
        var before = Localizer.Current;
        try { Localizer.SetLanguage("zh"); Assert.Equal(expected, QuotaMeterViewModel.TimeLeft(TimeSpan.FromMinutes(minutes))); }
        finally { Localizer.SetLanguage(before); }
    }

    [Fact]
    public void EachStep_IsToldOnce()
    {
        var watch = new QuotaWatch();
        QuotaNews? At(double left) => watch.Look(Account(Limit("5 h", left)), 20, Now).SingleOrDefault()?.News;
        Assert.Null(At(60));
        Assert.Null(At(21));
        Assert.Equal(QuotaNews.Low, At(20));
        Assert.Null(At(20));
        Assert.Null(At(12));
        Assert.Null(At(23));                       // around the line: no chatter
        Assert.Null(At(19));
        Assert.Equal(QuotaNews.Low, At(5));
        Assert.Null(At(3));
        Assert.Equal(QuotaNews.Gone, At(0));
        Assert.Null(At(0));
        Assert.Equal(QuotaNews.Back, At(100));
        Assert.Null(At(100));
        Assert.Equal(QuotaNews.Gone, At(0));       // straight down
    }

    [Fact]
    public void OnlyTheWorst_IsToldForAnAccount_AndNothingOutdated()
    {
        var watch = new QuotaWatch();
        var alert = Assert.Single(watch.Look(Account(Limit("5 h", 15), Limit("week", 8, 70)), 20, Now));
        Assert.Equal("week", alert.Meter.Label);
        Assert.Empty(new QuotaWatch().Look(Account(Limit("5 h", 2, -1)), 20, Now));                                      // started anew since
        Assert.Empty(new QuotaWatch().Look(Account(new QuotaMeterViewModel(new QuotaWindow("5 h", null, ""))), 20, Now));   // unknown is not empty
        Assert.Single(new QuotaWatch().Look(Account(new QuotaMeterViewModel(new QuotaBalance("$", 1), 10)), 20, Now));
        Assert.False(QuotaWatch.IsCurrent(alert, Now.AddHours(71)));
    }

    [Fact]
    public void ItAsksSooner_WhenALimitIsClose_AndRightAfterAReset()
    {
        Assert.Equal(Now + QuotaWatch.Usually, QuotaWatch.NextLook(new[] { Limit("5 h", 90) }, 20, Now));
        Assert.Equal(Now + QuotaWatch.WhenClose, QuotaWatch.NextLook(new[] { Limit("5 h", 30) }, 20, Now));
        Assert.Equal(Now + QuotaWatch.Usually, QuotaWatch.NextLook(new[] { Limit("5 h", 0) }, 20, Now));
        Assert.Equal(Now.AddMinutes(4), QuotaWatch.NextLook(new[] { Limit("5 h", 0, 0.05) }, 20, Now));
        Assert.Equal(Now + QuotaWatch.Usually, QuotaWatch.NextLook(Array.Empty<QuotaMeterViewModel>(), 20, Now));
    }

    [Fact]
    public void ItSaysWhichAccount_HowMuch_AndWhen()
    {
        var before = Localizer.Current;
        try
        {
            Localizer.SetLanguage("zh");
            var alert = Assert.Single(new QuotaWatch().Look(Account(Limit("5 小时会话", 10, 0.28), Limit("每周", 59, 75)), 20, Now));
            Assert.Equal(new[] { "Work\n5 小时会话只剩 10%\n17 分钟后重置", "每周还有 59%\n3 天 3 小时后重置" }, alert.Spoken(Now));
            Assert.Equal("Work 的额度快不够了", alert.Title);
            Assert.Equal("5 小时会话: 剩余 10% · 重置：22:16（17 分钟后）\n每周: 剩余 59% · 重置：12-27 01:00（3 天 3 小时后）", alert.Written(Now));
            foreach (var language in new[] { "zh", "en", "de" })
            {
                Localizer.SetLanguage(language);
                foreach (var news in Enum.GetValues<QuotaNews>())
                {
                    var any = alert with { News = news };
                    Assert.DoesNotContain("quota.", any.Title + any.Written(Now) + string.Concat(any.Spoken(Now)));
                    if (any.Occasion.Length > 0) Assert.Contains(any.Occasion, Services.Pets.PetDesign.Occasions);
                }
            }
        }
        finally { Localizer.SetLanguage(before); }
    }

    [Fact]
    public async Task TheGuard_WaitsForItsMoment_AndForThePet()
    {
        var quota = new QuotaViewModel();
        quota.Accounts.Clear();
        var account = new QuotaAccountViewModel(new QuotaAccount { Provider = QuotaProvider.Codex, Name = "Work" });
        account.Take(new QuotaReport(new[] { new QuotaWindow("5 h", 90, "", DateTime.Now.AddHours(2)) }, Array.Empty<QuotaBalance>()));   // just read, so nothing is asked
        quota.Accounts.Add(account);
        var s = new AppSettings();
        bool? pet = null;
        var (spoken, notified) = (0, 0);
        var guard = new QuotaGuard(quota, () => s) { Speak = _ => { if (pet == true) spoken++; return pet; }, Notify = _ => notified++ };
        var now = DateTime.Now;
        Assert.False(s.QuotaWatch);
        await guard.TickAsync(now, default, true);
        s.QuotaWatch = true;
        await guard.TickAsync(now, TimeSpan.FromHours(1), true);   // nobody there
        await guard.TickAsync(now, default, false);                // full screen
        await guard.TickAsync(now, default, true);                 // the pet still says something else
        Assert.Equal((0, 0), (spoken, notified));
        (pet, s.QuotaWatchNotify) = (true, false);
        await guard.TickAsync(now, default, true);
        await guard.TickAsync(now, default, true);
        Assert.Equal((1, 0), (spoken, notified));
        pet = false;                                               // no pet: a notification in any case
        Assert.True(await guard.TellNowAsync());
        Assert.Equal((1, 1), (spoken, notified));
        s.QuotaWatchLine = 30;                                     // another line counts afresh
        await guard.TickAsync(now, default, true);
        Assert.Equal((1, 2), (spoken, notified));
    }
}
