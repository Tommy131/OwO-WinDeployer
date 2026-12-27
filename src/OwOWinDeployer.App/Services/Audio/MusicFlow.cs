namespace OwOWinDeployer.App.Services.Audio;

public enum PlayerState { Unknown, Playing, Paused, Stopped }

/// <summary>What the media player says, without any name of what it plays.</summary>
/// <param name="Track">Goes up each time the player moves to another one.</param>
/// <param name="Position">In seconds; null when the player does not tell.</param>
public readonly record struct PlayerSignal(PlayerState State, int Track, double? Position = null, double? Duration = null);

/// <summary><c>Waiting</c> is a pause, <c>Listening</c> the start of another song, <c>Calming</c> the time after playing ended.</summary>
public enum MusicPhase { Off, Dancing, Waiting, Finished, Listening, Calming }

/// <summary>What has just happened; told once.</summary>
public enum MusicCue { None, Paused, Finished, Changed, Flicking, Resumed, Over }

/// <param name="Amplitude">How big the movement is, 0 … 1. It only ever changes gradually.</param>
/// <param name="Beats">The count the movement follows; it never jumps.</param>
/// <param name="NewSong">What was judged about the song before no longer counts.</param>
public readonly record struct MusicScene(MusicPhase Phase, double Amplitude, double Beats, double Energy, MusicMood Mood, MusicCue Cue = MusicCue.None, bool NewSong = false)
{
    public Dance Dance { get; init; }
    /// <summary>The dance that is passing out, and how much of it is still there, 1 … 0.</summary>
    public Dance Old { get; init; }
    public double OldShare { get; init; }
    /// <summary>How much bigger (below zero: smaller) the movement is because of the energy and the part of the song.</summary>
    public double Lift { get; init; }
    /// <summary>It has been sad or wistful for long enough to shed a tear.</summary>
    public bool Weeps { get; init; }

    public bool IsOn => Phase is not (MusicPhase.Off or MusicPhase.Calming);
    public bool Headphones => IsOn;
}

/// <summary>Follows a listening session through pauses, the ends of songs, changes of song and the end of it all, from what
/// is heard and, where the player tells, from what the player does. No clock of its own: the caller says what time it is.</summary>
public sealed class MusicFlow
{
    /// <summary>A pause longer than this is the end: the headphones come off.</summary>
    public const double HeadphonesAfter = 10;
    /// <summary>How loud the movement is while it is still finding its way into a new song.</summary>
    public const double Nodding = 0.3;
    private const double OwnPace = 72, LongestStep = 0.2, NearEnd = 3, QuietInASong = 4, SoundElsewhere = 3,
        EarsUp = 1.2, ResumeGrace = 4, LeastListening = 2, MostListening = 20, SameChange = 1, QuickWindow = 12;
    /// <summary>Sound goes on but it does not take it for music, as in a spoken part: how long it dances on. Longer when
    /// a player says that it plays.</summary>
    private const double Unsure = 8, UnsureWhilePlaying = 20;
    /// <summary>A dance lasts a phrase, and at least so many seconds. One that does not fit any more may end earlier.</summary>
    private const double PhraseBeats = 16, LeastSeconds = 7, MisfitBeats = 8, MisfitSeconds = 4;
    private const double BlendBeats = 4, LevelMargin = 0.05, EnergyMemory = 6, LiftPerSecond = 0.1, TempoPerSecond = 2;
    private const int BarBeats = 4;
    /// <summary>How long it dances to sad music before the first tear.</summary>
    private const double TearsAfter = 15;
    private const int Quick = 3;

    private readonly Queue<double> _changes = new();
    private MusicPhase _phase;
    private PlayerSignal? _before;
    private double _now = double.NaN, _since, _quietSince = double.NaN, _pausedSince = double.NaN, _endedAt = double.NegativeInfinity, _changedAt = double.NegativeInfinity, _nearEndAt = double.NegativeInfinity;
    private double _amplitude, _beats, _bpm = OwnPace, _energy;
    private MusicMood _mood;
    private bool _played, _skipped, _flicking, _wasHalted;
    private Dance _dance, _old;
    private int _level = -1;
    private double _blend = 1, _lift, _steadyEnergy, _dancedBeats, _dancedSeconds, _touched;
    private bool _weeps;

