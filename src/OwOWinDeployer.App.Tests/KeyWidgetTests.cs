using OwOWinDeployer.App.Services.Infra;
using OwOWinDeployer.App.Services.Sys;
using OwOWinDeployer.App.Views.Pet;
using Xunit;

namespace OwOWinDeployer.App.Tests;

public class KeyWidgetTests
{
    [Theory]
    [InlineData(0x1E, KeyHand.Left)]     // A
    [InlineData(0x30, KeyHand.Left)]     // B
    [InlineData(0x31, KeyHand.Right)]    // N
    [InlineData(0x1C, KeyHand.Right)]    // Enter
    [InlineData(0x1D, KeyHand.Left)]     // left Ctrl
    [InlineData(0x11D, KeyHand.Right)]   // right Ctrl
    [InlineData(0x14B, KeyHand.Right)]   // left arrow
    public void Hand_FollowsThePositionOfTheKey(int key, KeyHand hand) => Assert.Equal(hand, KeyLayout.HandFor(key, KeyHand.Left));

    [Fact]
    public void Space_AlternatesHands()
    {
        Assert.Equal(KeyHand.Right, KeyLayout.HandFor(0x39, KeyHand.Left));
        Assert.Equal(KeyHand.Left, KeyLayout.HandFor(0x39, KeyHand.Right));
    }

    [Theory]
    [InlineData(false, 104)]
    [InlineData(true, 105)]
    public void Board_HasEveryKeyOnce_WithoutOverlap(bool iso, int count)
    {
        var keys = KeyMap.Build(iso);
        Assert.Equal(count, keys.Count);
        Assert.Equal(count, keys.Select(k => k.Id).Distinct().Count());
        foreach (var a in keys)
        {
            Assert.True(new System.Windows.Rect(0, 0, KeyMap.Width, KeyMap.Height).Contains(a.Bounds), $"{a.Id:X} is off the board");
            foreach (var b in keys.Where(b => b != a))
                foreach (var part in new[] { a.Bounds, a.Extra ?? a.Bounds })
                {
                    var shared = System.Windows.Rect.Intersect(part, b.Bounds);
                    Assert.True(shared.IsEmpty || shared.Width * shared.Height < 1e-6, $"{a.Id:X} overlaps {b.Id:X}");
                }
        }
    }

    [Fact]
    public void KeyIds_TellApartKeysThatShareAScanCode()
    {
        Assert.Equal(0x1C, KeyLayout.IdOf(0x1C, false, false));    // Enter
        Assert.Equal(0x11C, KeyLayout.IdOf(0x1C, true, false));    // Enter on the number pad
        Assert.Equal(0x21D, KeyLayout.IdOf(0x1D, false, true));    // Pause, not Ctrl
        Assert.Equal(0x45, KeyLayout.IdOf(0x45, true, false));     // Num Lock
        Assert.Equal(0xA1, KeyLayout.VirtualKeyOf(0x36));          // right Shift
        Assert.Equal(0xA5, KeyLayout.VirtualKeyOf(0x138));         // right Alt
    }

    [Theory]
    [InlineData(0x04090409, false)]
    [InlineData(0x08040804, false)]
    [InlineData(0x04070407, true)]
    [InlineData(0x08090809, true)]
    public void BoardForm_IsGuessedFromTheLayout(int layout, bool iso) => Assert.Equal(iso, KeyMap.IsUsuallyIso(layout));

    [Fact]
    public void Label_ListsModifiersOnce()
    {
        Assert.Equal("Ctrl + Shift + S", KeyLayout.Label('S', ctrl: true, alt: false, shift: true, win: false, 0));
        Assert.Equal("Ctrl", KeyLayout.Label(0x11, ctrl: true, alt: false, shift: false, win: false, 0));
        Assert.Equal("F12", KeyLayout.Label(0x7B, false, false, false, false, 0));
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
        Assert.False(s.KeyWidgetMapKeys);
        Assert.False(s.KeyWidgetNoticeAccepted);
    }
}
