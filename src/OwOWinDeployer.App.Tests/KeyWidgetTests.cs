using OwOWinDeployer.App.Services.Infra;
using OwOWinDeployer.App.Services.Sys;
using OwOWinDeployer.App.Views.Pet;
using Xunit;

namespace OwOWinDeployer.App.Tests;

public class KeyWidgetTests
{
    [Theory]
    [InlineData(0x1E, KeyZone.Left)]      // A
    [InlineData(0x1D, KeyZone.Left)]      // left Ctrl
    [InlineData(0x22, KeyZone.Middle)]    // G
    [InlineData(0x30, KeyZone.Middle)]    // B
    [InlineData(0x19, KeyZone.Right)]     // P
    [InlineData(0x11D, KeyZone.Right)]    // right Ctrl
    [InlineData(0x4C, KeyZone.Right)]     // 5 on the number pad
    [InlineData(0x39, KeyZone.Space)]
    public void Zone_FollowsThePositionOfTheKey(int key, KeyZone zone) => Assert.Equal(zone, KeyLayout.ZoneOf(key));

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

    [Fact]
    public void AKeyInUse_KeepsItsNumber_AndARestingOneIsForgotten()
    {
        var spots = new KeySpots();
        var a = spots.Use(0x1E, 1000);
        var s = spots.Use(0x1F, 1200);
        Assert.NotEqual(a, s);
        for (var t = 1400; t < 9000; t += 400) Assert.Equal(a, spots.Use(0x1E, t));
        Assert.Equal(1, spots.Count);                                   // the other one rested
        Assert.NotEqual(s, spots.Use(0x1F, 9000));
        Assert.NotEqual(a, spots.Use(0x1E, 9000 + KeySpots.ForgetAfterMs));
    }

    [Fact]
    public void TheSameKey_StrikesTheSameCap_AndOthersTheirOwn() => OnUiThread(() =>
    {
        var board = new KeyboardBoard();
        var press = 0;
        System.Windows.Point Strike(KeyZone zone, int spot)
        {
            var at = board.Press(zone, ++press, spot);
            board.Advance(40);
            Assert.Equal(1, board.PushedCount);                         // one key, one cap
            board.Release(press);
            board.Advance(300);
            board.Advance(300);
            Assert.Equal(0, board.PushedCount);
            return at;
        }
        for (var round = 0; round < 20; round++)
        {
            // Four keys of one hand in turn, as in a game.
            var spots = Enumerable.Range(1 + 10 * round, 4).ToArray();
            var places = spots.Select(s => Strike(KeyZone.Left, s)).ToArray();
            Assert.Equal(4, places.Distinct().Count());
            for (var again = 0; again < 5; again++) Assert.Equal(places, spots.Select(s => Strike(KeyZone.Left, s)));
        }
        Assert.True(Enumerable.Range(1000, 40).Select(s => Strike(KeyZone.Middle, s)).Distinct().Count() > 5);   // otherwise anywhere in the area
    });

    [Fact]
    public void NeighbouringKeys_StrikeNeighbouringCaps() => OnUiThread(() =>
    {
        var board = new KeyboardBoard();
        var press = 0;
        System.Windows.Point Strike(int key) => board.Press(KeyLayout.ZoneOf(key), ++press, place: KeyLayout.PlaceOf(key));
        for (var again = 0; again < 5; again++)
        {
            // Seen from the pet, so the left side of the user is on the right.
            System.Windows.Point ctrl = Strike(KeyLayout.LeftCtrl), win = Strike(0x15B), alt = Strike(0x38), space = Strike(0x39);
            Assert.True(ctrl.X > win.X && win.X > alt.X && alt.X > space.X);
            Assert.True(ctrl.Y == win.Y && win.Y == alt.Y && alt.Y == space.Y);
            Assert.InRange(ctrl.X - alt.X, 30, 45);
            System.Windows.Point shift = Strike(0x2A), caps = Strike(0x3A), tab = Strike(0x0F);
            Assert.True(shift.X == ctrl.X && caps.X == ctrl.X && tab.X == ctrl.X);
            Assert.True(ctrl.Y < shift.Y && shift.Y < caps.Y && caps.Y < tab.Y);
            Assert.True(Strike(0x1C).X < space.X && Strike(0x0E).X < space.X);          // Enter and Backspace
        }
    });