    /// <summary>The temper of the pet: a playful one dances as if the music had more energy.</summary>
    public double Playful { get; set; } = 1;

    public void Reset()
    {
        _changes.Clear();
        (_phase, _before, _now, _quietSince, _pausedSince) = (MusicPhase.Off, null, double.NaN, double.NaN, double.NaN);
        (_amplitude, _beats, _bpm, _energy, _mood, _played, _flicking, _wasHalted) = (0, 0, OwnPace, 0, MusicMood.Unknown, false, false, false);
        (_dance, _old, _level, _blend, _lift, _steadyEnergy, _dancedBeats, _dancedSeconds, _touched, _weeps) = (default, default, -1, 1, 0, 0, 0, 0, 0, false);
        (_endedAt, _changedAt, _nearEndAt) = (double.NegativeInfinity, double.NegativeInfinity, double.NegativeInfinity);
    }

    /// <param name="now">Seconds on a clock that never goes back.</param>
    /// <param name="heard">The music, or null while none is recognised.</param>
    /// <param name="sounds">Something sounds, music or not.</param>
    public MusicScene Step(double now, Groove? heard, PlayerSignal? player = null, bool sounds = false, bool followBeat = false)
    {
        var passed = double.IsNaN(_now) ? 0 : Math.Clamp(now - _now, 0, LongestStep);
        _now = now;
        var cue = MusicCue.None;
        var newSong = false;

        if (heard != null) _quietSince = double.NaN; else if (double.IsNaN(_quietSince)) _quietSince = now;
        var quiet = double.IsNaN(_quietSince) ? 0 : now - _quietSince;

        // ── what the player says ──
        var signal = player is { State: not PlayerState.Unknown } p ? p : (PlayerSignal?)null;
        var changed = signal is { } s && _before is { } b && s.Track != b.Track && now - _changedAt > SameChange;
        var nearEnd = IsNearEnd(signal);
        // Remembered for a moment: the player may tell the new position before it tells that the song is another one.
        var wasNearEnd = now - _nearEndAt < NearEnd + 1;
        if (nearEnd) _nearEndAt = now;
        if (signal?.State == PlayerState.Playing) _played = true;
        var halted = signal?.State is PlayerState.Paused or PlayerState.Stopped && _played;
        if (!halted) _pausedSince = double.NaN; else if (double.IsNaN(_pausedSince)) _pausedSince = now;
        // Something still sounds well after the player stopped: it comes from elsewhere, and the sound is what counts.
        if (halted && heard != null && now - _pausedSince > SoundElsewhere) (halted, _played) = (false, false);
        _before = signal;
        if (changed) (newSong, _mood) = (true, MusicMood.Unknown);

        if (_phase == MusicPhase.Off)
        {
            if (heard != null && !halted) Enter(MusicPhase.Dancing);
        }
        else if (changed && !halted)
        {
            _changedAt = now;
            var natural = wasNearEnd;
            if (natural) _endedAt = now; else _changes.Enqueue(now);
            while (_changes.Count > 0 && now - _changes.Peek() > QuickWindow) _changes.Dequeue();
            if (_changes.Count >= Quick) { if (!_flicking) (_flicking, cue) = (true, MusicCue.Flicking); }
            // While it is still listening there is nothing new to show.
            else if (!natural && _phase != MusicPhase.Listening) cue = MusicCue.Changed;
            // A song that simply ran into the next one does not stop the movement.
            _skipped = !natural;
            Enter(MusicPhase.Listening);
        }
        else switch (_phase)
        {
            case MusicPhase.Dancing or MusicPhase.Listening:
                var ended = heard == null && (nearEnd || now - _endedAt < NearEnd) || halted && (nearEnd || wasNearEnd);
                // Without a player, any silence is a pause. With one that says it plays, a quiet passage is part of the song.
                // The same for a part that does not sound like music while the sound goes on.
                var plays = signal?.State == PlayerState.Playing;
                var stopped = halted || heard == null && quiet > (sounds ? plays ? UnsureWhilePlaying : Unsure : plays ? QuietInASong : 0);
                if (ended) { Enter(MusicPhase.Finished); cue = MusicCue.Finished; }
                else if (stopped) { Enter(MusicPhase.Waiting); cue = MusicCue.Paused; }
                else if (_phase == MusicPhase.Listening && heard is { } h && now - _since >= LeastListening && (h.Mood != MusicMood.Unknown || now - _since > MostListening)) Enter(MusicPhase.Dancing);
                break;
            case MusicPhase.Waiting or MusicPhase.Finished:
                // The player knows first that it goes on, before anything is heard; without one only the sound tells.
                var again = !halted && (heard != null && (_phase == MusicPhase.Waiting || now - _since > 2) || _wasHalted && signal?.State == PlayerState.Playing);
                if (again)
                {
                    cue = _phase == MusicPhase.Waiting ? MusicCue.Resumed : MusicCue.None;
                    if (_phase == MusicPhase.Finished) (newSong, _mood, _skipped) = (true, MusicMood.Unknown, false);
                    Enter(_phase == MusicPhase.Finished ? MusicPhase.Listening : MusicPhase.Dancing);
                    Await(heard);
                }
                else if (now - _since >= HeadphonesAfter) { Enter(MusicPhase.Calming); cue = MusicCue.Over; }
                break;
            case MusicPhase.Calming:
                if (!halted && (heard != null || _wasHalted && signal?.State == PlayerState.Playing))
                {
                    (newSong, _skipped, _mood) = (true, false, MusicMood.Unknown);
                    Enter(MusicPhase.Listening);
                    Await(heard);
                }
                else if (now - _since >= CalmFor(_mood)) Enter(MusicPhase.Off);
                break;
        }
        _wasHalted = halted;
        if (now - _changedAt > QuickWindow) _flicking = false;

        // ── the movement ──
        if (heard is { } music && !halted)
        {
            _energy = music.Energy;
            // Another tempo is taken up gradually, unless nothing moves yet.
            if (music.Bpm > 0) _bpm += (music.Bpm - _bpm) * (_amplitude <= 0 ? 1 : Math.Min(1, passed * TempoPerSecond));
            if (_phase == MusicPhase.Dancing && music.Mood != MusicMood.Unknown) _mood = music.Mood;
        }
        var period = 60 / _bpm;
        var before = _beats;
        _beats += passed / period;
        // Slide towards the heard beat by the fraction only, so that no beat is skipped or repeated, and never so fast
        // that it shows as a hurried or dragging step.
        if (followBeat && heard is { } shared && !halted) _beats = shared.Beats;
        else if (heard is { HasBeat: true } beat && !halted) _beats += Math.Clamp(Math.IEEERemainder(beat.Beats - _beats, 1) * Math.Min(1, passed * 2), -0.2 * passed / period, 0.2 * passed / period);

        var target = _phase switch
        {
            MusicPhase.Dancing => 1,
            MusicPhase.Listening => _skipped && now - _since < EarsUp ? 0 : Nodding,
            // Someone humming on after a cheerful song.
            MusicPhase.Calming when Hums(_mood) => Nodding * Math.Max(0, 1 - (now - _since) / CalmFor(_mood)),
            _ => 0,
        };
        // Down over a beat and a half, up over two.
        _amplitude += Math.Clamp(target - _amplitude, -passed / (1.5 * period), passed / (2 * period));
        ChooseDance(before, passed, passed / period, halted ? null : heard);
        var share = _blend * _blend * (3 - 2 * _blend);
        return new MusicScene(_phase, _amplitude, _beats, _energy, _mood, cue, newSong) { Dance = _dance, Old = _old, OldShare = 1 - share, Lift = _lift, Weeps = _weeps };
    }

