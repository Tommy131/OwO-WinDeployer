using OwOWinDeployer.App.Services.Net;
using OwOWinDeployer.App.Services.Sys;
using OwOWinDeployer.App.ViewModels.Tools;
using Xunit;

namespace OwOWinDeployer.App.Tests;

[Collection("Language")]
public class TypingAndQuotaTests
{
    private static readonly DateTime Start = new(2026, 1, 1, 0, 0, 0, DateTimeKind.Utc);

    [Fact]
    public void Test_CountsWordsOfFiveCharacters_FromTheFirstCharacter()
    {
        var test = new TypingTest(new string('a', 100), "en", TimeSpan.FromMinutes(1));
        test.Type("a", Start);
        test.Type(new string('a', 50), Start.AddSeconds(30));
        Assert.Equal(20, test.Speed(Start.AddSeconds(30)), 1);       // 50 characters = 10 words in half a minute
        Assert.Equal(1, test.Accuracy);
    }

    [Fact]
    public void Test_CountsCharactersForChinese()
    {
        var test = new TypingTest("猫头鹰今天也要认真工作", "zh", TimeSpan.FromMinutes(1));
        test.Type("猫头鹰", Start);
        test.Type("猫头鹰今天也", Start.AddSeconds(6));
        Assert.Equal(60, test.Speed(Start.AddSeconds(6)), 1);
    }

    [Fact]
    public void CorrectedMistakes_StillCountForAccuracy_ButNotAgainstSpeed()
    {
        var test = new TypingTest("abcd", "en", TimeSpan.FromMinutes(1));
        foreach (var input in new[] { "a", "ax", "a", "ab" }) test.Type(input, Start);
        Assert.Equal(2, test.Correct);
        Assert.Equal(2.0 / 3, test.Accuracy, 3);
        test.Type("abcd", Start.AddSeconds(3));
        Assert.True(test.IsOver);
    }

    [Fact]
    public void Test_EndsWithItsTime_AndIgnoresLateInput()
    {
        var test = new TypingTest("abcdef", "en", TimeSpan.FromSeconds(30));
        test.Type("ab", Start);
        test.Type("abc", Start.AddSeconds(31));
        Assert.True(test.IsOver);
        Assert.Equal("ab", test.Input);
        Assert.Equal(30, test.Elapsed(Start.AddHours(1)).TotalSeconds);
    }

    [Theory]
    [InlineData("zh", 400)]
    [InlineData("en", 1400)]
    [InlineData("de", 1400)]
    public void Texts_AreLongEnough(string language, int length)
        => Assert.True(TypingTexts.Compose(language, TimeSpan.FromMinutes(2), new Random(1)).Length >= length);

    [Fact]
    public void Meter_MeasuresOnlyWhileTyping()
    {
        var meter = new TypingMeter();
        for (var i = 0; i <= 25; i++) meter.Tap(Start.AddSeconds(i * 0.2));
        Assert.Equal(300, meter.PerMinute(Start.AddSeconds(5))!.Value, 1);
        Assert.Null(meter.PerMinute(Start.AddSeconds(9)));            // paused
        meter.Tap(Start.AddSeconds(60));
        Assert.Null(meter.PerMinute(Start.AddSeconds(60)));           // a new stretch; the break does not count
    }

    [Theory]
    [InlineData("""{"loggedIn":true,"email":"someone@example.com","orgName":"Someone","subscriptionType":"pro"}""", "pro")]
    [InlineData("""{"loggedIn":true,"authMethod":"api_key","subscriptionType":null}""", "")]
    [InlineData("""{"loggedIn":false}""", "")]
    [InlineData("[]", "")]
    [InlineData("error: unknown command 'auth'", "")]
    [InlineData("", "")]
    public void Claude_TellsThePlan_OrNothing(string answer, string expected) => Assert.Equal(expected, AgentQuota.ParseClaudePlan(answer));

