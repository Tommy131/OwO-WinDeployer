using OwOWinDeployer.App.Services.Audio;
using OwOWinDeployer.App.Views.Pet;
using OwOWinDeployer.App.Services.Infra;
using Xunit;

namespace OwOWinDeployer.App.Tests;

public class MusicSenseTests(Xunit.Abstractions.ITestOutputHelper output)
{
    private const int Rate = 48000;
    private readonly Random _random = new(3);

    private double Noise => _random.NextDouble() * 2 - 1;
    private static double Tone(double hz, double t) => Math.Sin(2 * Math.PI * hz * t);
    private static double Pitch(double note) => 440 * Math.Pow(2, (note - 69) / 12);

    private double Drums(double t, double bpm)
    {
        double Since(double beats, double shift = 0) => (t * bpm / 60 / beats + shift) % 1 * beats * 60 / bpm;
        double kick = Since(1), hat = Since(0.5), snare = Since(2, 0.5);
        return 0.6 * Math.Exp(-kick * 18) * Tone(50, kick) + 0.08 * Math.Exp(-hat * 60) * Noise + 0.25 * Math.Exp(-snare * 20) * Noise;
    }

    private static readonly int[][] Chords = { new[] { 48, 60, 64, 67 }, new[] { 45, 60, 64, 69 }, new[] { 41, 60, 65, 69 }, new[] { 43, 59, 62, 67 } };
    private static double Harmony(double t, double bpm) => Chords[(int)(t * bpm / 240) % 4].Sum(n => Tone(Pitch(n), t) + Tone(Pitch(n) * 2, t) / 4) * 0.08;

    /// <summary>Plays a sound to a new listener and reports what it hears every 20 ms from the sixth second on.</summary>
    private static List<Groove?> Listen(double seconds, Func<double, double> sound, double volume = 1, int rate = Rate) => Hear(seconds, sound, volume, rate).Heard;

    private static (List<Groove?> Heard, MusicSense Sense) Hear(double seconds, Func<double, double> sound, double volume = 1, int rate = Rate)
    {
        double now = 100;
        var sense = new MusicSense { Time = () => now };
        sense.SampleRate = rate;
        var chunk = new float[rate / 50];
        var heard = new List<Groove?>();
        for (var c = 0; c < seconds * 50; c++)
        {
            for (var i = 0; i < chunk.Length; i++) chunk[i] = (float)(volume * sound((c * chunk.Length + i) / (double)rate));
            now += 0.02;
            sense.AddSamples(chunk, null, null, chunk.Length);
            if (c >= 300) heard.Add(sense.Now);
        }
        return (heard, sense);
    }

    [Theory]
    [InlineData(80, 1, 48000)]
    [InlineData(120, 1, 44100)]
    [InlineData(120, 0.01, 48000)]     // nearly silent
    [InlineData(140, 1, 96000)]
    public void Music_IsRecognised_AtAnyVolume_WithItsTempo(double bpm, double volume, int rate)
        => Assert.All(Listen(12, t => Drums(t, bpm) + Harmony(t, bpm), volume, rate), g => Assert.InRange(Assert.NotNull(g).Bpm, bpm - 2, bpm + 2));

    [Fact]
    public void Beats_AreCountedWhenTheyAreHeard()
    {
        var heard = Listen(16, t => Drums(t, 120) + Harmony(t, 120)).Skip(250).ToList();   // time to settle
        for (var i = 1; i < heard.Count; i++) Assert.InRange(heard[i]!.Value.Beats - heard[i - 1]!.Value.Beats, 0, 0.15);
        // At 120 beats per minute the drum comes every half second.
        for (var i = 0; i < heard.Count; i++)
        {
            var beat = (11 + 0.02 * (i + 1)) * 2;
            var off = heard[i]!.Value.Beats - beat;
            Assert.InRange(Math.Abs(off - Math.Round(off)), 0, 0.12);
        }
    }

