using OwOWinDeployer.App.Services.Ftp;
using OwOWinDeployer.App.ViewModels.Ftp;
using Xunit;

namespace OwOWinDeployer.App.Tests.Ftp;

/// <summary>What the connection dialog edits: ports, saving, renaming and replacing connections.</summary>
[Collection("Language")]
public sealed class FtpConnectFormTests : IDisposable
{
    private readonly List<FtpClientProfile> _before = FtpClientStore.Load();
    private readonly List<FtpClientGroup> _groupsBefore = FtpClientStore.LoadGroups();
    private readonly FtpClientViewModel _vm;
    private bool _replace;

    public FtpConnectFormTests()
    {
        FtpClientStore.Save([]);
        FtpClientStore.SaveGroups([]);
        _vm = new FtpClientViewModel { ConfirmReplaceProfile = _ => _replace, OpenConnectDialog = () => { } };
    }

    public void Dispose() { _vm.Shutdown(); FtpClientStore.Save(_before); FtpClientStore.SaveGroups(_groupsBefore); }

    private void Save(string name, string host) { _vm.NewProfileCommand.Execute(null); (_vm.ProfileName, _vm.Host) = (name, host); _vm.SaveProfileCommand.Execute(null); }
    private static string Stored() => string.Join(" ", FtpClientStore.Load().Select(x => $"{x.Name}={x.Host}"));

    [Fact]
    public void PortFollowsTheProtocolUnlessChosenByHand()
    {
        foreach (var (mode, port) in new[] { (FtpModes.Sftp, 22), (FtpModes.Implicit, 990), (FtpModes.Plain, 21), (FtpModes.Explicit, 21) })
        {
            _vm.Mode = mode;
            Assert.Equal(port, _vm.Port);
        }
        _vm.Port = 2222;
        _vm.Mode = FtpModes.Sftp;
        Assert.Equal(2222, _vm.Port);
    }

    [Fact]
    public void SavingChangesTheSelectedConnectionAndAsksBeforeReplacingAnother()
    {
        Save("a", "one");
        Save("b", "two");
        _vm.ProfileName = "c";                       // b is selected: rename it
        _vm.SaveProfileCommand.Execute(null);
        Assert.Equal("a=one c=two", Stored());

        _vm.ProfileName = "a";
        _vm.SaveProfileCommand.Execute(null);        // the user says no
        Assert.Equal("a=one c=two", Stored());
        _replace = true;
        _vm.SaveProfileCommand.Execute(null);
        Assert.Equal("a=two", Stored());

        Save("", "three");
        Assert.Equal("a=two anonymous@three:21=three", Stored());
    }

    [Fact]
    public void SftpLoginSurvivesSavingAndLoading()
    {
        (_vm.Mode, _vm.Host, _vm.Port, _vm.UserName, _vm.Password) = (FtpModes.Sftp, "host", 2200, "me", "phrase");
        (_vm.UseKey, _vm.KeyPath, _vm.ProfileName) = (true, @"C:\keys\id", "site");
        _vm.SaveProfileCommand.Execute(null);
        _vm.NewProfileCommand.Execute(null);
        Assert.Equal((FtpModes.Explicit, "", 21, "", false), (_vm.Mode, _vm.Host, _vm.Port, _vm.Password, _vm.UseKey));

        _vm.SelectedProfile = _vm.Profiles.Single();
        Assert.Equal((FtpModes.Sftp, "host", 2200, "me", "phrase"), (_vm.Mode, _vm.Host, _vm.Port, _vm.UserName, _vm.Password));
        Assert.Equal((true, @"C:\keys\id"), (_vm.ShowKey, _vm.KeyPath));
        Assert.DoesNotContain("phrase", File.ReadAllText(Path.Combine(AppContext.BaseDirectory, "data", "ftp-clients.json")));
    }

    // ── groups and copies ────────────────────────────────────────────────────
    private FtpSitesViewModel Sites => _vm.Sites;
    private FtpSiteRow Row(string name) => Sites.Rows.Single(x => x.Name == name);
    private void AddGroup(string name) { Sites.AskGroupName = (_, _) => name; Sites.NewGroupCommand.Execute(null); }

    /// <summary>What a newly started app would show, read back from the files: "[group] site site".</summary>
    private static string Shown()
    {
        var fresh = new FtpClientViewModel();
        try { return string.Join(" ", fresh.Sites.Rows.Select(x => x.IsOwnGroup ? $"[{x.Name}]" : x.IsHeading ? "[]" : x.Name)); }
        finally { fresh.Shutdown(); }
    }

