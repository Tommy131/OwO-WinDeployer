using NAudio.Dsp;

namespace OwOWinDeployer.App.Services.Audio;

/// <summary>Takes captured samples; called on the capture thread.</summary>
public interface IAudioSink
{
    int SampleRate { set; }
    void AddSamples(float[] mono, float[]? left, float[]? right, int count);
    void Reset();
}

/// <summary>What <see cref="MusicSense"/> measured in the last seconds.</summary>
/// <param name="Clarity">How regular the beat is, 0 … 1.</param>
/// <param name="Steady">Share of the pitches that hold still for a moment, 0 … 1.</param>
/// <param name="Pauses">Share of the time that is nearly silent.</param>
/// <param name="Changes">Share of the pitches that were not there two seconds before.</param>
public readonly record struct Hearing(double Clarity, double Steady, double Pauses, double Changes, double Bpm, double Energy);

/// <summary>How the music feels, as far as the sound tells. <c>Unknown</c> until enough was heard.</summary>
public enum MusicMood { Unknown, Happy, Wild, Calm, Tender, Sad }

/// <summary>What the mood is judged by.</summary>
/// <param name="Major">Above 0 the notes fit a major key better, below 0 a minor one.</param>
/// <param name="Hits">Drum-like hits per second, bass drum and cymbals counted separately.</param>
/// <param name="Voice">How much moves in the range of the voice without being a hit: singing, strings.</param>
/// <param name="Valence">-1 gloomy … 1 cheerful.</param>
public readonly record struct Feeling(double Major, double Hits, double Voice, double Valence, double Arousal);

/// <summary>The music at one moment: beats counted since it began (whole numbers are on the beat) and how lively it is, 0 … 1.</summary>
/// <param name="IsTaught">The user said so.</param>
/// <param name="HasBeat">False when no beat stands out; the count then runs at a leisurely pace of its own.</param>
public readonly record struct Groove(double Beats, double Bpm, double Energy, MusicMood Mood = MusicMood.Unknown, bool HasBeat = true, bool IsTaught = false, SongSection Section = SongSection.Verse);

/// <summary>Tells music from speech and noise, and follows its beat. Notes stay on a pitch and then change, and
/// something returns regularly; the pitch of speech glides, and speech pauses. Independent of the volume.
/// Keeps about eight seconds of measurements, no sound.</summary>
public sealed class MusicSense : IAudioSink
{
    private const int Hop = 512, FluxBits = 10, FluxSize = 1 << FluxBits, ToneBits = 12, ToneSize = 1 << ToneBits, ToneHop = 2048, BandCount = 18;
    private const double MemorySeconds = 8, NeededSeconds = 3.2, EvaluateEvery = 0.5;
    /// <summary>Without sound for this long the music is over. Players that stop deliver nothing at all.</summary>
    private const double SilentSeconds = 1.5;
    /// <summary>Notes are remembered about this long to find the key; the mood needs this much music, and must hold to change.</summary>
    private const double KeyMemorySeconds = 15, MoodAfterSeconds = 8;
    /// <summary>In half seconds. A quiet part sounds like another mood but is still the same song.</summary>
    private const int LooksToChangeMood = 24, LooksToChangeMoodInAQuietPart = 48;
    /// <summary>A song hardly ever changes its tempo, but the same drums often fit two of them, such as 125 and 84. So the
    /// tempo is chosen by what fitted best over this many looks, and the one so far has an advantage.</summary>
    private const int LooksForTempo = 40;
    private const double TempoAdvantage = 1.2;
    private const double SlowestBeat = 60, FastestBeat = 180, OwnPace = 72;

