using System.Windows;
using OwOWinDeployer.App.Services.Audio;
using OwOWinDeployer.App.Views.Pet;
using OwOWinDeployer.Core.I18n;
using Xunit;

namespace OwOWinDeployer.App.Tests;

[Collection("Language")]
public class MusicFlowTests
{
    private const double Tick = 0.05, Bpm = 120;

    /// <summary>A player and an ear that a test drives second by second. Every step checks that nothing jumps.</summary>
    private sealed class Session
    {
        private readonly MusicFlow _flow = new();
        private MusicScene _last;
        private PetPose _pose;
        public double Time { get; private set; }
        public bool Sound = true, HasPlayer = true;
        public PlayerState State = PlayerState.Playing;
        public int Track;
        public double Position = 30, Length = 200;
        public MusicMood Mood = MusicMood.Happy;
        public readonly List<(double At, MusicCue Cue)> Cues = new();
        public MusicScene Scene => _last;
        public double LeastAmplitude = 1;

        public void Run(double seconds)
        {
            for (var i = 0; i < Math.Round(seconds / Tick); i++)
            {
                Time += Tick;
                if (State == PlayerState.Playing) Position += Tick;
                Groove? heard = Sound ? new Groove(Time * Bpm / 60, Bpm, 0.6, Mood) : null;
                var next = _flow.Step(Time, heard, HasPlayer ? new PlayerSignal(State, Track, Position, Length) : null);
                if (next.Cue != MusicCue.None) Cues.Add((Time, next.Cue));
                if (_last.Phase != MusicPhase.Off)
                {
                    // Never faster than the whole range within one beat.
                    Assert.InRange(Math.Abs(next.Amplitude - _last.Amplitude), 0, Tick * Bpm / 60 + 1e-9);
                    Assert.InRange(next.Beats - _last.Beats, 0, 3 * Tick * Bpm / 60);
                }
                var pose = PetActs.Listening(next);
                Assert.InRange(Math.Abs(pose.Rise - _pose.Rise), 0, 12);
                Assert.InRange(Math.Abs(pose.Slide - _pose.Slide), 0, 8);
                LeastAmplitude = Math.Min(LeastAmplitude, next.Amplitude);
                (_last, _pose) = (next, pose);
            }
        }

        public IEnumerable<MusicCue> Told => Cues.Select(c => c.Cue);
    }

    private static Session Dancing(bool player = true)
    {
        var s = new Session { HasPlayer = player };
        s.Run(5);
        Assert.Equal(MusicPhase.Dancing, s.Scene.Phase);
        Assert.Equal(1, s.Scene.Amplitude, 3);
        s.LeastAmplitude = 1;
        return s;
    }

    private static void Pause(Session s) { s.State = PlayerState.Paused; s.Sound = false; }
    private static void Resume(Session s) => s.State = PlayerState.Playing;

    [Fact]
    public void APause_ContinuedSoon_KeepsTheHeadphones_AndGoesOnDancing()
    {
        var s = Dancing();
        Pause(s);
        s.Run(2);
        Assert.Equal(MusicPhase.Waiting, s.Scene.Phase);
        Assert.Equal(0, s.Scene.Amplitude, 3);
        Assert.True(s.Scene.Headphones);
        Resume(s);
        s.Run(0.1);
        Assert.Equal(MusicPhase.Dancing, s.Scene.Phase);       // before anything is heard again
        s.Run(4);
        s.Sound = true;
        s.Run(3);
        Assert.Equal(new[] { MusicCue.Paused, MusicCue.Resumed }, s.Told);
        Assert.Equal(1, s.Scene.Amplitude, 3);
    }

    [Fact]
    public void APauseOfAMinute_TakesTheHeadphonesOffAfterTenSeconds_AndCalmsDown()
    {
        var s = Dancing();
        var paused = s.Time;
        Pause(s);
        s.Run(60);
        Assert.Equal(new[] { MusicCue.Paused, MusicCue.Over }, s.Told);
        Assert.InRange(s.Cues[^1].At - paused, 9.9, 10.3);
        Assert.Equal(MusicPhase.Off, s.Scene.Phase);
        Assert.False(s.Scene.Headphones);
        Resume(s);
        s.Sound = true;
        s.Run(5);
        Assert.Equal(MusicPhase.Dancing, s.Scene.Phase);
    }

