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
        // Up to 1.27 times as big in a loud chorus, and up to 1.2 times as fast while it catches up with the beat.
        // Lids, ears and the like hardly move within a dance; a passage may move them this much per frame, and close
        // the eyes for a slow blink.
        var most = new[] { 0, 0, 0, 0, 0, 0.1, 0.2, 0, 0, 0, 0d };
        foreach (var mood in Enum.GetValues<MusicMood>())
            foreach (var move in Enum.GetValues<DanceMove>())
                for (var beat = 0d; beat < 24; beat += Tick * Bpm / 60)
                {
                    var (a, b) = (Joints(PetActs.Dancing(beat, new Dance(move, mood))), Joints(PetActs.Dancing(beat + Tick * Bpm / 60, new Dance(move, mood))));
                    for (var i = 0; i < most.Length; i++) most[i] = Math.Max(most[i], 1.5 * Math.Abs(b[i] - a[i]));
                }
        return most;
    }

    /// <summary>Music whose judgement keeps changing, heard without a player: what the pet makes of it.</summary>
    private static List<(double Time, MusicScene Scene)> HearRestless(double seconds, int seed)
    {
        var (flow, random, scenes) = (new MusicFlow(), new Random(seed), new List<(double, MusicScene)>());
        var (mood, section, bpm) = (MusicMood.Happy, SongSection.Verse, Bpm);
        double beats = 0, silentUntil = 0;
        for (var i = 1; i <= seconds / Tick; i++)
        {
            var time = i * Tick;
            if (i % 40 == 0 && random.Next(3) == 0) mood = (MusicMood)random.Next(6);
            if (i % 130 == 0) section = (SongSection)random.Next(3);
            if (i % 60 == 0) bpm = random.Next(3) == 0 ? Bpm * 2 / 3 : Bpm;
            if (i % 400 == 0) silentUntil = time + 3;       // not taken for music for a moment, though it sounds
            beats += Tick * bpm / 60;
            var heard = time < silentUntil ? (Groove?)null : new Groove(beats, bpm, 0.5 + 0.4 * Math.Sin(time / 3), mood, Section: section);
            scenes.Add((time, flow.Step(time, heard, sounds: true)));
        }
        return scenes;
    }

    [Theory]
    [InlineData(5)]
    [InlineData(6)]
    [InlineData(7)]
    public void WhateverChangesInTheMusic_NothingJumps_AndEachDanceLasts(int seed)
    {
        var most = FastestInDancing();
        var scenes = HearRestless(600, seed).SkipWhile(s => s.Scene.Amplitude < 1).ToList();
        Assert.All(scenes, s => Assert.Equal(MusicPhase.Dancing, s.Scene.Phase));      // a moment of doubt is no pause
        Assert.All(scenes, s => Assert.Equal(MusicCue.None, s.Scene.Cue));
        var began = new List<double>();
        foreach (var (was, now) in scenes.Zip(scenes.Skip(1)))
        {
            var (a, b) = (Joints(PetActs.Listening(was.Scene)), Joints(PetActs.Listening(now.Scene)));
            for (var j = 0; j < most.Length; j++) Assert.True(Math.Abs(b[j] - a[j]) <= most[j] + 1e-9, $"joint {j} moved {Math.Abs(b[j] - a[j]):F2} > {most[j]:F2} at {now.Time:F2}");
            if (was.Scene.Dance == now.Scene.Dance) continue;
            Assert.InRange(now.Scene.Beats % 4, 0, 0.11);          // at the start of a bar
            Assert.InRange(now.Scene.OldShare, 0.9, 1);
            began.Add(now.Time);
        }
        Assert.InRange(began.Count, 20, 600 / 6);
        Assert.All(began.Zip(began.Skip(1)), p => Assert.True(p.Second - p.First >= 4, $"only {p.Second - p.First:F1} s"));
    }

    [Fact]
    public void SteadyMusic_ChangesTheDanceOncePerPhrase()
    {
        var flow = new MusicFlow();
        var changes = new List<double>();
        Dance last = default;
        for (var i = 1; i <= 2400; i++)
        {
            var scene = flow.Step(i * Tick, new Groove(i * Tick * Bpm / 60, Bpm, 0.5, MusicMood.Happy));
            if (scene.Amplitude >= 1 && last != default && scene.Dance != last) { changes.Add(scene.Beats); Assert.NotEqual(last.Move, scene.Dance.Move); }
            last = scene.Dance;
        }
        Assert.All(changes.Zip(changes.Skip(1)), p => Assert.Equal(16, p.Second - p.First, 0.2));
        Assert.InRange(changes.Count, 13, 15);
    }

    [Fact]
    public void AfterAPause_TheDanceIsNotChangedAsSoonAsItIsSeen()
    {
        for (var pause = 1d; pause < 5; pause += 0.35)
        {
            var s = Dancing();
            Pause(s);
            s.Run(pause);
            (s.State, s.Sound) = (PlayerState.Playing, true);
            while (s.Scene.Amplitude <= MusicFlow.Nodding) s.Run(Tick);
            var (dance, from) = (s.Scene.Dance, s.Time);
            while (s.Scene.Dance == dance) s.Run(Tick);
            Assert.InRange(s.Time - from, 6.9, 11);
        }
    }

    [Fact]
    public void AChorus_MakesTheMovementBigger_WithoutBreakingOffTheDance()
    {
        var flow = new MusicFlow();
        MusicScene Step(int i, SongSection section) => flow.Step(i * Tick, new Groove(i * Tick * Bpm / 60, Bpm, 0.6, MusicMood.Happy, Section: section));
        var i = 1;
        MusicScene scene = default;
        // Just after a change to a dance that belongs to both.
        do scene = Step(i++, SongSection.Verse); while (scene.Amplitude < 1 || scene.Dance.Move != DanceMove.Step || scene.OldShare > 0);
        var (dance, lift) = (scene.Dance, scene.Lift);
        for (var k = 0; k < 60; k++) scene = Step(i++, SongSection.Chorus);
        Assert.Equal(dance, scene.Dance);
        Assert.InRange(scene.Lift, lift + 0.08, 0.3);
    }

    public static TheoryData<MusicMood, MusicMood> Turns()
    {
        var turns = new TheoryData<MusicMood, MusicMood>();
        foreach (var from in Enum.GetValues<MusicMood>())
            foreach (var to in Enum.GetValues<MusicMood>())
                if (from != to && to != MusicMood.Unknown) turns.Add(from, to);
        return turns;
    }

    /// <summary>A song that turns from one mood to another in the middle.</summary>
    [Theory]
    [MemberData(nameof(Turns))]
    public void ASongThatTurns_IsFollowedStepByStep(MusicMood from, MusicMood to)
    {
        var flow = new MusicFlow();
        PetPose last = default;
        double turned = 30.3, arrived = 0, wept = 0;
        for (var i = 1; i * Tick < 90; i++)
        {
            var time = i * Tick;
            var scene = flow.Step(time, new Groove(time * Bpm / 60, Bpm, time < turned ? 0.7 : 0.4, time < turned ? from : to));
            var pose = PetActs.Listening(scene);
            // A laughing or fierce face never becomes a sad one, or the other way round, before one's eyes.
            bool Lively(PetPose p) => p.Face is PetFace.Happy or PetFace.Annoyed;
            if (time > 5) Assert.False(Lively(last) && pose.Face == PetFace.Sad || last.Face == PetFace.Sad && Lively(pose), $"{last.Face} to {pose.Face} at {time:F2}");
            if (time > turned && arrived == 0 && scene.Dance.Mood == to) arrived = time;
            if (time > turned && to == MusicMood.Sad && from != MusicMood.Tender && wept == 0 && pose.Tear > 0) wept = time;
            last = pose;
        }
        Assert.InRange(arrived - turned, 0, 25);
        if (to == MusicMood.Sad && from != MusicMood.Tender) Assert.InRange(wept - arrived, 10, 40);
    }

    [Fact]
    public void ANewMood_IsTakenOverAtABar_NotAtOnce()
    {
        var flow = new MusicFlow();
        MusicScene Step(int i, MusicMood mood) => flow.Step(i * Tick, new Groove(i * Tick * Bpm / 60, Bpm, 0.5, mood));
        var i = 1;
        var scene = Step(i++, MusicMood.Happy);
        while (scene.Amplitude < 1) scene = Step(i++, MusicMood.Happy);
        var from = i;
        while (scene.Dance.Mood != MusicMood.Sad) scene = Step(i++, MusicMood.Sad);
        // After the dance it was in: a nod and one with closed eyes.
        Assert.InRange((i - from) * Tick, 8, 20);
        Assert.InRange(scene.Beats % 4, 0, 0.11);
        Assert.InRange(scene.OldShare, 0.9, 1);
        for (var k = 0; k < 40; k++) scene = Step(i++, MusicMood.Sad);
        Assert.Equal(0, scene.OldShare);
        Assert.Contains(scene.Dance.Move, Dances.For(MusicMood.Sad, 1));
    }

    [Fact]
    public void SoundThatIsNoMusicAnyMore_EndsTheDanceAfterAWhile()
    {
        var flow = new MusicFlow();
        MusicScene scene = default;
        var i = 1;
        for (; i <= 200; i++) scene = flow.Step(i * Tick, new Groove(i * Tick * Bpm / 60, Bpm, 0.5, MusicMood.Happy), sounds: true);
        for (var k = 0; k < 7 / Tick; k++) scene = flow.Step(i++ * Tick, null, sounds: true);
        Assert.Equal(MusicPhase.Dancing, scene.Phase);
        for (var k = 0; k < 2 / Tick; k++) scene = flow.Step(i++ * Tick, null, sounds: true);
        Assert.Equal(MusicPhase.Waiting, scene.Phase);
        // Silence is a pause at once.
        var other = new MusicFlow();
        for (var k = 1; k <= 200; k++) other.Step(k * Tick, new Groove(k * Tick * Bpm / 60, Bpm, 0.5, MusicMood.Happy), sounds: true);
        other.Step(201 * Tick, null);
        Assert.Equal(MusicPhase.Waiting, other.Step(202 * Tick, null).Phase);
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