    private readonly object _gate = new();
    private readonly SongSections _sections = new();
    private readonly float[] _ring = new float[ToneSize];
    private readonly Complex[] _fluxFft = new Complex[FluxSize], _toneFft = new Complex[ToneSize];
    private readonly float[] _fluxWindow = Hann(FluxSize), _toneWindow = Hann(ToneSize);
    private readonly double[] _bands = new double[BandCount], _spectrum = new double[ToneSize / 2];
    /// <summary>The bands of the bass drum, of voices and most instruments, and of cymbals.</summary>
    private static readonly (int From, int To)[] Ranges = { (0, 6), (6, 13), (13, BandCount) };
    private readonly History[] _rises = { new(1024), new(1024), new(1024) };
    private readonly History _onsets = new(1024), _levels = new(1024), _steady = new(256), _changes = new(256);
    private readonly List<double>[] _tones = Enumerable.Range(0, 64).Select(_ => new List<double>()).ToArray();
    private int[] _edges = Array.Empty<int>();
    private int _rate, _skip = 1, _skipped, _write, _sinceHop, _sinceTone, _toneCount;
    private double _skipSum, _loudest;
    private long _samples;              // after thinning out
    private double _clock;              // wall time of sample 0
    private double _heardAt = double.NegativeInfinity, _nextLook, _liveliness;
    private int _votes, _doubts, _tempoLooks, _moodLooks, _feelLooks;
    private readonly double[] _notes = new double[12];     // how much each of the twelve notes sounded lately
    private double _hits, _voice, _roar, _musicSince, _lostAt = double.NegativeInfinity, _valence, _arousal;
    private bool _hasBeat, _knowsTempo;
    private MusicMood _mood, _nextMood;
    private bool _music;
    private double[] _tempoFits = Array.Empty<double>();   // how well each tempo fitted lately
    private double _period, _origin, _count;   // beat number _count was at time _origin

    /// <summary>Seconds on a clock that never jumps. Replaced in tests.</summary>
    public Func<double> Time { get; init; } = () => Clock;
    /// <summary>Exact: the tick count of Windows only moves on every 16 ms, which shows as a stutter.</summary>
    public static double Clock => System.Diagnostics.Stopwatch.GetTimestamp() / (double)System.Diagnostics.Stopwatch.Frequency;
    public Hearing Last { get; private set; }
    public Feeling LastFeeling { get; private set; }

    public int SampleRate { set { lock (_gate) { Clear(); SetRate(value); } } }

    public MusicSense() => SetRate(48000);

    public void Reset() { lock (_gate) Clear(); }

    /// <summary>Another song: judge its mood from the beginning.</summary>
    public void StartOver()
    {
        lock (_gate)
        {
            Array.Clear(_notes);
            _sections.Reset();
            _tempoLooks = 0;
            (_musicSince, _feelLooks, _moodLooks, _mood, _nextMood) = (Time(), 0, 0, MusicMood.Unknown, MusicMood.Unknown);
        }
    }

    /// <summary>Something sounds, whether it is taken for music or not.</summary>
    public bool Sounds { get { lock (_gate) return Time() - _heardAt <= SilentSeconds; } }

    /// <summary>The music right now, or null when none plays.</summary>
    public Groove? Now
    {
        get
        {
            lock (_gate)
            {
                var now = Time();
                if (!_music || now - _heardAt > SilentSeconds) return null;
                return new Groove(_count + (now - _origin) / _period, 60 / _period, _liveliness, _mood, _hasBeat, Section: _sections.Current);
            }
        }
    }

    private void SetRate(int rate)
    {
        // High sample rates carry nothing more of interest here.
        _skip = Math.Max(1, rate / 44100);
        _rate = rate / _skip;
        _edges = Enumerable.Range(0, BandCount + 1).Select(i => (int)Math.Round(60 * Math.Pow(9000 / 60.0, i / (double)BandCount) * FluxSize / _rate)).ToArray();
        for (var i = 1; i < _edges.Length; i++) _edges[i] = Math.Max(_edges[i], _edges[i - 1] + 1);
    }

    private void Clear()
    {
        Array.Clear(_ring);
        Array.Clear(_bands);
        foreach (var history in _rises.Concat(new[] { _onsets, _levels, _steady, _changes })) history.Clear();
        foreach (var tones in _tones) tones.Clear();
        (_write, _sinceHop, _sinceTone, _toneCount, _skipped, _votes, _doubts, _tempoLooks) = (0, 0, 0, 0, 0, 0, 0, 0);
        (_skipSum, _loudest, _samples, _clock, _nextLook, _period, _liveliness) = (0, -120, 0, 0, 0, 0, 0);
        _heardAt = double.NegativeInfinity;
        _music = _hasBeat = false;
        Array.Clear(_notes);
        _sections.Reset();
        (_hits, _voice, _roar, _musicSince, _lostAt, _valence, _arousal, _moodLooks, _feelLooks, _mood, _nextMood) = (0, 0, 0, 0, double.NegativeInfinity, 0, 0, 0, 0, MusicMood.Unknown, MusicMood.Unknown);
        (Last, LastFeeling) = (default, default);
    }

