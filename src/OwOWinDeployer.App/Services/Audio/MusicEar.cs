using NAudio.CoreAudioApi;
using OwOWinDeployer.App.Services.Infra;

namespace OwOWinDeployer.App.Services.Audio;

/// <summary>Listens to what the computer plays (never the microphone) for the pet. A look at the volume meter tells
/// whether anything sounds; only then the sound is captured, because an open capture costs power and can keep
/// Windows from going to sleep.</summary>
public sealed class MusicEar
{
    private static readonly TimeSpan LookEvery = TimeSpan.FromSeconds(1);
    private const int QuietLooksToStop = 8;

    private readonly MusicSense _sense = new();
    private readonly AudioCaptureService _capture;
    private readonly PlayerWatch _player = new();
    private readonly object _gate = new();
    private Timer? _timer;
    private int _quietLooks;
    private bool _wanted, _capturing;

    /// <summary>One for the whole app, so that everybody hears the same.</summary>
    public static MusicEar Shared { get; } = new();

    private MusicEar() => _capture = new AudioCaptureService(_sense);

    private const double AskedFor = 5;
    private volatile string? _song;
    private MusicMood? _onlyNow;
    private double _askedAt = double.NegativeInfinity;
    private int _reading;
    private static double Clock => Environment.TickCount64 / 1000.0;

    /// <summary>What the pet hears. A mood taught by the user beats the guess, and is there at once.</summary>
    public Groove? Now
    {
        get
        {
            if (!_wanted || _sense.Now is not { } music) { _onlyNow = null; return null; }
            return Taught is { } mood ? music with { Mood = mood, IsTaught = true } : music;
        }
    }

    /// <summary>The song that plays, while somebody wants to know; null when its name cannot be read.</summary>
    public string? Song => _song;
    public MusicMood? Taught => _song is { } song ? SongMoods.Get(song) : _onlyNow;

    /// <summary>The pet has favourite songs and must know which one plays.</summary>
    public bool KnowsFavourites { get; set; }
    private bool ReadsNames => KnowsFavourites || SongMoods.Count > 0 || Clock - _askedAt < AskedFor;

    /// <summary>Keeps the name of the song up to date for the next seconds. Without a corrected song, a favourite one and
    /// this, names are never read.</summary>
    public void AskForSong() { _askedAt = Clock; if (_wanted) _ = ReadSongAsync(); }

    /// <summary>The guess was wrong. Null goes back to guessing. A song without a name is only corrected until it ends.</summary>
    public void Teach(MusicMood? mood)
    {
        if (_song is { } song) SongMoods.Set(song, mood); else _onlyNow = mood;
    }

    private async Task ReadSongAsync()
    {
        if (Interlocked.Exchange(ref _reading, 1) == 1) return;
        try
        {
            var song = await Task.Run(SongTitle.ReadAsync);
            if (song == _song) return;
            if (_song != null) { _onlyNow = null; _sense.StartOver(); }
            _song = song;
        }
        finally { Volatile.Write(ref _reading, 0); }
    }
    /// <summary>Something sounds, whether it is taken for music or not.</summary>
    public bool IsSounding => _wanted && _sense.Sounds;

    /// <summary>What the player does, while listening; no name of what it plays is read for this.</summary>
    public PlayerSignal? Player => _wanted ? _player.Now : null;

    /// <summary>The player moved on: what was judged or taught for the last song does not fit this one.</summary>
    public void NewSong()
    {
        (_onlyNow, _song) = (null, null);
        _sense.StartOver();
        // Only reads a name where it would be read anyway.
        if (ReadsNames) _ = ReadSongAsync();
    }

    public Hearing Last => _sense.Last;
    public Feeling LastFeeling => _sense.LastFeeling;

    public bool IsOn
    {
        get => _wanted;
        set
        {
            if (value == _wanted) return;
            _wanted = value;
            if (value) _timer = new Timer(_ => Look(), null, TimeSpan.Zero, LookEvery);
            else { _timer?.Dispose(); _timer = null; Task.Run(Look); }
        }
    }

    private void Look()
    {
        // A slow device must not pile up calls.
        if (!Monitor.TryEnter(_gate, _wanted ? 0 : Timeout.Infinite)) return;
        try
        {
            if (_wanted) _player.Refresh(); else _player.Stop();
            _quietLooks = _wanted && Sounds() ? 0 : _quietLooks + 1;
            var capture = _wanted && (_quietLooks == 0 || _capturing && _quietLooks < QuietLooksToStop);
            if (capture && ReadsNames) _ = ReadSongAsync();
            if (capture == _capturing) return;
            _capturing = capture;
            if (capture) _capture.Start(); else _capture.Stop();
        }
        catch (Exception e) { AuditLog.Warn("桌宠听音乐：" + e.Message); }
        finally { Monitor.Exit(_gate); }
    }

    private static bool Sounds()
    {
        try
        {
            using var devices = new MMDeviceEnumerator();
            using var device = devices.GetDefaultAudioEndpoint(DataFlow.Render, Role.Multimedia);
            return device.AudioMeterInformation.MasterPeakValue > 0.00005f;
        }
        catch { return false; }   // no output device
    }
}
