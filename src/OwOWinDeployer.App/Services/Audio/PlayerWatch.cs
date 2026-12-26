using Windows.Media.Control;
using Session = Windows.Media.Control.GlobalSystemMediaTransportControlsSession;
using Status = Windows.Media.Control.GlobalSystemMediaTransportControlsSessionPlaybackStatus;

namespace OwOWinDeployer.App.Services.Audio;

/// <summary>Follows play, pause and change of track of the media player, as Windows knows them. It never asks what is
/// playing: no title, artist or picture is read, only the state and how far along it is.</summary>
public sealed class PlayerWatch
{
    private readonly object _gate = new();
    private GlobalSystemMediaTransportControlsSessionManager? _manager;
    private Session? _session;
    private PlayerState _state;
    private int _track, _starting;
    private double _position, _duration, _countedDuration;
    private DateTimeOffset _at;

    /// <summary>Where the player is right now; null while there is none.</summary>
    public PlayerSignal? Now
    {
        get
        {
            lock (_gate)
            {
                if (_session == null || _state == PlayerState.Unknown) return null;
                if (_duration <= 0) return new PlayerSignal(_state, _track);
                return new PlayerSignal(_state, _track, Position, _duration);
            }
        }
    }

    private double Position => Math.Clamp(_position + (_state == PlayerState.Playing && _at != default ? Math.Max(0, (DateTimeOffset.Now - _at).TotalSeconds) : 0), 0, Math.Max(0, _duration));

    /// <summary>Call now and then while listening: it finds the player and catches what no event told.</summary>
    public void Refresh()
    {
        if (_manager == null) { _ = OpenAsync(); return; }
        try
        {
            var all = _manager.GetSessions();
            Session? old;
            lock (_gate) old = _session;
            var kept = all.FirstOrDefault(s => s.SourceAppUserModelId == old?.SourceAppUserModelId);
            var pick = kept != null && IsPlaying(kept) ? kept : all.FirstOrDefault(IsPlaying) ?? kept ?? _manager.GetCurrentSession();
            Follow(pick);
        }
        catch { /* the player just closed */ }
    }

    public void Stop()
    {
        Follow(null);
        _manager = null;
    }

    private async Task OpenAsync()
    {
        if (Interlocked.Exchange(ref _starting, 1) == 1) return;
        try { _manager = await GlobalSystemMediaTransportControlsSessionManager.RequestAsync(); }
        catch { /* not available on this Windows */ }
        finally { Volatile.Write(ref _starting, 0); }
    }

    private static bool IsPlaying(Session s)
    {
        try { return s.GetPlaybackInfo()?.PlaybackStatus == Status.Playing; }
        catch { return false; }
    }

    private void Follow(Session? next)
    {
        lock (_gate)
        {
            // Windows hands out a new object for the same player each time.
            if (next?.SourceAppUserModelId != _session?.SourceAppUserModelId)
            {
                if (_session != null)
                {
                    _session.MediaPropertiesChanged -= OnTrack;
                    _session.PlaybackInfoChanged -= OnPlayback;
                }
                // Another player takes over: that is another song.
                if (_session != null && next != null) _track++;
                _session = next;
                (_state, _position, _duration) = (PlayerState.Unknown, 0, 0);
                if (_session != null)
                {
                    _session.MediaPropertiesChanged += OnTrack;
                    _session.PlaybackInfoChanged += OnPlayback;
                }
            }
            Read();
            _countedDuration = _duration;
        }
    }

    // Only that something changed is used; the properties themselves are never asked for.
    private async void OnTrack(Session sender, MediaPropertiesChangedEventArgs e)
    {
        // Players tell the new position a little after the new song.
        await Task.Delay(800);
        lock (_gate)
        {
            if (!ReferenceEquals(sender, _session)) return;
            Read();
            // Some report the same song again, for example when its picture arrives. Then it is well along.
            if (_duration > 0 && _duration == _countedDuration && Position > 8) return;
            _countedDuration = _duration;
            _track++;
        }
    }

    private void OnPlayback(Session sender, PlaybackInfoChangedEventArgs e) { lock (_gate) Read(); }

    private void Read()
    {
        if (_session == null) return;
        try
        {
            _state = _session.GetPlaybackInfo()?.PlaybackStatus switch
            {
                Status.Playing or Status.Changing => PlayerState.Playing,
                Status.Paused => PlayerState.Paused,
                Status.Stopped or Status.Closed => PlayerState.Stopped,
                _ => PlayerState.Unknown,
            };
            var line = _session.GetTimelineProperties();
            (_position, _duration, _at) = ((line.Position - line.StartTime).TotalSeconds, (line.EndTime - line.StartTime).TotalSeconds, line.LastUpdatedTime);
        }
        catch { _state = PlayerState.Unknown; }
    }
}