    [Fact]
    public void ABreakInTheRhythm_IsNoOtherTempo_ButAnotherSongIs()
    {
        // For five seconds the drums mark every third half beat, which on its own sounds like two thirds of the tempo.
        double Song(double t) => Harmony(t, 126) + (t is > 20 and < 25 ? Drums(t, 84) : Drums(t, 126));
        Assert.All(Listen(40, Song).Skip(200), g => Assert.InRange(Assert.NotNull(g).Bpm, 122, 130));
        var other = Listen(50, t => t < 20 ? Harmony(t, 126) + Drums(t, 126) : Harmony(t, 95) + Drums(t, 95));
        Assert.InRange(other[^1]!.Value.Bpm, 92, 98);
    }

    [Fact]
    public void MusicWithoutDrums_AndDrumsWithoutMusic_Count()
    {
        int[] melody = { 72, 76, 79, 76, 74, 77, 81, 77, 71, 74, 79, 74 };
        Assert.All(Listen(10, t => 0.3 * Math.Exp(-(t * 3 % 1) * 1.5) * Tone(Pitch(melody[(int)(t * 3) % 12]), t) + Harmony(t, 90)), g => Assert.NotNull(g));
        Assert.All(Listen(10, t => Drums(t, 128)), g => Assert.NotNull(g));
    }

    [Fact]
    public void OtherSounds_AreNotMusic()
    {
        // A voice: a gliding pitch with overtones, in syllables of uneven length and with pauses.
        double phase = 0, at = 0, syllable = 0.2, pitch = 120, target = 140;
        double Voice(double t)
        {
            if (t - at > syllable) (at, syllable, pitch, target) = (t, 0.1 + 0.25 * _random.NextDouble() + (_random.Next(6) == 0 ? 0.6 : 0), target, 95 + 90 * _random.NextDouble());
            var p = (t - at) / syllable;
            phase += (pitch + (target - pitch) * p) / Rate;
            return p > 1 || syllable > 0.5 ? 0 : 0.2 * Math.Sin(Math.PI * p) * Enumerable.Range(1, 12).Sum(h => Math.Sin(2 * Math.PI * h * phase) / h);
        }
        var sounds = new Dictionary<string, Func<double, double>>
        {
            ["silence"] = _ => 0, ["noise"] = _ => 0.2 * Noise, ["hum"] = t => 0.2 * Tone(50, t) + 0.1 * Tone(150, t),
            ["beep"] = t => t % 2 < 0.3 ? 0.3 * Tone(880, t) : 0, ["voice"] = Voice,
        };
        foreach (var (name, sound) in sounds) Assert.True(Listen(12, sound).All(g => g == null), name);
    }

    [Fact]
    public void WhenThePlayerStops_TheMusicIsOver()
    {
        double now = 100;
        var sense = new MusicSense { Time = () => now };
        var chunk = new float[960];
        for (var c = 0; c < 400; c++)
        {
            for (var i = 0; i < 960; i++) chunk[i] = (float)(Drums((c * 960 + i) / 48000.0, 120) + Harmony((c * 960 + i) / 48000.0, 120));
            now += 0.02;
            sense.AddSamples(chunk, null, null, 960);
        }
        Assert.NotNull(sense.Now);
        now += 2;                       // nothing arrives any more
        Assert.Null(sense.Now);
    }

    private static readonly int[][] MajorSong = { new[] { 60, 64, 67 }, new[] { 65, 69, 72 }, new[] { 67, 71, 74 }, new[] { 60, 64, 67 } }, MinorSong = { new[] { 57, 60, 64 }, new[] { 62, 65, 69 }, new[] { 64, 67, 71 }, new[] { 57, 60, 64 } };

