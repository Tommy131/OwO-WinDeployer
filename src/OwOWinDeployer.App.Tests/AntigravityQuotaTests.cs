using System.Diagnostics;
using System.IO;
using OwOWinDeployer.App.Services.Net;
using OwOWinDeployer.App.ViewModels.Tools;
using OwOWinDeployer.Core.I18n;
using Xunit;

namespace OwOWinDeployer.App.Tests;

[Collection("Language")]
public class AntigravityQuotaTests
{
    private const string Answer = """
        {"status":"SUCCESS","response":"...","command":{"name":"usage","data":{"groups":[
        {"name":"Gemini Models","buckets":[
          {"id":"gemini-weekly","name":"Weekly Limit Remaining","window":"weekly","remaining_fraction":0.67,"reset_time":"2026-12-30T23:04:16Z"},
          {"id":"gemini-5h","name":"Five Hour Limit Remaining","window":"5h","remaining_fraction":0.9877,"reset_time":"2026-12-28T01:35:46Z"}]},
        {"name":"Claude and GPT models","buckets":[
          {"id":"3p-weekly","name":"Weekly Limit Remaining","window":"weekly","remaining_fraction":1},
          {"id":"3p-day","name":"Daily Limit Remaining","window":"daily"}]}]}}}
        """;

    [Fact]
    public void EachGroup_ShowsItsLimits()
    {
        var windows = AgentQuota.ParseAntigravity(Answer).Windows;
        Assert.Equal(new[] { $"Gemini · {Localizer.T("quota.week")}", $"Gemini · {Localizer.Format("quota.hours", 5)}", $"Claude and GPT · {Localizer.T("quota.week")}", "Claude and GPT · Daily Limit Remaining" }, windows.Select(w => w.Label));
        Assert.Equal(33, windows[0].UsedPercent!.Value, 3);
        Assert.Equal(new DateTime(2026, 12, 30, 23, 4, 16, DateTimeKind.Utc).ToLocalTime(), windows[0].ResetsAt);
        Assert.Equal(0, windows[2].UsedPercent);
        Assert.Null(windows[2].ResetsAt);          // nothing used yet, so nothing to reset
        Assert.Null(windows[3].UsedPercent);       // not told is not "used up"
        Assert.Equal(QuotaLevel.Unknown, new QuotaMeterViewModel(windows[3]).Level);
    }

    [Theory]
    [InlineData("You are not signed in. Run agy login.", true)]
    [InlineData("{\"status\":\"ERROR\",\"error\":\"authentication required\"}", true)]
    [InlineData("unknown command: usage", false)]
    [InlineData("{\"status\":\"ERROR\",\"error\":\"unknown command: usage\"}", false)]
    public void WithoutNumbers_ItSaysWhy(string answer, bool signIn)
    {
        var report = AgentQuota.ParseAntigravity(answer);
        Assert.False(report.HasData);
        Assert.Equal(signIn ? Localizer.Format("quota.signIn", "agy") : "unknown command: usage", report.Problem);
    }

    [Fact]
    public void AnEmptyAnswer_IsNotUnderstood() => Assert.Equal(Localizer.T("quota.unknownAnswer"), AgentQuota.ParseAntigravity("").Problem);

    [Fact]
    public void ThePlan_StandsBesideTheName()
    {
        var account = new QuotaAccountViewModel(new QuotaAccount { Provider = QuotaProvider.Antigravity });
        account.Take(AgentQuota.ParseAntigravity(Answer) with { Plan = "Google AI Pro" });
        Assert.Equal("Antigravity · Google AI Pro", account.FullName);
    }

    [Fact]
    public void ThePlan_IsOneShortLine()
    {
        Assert.Equal("Pro[31m", AntigravityPlan.Clean("\u001bPro\r\n[31m "));
        Assert.Equal(40, AntigravityPlan.Clean(new string('x', 500)).Length);
    }

    /// <summary>The payload has the e-mail address and paths too; they must not reach the disk.</summary>
    [Fact]
    public void TheScript_KeepsNothingButThePlan()
    {
        var folder = Directory.CreateDirectory(Path.Combine(Path.GetTempPath(), "owo 套餐 " + Guid.NewGuid().ToString("N"))).FullName;
        try
        {
            File.WriteAllText(Path.Combine(folder, "plan.ps1"), AntigravityPlan.Script);
            Assert.False(Run("""{"email":"a@example.com","cwd":"C:\\x"}"""));   // before the sign-in is through
            Assert.True(Run("""{"plan_tier":"Google AI Pro","email":"a@example.com","cwd":"C:\\x"}"""));
            Assert.Equal("Google AI Pro", File.ReadAllText(Path.Combine(folder, "plan.txt")));
            Assert.Equal(2, Directory.GetFiles(folder).Length);
        }
        finally { Directory.Delete(folder, true); }

        bool Run(string payload)
        {
            using var shell = Process.Start(new ProcessStartInfo("powershell", "-NoProfile -ExecutionPolicy Bypass -File plan.ps1") { WorkingDirectory = folder, RedirectStandardInput = true, UseShellExecute = false, CreateNoWindow = true })!;
            shell.StandardInput.Write(payload);
            shell.StandardInput.Close();
            Assert.True(shell.WaitForExit(30000));
            return File.Exists(Path.Combine(folder, "plan.txt"));
        }
    }

    /// <summary>The page picks by position.</summary>
    [Fact]
    public void ANewProvider_IsAddedAtTheEnd() => Assert.Equal(6, (int)QuotaProvider.Antigravity);
}
