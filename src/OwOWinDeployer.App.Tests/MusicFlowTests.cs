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
