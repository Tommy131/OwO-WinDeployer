using OwOWinDeployer.App.Services.Infra;
using OwOWinDeployer.App.Services.Sys;
using OwOWinDeployer.App.ViewModels.Shell;
using OwOWinDeployer.App.ViewModels.Sys;
using OwOWinDeployer.App.ViewModels.Tools;
using Xunit;

namespace OwOWinDeployer.App.Tests;

public sealed class SettingsAndToolsTests
{
    [Fact]
    public async Task FlushingDraftPersistsTrimmedKeywordsAndRaisesSaved()
    {
        var settings = new AppSettings();
        string? persisted = null;
        using var vm = new SettingsViewModel(settings,
            value => { persisted = value.RedactKeywords; return true; }, _ => throw new InvalidOperationException());
        var saved = 0;
        vm.Saved += () => saved++;

        vm.MarkEditorChanged(nameof(vm.RedactKeywords), "  token-name, secret-name  ");
        await vm.FlushPendingEditsAsync();

        Assert.Equal("token-name, secret-name", persisted);
        Assert.Equal(1, saved);
        Assert.NotEmpty(vm.RedactKeywordsNote);
    }

    [Fact]
    public async Task InvalidFolderKeepsSavedValueAndVisibleEdit()
    {
        var settings = new AppSettings { DevRoot = @"C:\saved" };
        using var vm = new SettingsViewModel(settings, _ => throw new InvalidOperationException(), _ => throw new InvalidOperationException());

        vm.DevRoot = "relative";
        await vm.FlushPendingEditsAsync();

        Assert.Equal(@"C:\saved", settings.DevRoot);
        Assert.Equal("relative", vm.DevRoot);
        Assert.NotEmpty(vm.DevRootNote);
    }

    [Fact]
    public async Task FailedWriteRollsBackSettingWithoutChangingInput()
    {
        var settings = new AppSettings { Mirror = "previous" };
        using var vm = new SettingsViewModel(settings, _ => false, _ => throw new InvalidOperationException());

        vm.Mirror = "new";
        await vm.FlushPendingEditsAsync();

        Assert.Equal("previous", settings.Mirror);
        Assert.Equal("new", vm.Mirror);
        Assert.NotEmpty(vm.MirrorNote);
    }

    [Fact]
    public async Task OlderProxyResultCannotReplaceNewerProxyOrBeAppliedAfterDisable()
    {
        const string firstUrl = "http://127.0.0.1:8080";
        const string secondUrl = "http://127.0.0.1:8181";
        var first = new TaskCompletionSource<(bool, string)>();
        var second = new TaskCompletionSource<(bool, string)>();
        var applied = new List<(bool, string)>();
        var settings = new AppSettings { ProxyUrl = firstUrl };
        using var vm = new SettingsViewModel(settings, _ => true,
            url => url == firstUrl ? first.Task : second.Task, (enabled, url) => applied.Add((enabled, url)));

        vm.ProxyEnabled = true;
        var firstSave = vm.FlushPendingEditsAsync();
        vm.ProxyUrl = secondUrl;
        second.SetResult((true, ""));
        await vm.FlushPendingEditsAsync();
        Assert.Equal(secondUrl, settings.ProxyUrl);
        Assert.True(settings.ProxyEnabled);

        vm.ProxyEnabled = false;
        first.SetResult((true, ""));
        await firstSave;
        Assert.Equal(secondUrl, settings.ProxyUrl);
        Assert.False(settings.ProxyEnabled);
        Assert.Equal(new[] { (true, secondUrl), (false, secondUrl) }, applied);
    }

    [Fact]
    public async Task FailedProxyTestKeepsTheSavedProxyAndAllowsRetry()
    {
        const string savedUrl = "http://127.0.0.1:8080";
        const string newUrl = "http://127.0.0.1:8181";
        var settings = new AppSettings { ProxyEnabled = true, ProxyUrl = savedUrl };
        var attempts = 0;
        var applied = new List<string>();
        using var vm = new SettingsViewModel(settings, _ => true,
            _ => Task.FromResult((++attempts > 1, "test detail")), (_, url) => applied.Add(url));

        vm.ProxyUrl = newUrl;
        await vm.FlushPendingEditsAsync();
        Assert.Equal(savedUrl, settings.ProxyUrl);
        Assert.Empty(applied);
        Assert.True(vm.CanRetryProxy);
        Assert.Contains("test detail", vm.ProxyUrlNote);

        vm.RetryProxyCommand.Execute(null);
        await vm.FlushPendingEditsAsync();
        Assert.Equal(newUrl, settings.ProxyUrl);
        Assert.Equal(newUrl, Assert.Single(applied));
        Assert.False(vm.CanRetryProxy);
    }

    [Fact]
    public async Task TypingANewProxyAddressInvalidatesThePendingTestBeforeFocusLeaves()
    {
        const string firstUrl = "http://127.0.0.1:8080";
        const string newUrl = "http://127.0.0.1:8181";
        var first = new TaskCompletionSource<(bool, string)>();
        var settings = new AppSettings { ProxyUrl = firstUrl };
        using var vm = new SettingsViewModel(settings, _ => true,
            url => url == firstUrl ? first.Task : Task.FromResult((true, "")));

        vm.ProxyEnabled = true;
        var firstSave = vm.FlushPendingEditsAsync();
        vm.MarkEditorChanged(nameof(vm.ProxyUrl), newUrl);
        first.SetResult((true, ""));
        await firstSave;
        Assert.False(settings.ProxyEnabled);
        Assert.Equal(firstUrl, settings.ProxyUrl);

        await vm.FlushPendingEditsAsync();
        Assert.True(settings.ProxyEnabled);
        Assert.Equal(newUrl, settings.ProxyUrl);
    }

    [Fact]
    public async Task RecentErrorsAreReadOnDemand()
    {
        var read = new TaskCompletionSource<List<EventRow>>();
        var reads = 0;
        using var vm = new MaintenanceViewModel(() => { reads++; return read.Task; });
        Assert.Equal(0, reads);
        Assert.False(vm.HasLoadedEvents);

        var load = vm.LoadEventsAsync();
        Assert.True(vm.IsLoadingEvents);
        Assert.False(vm.HasLoadedEvents);
        read.SetResult([new("2026-12-28", "Critical", 41, "Kernel-Power", "Restarted")]);
        await load;

        Assert.Equal(1, reads);
        Assert.True(vm.HasLoadedEvents);
        Assert.True(Assert.Single(vm.Events).IsCrash);
    }

    [Fact]
    public async Task ToolOutputIsHiddenInitiallyAndCanBeClearedAfterFailure()
    {
        using var vm = new AdvancedToolsViewModel();
        Assert.False(vm.ShowOutput);

        await vm.RunToolAsync("advtools.btn.doctor", () =>
        {
            Assert.True(vm.ShowOutput);
            Assert.NotEmpty(vm.RunningText);
            throw new InvalidOperationException("test failure");
        });

        Assert.False(vm.IsBusy);
        Assert.Contains("test failure", vm.Output);
        vm.ClearCommand.Execute(null);
        Assert.False(vm.ShowOutput);
    }
}
