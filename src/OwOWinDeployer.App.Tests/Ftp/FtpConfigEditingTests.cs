using System.Windows;
using System.Windows.Controls;
using OwOWinDeployer.App.Services.Infra;
using OwOWinDeployer.App.Services.Ftp;
using OwOWinDeployer.App.ViewModels.Ftp;
using OwOWinDeployer.App.Views.Ftp;
using Xunit;

namespace OwOWinDeployer.App.Tests.Ftp;

[CollectionDefinition("Operation feedback", DisableParallelization = true)]
public sealed class OperationFeedbackCollection { }

[Collection("Operation feedback")]
public sealed class FtpConfigEditingTests
{
    [Theory]
    [InlineData("personal", 4)]
    [InlineData("SHARED", 3)]
    public void ResolveMounts_MergesAndPrefersUserAlias(string alias, int count)
    {
        var group = new FtpGroup
        {
            Name = "team", Permissions = FtpPerm.ReadOnly,
            Mounts = [new() { Alias = "shared", ReadOnly = true }, new() { Alias = "docs" }, new() { Alias = "media" }],
        };
        var own = new FtpMount { Alias = alias, Path = "personal", ReadOnly = false };
        var user = new FtpUser { Group = group.Name, Permissions = FtpPerm.Full, Mounts = [own] };
        var config = new FtpServerConfig { Groups = [group], Users = [user] };

        var mounts = config.ResolveMounts(user);
        Assert.Equal(count, mounts.Count);
        Assert.Same(own, Assert.Single(mounts, m => m.Alias.Equals(alias, StringComparison.OrdinalIgnoreCase)));
        Assert.Equal(FtpPerm.ReadOnly, config.Resolve(user).Perms);
        user.UseGroupPermissions = false;
        Assert.Equal(FtpPerm.Full, config.Resolve(user).Perms);
        Assert.Equal(count, config.ResolveMounts(user).Count);
    }

    [Fact]
    public void InvalidSetting_LeavesSavedConfigAvailableToOtherEdits()
    {
        var writes = new List<FtpServerConfig>();
        using var vm = new FtpConfigViewModel(new(), config => { writes.Add(config); return true; });
        Assert.Throws<ArgumentException>(() => vm.Port = "");
        Assert.Throws<ArgumentException>(() => vm.PassiveMax = "49999");
        Assert.Throws<ArgumentException>(() => vm.AllowAnonymous = true);
        Assert.Empty(writes);

        vm.ListenAddress = "127.0.0.1";
        var saved = Assert.Single(writes);
        Assert.Equal("127.0.0.1", saved.ListenAddress);
        Assert.Equal(21, saved.Port);
        Assert.False(saved.AllowAnonymous);
        Assert.True(vm.NeedsRestart);
    }

    [Fact]
    public void FailedSave_DoesNotChangeStartupSnapshotOrUserState()
    {
        var user = new FtpUser { Name = "alice" };
        using var vm = new FtpConfigViewModel(new() { Users = [user] }, _ => false);
        Assert.Throws<ArgumentException>(() => vm.Port = "2121");
        Assert.Equal(21, vm.Snapshot().Port);
        Assert.False(vm.NeedsRestart);
        Assert.False(vm.SetUserEnabled(vm.Users[0], false));
        Assert.True(vm.Users[0].Enabled);
        Assert.True(vm.Snapshot().Users[0].Enabled);
    }

    [Fact]
    public void DeleteFailureKeepsTheRowAndUndoRestoresTheSavedOrder() => Sta.Run(() =>
    {
        var existing = new[] { "first", "middle", "last" }
            .Select(name => new FtpMount { Alias = name, Path = Path.GetTempPath() }).ToArray();
        var allowWrite = false;
        IReadOnlyList<FtpMount> persisted = existing;
        var editor = new FtpMountsEditor(existing, () => "", mounts =>
        {
            if (!allowWrite) return false;
            persisted = mounts;
            return true;
        });
        var panel = (StackPanel)editor.Build();
        var rows = (StackPanel)panel.Children[2];
        var middle = (Border)rows.Children[1];
        var delete = (Button)((Grid)((StackPanel)middle.Child).Children[0]).Children.OfType<DockPanel>().Last().Children[0];
        var bubbles = new List<BubbleItem>();
        Bubble.Shown = bubbles.Add;
        try
        {
            delete.RaiseEvent(new RoutedEventArgs(Button.ClickEvent));
            Assert.Same(middle, rows.Children[1]);
            Assert.Contains("middle", persisted.Select(m => m.Alias));
            Assert.NotEmpty(((TextBlock)((StackPanel)middle.Child).Children[1]).Text);
            Assert.Empty(bubbles);

            allowWrite = true;
            delete.RaiseEvent(new RoutedEventArgs(Button.ClickEvent));
            Assert.Equal(new[] { "first", "last" }, persisted.Select(m => m.Alias));
            Assert.Equal(2, rows.Children.Count);
            var undo = Assert.Single(bubbles);
            Assert.Equal(TimeSpan.FromSeconds(8), undo.Left);
            Assert.NotNull(undo.Run);
            undo.Run!();

            Assert.Same(middle, rows.Children[1]);
            Assert.Equal(new[] { "first", "middle", "last" }, persisted.Select(m => m.Alias));
            Assert.Equal(persisted, editor.Get());
        }
        finally { Bubble.Shown = null; }
    });

    [Theory]
    [InlineData("")]
    [InlineData("..")]
    [InlineData("other/path")]
    [InlineData("other:name")]
    public void AliasValidation_RejectsInvalidNames(string name) =>
        Assert.NotNull(FtpMountsEditor.AliasError(name));
}