    /// <summary>Chords as a soft piano or a bright band plays them.</summary>
    private static double Chord(int[][] song, double t, double bpm, int overtones)
    {
        var bar = t * bpm / 240;
        var since = bar % 1 * 240 / bpm;
        return song[(int)bar % 4].Append(song[(int)bar % 4][0] - 12).Sum(n => Enumerable.Range(1, overtones).Sum(h => Tone(Pitch(n) * h, t) / Math.Pow(h, 1.3))) * 0.07 * Math.Min(1, since * 100) * Math.Exp(-since * 0.7);
    }

    [Fact]
    public void Mood_FollowsKeySoundAndLiveliness()
    {
        void Check(MusicMood mood, Func<double, double> sound)
        {
            var (heard, sense) = Hear(20, sound);
            Assert.True(heard[^1]?.Mood == mood, $"{mood} expected, {heard[^1]} {sense.LastFeeling} {sense.Last}");
        }
        Check(MusicMood.Happy, t => 0.8 * Drums(t, 126) + Chord(MajorSong, t, 126, 8));
        Check(MusicMood.Wild, t => 0.8 * Drums(t, 150) + 0.2 * Math.Tanh(12 * Chord(MinorSong, t, 150, 6)) + 0.12 * Noise);   // distorted guitars and crash cymbals
        Check(MusicMood.Calm, t => Chord(MajorSong, t, 70, 3));
        Check(MusicMood.Sad, t => Chord(MinorSong, t, 66, 3));
    }

    /// <summary>From the sound to the pose: a song with a loud first half and a quiet, sad second one, and the reverse.</summary>
    [Theory]
    [InlineData(true)]
    [InlineData(false)]
    public void ASongWithTwoHalves_HasNoSuddenTears(bool loudFirst)
    {
        const double half = 45;
        double Loud(double t) => 0.8 * Drums(t, 132) + 0.2 * Math.Tanh(12 * Chord(MinorSong, t, 132, 6)) + 0.12 * Noise;
        double Soft(double t) => Chord(MinorSong, t, 66, 3);
        var (heard, _) = Hear(2 * half, t => t < half == loudFirst ? Loud(t) : Soft(t));
        var flow = new MusicFlow();
        var story = new List<string>();
        PetPose last = default;
        double judged = 0, wept = 0;
        for (var i = 0; i < heard.Count; i++)
        {
            var time = 6 + i * 0.02;
            var scene = flow.Step(time, heard[i], sounds: true);
            var pose = PetActs.Listening(scene);
            if (time > half && judged == 0 && heard[i]?.Mood == (loudFirst ? MusicMood.Sad : MusicMood.Wild)) judged = time;
            if (time > half && wept == 0 && pose.Tear > 0) wept = time;
            if (pose.Face != last.Face) story.Add($"{time:F1} {last.Face}>{pose.Face} {scene.Dance}");
            bool Lively(PetPose p) => p.Face is PetFace.Happy or PetFace.Annoyed;
            Assert.False(Lively(last) && pose.Face == PetFace.Sad || last.Face == PetFace.Sad && Lively(pose), string.Join("\n", story));
            last = pose;
        }
        Assert.True(judged > 0, "the turn was not noticed: " + string.Join("\n", story));
        output.WriteLine($"judged {judged:F1}, wept {wept:F1}\n" + string.Join("\n", story));
        if (loudFirst) Assert.True(wept == 0 || wept - judged > 15, $"judged {judged:F1}, wept {wept:F1}\n" + string.Join("\n", story));
    }

    [Theory]
    [InlineData(0.8, 0.7, 0.2, MusicMood.Happy)]
    [InlineData(-0.5, 0.7, 0.9, MusicMood.Wild)]
    [InlineData(0.67, 0.43, 0.82, MusicMood.Tender)]     // measured: a slow Korean ballad about parting, in a major key
    [InlineData(-0.6, 0.3, 0.8, MusicMood.Sad)]
    [InlineData(0.6, 0.0, 0.0, MusicMood.Calm)]
    [InlineData(-0.6, 0.0, 0.0, MusicMood.Sad)]
    public void Ballads_AreNotCheerful_EvenInAMajorKey(double valence, double arousal, double voice, MusicMood mood) => Assert.Equal(mood, MusicSense.MoodOf(valence, arousal, voice));

