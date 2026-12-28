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
    private readonly TimeProvider _timers;
    private ITimer? _timer;
    private int _quietLooks;
    private volatile bool _petListening, _canDance, _wanted;
    private bool _sharing, _working, _capturing, _watchingPlayer;
    private int _petSession, _shareSession, _readingShared;
    private MusicTitle? _sharedTitle;
    private long _sharedAt;
    private TimeSpan? _shareFor;

    /// <summary>One for the whole app, so that everybody hears the same.</summary>
    public static MusicEar Shared { get; } = new(TimeProvider.System);

    internal MusicEar(TimeProvider timers)
    {
        _timers = timers;
        _capture = new AudioCaptureService(_sense);
    }

    private const double AskedFor = 5;
    private volatile string? _song;
    private MusicMood? _onlyNow;
    private double _askedAt = double.NegativeInfinity;
    private int _reading;
    private static double Clock => Environment.TickCount64 / 1000.0;

    /// <summary>What the pet hears. A mood taught by the user beats the guess, and is there at once.</summary>
    public Groove? Now => LocalAt(MusicSense.Clock);

    internal MusicPlayback Playback
    {
        get
        {
            var now = MusicSense.Clock;
            return ListenTogether.Hear(now, LocalAt(now), Player, IsSounding);
        }
    }

    internal Groove? LocalAt(double now)
    {
        if (!_petListening || _sense.At(now) is not { } music) { _onlyNow = null; return null; }
        return Taught is { } mood ? music with { Mood = mood, IsTaught = true } : music;
    }

    internal Groove? ForSharing(double now)
    {
        lock (_gate)
            return _sharing && !SharingExpired() ? _sense.At(now) : null;
    }

    internal MusicTitle? TitleForSharing()
    {
        lock (_gate) return _sharing && !SharingExpired() ? _sharedTitle : null;
    }

    private async Task ReadSharedTitleAsync(int session)
    {
        if (Interlocked.Exchange(ref _readingShared, 1) == 1) return;
        try
        {
            var (title, artist) = await Task.Run(SongTitle.ReadPlayerAsync).ConfigureAwait(false);
            lock (_gate)
                if (_sharing && session == _shareSession && !SharingExpired())
                    _sharedTitle = MusicTitle.Clean(title, artist);
        }
        finally { Volatile.Write(ref _readingShared, 0); }
    }

    /// <summary>The song that plays, while somebody wants to know; null when its name cannot be read.</summary>
    public string? Song => _song;
    public MusicMood? Taught => _song is { } song ? SongMoods.Get(song) : _onlyNow;

    /// <summary>The pet has favourite songs and must know which one plays.</summary>
    public bool KnowsFavourites { get; set; }
    private bool ReadsNames => KnowsFavourites || SongMoods.Count > 0 || Clock - _askedAt < AskedFor;

    /// <summary>Keeps the name of the song up to date for the next seconds. Without a corrected song, a favourite one and
    /// this, names are never read.</summary>
    public void AskForSong() { _askedAt = Clock; if (_petListening) _ = ReadSongAsync(); }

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
            var session = Volatile.Read(ref _petSession);
            var song = await Task.Run(SongTitle.ReadAsync).ConfigureAwait(false);
            lock (_gate)
            {
                if (!_petListening || session != _petSession || song == _song) return;
                if (_song != null) { _onlyNow = null; _sense.StartOver(); }
                _song = song;
            }
        }
        finally { Volatile.Write(ref _reading, 0); }
    }
    /// <summary>Something sounds, whether it is taken for music or not.</summary>
    public bool IsSounding => _petListening && _sense.Sounds;

    /// <summary>What the player does, while listening; no name of what it plays is read for this.</summary>
    public PlayerSignal? Player => _petListening ? _player.Now : null;

    /// <summary>The player moved on: what was judged or taught for the last song does not fit this one.</summary>
    public void NewSong()
    {
        (_onlyNow, _song) = (null, null);
        _sense.StartOver();
        // Only reads a name where it would be read anyway.
        if (_petListening && ReadsNames) _ = ReadSongAsync();
    }

    public Hearing Last => _sense.Last;
    public Feeling LastFeeling => _sense.LastFeeling;

    public bool IsOn => _petListening;
    internal bool CanDance => _canDance;
    internal event Action? DanceAvailabilityChanged;

    internal void SetPetListening(bool canDance, bool localSound)
    {
        Demand(pet: canDance && localSound);
        if (_canDance == canDance) return;
        _canDance = canDance;
        DanceAvailabilityChanged?.Invoke();
    }

    internal void Share(bool on, TimeSpan? lease = null) => Demand(sharing: on, lease: lease);

    private bool SharingExpired() => _shareFor is { } duration && _timers.GetElapsedTime(_sharedAt) >= duration;

    private void Demand(bool? pet = null, bool? sharing = null, TimeSpan? lease = null)
    {
        lock (_gate)
        {
            if (pet is { } local && local != _petListening)
            {
                _petSession++;
                _petListening = local;
                if (!local) (_song, _onlyNow) = (null, null);
            }
            if (sharing is { } remote)
            {
                if (!remote || !_sharing || SharingExpired()) { _shareSession++; _sharedTitle = null; }
                _sharing = remote;
                _shareFor = lease;
                _sharedAt = _timers.GetTimestamp();
            }
            var wanted = _petListening || _sharing;
            if (wanted == _wanted) return;
            _wanted = wanted;
            _timer ??= _timers.CreateTimer(_ => Look(), null, Timeout.InfiniteTimeSpan, Timeout.InfiniteTimeSpan);
            if (!_working) _timer.Change(TimeSpan.Zero, Timeout.InfiniteTimeSpan);
        }
    }

    private void Look()
    {
        bool wanted, pet;
        int? sharing;
        lock (_gate)
        {
            if (_working || _timer == null) return;
            if (_sharing && SharingExpired())
            {
                _sharing = false;
                _sharedTitle = null;
                _wanted = _petListening;
            }
            _working = true;
            (wanted, pet) = (_wanted, _petListening);
            sharing = _sharing ? _shareSession : null;
        }
        try
        {
            if (pet) _player.Refresh(); else if (_watchingPlayer) _player.Stop();
            _watchingPlayer = pet;
            _quietLooks = wanted && Sounds() ? 0 : Math.Min(QuietLooksToStop, _quietLooks + 1);
            var capture = wanted && (_quietLooks == 0 || _capturing && _quietLooks < QuietLooksToStop);
            if (capture && sharing is { } session) _ = ReadSharedTitleAsync(session);
            if (capture && pet && ReadsNames) _ = ReadSongAsync();
            if (capture == _capturing) return;
            _capturing = capture;
            if (capture) _capture.Start(); else _capture.Stop();
        }
        catch (Exception e) { AuditLog.Warn("桌宠听音乐：" + e.Message); }
        finally
        {
            lock (_gate)
            {
                // One worker owns the hardware, even when either consumer toggles during a slow probe.
                _working = false;
                if (wanted != _wanted) _timer!.Change(TimeSpan.Zero, Timeout.InfiniteTimeSpan);
                else if (wanted) _timer!.Change(LookEvery, Timeout.InfiniteTimeSpan);
                else { _timer!.Dispose(); _timer = null; }
            }
        }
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
