using OwOWinDeployer.App.Services.Infra;
using Xunit;

namespace OwOWinDeployer.App.Tests;

public class BubbleTests
{
    private static readonly TimeSpan Long = TimeSpan.FromMinutes(1);

    [Fact]
    public void ANewerMessageAboutTheSameThing_TakesThePlaceOfTheOlder()
    {
        var list = new BubbleList();
        list.Add(new("copy", "one"));
        list.Add(new("save", "two"));
        list.Add(new("copy", "three", Failed: true));
        Assert.Equal(["two", "three"], list.Items.Select(i => i.Text));
    }

    [Fact]
    public void WhatWorked_Goes_WhatFailed_Stays()
    {
        var list = new BubbleList();
        list.Add(new("a", "saved"));
        list.Add(new("b", "failed", Failed: true));
        Assert.False(list.Pass(Long, held: true));
        Assert.Equal(2, list.Items.Count);
        Assert.True(list.Pass(Long, held: false));
        Assert.Equal("failed", Assert.Single(list.Items).Text);
        Assert.False(list.Pass(Long, held: false));
    }

    [Fact]
    public void AMessageWithAnAction_StaysLonger()
    {
        var list = new BubbleList();
        list.Add(new("a", "saved"));
        list.Add(new("b", "deleted", ActionText: "Undo", Run: () => { }));
        list.Pass(TimeSpan.FromSeconds(5), held: false);
        Assert.Equal("deleted", Assert.Single(list.Items).Text);
    }

    [Fact]
    public void TooMany_DropTheOldestThatWorked()
    {
        var list = new BubbleList();
        list.Add(new("a", "failed", Failed: true));
        foreach (var n in Enumerable.Range(1, BubbleList.Most)) list.Add(new("k" + n, "ok" + n));
        Assert.Equal(BubbleList.Most, list.Items.Count);
        Assert.Contains(list.Items, i => i.Failed);
        Assert.DoesNotContain(list.Items, i => i.Text == "ok1");
    }
}