    [Theory]
    [InlineData("pro", "Pro", "Work · Pro")]
    [InlineData("free_workspace", "Free workspace", "Work · Free workspace")]
    [InlineData("", "", "Work")]
    public void Plan_IsShownWithTheName(string plan, string shown, string full)
    {
        var account = new QuotaAccountViewModel(new QuotaAccount { Provider = QuotaProvider.Claude, Name = "Work" });
        account.Take(new QuotaReport(new[] { new QuotaWindow("5 h", 10, "") }, Array.Empty<QuotaBalance>(), plan));
        Assert.Equal((shown, full, plan.Length > 0), (account.Plan, account.FullName, account.HasPlan));
    }

    [Fact]
    public void Codex_ReadsWindowsAndPlan()
    {
        var report = AgentQuota.ParseCodex("""{"id":2,"result":{"rateLimits":{"primary":{"usedPercent":12,"windowDurationMins":300,"resetsAt":1800376193},"secondary":{"usedPercent":85.5,"windowDurationMins":10080,"resetsAt":1800376193},"credits":{"hasCredits":false,"unlimited":false,"balance":null},"planType":"plus"}}}""");
        Assert.Equal(new double?[] { 12, 85.5 }, report.Windows.Select(w => w.UsedPercent));
        Assert.Equal("plus", report.Plan);
        Assert.Empty(report.Balances);
        Assert.NotEqual("", AgentQuota.ParseCodex("""{"id":2,"error":{"code":-32600,"message":"codex account authentication required"}}""").Problem);
    }

    [Theory]
    [InlineData("Current session: 12% used · resets 3pm\\nCurrent week (all models): 40% used · resets Dec 29\\n\\nLast 24h\\n  25% used by subagents")]
    [InlineData("Current session\\n12% used\\nResets 3pm\\n\\nCurrent week (all models)\\n40% used\\nResets Dec 29")]
    public void Claude_ReadsTheLimits_InEitherShape(string text)
    {
        var report = AgentQuota.ParseClaude($$"""{"type":"result","result":"{{text}}"}""");
        Assert.Equal(new double?[] { 12, 40 }, report.Windows.Select(w => w.UsedPercent));
        Assert.Equal(new[] { "3pm", "Dec 29" }, report.Windows.Select(w => w.Resets));
    }

    [Fact]
    public void Claude_WithoutLimits_ShowsWhatItSaid()
    {
        Assert.Contains("claude", AgentQuota.ParseClaude("""{"result":"Not logged in · Please run /login"}""").Problem);
        Assert.Contains("claude", AgentQuota.ParseClaude("""{"result":"Login expired · Run /login to sign in again"}""").Problem);
        Assert.Contains("claude", AgentQuota.ParseClaude("""{"result":"Total cost:            $0.0000"}""").Problem);
        Assert.Equal("Something new", AgentQuota.ParseClaude("""{"result":"Something new\nmore"}""").Problem);
    }

    [Fact]
    public void Balances_AreReadFromTheDocumentedAnswers()
    {
        Assert.Equal(new QuotaBalance("¥", 110m), AgentQuota.ParseDeepSeek("""{"is_available":true,"balance_infos":[{"currency":"CNY","total_balance":"110.00","granted_balance":"10.00","topped_up_balance":"100.00"}]}""").Balances[0]);
        Assert.Equal(49.58894m, AgentQuota.ParseKimi("""{"code":0,"data":{"available_balance":49.58894,"voucher_balance":46.58893,"cash_balance":3.00001},"scode":"0x0","status":true}""", "¥").Balances[0].Left);
        Assert.Equal(new QuotaBalance("$", 74.75m, 100.5m), AgentQuota.ParseOpenRouter("""{"data":{"total_credits":100.5,"total_usage":25.75}}""").Balances[0]);
    }