    private double HopRate => _rate / (double)Hop;
    private double ToneRate => _rate / (double)ToneHop;

    public void AddSamples(float[] mono, float[]? left, float[]? right, int count)
    {
        lock (_gate)
        {
            var now = Time();
            // The chunk ends now. Chunks arrive late rather than early, so trust the earliest arrival.
            var clock = now - (_samples + count / (double)_skip) / _rate;
            if (_samples == 0 || clock - _clock > 1) { if (_samples > 0) Clear(); _clock = now - count / (double)_skip / _rate; }
            else _clock = clock < _clock ? clock : _clock + (clock - _clock) * 0.01;

            for (var i = 0; i < count; i++)
            {
                _skipSum += mono[i];
                if (++_skipped < _skip) continue;
                _ring[_write] = (float)(_skipSum / _skip);
                (_skipSum, _skipped) = (0, 0);
                _write = (_write + 1) % ToneSize;
                _samples++;
                if (++_sinceHop == Hop) { _sinceHop = 0; ListenForOnset(); }
                if (++_sinceTone == ToneHop) { _sinceTone = 0; ListenForTones(); }
            }
            if (now >= _nextLook) { _nextLook = now + EvaluateEvery; Judge(now); }
        }
    }

    // ── measuring ────────────────────────────────────────────────────────────
    private void Fill(Complex[] fft, float[] window)
    {
        var start = _write - fft.Length + ToneSize;
        for (var i = 0; i < fft.Length; i++) (fft[i].X, fft[i].Y) = (_ring[(start + i) % ToneSize] * window[i], 0);
    }

    /// <summary>How much louder the bands became since the last hop, in decibels.</summary>
    private void ListenForOnset()
    {
        Fill(_fluxFft, _fluxWindow);
        FastFourierTransform.FFT(true, FluxBits, _fluxFft);
        double total = 0, rise = 0;
        Span<double> bands = stackalloc double[BandCount], risen = stackalloc double[3];
        for (var b = 0; b < BandCount; b++)
        {
            for (var k = _edges[b]; k < _edges[b + 1]; k++) bands[b] += _fluxFft[k].X * (double)_fluxFft[k].X + _fluxFft[k].Y * (double)_fluxFft[k].Y;
            total += bands[b];
        }
        var level = Decibel(total);
        _loudest = Math.Max(level, _loudest - 1.5 / HopRate);
        if (level > -90) _heardAt = _clock + _samples / (double)_rate;
        // Below this, bands count as silent; relative to the volume.
        var floor = Math.Max(-105, _loudest - 50);
        for (var b = 0; b < BandCount; b++)
        {
            var now = Math.Max(floor, Decibel(bands[b]));
            var more = Math.Max(0, now - _bands[b]);
            rise += more;
            for (var r = 0; r < 3; r++) if (b >= Ranges[r].From && b < Ranges[r].To) risen[r] += more / (Ranges[r].To - Ranges[r].From);
            _bands[b] = now;
        }
        for (var r = 0; r < 3; r++) _rises[r].Add(risen[r]);
        _onsets.Add(rise / BandCount);
        _levels.Add(level);
    }