    [Fact]
    public void Letters_AreOnlyShownRoughly()
    {
        // Everything that writes text: the main block without control keys, and the key beside left Shift.
        var writing = Enumerable.Range(0x02, 12).Concat(Enumerable.Range(0x10, 12)).Concat(Enumerable.Range(0x1E, 11)).Concat(Enumerable.Range(0x2B, 11)).Append(0x29).Append(0x56).ToList();
        foreach (var group in writing.GroupBy(KeyLayout.PlaceOf))
        {
            Assert.True(group.Count() >= 7, $"{group.Key}: only {group.Count()} keys");
            var place = group.Key;
            Assert.True((place.ToRow - place.FromRow + 1) * (place.ToColumn - place.FromColumn + 1) >= 4);
            Assert.True(place.Contains(2, place.FromColumn));                             // the shared row
        }
        Assert.Equal(6, writing.Select(KeyLayout.PlaceOf).Distinct().Count());
        // Control keys do not sit among them.
        foreach (var key in new[] { 0x1D, 0x15B, 0x38, 0x2A, 0x3A, 0x0F, 0x1C, 0x0E, 0x36 })
            Assert.DoesNotContain(writing.Select(KeyLayout.PlaceOf), p => p.Contains(KeyLayout.PlaceOf(key).FromRow, KeyLayout.PlaceOf(key).FromColumn));
    }

    [Fact]
    public void QuickStrokes_CanBeSeenOneByOne() => OnUiThread(() =>
    {
        var board = new KeyboardBoard();
        for (var press = 1; press < 10; press++)
        {
            board.Press(KeyZone.Left, press, spot: 1);
            Assert.Equal(0, board.PushedCount);                         // up for a moment
            board.Advance(40);
            Assert.Equal(1, board.PushedCount);
            board.Release(press);
            board.Advance(20);
        }
    });