    [Fact]
    public void ClonesAreNumberedAndKeepTheLogin()
    {
        (_vm.Mode, _vm.Host, _vm.UserName, _vm.Password, _vm.ProfileName) = (FtpModes.Sftp, "host", "me", "secret", "web");
        _vm.SaveProfileCommand.Execute(null);
        Save("other", "x");
        for (var i = 0; i < 2; i++) Sites.CloneCommand.Execute(Row("web"));
        Sites.CloneCommand.Execute(Row("web (2)"));      // a copy of a copy joins the same row of numbers
        Assert.Equal("web web (2) web (3) web (4) other", Shown());

        _vm.SelectedProfile = Row("web (4)").Site;
        Assert.Equal((FtpModes.Sftp, "host", "me", "secret"), (_vm.Mode, _vm.Host, _vm.UserName, _vm.Password));
        _vm.Host = "changed";
        _vm.SaveProfileCommand.Execute(null);
        Assert.Equal("host", Row("web").Site!.Host);     // copies are independent
    }

    [Fact]
    public void DraggingMovesCopiesAndSorts()
    {
        foreach (var x in new[] { "a", "b", "c" }) Save(x, x);
        Assert.Equal("a b c", Shown());                  // no headings until there is a group
        AddGroup("Work");
        AddGroup("Home");
        Sites.Drop(Row("b"), Row("Work"), after: false, copy: false);
        Sites.Drop(Row("a"), Row("b"), after: false, copy: false);
        Assert.Equal("[] c [Work] a b [Home]", Shown());

        Sites.Drop(Row("a"), Row("Home"), after: false, copy: true);
        Sites.Drop(Row("a"), Row("b"), after: true, copy: false);
        Sites.Drop(Row("Home"), Row("Work"), after: false, copy: false);
        Assert.Equal("[] c [Home] a (2) [Work] b a", Shown());

        Sites.Drop(Row("b"), Sites.Rows[0], after: false, copy: false);
        Assert.Equal("[] c b [Home] a (2) [Work] a", Shown());
    }

    [Fact]
    public void PointlessDropsAreRefused()
    {
        foreach (var x in new[] { "a", "b" }) Save(x, x);
        AddGroup("Work");
        var none = Sites.Rows[0];
        Assert.Null(Sites.DescribeDrop(Row("a"), Row("a"), copy: false));
        Assert.Null(Sites.DescribeDrop(Row("a"), none, copy: false));          // already there
        Assert.Null(Sites.DescribeDrop(none, Row("Work"), copy: false));       // that heading stays on top
        Assert.Null(Sites.DescribeDrop(Row("Work"), Row("Work"), copy: false));
        Assert.NotNull(Sites.DescribeDrop(Row("a"), none, copy: true));
        Sites.Drop(Row("a"), Row("a"), after: true, copy: false);
        Assert.Equal("[] a b [Work]", Shown());
    }

    [Fact]
    public void RenamingAndDeletingAGroupKeepsItsConnections()
    {
        AddGroup("Work");
        AddGroup("work");                                // same name: refused
        _vm.NewInGroupCommand.Execute("Work");
        (_vm.ProfileName, _vm.Host) = ("a", "a");
        _vm.SaveProfileCommand.Execute(null);
        Assert.Equal("[] [Work] a", Shown());

        Sites.AskGroupName = (_, current) => { Assert.Equal("Work", current); return "Office"; };
        Sites.RenameGroupCommand.Execute(Row("Work"));
        Assert.Equal(("[] [Office] a", "Office"), (Shown(), _vm.ProfileGroup));

        Sites.Toggle(Row("Office"));
        Assert.Equal("[] [Office]", Shown());            // closed groups stay closed
        Assert.Equal("a", _vm.SelectedProfile!.Name);    // and what is being edited stays open

        var answer = false;
        Sites.ConfirmDeleteGroup = (name, count) => { Assert.Equal(("Office", 1), (name, count)); return answer; };
        Sites.DeleteGroupCommand.Execute(Row("Office"));
        Assert.Equal("[] [Office]", Shown());
        answer = true;
        Sites.DeleteGroupCommand.Execute(Row("Office"));
        Assert.Equal(("a", ""), (Shown(), _vm.ProfileGroup));
    }

    [Fact]
    public void GroupsSurviveTheLossOfTheirFile()
    {
        AddGroup("Work");
        Save("a", "a");
        Sites.Drop(Row("a"), Row("Work"), after: false, copy: false);
        FtpClientStore.SaveGroups([]);
        Assert.Equal("[] [Work] a", Shown());
    }

    [Fact]
    public void AFailedOneClickConnectOpensTheDialogWithTheReason()
    {
        Save("broken", "host");
        _vm.Port = 0;
        _vm.SaveProfileCommand.Execute(null);
        var opened = 0;
        _vm.OpenConnectDialog = () => { opened++; Assert.True(_vm.FormFailed); Assert.Equal("host", _vm.Host); };
        _vm.ConnectSiteCommand.Execute(_vm.Profiles.Single());
        Assert.Equal(1, opened);
    }
}