    /// <summary>Which pitches sound, how many of them were already there a moment ago, and how many are new since two seconds.</summary>
    private void ListenForTones()
    {
        Fill(_toneFft, _toneWindow);
        FastFourierTransform.FFT(true, ToneBits, _toneFft);
        for (var k = 0; k < _spectrum.Length; k++) _spectrum[k] = Math.Sqrt(_toneFft[k].X * (double)_toneFft[k].X + _toneFft[k].Y * (double)_toneFft[k].Y);
        var tones = _tones[_toneCount % _tones.Length];
        tones.Clear();
        int from = (int)(120.0 * ToneSize / _rate), to = (int)(2600.0 * ToneSize / _rate);
        double strongest = 0;
        for (var k = from; k < to; k++) strongest = Math.Max(strongest, _spectrum[k]);
        if (strongest > 1e-6)
        {
            var peaks = new List<(double Size, double At)>();
            for (var k = from; k < to; k++)
            {
                double a = _spectrum[k - 1], b = _spectrum[k], c = _spectrum[k + 1];
                if (b < a || b <= c || b < strongest * 0.06) continue;
                double around = 0;
                for (var d = 4; d <= 9; d++) around += _spectrum[k - d] + _spectrum[k + d];
                if (b < 3.5 * around / 12) continue;          // a tone stands out from what is beside it
                peaks.Add((b, k + 0.5 * (a - c) / (a - 2 * b + c)));
            }
            tones.AddRange(peaks.OrderByDescending(p => p.Size).Take(8).Select(p => p.At));
        }
        _toneCount++;
        RememberNotes(tones, strongest);
        // The share of the power above 3 kHz: small in singing and most bands, large in a wall of cymbals and distortion.
        double all = 1e-12, high = 0;
        for (var k = from; k < _spectrum.Length; k++) { var power = _spectrum[k] * _spectrum[k]; all += power; if (k > 3000.0 * ToneSize / _rate) high += power; }
        _roar += (high / all - _roar) * (1 - Math.Exp(-1 / (4 * ToneRate)));
        double Shared(double secondsAgo, int least)
        {
            var back = (int)Math.Round(secondsAgo * ToneRate);
            if (_toneCount <= back) return 0;
            var before = _tones[(_toneCount - 1 - back) % _tones.Length];
            // A third of a bin is about four cents at 1500 Hz, and a semitone at 60 Hz.
            return tones.Count(t => before.Any(o => Math.Abs(o - t) < 0.33)) / (double)Math.Max(least, tones.Count);
        }
        _steady.Add(Math.Min(Shared(0.09, 3), Shared(0.18, 3)));
        _changes.Add(tones.Count == 0 ? 0 : 1 - Shared(2, 1));
    }

    /// <summary>Adds the pitches to the twelve notes. Overtones count little: those of a minor chord sound like a major one.</summary>
    private void RememberNotes(List<double> tones, double strongest)
    {
        var fade = Math.Exp(-1 / (KeyMemorySeconds * ToneRate));
        for (var i = 0; i < 12; i++) _notes[i] *= fade;
        if (strongest <= 1e-6) return;
        var before = _tones[(_toneCount - 3 + _tones.Length) % _tones.Length];
        foreach (var tone in tones)
        {
            var hz = tone * _rate / ToneSize;
            if (hz > 1100) continue;
            var note = 69 + 12 * Math.Log2(hz / 440);
            var off = Math.Abs(note - Math.Round(note));
            // A pitch that stays is a note; the rest is mostly drums and voice.
            var held = before.Any(o => Math.Abs(o - tone) < 0.4) ? 1 : 0.2;
            var overtone = tones.Any(o => o < tone * 0.6 && Math.Round(tone / o) is >= 2 and <= 8 and var times && Math.Abs(tone / o - times) < 0.012 * times) ? 0.15 : 1;
            _notes[((int)Math.Round(note) % 12 + 12) % 12] += (1 - 1.6 * off) * held * overtone * Math.Sqrt(_spectrum[(int)Math.Round(tone)] / strongest);
        }
    }

    // How well each note fits a key, counted from its first note (Krumhansl and Kessler 1982).
    private static readonly double[] MajorKey = { 6.35, 2.23, 3.48, 2.33, 4.38, 4.09, 2.52, 5.19, 2.39, 3.66, 2.29, 2.88 }, MinorKey = { 6.33, 2.68, 3.52, 5.38, 2.60, 3.53, 2.54, 4.75, 3.98, 2.69, 3.34, 3.17 };

    /// <summary>How much better the best major key fits than the best minor one, by correlation.</summary>
    public static double MajorOrMinor(IReadOnlyList<double> notes)
    {
        double Best(double[] key) => Enumerable.Range(0, 12).Max(first => Fit(notes, key, first));
        return notes.Sum() < 1e-6 ? 0 : Best(MajorKey) - Best(MinorKey);
    }

    private static double Fit(IReadOnlyList<double> notes, double[] key, int first)
    {
        double a = notes.Average(), b = key.Average(), both = 0, own = 0, ideal = 0;
        for (var i = 0; i < 12; i++)
        {
            double x = notes[(i + first) % 12] - a, y = key[i] - b;
            (both, own, ideal) = (both + x * y, own + x * x, ideal + y * y);
        }
        return own < 1e-12 ? 0 : both / Math.Sqrt(own * ideal);
    }