    [Theory]
    [InlineData(PlayerState.Stopped)]
    [InlineData(PlayerState.Playing)]
    public void ASongThatPlaysOut_GetsAClosingGesture(PlayerState after)
    {
        var s = Dancing();
        s.Position = s.Length - 1;
        s.Run(1);
        (s.State, s.Sound) = (after, false);
        s.Run(3);
        Assert.Equal(new[] { MusicCue.Finished }, s.Told);
        Assert.Equal(MusicPhase.Finished, s.Scene.Phase);
        Assert.Equal(MusicMood.Happy, s.Scene.Mood);
        Assert.Same(PetActs.Applaud, PetActs.Closing(s.Scene.Mood));
        s.Run(10);
        Assert.Equal(MusicCue.Over, s.Cues[^1].Cue);
    }

    [Fact]
    public void TheNextSongByHand_IsListenedTo_AndTheOldMoodIsNotUsed()
    {
        var s = Dancing();
        (s.Track, s.Position, s.Mood) = (1, 0, MusicMood.Unknown);
        s.Run(0.05);
        Assert.True(s.Scene.NewSong);
        Assert.Equal(MusicPhase.Listening, s.Scene.Phase);
        Assert.Equal(MusicMood.Unknown, s.Scene.Mood);
        s.Run(1);
        Assert.Equal(0, s.Scene.Amplitude, 3);                  // a short stop, ears up
        s.Run(4);
        Assert.InRange(s.Scene.Amplitude, 0.25, MusicFlow.Nodding + 0.001);
        s.Mood = MusicMood.Sad;
        s.Run(4);
        Assert.Equal(MusicPhase.Dancing, s.Scene.Phase);
        Assert.Equal(MusicMood.Sad, s.Scene.Mood);
        Assert.Equal(new[] { MusicCue.Changed }, s.Told);
    }

    [Fact]
    public void FiveQuickChanges_AreOnePerk_AndOneWord()
    {
        var s = Dancing();
        for (var i = 1; i <= 5; i++)
        {
            (s.Track, s.Position, s.Mood) = (i, 0, MusicMood.Unknown);
            s.Run(2.5);
        }
        Assert.Equal(new[] { MusicCue.Changed, MusicCue.Flicking }, s.Told);
        s.Mood = MusicMood.Calm;
        s.Run(5);
        Assert.Equal(MusicPhase.Dancing, s.Scene.Phase);
    }

    [Fact]
    public void AnAlbumWithoutGaps_GoesOnWithoutStopping()
    {
        var s = Dancing();
        s.Position = s.Length - 1;
        s.Run(1);
        (s.Track, s.Position, s.Mood) = (1, 0, MusicMood.Unknown);
        s.Run(4);
        Assert.Empty(s.Told);
        Assert.True(s.Scene.Headphones);
        Assert.True(s.LeastAmplitude >= MusicFlow.Nodding - 0.001);
    }

    [Fact]
    public void WithoutAPlayer_TheSoundDecides()
    {
        var s = Dancing(player: false);
        s.Sound = false;
        s.Run(3);
        s.Sound = true;
        s.Run(3);
        Assert.Equal(new[] { MusicCue.Paused, MusicCue.Resumed }, s.Told);
        s.Sound = false;
        s.Run(30);
        Assert.Equal(MusicCue.Over, s.Cues[^1].Cue);
        Assert.Equal(MusicPhase.Off, s.Scene.Phase);
    }

    [Fact]
    public void APausedPlayer_DoesNotSilenceWhatComesFromElsewhere()
    {
        var s = Dancing();
        s.State = PlayerState.Paused;
        s.Run(8);
        Assert.Equal(MusicPhase.Dancing, s.Scene.Phase);
    }

    /// <summary>Every part of a pose that moves a joint; a wing that is not placed hangs.</summary>
    private static double[] Joints(PetPose p)
    {
        Point left = p.LeftWing ?? new Point(52, 142), right = p.RightWing ?? new Point(168, 142);
        return new[] { p.Tilt, p.Rise, p.Stretch, p.Slide, p.Tail, p.Ears, p.Lids, left.X, left.Y, right.X, right.Y };
    }

    /// <summary>The most each joint moves in one frame while one dance simply goes on.</summary>
    private static double[] FastestInDancing()
    {
        // Lids, ears and the like hardly move within a dance; a passage may move them this much per frame.
        var most = new[] { 0, 0, 0, 0, 0, 0.1, 0.06, 0, 0, 0, 0d };
        foreach (var mood in Enum.GetValues<MusicMood>())
            foreach (var section in Enum.GetValues<SongSection>())
                foreach (var level in new[] { 0, 1, 2 })
                    for (var beat = 0d; beat < 160; beat += Tick * Bpm / 60)
                    {
                        var next = beat + Tick * Bpm / 60;
                        // The turn to the next dance is left out: it is not part of the movement.
                        if (Math.Floor(beat / PetActs.DanceBeats) != Math.Floor(next / PetActs.DanceBeats)) continue;
                        var style = new DanceStyle(mood, level, section);
                        var (a, b) = (Joints(PetActs.Dancing(beat, style)), Joints(PetActs.Dancing(next, style)));
                        for (var i = 0; i < most.Length; i++) most[i] = Math.Max(most[i], 1.15 * Math.Abs(b[i] - a[i]));
                    }
        return most;
    }