    [Fact]
    public void AVerse_IsStillTheSong_ButSpeechIsNot()
    {
        // Measured in a real song between two choruses, and in clear speech.
        var verse = new Hearing(0.26, 0.08, 0.02, 0.93, 131, 0.5);
        var speech = new Hearing(0.17, 0.01, 0.24, 0.87, 143, 0.9);
        Assert.False(MusicSense.IsMusic(verse));
        Assert.True(MusicSense.StillMusic(verse));
        Assert.False(MusicSense.IsMusic(speech) || MusicSense.StillMusic(speech));
    }

    [Fact]
    public void Mood_IsNotGuessedTooEarly()
    {
        var heard = Listen(16, t => 0.8 * Drums(t, 126) + Chord(MajorSong, t, 126, 8));
        Assert.Equal(MusicMood.Unknown, heard[0]!.Value.Mood);
        Assert.NotEqual(MusicMood.Unknown, heard[^1]!.Value.Mood);
    }

    [Fact]
    public void Key_IsMajorOrMinor()
    {
        double[] Notes(params int[] notes) => Enumerable.Range(0, 12).Select(n => (double)notes.Count(x => x % 12 == n)).ToArray();
        Assert.True(MusicSense.MajorOrMinor(Notes(0, 4, 7, 0, 5, 9, 7, 11, 2, 0)) > 0.05);
        Assert.True(MusicSense.MajorOrMinor(Notes(9, 0, 4, 9, 2, 5, 4, 8, 11, 9)) < -0.05);
        Assert.Equal(0, MusicSense.MajorOrMinor(new double[12]));
    }

    [Fact]
    public void CorrectedMoods_AreRemembered_WithoutTheNameOfTheSong()
    {
        var file = Path.Combine(Path.GetTempPath(), $"owo-moods-{Guid.NewGuid():N}.json");
        try
        {
            SongMoods.Use(file);
            Assert.Null(SongMoods.Get("True Story - Somebody"));
            SongMoods.Set("True Story - Somebody", MusicMood.Sad);
            SongMoods.Use(file);                                            // as after a restart
            Assert.Equal(MusicMood.Sad, SongMoods.Get("true  story - SOMEBODY "));
            Assert.Null(SongMoods.Get("True Story - Somebody Else"));
            Assert.DoesNotContain("story", File.ReadAllText(file), StringComparison.OrdinalIgnoreCase);
            SongMoods.Set("True Story - Somebody", null);
            SongMoods.Use(file);
            Assert.Equal(0, SongMoods.Count);
            File.WriteAllText(file, "broken");
            SongMoods.Use(file);
            Assert.Null(SongMoods.Get("anything"));
        }
        finally { SongMoods.Use(Path.Combine(OwOWinDeployer.App.Services.Infra.AppPaths.DataRoot, "song-moods.json")); File.Delete(file); }
    }

    [Fact]
    public void AnotherSong_IsJudgedFromTheBeginning()
    {
        double now = 100;
        var sense = new MusicSense { Time = () => now };
        var chunk = new float[960];
        void Play(int seconds, Func<double, double> sound)
        {
            for (var c = 0; c < seconds * 50; c++)
            {
                for (var i = 0; i < 960; i++) chunk[i] = (float)sound((c * 960 + i) / 48000.0);
                now += 0.02;
                sense.AddSamples(chunk, null, null, 960);
            }
        }
        Play(20, t => 0.8 * Drums(t, 126) + Chord(MajorSong, t, 126, 8));
        Assert.Equal(MusicMood.Happy, sense.Now!.Value.Mood);
        sense.StartOver();
        Assert.Equal(MusicMood.Unknown, sense.Now!.Value.Mood);
        Play(18, t => 0.8 * Drums(t, 126) + Chord(MajorSong, t, 126, 8));
        Assert.Equal(MusicMood.Happy, sense.Now!.Value.Mood);
    }