    /// <summary>Drums make music lively; then a cheerful key is happy and a gloomy one wild. Without them, singing is
    /// tender rather than cheerful even in a major key: that is how most ballads about a lost love are written.</summary>
    /// <param name="now">The mood so far: it takes a little more to leave it than it took to stay.</param>
    public static MusicMood MoodOf(double valence, double arousal, double voice, MusicMood now = MusicMood.Unknown)
        => arousal > (now == MusicMood.Unknown ? 0.6 : now is MusicMood.Happy or MusicMood.Wild ? 0.55 : 0.65) ? valence > 0.2 ? MusicMood.Happy : MusicMood.Wild
            : voice > 0.5 ? valence > -0.2 ? MusicMood.Tender : MusicMood.Sad
            : valence > 0.05 ? MusicMood.Calm : MusicMood.Sad;

    /// <summary>Moments that stand out clearly from the average, per second.</summary>
    private double HitsPerSecond(History rises, int hops)
    {
        var least = rises.Mean(hops) + 6;
        var hits = 0;
        for (var i = 3; i < hops - 3; i++)
        {
            var here = rises.Back(i);
            if (here < least) continue;
            var top = true;
            for (var d = 1; d <= 3 && top; d++) top = here > rises.Back(i + d) && here >= rises.Back(i - d);
            if (top) hits++;
        }
        return hits / (hops / HopRate);
    }

    private void Feel(double now, double attacks, int hops)
    {
        var major = MajorOrMinor(_notes);
        // The tempo counts little: slow music with quick notes is easily heard at twice its speed.
        var tempo = _hasBeat ? Math.Clamp((60 / _period - 110) / 60, -1, 1) : -0.5;
        var valence = Math.Clamp(Math.Clamp(major * 4, -1, 1) * 0.85 + tempo * 0.12, -1, 1);
        var hits = HitsPerSecond(_rises[0], hops) + HitsPerSecond(_rises[2], hops);
        var voice = Math.Clamp((_rises[1].Mean(hops) - 0.5) / 0.5, 0, 1);
        // In a wall of sound no hit stands out any more.
        var arousal = Math.Max(0.75 * Math.Clamp((hits - 0.8) / 4.5, 0, 1) + 0.25 * attacks, 0.9 * Math.Clamp((_roar - 0.12) / 0.15, 0, 1));
        // An average over about ten seconds, so that a loud chorus does not turn a ballad into a party.
        var share = Math.Max(0.05, 1.0 / ++_feelLooks);
        _valence += (valence - _valence) * share;
        _arousal += (arousal - _arousal) * share;
        _hits += (hits - _hits) * share;
        _voice += (voice - _voice) * share;
        LastFeeling = new Feeling(major, _hits, _voice, _valence, _arousal);
        if (now - _musicSince < MoodAfterSeconds) return;
        var mood = MoodOf(_valence, _arousal, _voice, now - _musicSince < 25 ? MusicMood.Unknown : _mood);
        _moodLooks = mood == _nextMood ? _moodLooks + 1 : 0;
        _nextMood = mood;
        // The first guess rests on little, so it may be corrected quickly; later the mood is kept steady.
        if (_moodLooks >= (now - _musicSince < 25 ? 3 : _sections.Current == SongSection.Quiet ? LooksToChangeMoodInAQuietPart : LooksToChangeMood)) _mood = mood;
    }