    [Fact]
    public void ChangesOfMoodEnergyAndSection_ArePassedOver_WithoutAJump()
    {
        var most = FastestInDancing();
        var flow = new MusicFlow();
        var random = new Random(5);
        MusicScene last = default;
        var (mood, section, energy) = (MusicMood.Happy, SongSection.Verse, 0.5);
        var passages = 0;
        for (var i = 1; i <= 20000; i++)
        {
            var time = i * Tick;
            // Something changes every few seconds, sometimes back again before the passage is through.
            if (i % 37 == 0 && random.Next(3) == 0) mood = (MusicMood)random.Next(6);
            if (i % 130 == 0) section = (SongSection)random.Next(3);
            energy = 0.5 + 0.4 * Math.Sin(time / 3);
            var scene = flow.Step(time, new Groove(time * Bpm / 60, Bpm, energy, mood, Section: section));
            if (scene.OldShare > 0 && last.OldShare == 0) passages++;
            if (i > 200 && Math.Floor(scene.Beats / PetActs.DanceBeats) == Math.Floor(last.Beats / PetActs.DanceBeats))
            {
                var (a, b) = (Joints(PetActs.Listening(last)), Joints(PetActs.Listening(scene)));
                for (var j = 0; j < most.Length; j++) Assert.True(Math.Abs(b[j] - a[j]) <= most[j] + 1e-9, $"joint {j} moved {Math.Abs(b[j] - a[j]):F2} > {most[j]:F2} at {time:F2}");
            }
            last = scene;
        }
        Assert.InRange(passages, 50, int.MaxValue);
    }

    [Fact]
    public void ANewMood_IsTakenOverOnABeat_AndTurnedAroundWhenItComesBack()
    {
        var flow = new MusicFlow();
        MusicScene Step(int i, MusicMood mood, SongSection section = SongSection.Verse)
            => flow.Step(i * Tick, new Groove(i * Tick * Bpm / 60, Bpm, 0.5, mood, Section: section));
        var i = 1;
        for (; i <= 205; i++) Step(i, MusicMood.Happy);
        var scene = Step(i++, MusicMood.Sad);
        Assert.Equal(MusicMood.Happy, scene.Style.Mood);                       // not between two beats
        while (scene.Style.Mood != MusicMood.Sad) scene = Step(i++, MusicMood.Sad);
        Assert.InRange(scene.Beats % 1, 0, 0.11);
        Assert.InRange(scene.OldShare, 0.9, 1);
        for (var k = 0; k < 20; k++) scene = Step(i++, MusicMood.Sad);       // halfway
        var sad = 1 - scene.OldShare;
        while (scene.Style.Mood != MusicMood.Happy) scene = Step(i++, MusicMood.Happy);
        Assert.InRange(scene.OldShare, sad - 0.3, sad + 0.3);
        for (var k = 0; k < 100; k++) scene = Step(i++, MusicMood.Happy);
        Assert.Equal((MusicMood.Happy, 0d), (scene.Style.Mood, scene.OldShare));
        // Another section waits for the next bar.
        while (scene.Style.Section != SongSection.Chorus) scene = Step(i++, MusicMood.Happy, SongSection.Chorus);
        Assert.InRange(scene.Beats % 4, 0, 0.11);
    }

    [Theory]
    [InlineData("zh")]
    [InlineData("en")]
    [InlineData("de")]
    public void StoppingAndChanging_HaveLinesOfTheirOwn_NeverTwiceInARow(string language)
    {
        var before = Localizer.Current;
        try
        {
            Localizer.SetLanguage(language);
            var lines = new PetLines(new Random(1));
            foreach (var group in new[] { "musicover", "musicnext", "musicflick" })
            {
                var said = Enumerable.Range(0, 40).Select(_ => lines.Pick(group)).ToList();
                Assert.All(said, Assert.NotEmpty);
                Assert.All(said.Zip(said.Skip(1)), p => Assert.NotEqual(p.First, p.Second));
            }
        }
        finally { Localizer.SetLanguage(before); }
    }
}