    /// <summary>Which dance it is. Each lasts a phrase and gives way to the next at the start of a bar, both mixed for a
    /// few beats. A change of the music changes the size of the movement; the dance itself goes on as long as it fits.</summary>
    private void ChooseDance(double before, double passed, double beatsPassed, Groove? heard)
    {
        // Too small to see a dance: whatever comes next needs no passage.
        var unseen = _amplitude <= Nodding;
        var section = heard?.Section ?? SongSection.Verse;
        if (heard is { } music && _phase == MusicPhase.Dancing)
        {
            _steadyEnergy += (music.Energy - _steadyEnergy) * (unseen ? 1 : Math.Min(1, passed / EnergyMemory));
            var target = Math.Clamp((_steadyEnergy - 0.6) * 0.3, -0.15, 0.15) + section switch { SongSection.Chorus => 0.12, SongSection.Quiet => -0.2, _ => 0 };
            _lift += Math.Clamp(target - _lift, -LiftPerSecond * passed, LiftPerSecond * passed);
            _level = LevelOf(_mood, _steadyEnergy + 0.25 * (Playful - 1), _level);
        }
        (_dancedBeats, _dancedSeconds) = (_dancedBeats + beatsPassed, _dancedSeconds + passed);
        _blend = Math.Min(1, _blend + beatsPassed / BlendBeats);

        var dances = Dances.For(_mood, _level, section);
        var fits = dances.Contains(_dance.Move);
        var bar = Math.Floor(_beats / BarBeats) != Math.Floor(before / BarBeats);
        // Tears come late, and only from the start of a bar: none appears halfway down.
        _touched = unseen || _dance.Mood is not (MusicMood.Sad or MusicMood.Tender) ? 0 : _touched + passed;
        if (_touched <= 0) _weeps = false; else if (bar) _weeps = _touched >= TearsAfter && _mood is MusicMood.Sad or MusicMood.Tender;
        if (unseen)
        {
            _dance = new(fits ? _dance.Move : dances[0], _mood);
            // Its time only counts from when it can be seen.
            (_old, _blend, _dancedBeats, _dancedSeconds) = (_dance, 1, 0, 0);
        }
        // Nothing is decided while it cannot hear.
        else if (heard != null && _blend >= 1 && bar
            && (_dancedBeats >= PhraseBeats - 1 && _dancedSeconds >= LeastSeconds || !fits && _dancedBeats >= MisfitBeats - 1 && _dancedSeconds >= MisfitSeconds))
            (_old, _dance, _blend, _dancedBeats, _dancedSeconds) = (_dance, Dances.Towards(_dance, new(dances.After(_dance.Move), _mood)), 0, 0, 0);
    }

