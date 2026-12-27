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

/// <summary>What a dance is chosen by.</summary>
/// <param name="Level">0 calm, 1 lively, 2 wild; only counts where the energy chooses the dance.</param>
public readonly record struct DanceStyle(MusicMood Mood, int Level, SongSection Section = SongSection.Verse);

/// <param name="Amplitude">How big the movement is, 0 … 1. It only ever changes gradually.</param>
/// <param name="Beats">The count the movement follows; it never jumps.</param>
/// <param name="NewSong">What was judged about the song before no longer counts.</param>
public readonly record struct MusicScene(MusicPhase Phase, double Amplitude, double Beats, double Energy, MusicMood Mood, MusicCue Cue = MusicCue.None, bool NewSong = false)
{
    public DanceStyle Style { get; init; }
    /// <summary>The dance that is passing out, and how much of it is still there, 1 … 0.</summary>
    public DanceStyle Old { get; init; }
    public double OldShare { get; init; }
    /// <summary>How much bigger (below zero: smaller) the movement is because of the energy.</summary>
    public double Lift { get; init; }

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
    private const double BlendBeats = 4, LevelMargin = 0.05, LiftPerSecond = 0.1;
    private const int BarBeats = 4;
    private const int Quick = 3;

    private readonly Queue<double> _changes = new();
    private MusicPhase _phase;
    private PlayerSignal? _before;
    private double _now = double.NaN, _since, _quietSince = double.NaN, _pausedSince = double.NaN, _endedAt = double.NegativeInfinity, _changedAt = double.NegativeInfinity, _nearEndAt = double.NegativeInfinity;
    private double _amplitude, _beats, _bpm = OwnPace, _energy;
    private MusicMood _mood;
    private bool _played, _skipped, _flicking, _wasHalted;
    private DanceStyle _style, _old;
    private SongSection _section;
    private int _level = -1;
    private double _blend = 1, _lift;

    /// <summary>The temper of the pet: a playful one dances as if the music had more energy.</summary>
    public double Playful { get; set; } = 1;

    public void Reset()
    {
        _changes.Clear();
        (_phase, _before, _now, _quietSince, _pausedSince) = (MusicPhase.Off, null, double.NaN, double.NaN, double.NaN);
        (_amplitude, _beats, _bpm, _energy, _mood, _played, _flicking, _wasHalted) = (0, 0, OwnPace, 0, MusicMood.Unknown, false, false, false);
        (_style, _old, _section, _level, _blend, _lift) = (default, default, SongSection.Verse, -1, 1, 0);
        (_endedAt, _changedAt, _nearEndAt) = (double.NegativeInfinity, double.NegativeInfinity, double.NegativeInfinity);
    }

    /// <param name="now">Seconds on a clock that never goes back.</param>
    /// <param name="heard">The music, or null while none sounds.</param>
    public MusicScene Step(double now, Groove? heard, PlayerSignal? player = null)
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
                var stopped = halted || heard == null && (signal?.State != PlayerState.Playing || quiet > QuietInASong);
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
            (_bpm, _energy) = (music.Bpm > 0 ? music.Bpm : _bpm, music.Energy);
            if (_phase == MusicPhase.Dancing && music.Mood != MusicMood.Unknown) _mood = music.Mood;
        }
        var period = 60 / _bpm;
        var before = _beats;
        _beats += passed / period;
        // Slide towards the heard beat by the fraction only, so that no beat is skipped or repeated.
        if (heard is { HasBeat: true } beat && !halted) _beats += Math.IEEERemainder(beat.Beats - _beats, 1) * Math.Min(1, passed * 2);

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
        ChooseDance(before, passed / period, heard, halted);
        var share = _blend * _blend * (3 - 2 * _blend);
        return new MusicScene(_phase, _amplitude, _beats, _energy, _mood, cue, newSong) { Style = _style, Old = _old, OldShare = 1 - share, Lift = _lift };
    }

    /// <summary>Which dance it is. A change of mood or energy begins on a beat, one of section on a bar; old and new are
    /// then mixed over a few beats.</summary>
    private void ChooseDance(double before, double beatsPassed, Groove? heard, bool halted)
    {
        // Too small to see a dance: whatever comes next needs no passage.
        var unseen = _amplitude <= Nodding;
        if (heard is { } music && !halted && _phase == MusicPhase.Dancing)
        {
            if (unseen || Math.Floor(_beats / BarBeats) != Math.Floor(before / BarBeats)) _section = music.Section;
            var target = Math.Clamp((music.Energy - 0.6) * 0.3, -0.15, 0.15);
            _lift += Math.Clamp(target - _lift, -LiftPerSecond * beatsPassed * 60 / _bpm, LiftPerSecond * beatsPassed * 60 / _bpm);
        }
        _level = LevelOf(_mood, _energy + 0.25 * (Playful - 1), _level);
        var wanted = new DanceStyle(_mood, _level, _section);
        if (unseen) (_style, _old, _blend) = (wanted, wanted, 1);
        else if (Math.Floor(_beats) != Math.Floor(before))
        {
            // Back again during a change: turn around where it is. Anything else waits until the change is through.
            if (_blend < 1 && wanted == _old) (_style, _old, _blend) = (_old, _style, 1 - _blend);
            else if (_blend >= 1 && wanted != _style) (_old, _style, _blend) = (_style, wanted, 0);
        }
        _blend = Math.Min(1, _blend + beatsPassed / BlendBeats);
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
