using OwOWinDeployer.App.ViewModels.Shell;
using OwOWinDeployer.App.ViewModels.Tools;
using Xunit;

namespace OwOWinDeployer.App.Tests;

[Collection("Language")]
public class PanelTests
{
    private List<string>? _saved;
    private readonly List<string> _ran = new();

    private SearchEntry Page(string name) => new(SearchKind.Page, name, "", "", "", () => _ran.Add("open " + name)) { Key = "nav." + name };
    private SearchEntry App(string name, bool? installed) => new(SearchKind.App, name, "", "", "", () => _ran.Add("page of " + name)) { Key = PanelShortcuts.AppPrefix + name, Installed = installed, Shortcut = () => _ran.Add("start " + name) };

    private PetPanelViewModel Panel(params string[] keys)
    {
        var entries = Enumerable.Range(1, 8).Select(i => Page("p" + i)).Concat(new[] { App("git", true), App("vlc", false), App("obs", null) }).Append(new SearchEntry(SearchKind.Action, "theme", "", "", "", () => { }));
        return new PetPanelViewModel(() => entries, () => _ran.Add("window"), new PanelShortcuts(keys, k => _saved = k.ToList()), new PanelTile("", "main", () => _ran.Add("main")), new PanelTile("", "settings", () => { }), Array.Empty<PanelTile>(), new QuotaViewModel());
    }

    private static string Order(PetPanelViewModel panel) => string.Join(" ", panel.Tiles.Select(t => t.Text));
    private static PanelResult Find(PetPanelViewModel panel, string name) { panel.Search.Query = name; return panel.Results.First(r => r.Entry.Title == name); }

    [Fact]
    public void FirstAndLast_StayWhereTheyAre()
    {
        var panel = Panel("nav.p1", "nav.p2", "nav.p3");
        panel.Move("nav.p3", 0);
        Assert.Equal("main p3 p1 p2 settings", Order(panel));
        panel.Move("nav.p3", 7);
        Assert.Equal("main p1 p2 p3 settings", Order(panel));
        panel.RemoveCommand.Execute(panel.Tiles[0]);
        panel.RemoveCommand.Execute(panel.Tiles[^1]);
        Assert.Equal(5, panel.Tiles.Count);
        panel.RemoveCommand.Execute(panel.Tiles[2]);
        Assert.Equal("main p1 p3 settings", Order(panel));
        Assert.Equal(new[] { "nav.p1", "nav.p3" }, _saved);
        foreach (var tile in panel.Tiles.Where(t => t.IsOwn).ToList()) panel.RemoveCommand.Execute(tile);
        Assert.Equal("main settings", Order(panel));
    }

    [Fact]
    public void OnlyPagesAndInstalledSoftware_BecomeShortcuts()
    {
        var panel = Panel();
        Assert.True(Find(panel, "git").HasButton);
        panel.PinCommand.Execute(Find(panel, "git"));
        Assert.True(Find(panel, "git").IsShortcut);
        foreach (var name in new[] { "vlc", "obs", "theme" })
        {
            Assert.False(Find(panel, name).HasButton);
            panel.TogglePin(Find(panel, name).Entry);
        }
        Assert.Equal("main git settings", Order(panel));
        Assert.True(Find(panel, "vlc").IsMissing);
        Assert.NotEqual(Find(panel, "vlc").Entry.KindText, Find(panel, "git").Entry.KindText);
        panel.PinCommand.Execute(Find(panel, "git"));
        Assert.Equal("main settings", Order(panel));
    }

    [Fact]
    public void SixIsTheLimit()
    {
        var panel = Panel("nav.p1", "nav.p2", "nav.p3", "nav.p4", "nav.p5", "nav.p6");
        Assert.False(panel.HasRoom);
        Assert.False(Find(panel, "p7").CanPress);
        Assert.True(Find(panel, "p1").CanPress);
        panel.PinCommand.Execute(Find(panel, "p7"));
        Assert.Equal(8, panel.Tiles.Count);
        Assert.Null(_saved);
    }

    [Fact]
    public void WhatIsGone_IsNotShown_AndWhatIsBeingChecked_Is()
        => Assert.Equal("main p1 obs settings", Order(Panel("nav.gone", "nav.p1", "app:vlc", "app:obs", "app:removed")));

    [Fact]
    public void SoftwareShortcuts_StartIt_WithoutTheMainWindow()
    {
        var panel = Panel("app:git", "nav.p1");
        panel.IsEditing = true;
        panel.RunCommand.Execute(panel.Tiles[1]);
        Assert.Empty(_ran);                                    // while editing nothing runs
        panel.IsEditing = false;
        panel.RunCommand.Execute(panel.Tiles[1]);
        panel.RunCommand.Execute(panel.Tiles[2]);
        Assert.Equal(new[] { "start git", "window", "open p1" }, _ran);
    }
}