    /// <summary>Calm, lively or wild by the energy, with room around the limits so that it does not go back and forth.</summary>
    public static int LevelOf(MusicMood mood, double energy, int was)
    {
        int Above(double limit, int level) => energy > limit + (was < 0 ? 0 : was >= level ? -LevelMargin : LevelMargin) ? 1 : 0;
        return mood switch
        {
            MusicMood.Unknown => Above(0.3, 1) + Above(0.62, 2),
            MusicMood.Happy => 1 + Above(0.7, 2),
            _ => 1,
        };
    }

    public static bool Hums(MusicMood mood) => mood is MusicMood.Happy or MusicMood.Wild;

    /// <summary>A sad song is followed by a longer quiet moment, a cheerful one by some humming.</summary>
    public static double CalmFor(MusicMood mood) => mood is MusicMood.Sad or MusicMood.Tender ? 20 : Hums(mood) ? 14 : 6;

    private void Enter(MusicPhase phase) => (_phase, _since) = (phase, _now);

    /// <summary>The player goes on before anything is heard again: the ear needs some seconds to tell music.</summary>
    private void Await(Groove? heard) { if (heard == null) _quietSince = _now + ResumeGrace; }

    private static bool IsNearEnd(PlayerSignal? signal) => signal is { Position: { } at, Duration: > 0 and var length } && at >= length - NearEnd;
}