    [Fact]
    public void Total_IsTheBalanceAfterTheLastTopUp()
    {
        SeenBalance? seen = null;
        foreach (var balance in new[] { 100m, 80m, 30m }) seen = SeenBalance.Next(seen, balance);
        Assert.Equal(100, seen!.Full);
        seen = SeenBalance.Next(seen, 60);        // topped up by 30
        Assert.Equal(60, seen.Full);
        Assert.Equal(60, SeenBalance.Next(seen, 45).Full);
    }

    [Fact]
    public void Meters_ShowWhatIsLeft()
    {
        Assert.Equal(88, new QuotaMeterViewModel(new QuotaWindow("5 h", 12, "")).Left);
        Assert.Equal(QuotaLevel.Critical, new QuotaMeterViewModel(new QuotaWindow("5 h", 85, "")).Level);
        var balance = new QuotaMeterViewModel(new QuotaBalance("¥", 25), 100);
        Assert.Equal(25, balance.Left);
        Assert.All(new[] { "¥25.00", "¥100.00", "¥75.00" }, amount => Assert.Contains(amount, balance.Detail));
        Assert.Equal(100, new QuotaMeterViewModel(new QuotaBalance("¥", 25), 10).Left);   // more than the total that was set
        Assert.Equal(0, new QuotaMeterViewModel(new QuotaBalance("¥", 0), 0).Left);
        Assert.Equal(0, new QuotaMeterViewModel(new QuotaBalance("¥", -3), 100).Left);     // in debt
        Assert.Equal("<1%", new QuotaMeterViewModel(new QuotaBalance("¥", 0.2m), 100).PercentText);
    }

    [Fact]
    public void Accounts_WithoutPermission_HaveNothingToShow_ButKeepNumbersWhenOffline()
    {
        var account = new QuotaAccountViewModel(new QuotaAccount { Provider = QuotaProvider.DeepSeek });
        Assert.False(account.HasData);
        account.Take(QuotaReport.Failed("bad key"));
        Assert.False(account.HasData);
        account.Take(AgentQuota.ParseDeepSeek("""{"balance_infos":[{"currency":"CNY","total_balance":"40.00"}]}"""));
        account.Take(AgentQuota.ParseDeepSeek("""{"balance_infos":[{"currency":"CNY","total_balance":"10.00"}]}"""));
        Assert.Equal(25, account.Meters[0].Left);
        account.SetTotal(20);
        Assert.Equal(50, account.Meters[0].Left);
        account.Take(QuotaReport.Failed("offline", isTemporary: true));
        Assert.True(account.HasData);
        account.Take(QuotaReport.Failed("bad key"));
        Assert.False(account.HasData);
    }

    [Fact]
    public void Keys_AreNotStoredInPlainText()
    {
        var stored = QuotaStore.Encrypt(" secret-value ");
        Assert.DoesNotContain("secret", stored);
        Assert.NotEqual("", stored);
    }

    [Fact]
    public void ViewModel_RemembersLanguageDuration_AndBestPerDuration()
    {
        var s = OwOWinDeployer.App.Services.Infra.SettingsStore.Load();
        var prevLang = s.TypingLanguage;
        var prevDur = s.TypingDuration;
        var prevBest = new Dictionary<string, double>(s.TypingBest);
        try
        {
            s.TypingBest["de:30"] = 88;
            s.TypingBest["de:120"] = 72;
            s.TypingLanguage = "de";
            s.TypingDuration = 0;
            OwOWinDeployer.App.Services.Infra.SettingsStore.Save(s);

            var vm = new TypingTestViewModel();
            Assert.Equal(2, vm.LanguageIndex);
            Assert.Equal(0, vm.LimitIndex);
            Assert.Equal("88", vm.BestText);

            vm.LimitIndex = 2;
            Assert.Equal("72", vm.BestText);
            Assert.Equal(2, OwOWinDeployer.App.Services.Infra.SettingsStore.Load().TypingDuration);
        }
        finally
        {
            s.TypingLanguage = prevLang;
            s.TypingDuration = prevDur;
            s.TypingBest = prevBest;
            OwOWinDeployer.App.Services.Infra.SettingsStore.Save(s);
        }
    }
}
