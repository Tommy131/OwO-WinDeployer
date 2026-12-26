using System.Runtime.CompilerServices;
using OwOWinDeployer.App.Services.Infra;
using OwOWinDeployer.App.ViewModels;
using OwOWinDeployer.App.ViewModels.Deploy;
using OwOWinDeployer.Core;
using OwOWinDeployer.Core.Engine;
using OwOWinDeployer.Core.Models;
using Xunit;

namespace OwOWinDeployer.App.Tests;

/// <summary>Retry, skip and the remembered ticks. No installer is ever run.</summary>
[Collection("Language")]
public class InstallRunTests
{
    private static ProgressItemViewModel Row(string id, string op, string kind, string? version = null)
        => new(id, "winget", op) { Id = id, Kind = kind, Version = version };

    [Fact]
    public async Task Retry_RepeatsTheSameOperation()
    {
        var done = new List<string>();
        var actions = new RetryActions(
            i => { done.AddRange(i.Select(x => "install " + x.Id)); return Task.CompletedTask; },
            i => { done.AddRange(i.Select(x => "update " + x.Id)); return Task.CompletedTask; },
            i => { done.Add("uninstall " + i.Id); return Task.CompletedTask; },
            (i, v) => { done.Add($"downgrade {i.Id} {v}"); return Task.CompletedTask; },
            (i, op) => { done.Add($"{op} {i.Id}"); return Task.CompletedTask; });
        var rows = new[]
        {
            Row("a", RunOps.Uninstall, "failed"), Row("b", RunOps.Update, "failed"), Row("c", RunOps.Downgrade, "failed", "1.2"),
            Row("d", RunOps.Stop, "failed"), Row("e", RunOps.Install, "interrupted"),
            Row("old", "", "failed"), Row("f", RunOps.Downgrade, "failed"),
            Row("g", RunOps.Install, "failed"), Row("g", RunOps.Install, "ok"),
        };

        await RunRetry.RunAsync(RunRetry.Pick(rows), id => new CatalogItem { Id = id }, actions);

        Assert.Equal(new[] { "install e", "update b", "uninstall a", "downgrade c 1.2", "stop d" }, done);
        Assert.False(rows[5].CanRetry);
    }

    [Fact]
    public void History_KeepsTheOperation_AndOldLinesOfferNoRetry()
    {
        RunHistory.Clear();
        try
        {
            RunHistory.Append(new RunRecord { Id = "old", Name = "Old", Op = "卸载", Status = "失败" });
            var page = new ProgressViewModel();
            page.Done(page.Enqueue("new", "New", "winget", RunOps.Uninstall), StepStatus.Failed, "boom");

            var loaded = new ProgressViewModel().Items;

            Assert.False(loaded[0].CanRetry);
            Assert.Equal("卸载", loaded[0].Verb);
            Assert.True(loaded[1].CanRetry);
            Assert.Equal(RunOps.Uninstall, loaded[1].Op);
        }
        finally { RunHistory.Clear(); }
    }

    [Fact]
    public void ARowWhoseRunNeverBegan_IsCanceled_WithoutCountingIntoAnotherRun()
    {
        RunHistory.Clear();
        try
        {
            var page = new ProgressViewModel();
            page.BeginRun(RunOps.Install, 1);
            var before = page.Overall;
            var row = page.Enqueue("late", "Late", "winget", RunOps.Install);

            page.MarkCanceled(row, inRun: false);

            Assert.Equal("canceled", row.Kind);
            Assert.Equal(before, page.Overall);
            Assert.Equal(0, page.QueuedCount);
        }
        finally { RunHistory.Clear(); }
    }

    [Fact]
    public async Task Skip_EndsOnlyTheRunningItem()
    {
        var skip = new SkipSwitch();
        Assert.False(skip.Skip());

        var first = skip.RunAsync(default, async ct => { await Task.Delay(Timeout.Infinite, ct); return StepOutcome.Done(); });
        Assert.True(skip.Skip());
        var (outcome, skipped) = await first;
        Assert.True(skipped);
        Assert.Equal(StepStatus.Skipped, outcome.Status);

        var next = await skip.RunAsync(default, _ => Task.FromResult(StepOutcome.Done()));
        Assert.False(next.Skipped);
        Assert.Equal(StepStatus.Ok, next.Outcome.Status);

        using var batch = new CancellationTokenSource();
        var cancelled = skip.RunAsync(batch.Token, async ct => { await Task.Delay(Timeout.Infinite, ct); return StepOutcome.Done(); });
        batch.Cancel();
        Assert.False((await cancelled).Skipped);
    }

    private static readonly string CatalogDir = Path.GetFullPath(Path.Combine(Path.GetDirectoryName(Here())!, "..", "..", "catalog"));

    private static InstallCenterViewModel Page(UsageLevel level)
    {
        var vm = new InstallCenterViewModel();
        vm.SetLevel(level);
        vm.Initialize(CatalogLoader.Load(Path.Combine(CatalogDir, "catalog.json")), CatalogDir);
        return vm;
    }

    private static List<AppItemViewModel> All(InstallCenterViewModel vm) => vm.Groups.SelectMany(g => g.Items).ToList();
    private static string[] Ticked(InstallCenterViewModel vm) => All(vm).Where(i => i.IsSelected).Select(i => i.Id).Order().ToArray();

    [Fact]
    public void Ticks_FollowTheLevel_AndSurviveARestart()
    {
        SettingsStore.Load().SoftwareTicks.Clear();
        try
        {
            var vm = Page(UsageLevel.Basic);
            // Hidden defaults are not ticked, so not counted and not installed.
            Assert.DoesNotContain(All(vm), i => i.Hidden && i.IsSelected);
            Assert.False(All(vm).First(i => i.Id == "git").IsSelected);
            vm.SetLevel(UsageLevel.Full);
            var git = All(vm).First(i => i.Id == "git");
            Assert.True(git.IsSelected);

            git.IsSelected = false;
            All(vm).First(i => i.Id == "flutter").IsSelected = true;
            var chosen = Ticked(vm);
            Assert.Equal(chosen, Ticked(Page(UsageLevel.Full)));

            // Ticked while listed: not counted once hidden, back when listed again.
            vm.SetLevel(UsageLevel.Basic);
            Assert.DoesNotContain("flutter", Ticked(vm));
            vm.SetLevel(UsageLevel.Full);
            Assert.Contains("flutter", Ticked(vm));

            // Ticked while hidden (peek, profile with hidden items): the user asked for it.
            var basic = Page(UsageLevel.Basic);
            All(basic).First(i => i.Id == "go").IsSelected = true;
            Assert.Contains("go", Ticked(Page(UsageLevel.Basic)));

            // Installed software is not preselected, and the tick does not return after install / uninstall.
            basic.Settle("go");
            Assert.DoesNotContain("go", Ticked(Page(UsageLevel.Basic)));
            var full = Page(UsageLevel.Full);
            var node = All(full).First(i => i.Id == "nodejs");
            node.Installed = true;
            Assert.False(node.IsSelected);
        }
        finally
        {
            SettingsStore.Load().SoftwareTicks.Clear();
            SettingsStore.Save(SettingsStore.Load());
        }
    }

    private static string Here([CallerFilePath] string path = "") => path;
}