    private static void OnUiThread(Action test)
    {
        Exception? failure = null;
        var thread = new Thread(() => { try { test(); } catch (Exception e) { failure = e; } });
        thread.SetApartmentState(ApartmentState.STA);
        thread.Start();
        thread.Join();
        if (failure != null) throw new Xunit.Sdk.XunitException(failure.ToString());
    }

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
        var t = Start;
        var pace = new TypingPace();
        Assert.Equal(TypingMood.None, pace.At(t));
        pace.Tap(t);
        Assert.Equal(TypingMood.Typing, pace.At(t));
        Assert.Equal(TypingMood.None, pace.At(t.AddSeconds(2)));
        for (var i = 0; i < 20; i++) pace.Tap(t.AddSeconds(3 + i * 0.1));
        Assert.Equal(TypingMood.Excited, pace.At(t.AddSeconds(5)));
    }

    [Fact]
    public void IdleTime_LeadsFromAnticsToATripAndASleep_AndInputStartsOver()
    {
        var trips = new HashSet<Trip>();
        for (var seed = 0; seed < 30; seed++)
        {
            var plan = new IdlePlan(new Random(seed));
            var seen = Enumerable.Range(0, 1200).Select(s => plan.At(TimeSpan.FromSeconds(s), mayLeave: true)).ToList();
            Assert.Equal(Doing.Awake, seen[5]);
            Assert.Equal(Doing.Bored, seen[30]);
            Assert.Contains(Doing.Drowsy, seen);
            Assert.InRange(seen.Count(d => d == Doing.Away), 69, 111);
            Assert.Equal(Doing.Asleep, seen[^1]);
            var first = plan.Trip;
            trips.Add(first);
            Assert.Equal(Doing.Awake, plan.At(TimeSpan.Zero, true));
            plan.At(TimeSpan.FromSeconds(60), true);
            Assert.NotEqual(first, plan.Trip);
        }
        Assert.Equal(3, trips.Count);
    }

    [Fact]
    public void WithoutPermission_ThePetStaysAtHome()
    {
        var plan = new IdlePlan(new Random(1));
        Assert.DoesNotContain(Doing.Away, Enumerable.Range(0, 1200).Select(s => plan.At(TimeSpan.FromSeconds(s), mayLeave: false)));
    }

    [Theory]
    [InlineData(1)]
    [InlineData(-1)]
    public void CirclingPointer_IsCounted_InBothDirections(int direction)
    {
        var watch = new CircleWatch();
        double turns = 0;
        for (var i = 0; i <= 100; i++) turns = Circle(watch, i, direction);
        Assert.InRange(turns, 3.9, 4.1);
    }

    [Fact]
    public void OtherPointerMovements_AreNotCircles()
    {
        var watch = new CircleWatch();
        for (var i = 0; i < 200; i++)   // back and forth beside the pet
            Assert.InRange(watch.Turns(Start.AddMilliseconds(40 * i), new(300 * Math.Cos(i * 0.4), 80)), 0, 1);
        for (var i = 0; i <= 50; i++) Circle(watch, i, 1);
        Assert.Equal(0, watch.Turns(Start.AddSeconds(30), Place(50)));                 // paused
        Assert.Equal(0, watch.Turns(Start.AddSeconds(30), new(3000, 0)));              // far away
    }

    private static readonly DateTime Start = new(2026, 1, 1, 0, 0, 0, DateTimeKind.Utc);
    private static System.Windows.Vector Place(int i, int direction = 1) => new(200 * Math.Cos(direction * i * Math.PI / 12.5), 200 * Math.Sin(direction * i * Math.PI / 12.5));
    private static double Circle(CircleWatch watch, int i, int direction) => watch.Turns(Start.AddSeconds(10).AddMilliseconds(40 * i), Place(i, direction));

    [Fact]
    public void EveryAct_BeginsAndEndsCloseToStandingStill()
    {
        var acts = PetActs.Antics.Concat(new[] { PetActs.Hop, PetActs.WaveHello, PetActs.Sway, PetActs.Giggle, PetActs.Annoyed, PetActs.Forgive, PetActs.Woozy, PetActs.Dizzy, PetActs.WakeUp, PetActs.Land, PetActs.Savour, PetActs.NoMore, PetActs.Stroked, PetActs.Hungry, PetActs.Thirsty, PetActs.Mope, PetActs.Amazed, PetActs.Tipsy });
        foreach (var act in acts)
            foreach (var pose in new[] { act.At(0), act.At(act.Seconds) })
            {
                Assert.InRange(pose.Tilt, -8, 8);
                Assert.InRange(pose.Rise, -5, 5);
                Assert.InRange(pose.Stretch, -0.03, 0.03);
            }
    }

    [Fact]
    public void Clicks_EscalateWithTheirFrequency_AndCalmDown()
    {
        var t = Start;
        var pokes = new PokeRhythm();
        Poke? Click(double after, bool asleep = false, bool typing = false) => pokes.At(t = t.AddSeconds(after), asleep, typing);

        Assert.Equal(Poke.Hello, Click(0));
        Assert.Equal(Poke.Hello, Click(5));                    // slow clicks stay greetings
        var series = Enumerable.Range(0, PokeRhythm.DizzyAt - 1).Select(_ => Click(0.3)).ToList();
        Assert.Equal(new Poke?[] { Poke.Hello, Poke.Giggle, Poke.Annoyed, Poke.Dizzy }, series.Distinct());
        Assert.Null(Click(1));                                 // too dizzy
        Assert.Equal(Poke.Forgive, Click(6));
        Assert.Equal(Poke.Hello, Click(6));
        Assert.Equal(Poke.Wake, Click(90, asleep: true));
        Assert.Equal(Poke.Busy, Click(6, typing: true));
    }

    [Fact]
    public void Eyes_TurnTowardsThePointer_WithinTheirRim()
    {
        Assert.Equal(default, DeskPet.Towards(default));
        Assert.Equal(new System.Windows.Vector(-9, 0), DeskPet.Towards(new(-2000, 0)));
        var near = DeskPet.Towards(new(0, 50));
        Assert.InRange(near.Y, 0.5, 8);
        Assert.InRange(DeskPet.Towards(new(900, 900)).Length, 8.99, 9.01);
    }

    [Fact]
    public void EveryReaction_HasLines_AndTheyDoNotRepeat()
    {
        var lines = new PetLines(new Random(1));
        foreach (var group in Enum.GetNames<Poke>().Select(n => n.ToLowerInvariant()).Concat(new[] { "night", "bedtime", "caps", "spin", "bored", "dream", "leave", "trip", "found", "back", "music", "musichappy", "musicwild", "musiccalm", "musictender", "musicsad", "musicover", "lifted", "landed", "meal", "treat", "yuck", "full", "drink", "stroked", "hungry", "thirsty", "glum", "whee", "fast", "bye" }))
        {
            var said = Enumerable.Range(0, 20).Select(_ => lines.Pick(group)).ToList();
            Assert.DoesNotContain("", said);
            Assert.All(said.Zip(said.Skip(1)), pair => Assert.NotEqual(pair.First, pair.Second));
        }
    }

    [Theory]
    [InlineData("23:29", false)]
    [InlineData("23:30", true)]
    [InlineData("00:00", true)]
    [InlineData("05:59", true)]
    [InlineData("06:00", false)]
    [InlineData("14:00", false)]
    public void Bedtime_GoesPastMidnight(string time, bool asleep)
    {
        var s = new AppSettings();
        Assert.True(s.KeyWidgetBedtime);
        Assert.Equal(asleep, Bedtime.IsIt(DateTime.Parse("2026-01-01 " + time), s.KeyWidgetBedtimeFrom, s.KeyWidgetBedtimeTo));
    }

    [Fact]
    public void Bedtime_CanBeWithinOneDay_OrEmpty()
    {
        var one = new DateTime(2026, 1, 1, 1, 0, 0);
        Assert.True(Bedtime.IsIt(one, 30, 120));
        Assert.False(Bedtime.IsIt(one, 120, 300));
        Assert.False(Bedtime.IsIt(one, 60, 60));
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