    /// <summary>A song with a beat whose parts differ in loudness and in how much the drums do.</summary>
    private double Part(double t, SongSection part) => part switch
    {
        SongSection.Chorus => 1.25 * (0.8 * Drums(t, 120) + Harmony(t, 120)) + 0.12 * Math.Exp(-(t * 8 % 1) / 8 * 40) * Noise,
        SongSection.Quiet => 0.25 * Harmony(t, 120),
        _ => 0.7 * (0.6 * Drums(t, 120) + Harmony(t, 120)),
    };

    /// <summary>The sections heard, with the time each was first told.</summary>
    private List<(double At, SongSection Section)> Sections(double seconds, Func<double, double> sound)
    {
        var (heard, _) = Hear(seconds, sound);
        var told = new List<(double, SongSection)> { (6, SongSection.Verse) };
        for (var i = 0; i < heard.Count; i++)
            if (heard[i] is { } g && g.Section != told[^1].Item2) told.Add((6 + (i + 1) * 0.02, g.Section));
        return told;
    }

    [Fact]
    public void ChorusVerseAndQuietParts_AreFound_WithinAFewSeconds()
    {
        (double From, SongSection Part)[] song = { (0, SongSection.Verse), (20, SongSection.Chorus), (40, SongSection.Verse), (60, SongSection.Quiet), (80, SongSection.Chorus) };
        var told = Sections(100, t => Part(t, song.Last(p => p.From <= t).Part));
        Assert.True(told.Count == song.Length, string.Join(", ", told));
        for (var i = 1; i < song.Length; i++)
        {
            Assert.Equal(song[i].Part, told[i].Section);
            Assert.InRange(told[i].At - song[i].From, 0, 6);
        }
    }

    [Fact]
    public void AnEvenSong_HasNoSections()
        => Assert.Single(Sections(70, t => Part(t, SongSection.Verse)));

    [Fact]
    public void ASlowRise_IsNoNewSection()
        => Assert.Single(Sections(70, t => (0.5 + t / 100) * Part(t, SongSection.Verse)));

    [Fact]
    public void Sections_DoNotFlicker()
    {
        var sections = new SongSections();
        var changes = new List<double>();
        var last = sections.Current;
        for (var i = 0; i < 400; i++)
        {
            sections.Hear(i * 0.5, i / 6 % 2 == 0 ? -20 : -10);       // three seconds each
            if (sections.Current == last) continue;
            (last, _) = (sections.Current, 0);
            changes.Add(i * 0.5);
        }
        Assert.All(changes.Zip(changes.Skip(1)), p => Assert.True(p.Second - p.First >= SongSections.Shortest));
    }

    [Fact]
    public void AnEnergyAtTheThreshold_DoesNotGoBackAndForth()
    {
        var level = MusicFlow.LevelOf(MusicMood.Unknown, 0.6, -1);
        foreach (var energy in new[] { 0.63, 0.61, 0.64, 0.60, 0.66 }) Assert.Equal(level, MusicFlow.LevelOf(MusicMood.Unknown, energy, level));
        Assert.Equal(2, MusicFlow.LevelOf(MusicMood.Unknown, 0.68, level));
        Assert.Equal(2, MusicFlow.LevelOf(MusicMood.Unknown, 0.6, 2));
        Assert.Equal(1, MusicFlow.LevelOf(MusicMood.Unknown, 0.56, 2));
        Assert.Equal(MusicMood.Wild, MusicSense.MoodOf(-0.5, 0.58, 0, MusicMood.Wild));
        Assert.Equal(MusicMood.Sad, MusicSense.MoodOf(-0.5, 0.62, 0, MusicMood.Sad));
    }

    [Fact]
    public void Listening_IsOffByDefault() => Assert.False(new AppSettings().KeyWidgetMusic);
}