    // ── judging ──────────────────────────────────────────────────────────────
    private void Judge(double now)
    {
        var hops = (int)Math.Min(_onsets.Count, MemorySeconds * HopRate);
        if (hops < NeededSeconds * HopRate) return;
        var (period, clarity) = FindBeat(hops);
        var tones = (int)Math.Min(_steady.Count, 5 * ToneRate);
        var levels = Enumerable.Range(0, (int)(5 * HopRate) is var n && n < hops ? n : hops).Select(_levels.Back).ToArray();
        var quiet = levels.Max() - 28;
        double steady = _steady.Mean(tones), changes = _changes.Mean(tones), pauses = levels.Count(l => l < quiet) / (double)levels.Length;
        var rises = _onsets.Mean(hops);
        // An even hum has no beat, only rounding errors that look like one.
        if (rises < 0.08) clarity = 0;
        // Fast and full of attacks is lively.
        var attacks = Math.Clamp((rises - 0.6) / 2.2, 0, 1);
        var energy = 0.7 * attacks + 0.3 * (clarity > 0.12 ? Math.Clamp((60 / period - 70) / 80, 0, 1) : 0);
        Last = new Hearing(clarity, steady, pauses, changes, 60 / period, energy);

        var music = levels.Max() > -85 && (IsMusic(Last) || _music && StillMusic(Last));
        // A second and a half of agreement to start, three to stop: a break in a song is not its end.
        _votes = Math.Clamp(_votes + (music ? 1 : -1), 0, 9);
        var was = _music;
        _music = _music ? _votes > 0 && (music || _votes > 3) : _votes >= 3;
        if (!_music) { if (was) _lostAt = now; return; }
        // After a quiet passage it is still the same song.
        if (!was && now - _lostAt > 8)
        {
            (_musicSince, _feelLooks, _mood, _nextMood) = (now, 0, MusicMood.Unknown, MusicMood.Unknown);
            _sections.Reset();
        }
        if (!was) { _votes = 9; _knowsTempo = false; _tempoLooks = Math.Min(_tempoLooks, 6); (_count, _origin, _period, _liveliness) = (0, now, 60 / OwnPace, energy); }
        _liveliness += (energy - _liveliness) * 0.25;
        _hasBeat = clarity > 0.12;
        _knowsTempo |= _hasBeat;
        // A quiet passage without a beat goes on at the tempo of the song.
        FollowBeat(now, _hasBeat ? period : _knowsTempo ? _period : 60 / OwnPace, _hasBeat, hops);
        Feel(now, attacks, hops);
        _sections.Hear(now, Intensity(Math.Min(hops, (int)(2 * HopRate))));
    }

    /// <summary>How much is going on: loudness in decibels, raised by many onsets and by a bright sound.</summary>
    private double Intensity(int hops)
    {
        double power = 0;
        for (var i = 0; i < hops; i++) power += Math.Pow(10, _levels.Back(i) / 10);
        return Decibel(power / hops) + 3 * Math.Log2(Math.Max(0.2, _onsets.Mean(hops))) + 20 * _roar;
    }

    public static bool IsMusic(in Hearing h)
        => h.Clarity > 0.75 && h.Pauses < 0.65                                                 // drums alone leave gaps
           || h.Pauses < 0.45 && (h.Clarity > 0.4 && h.Pauses < 0.4 && h.Changes > 0.05
                                  || h.Changes > 0.12 && (h.Steady > 0.42 || h.Steady > 0.25 && h.Clarity > 0.2));

    /// <summary>For music that is already playing: a sung verse blurs the beat, but unlike speech it leaves no pauses.</summary>
    public static bool StillMusic(in Hearing h) => h.Pauses < 0.15 && h.Changes > 0.05 && (h.Clarity > 0.15 || h.Steady > 0.12);

