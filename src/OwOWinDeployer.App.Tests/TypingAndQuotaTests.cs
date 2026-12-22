using OwOWinDeployer.App.Services.Net;
using OwOWinDeployer.App.Services.Sys;
using Xunit;

namespace OwOWinDeployer.App.Tests;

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

    [Fact]
    public void Codex_ReadsWindowsAndPlan()
    {
        var report = AgentQuota.ParseCodex("""{"id":2,"result":{"rateLimits":{"primary":{"usedPercent":12,"windowDurationMins":300,"resetsAt":1800376193},"secondary":{"usedPercent":85.5,"windowDurationMins":10080,"resetsAt":1800376193},"credits":{"hasCredits":false,"unlimited":false,"balance":null},"planType":"plus"}}}""");
        Assert.Equal(new[] { 12, 85.5 }, report.Windows.Select(w => w.UsedPercent));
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
        Assert.Equal(new[] { 12.0, 40.0 }, report.Windows.Select(w => w.UsedPercent));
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
        Assert.Equal("¥110.00", AgentQuota.ParseDeepSeek("""{"is_available":true,"balance_infos":[{"currency":"CNY","total_balance":"110.00","granted_balance":"10.00","topped_up_balance":"100.00"}]}""").Balances[0]);
        Assert.Equal("¥49.59", AgentQuota.ParseKimi("""{"code":0,"data":{"available_balance":49.58894,"voucher_balance":46.58893,"cash_balance":3.00001},"scode":"0x0","status":true}""", "¥").Balances[0]);
        Assert.Equal("$74.75", AgentQuota.ParseOpenRouter("""{"data":{"total_credits":100.5,"total_usage":25.75}}""").Balances[0]);
    }

    [Fact]
    public void Keys_AreNotStoredInPlainText()
    {
        var stored = QuotaStore.Encrypt(" secret-value ");
        Assert.DoesNotContain("secret", stored);
        Assert.NotEqual("", stored);
    }
}
