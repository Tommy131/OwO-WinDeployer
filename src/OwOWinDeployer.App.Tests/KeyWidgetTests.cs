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
    [InlineData(false, 78)]
    [InlineData(true, 79)]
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
    public void KeysMissingOnTheSmallBoard_AreShownOnTheirCounterparts()
    {
        Assert.Equal(new[] { 0x02, 0x06, 0x0A, 0x0B, 0x1C }, new[] { 0x4F, 0x4C, 0x49, 0x52, 0x11C }.Select(KeyMap.Shown));   // 1 5 9 0 Enter
        Assert.Equal(0x14B, KeyMap.Shown(0x147));    // Home: Fn + left
        Assert.Equal(0x1E, KeyMap.Shown(0x1E));
        foreach (var iso in new[] { false, true })
        {
            var ids = KeyMap.Build(iso).Select(k => k.Id).ToHashSet();
            Assert.All(ids, id => Assert.Equal(id, KeyMap.Shown(id)));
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
    public void Clicks_EscalateWithTheirFrequency_AndCalmDown()
    {
        var t = new DateTime(2026, 1, 1, 0, 0, 0, DateTimeKind.Utc);
        var pokes = new PokeRhythm();
        Poke? Click(double after, PetMood mood = PetMood.Idle) => pokes.At(t = t.AddSeconds(after), mood);

        Assert.Equal(Poke.Hello, Click(0));
        Assert.Equal(Poke.Hello, Click(5));                    // slow clicks stay greetings
        var series = Enumerable.Range(0, PokeRhythm.DizzyAt - 1).Select(_ => Click(0.3)).ToList();
        Assert.Equal(new Poke?[] { Poke.Hello, Poke.Giggle, Poke.Annoyed, Poke.Dizzy }, series.Distinct());
        Assert.Null(Click(1));                                 // too dizzy
        Assert.Equal(Poke.Forgive, Click(6));
        Assert.Equal(Poke.Hello, Click(6));
        Assert.Equal(Poke.Wake, Click(90, PetMood.Asleep));
        Assert.Equal(Poke.Busy, Click(6, PetMood.Typing));
    }

    [Fact]
    public void Eyes_TurnTowardsThePointer_WithinTheirRim()
    {
        Assert.Equal(default, OwlPet.Towards(default));
        Assert.Equal(new System.Windows.Vector(-9, 0), OwlPet.Towards(new(-2000, 0)));
        var near = OwlPet.Towards(new(0, 50));
        Assert.InRange(near.Y, 0.5, 8);
        Assert.InRange(OwlPet.Towards(new(900, 900)).Length, 8.99, 9.01);
    }

    [Fact]
    public void EveryReaction_HasLines_AndTheyDoNotRepeat()
    {
        var lines = new PetLines(new Random(1));
        foreach (var group in Enum.GetNames<Poke>().Select(n => n.ToLowerInvariant()).Append("night").Append("caps"))
        {
            var said = Enumerable.Range(0, 20).Select(_ => lines.Pick(group)).ToList();
            Assert.DoesNotContain("", said);
            Assert.All(said.Zip(said.Skip(1)), pair => Assert.NotEqual(pair.First, pair.Second));
        }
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