    /// <summary>The time between beats, from how well the onsets match themselves when moved by it.</summary>
    private (double Period, double Clarity) FindBeat(int hops)
    {
        var mean = _onsets.Mean(hops);
        var x = new double[hops];
        // Oldest first, without the average.
        for (var i = 0; i < hops; i++) x[i] = _onsets.Back(hops - 1 - i) - mean;
        // A beat that falls between two hops matches itself badly and would lose against a slower tempo that does not.
        // A slightly blurred copy does not care where between the hops a beat falls.
        var soft = new double[hops];
        for (var i = 0; i < hops; i++) soft[i] = 0.25 * x[Math.Max(0, i - 1)] + 0.5 * x[i] + 0.25 * x[Math.Min(hops - 1, i + 1)];
        double Match(double[] x, double lag)
        {
            var whole = (int)lag;
            var share = lag - whole;
            double sum = 0;
            for (var i = 0; i + whole + 1 < hops; i++) sum += x[i] * (x[i + whole] * (1 - share) + x[i + whole + 1] * share);
            return sum / (hops - whole);
        }
        double self = Match(x, 0), softSelf = Match(soft, 0);
        if (self < 1e-6 || softSelf < 1e-9) return (60 / OwnPace, 0);
        double first = HopRate * 60 / FastestBeat, best = 0, clarity = 0, chosen = 0;
        var scores = new double[(int)((HopRate * 60 / SlowestBeat - first) / 0.25) + 1];
        if (_tempoFits.Length != scores.Length) (_tempoFits, _tempoLooks) = (new double[scores.Length], 0);
        var now = _tempoLooks > 0 && _period > 0 ? _period * HopRate : 0;
        var share = 1.0 / Math.Min(LooksForTempo, ++_tempoLooks);
        var at = 0;
        for (var i = 0; i < scores.Length; i++)
        {
            var lag = first + i * 0.25;
            double one = Match(x, lag) / self, two = Match(x, 2 * lag) / self;
            // When several tempos fit, prefer the one people would walk or nod to.
            var octaves = Math.Log2(60 * HopRate / lag / 105);
            var habit = Math.Exp(-0.5 * octaves * octaves / 0.55);
            if ((one + 0.6 * two) * habit is var sharp && sharp > best) (best, clarity) = (sharp, Math.Max(one, two));
            var score = scores[i] = (Match(soft, lag) + 0.6 * Match(soft, 2 * lag)) / softSelf * habit;
            _tempoFits[i] += (score - _tempoFits[i]) * share;
            var fit = _tempoFits[i] * (Math.Abs(lag - now) < 0.04 * now ? TempoAdvantage : 1);
            if (fit > chosen) (chosen, at) = (fit, i);
        }
        // Exactly where it fits right now, close to that.
        var near = Math.Max(1, (int)(0.04 * (first + at * 0.25) / 0.25));
        for (int i = Math.Max(0, at - near), to = Math.Min(scores.Length - 1, at + near); i <= to; i++) if (scores[i] > scores[at]) at = i;
        return ((first + at * 0.25) / HopRate, Math.Clamp(clarity, 0, 1));
    }

    /// <summary>Slide the count towards the beat that is heard, so that a dancer never jumps.</summary>
    private void FollowBeat(double now, double period, bool heard, int hops)
    {
        _count += (now - _origin) / _period;
        _origin = now;
        _period = Math.Abs(period - _period) / _period < 0.08 ? _period + (period - _period) * 0.4 : period;
        if (!heard) return;

        // Try 24 places of the beat and take the one with most onsets on it, the latest counting most.
        double best = double.MinValue, place = 0;
        var end = _clock + _samples / (double)_rate - 0.5 * FluxSize / _rate;   // time of the newest onset
        for (var p = 0; p < 24; p++)
        {
            double ago = _period * p / 24, sum = 0, weight = 1;
            for (var back = ago; back * HopRate < hops - 2; back += _period, weight *= 0.9)
            {
                var at = (int)(back * HopRate);
                sum += weight * Math.Max(_onsets.Back(at), _onsets.Back(at + 1));
            }
            if (sum > best) (best, place) = (sum, end - ago);
        }
        var phase = _count + (place - now) / _period;             // the count at that beat; should be whole
        var error = phase - Math.Round(phase);
        // Between two beats there is often something as loud. Believe a large difference only when it stays.
        _doubts = Math.Abs(error) > 0.2 ? _doubts + 1 : 0;
        if (_doubts is 0 or >= 5) _count -= error * 0.35;
    }

    private static double Decibel(double power) => 10 * Math.Log10(power + 1e-12);
    private static float[] Hann(int size) => Enumerable.Range(0, size).Select(i => (float)(0.5 - 0.5 * Math.Cos(2 * Math.PI * i / (size - 1)))).ToArray();

    /// <summary>The latest measurements.</summary>
    private sealed class History(int size)
    {
        private readonly double[] _values = new double[size];
        private int _next;
        public int Count { get; private set; }
        public void Add(double value) { _values[_next] = value; _next = (_next + 1) % size; Count = Math.Min(size, Count + 1); }
        /// <summary>0 is the newest.</summary>
        public double Back(int steps) => _values[(_next - 1 - steps + 2 * size) % size];
        public double Mean(int count) { double sum = 0; for (var i = 0; i < count; i++) sum += Back(i); return count == 0 ? 0 : sum / count; }
        public void Clear() { Count = 0; _next = 0; }
    }
}
