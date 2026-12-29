using System.Windows;
using System.Windows.Controls;
using System.Windows.Controls.Primitives;
using System.Windows.Media;
using System.Windows.Threading;
using OwOWinDeployer.App.Services.Infra;
using OwOWinDeployer.App.Views.Common;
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
        list.Add(new("copy", "three", failed: true));
        Assert.Equal(["two", "three"], list.Items.Select(i => i.Text));
    }

    [Fact]
    public void WhatWorked_Goes_WhatFailed_Stays()
    {
        var list = new BubbleList();
        list.Add(new("a", "saved"));
        list.Add(new("b", "failed", failed: true));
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
        list.Add(new("b", "deleted", actionText: "Undo", run: () => { }));
        list.Pass(TimeSpan.FromSeconds(5), held: false);
        Assert.Equal("deleted", Assert.Single(list.Items).Text);
    }

    [Fact]
    public void TooMany_DropTheOldestThatWorked()
    {
        var list = new BubbleList();
        list.Add(new("a", "failed", failed: true));
        foreach (var n in Enumerable.Range(1, BubbleList.Most)) list.Add(new("k" + n, "ok" + n));
        Assert.Equal(BubbleList.Most, list.Items.Count);
        Assert.Contains(list.Items, i => i.Failed);
        Assert.DoesNotContain(list.Items, i => i.Text == "ok1");
    }

    /// <summary>What is drawn for a message is looked up by the message, also after time has passed.</summary>
    [Fact]
    public void AMessage_CanStillBeFoundAfterTimeHasPassed()
    {
        var item = new BubbleItem("a", "saved");
        var drawn = new Dictionary<BubbleItem, int> { [item] = 1 };
        var list = new BubbleList();
        list.Add(item);
        list.Pass(TimeSpan.FromSeconds(1), held: false);
        Assert.True(drawn.ContainsKey(item));
    }

    /// <summary>In a real window, off the screen: the message is drawn, goes by itself, and one with an action can be used.</summary>
    [Fact]
    public void InAWindow_AMessageGoesByItself_AndItsActionRuns() => Sta.Run(() =>
    {
        var window = new Window
        {
            Content = new Grid(), Width = 400, Height = 300, Left = -20000, Top = -20000,
            WindowStartupLocation = WindowStartupLocation.Manual, ShowActivated = false, ShowInTaskbar = false,
        };
        window.Show();
        try
        {
            var layer = BubbleLayer.Of(window)!;
            var stack = (StackPanel)VisualTreeHelper.GetChild(layer, 0);
            var ran = false;
            layer.Add(new("a", "saved") { Left = TimeSpan.FromMilliseconds(600) });
            layer.Add(new("b", "deleted", actionText: "Undo", run: () => ran = true));
            layer.Add(new("c", "failed", failed: true));
            Assert.Equal(3, stack.Children.Count);

            Wait(1500);
            Assert.Equal(2, stack.Children.Count);

            var undo = ((DockPanel)((Border)stack.Children[1]).Child).Children.OfType<Button>().Single(b => (b.Content as string) == "Undo");
            undo.RaiseEvent(new RoutedEventArgs(ButtonBase.ClickEvent));
            Assert.True(ran);
            Assert.Single(stack.Children);
        }
        finally { window.Close(); }
    });

    private static void Wait(int milliseconds)
    {
        var frame = new DispatcherFrame();
        var timer = new DispatcherTimer(TimeSpan.FromMilliseconds(milliseconds), DispatcherPriority.Background, (_, _) => frame.Continue = false, Dispatcher.CurrentDispatcher);
        Dispatcher.PushFrame(frame);
        timer.Stop();
    }
}
