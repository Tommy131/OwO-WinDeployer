using OwOWinDeployer.App.Services.Infra;
using OwOWinDeployer.App.Services.Sys;
using OwOWinDeployer.App.Views.Pet;
using Xunit;

namespace OwOWinDeployer.App.Tests;

public class KeyWidgetTests
{
    [Theory]
    [InlineData(0x1E, false, KeyHand.Left)]    // A
    [InlineData(0x30, false, KeyHand.Left)]    // B
    [InlineData(0x31, false, KeyHand.Right)]   // N
    [InlineData(0x1C, false, KeyHand.Right)]   // Enter
    [InlineData(0x1D, false, KeyHand.Left)]    // left Ctrl
    [InlineData(0x1D, true, KeyHand.Right)]    // right Ctrl
    [InlineData(0x4B, true, KeyHand.Right)]    // left arrow
    public void Hand_FollowsThePositionOfTheKey(int scan, bool extended, KeyHand hand)
        => Assert.Equal(hand, KeyLayout.HandFor(scan, extended, KeyHand.Left));

    [Fact]
    public void Space_AlternatesHands()
    {
        Assert.Equal(KeyHand.Right, KeyLayout.HandFor(0x39, false, KeyHand.Left));
        Assert.Equal(KeyHand.Left, KeyLayout.HandFor(0x39, false, KeyHand.Right));
    }

    [Fact]
    public void Label_ListsModifiersOnce()
    {
        Assert.Equal("Ctrl + Shift + S", KeyLayout.Label('S', ctrl: true, alt: false, shift: true, win: false));
        Assert.Equal("Ctrl", KeyLayout.Label(0x11, ctrl: true, alt: false, shift: false, win: false));
        Assert.Equal("F12", KeyLayout.Label(0x7B, false, false, false, false));
    }

    [Fact]
    public void Mood_FollowsTheTypingRhythm()
    {
        var t = new DateTime(2026, 1, 1, 0, 0, 0, DateTimeKind.Utc);
        var pace = new TypingPace(t);
        Assert.Equal(PetMood.Idle, pace.At(t));
        pace.Tap(t);
        Assert.Equal(PetMood.Typing, pace.At(t));
        Assert.Equal(PetMood.Idle, pace.At(t.AddSeconds(2)));
        for (var i = 0; i < 20; i++) pace.Tap(t.AddSeconds(3 + i * 0.1));
        Assert.Equal(PetMood.Excited, pace.At(t.AddSeconds(5)));
        Assert.Equal(PetMood.Asleep, pace.At(t.AddSeconds(70)));
    }

    [Fact]
    public void ListeningAndShowingKeys_AreOffByDefault()
    {
        var s = new AppSettings();
        Assert.False(s.ShowKeyWidget);
        Assert.False(s.KeyWidgetShowKeys);
        Assert.False(s.KeyWidgetNoticeAccepted);
    }
}
