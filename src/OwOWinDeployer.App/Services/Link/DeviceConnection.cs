namespace OwOWinDeployer.App.Services.Link;

internal enum DeviceConnectionState { NotPaired, Connected, Reconnecting, Offline }
internal enum DeviceConnectionNotice { Lost, Returned }

internal readonly record struct DeviceConnectionStatus(string? Name = null, DeviceConnectionState State = default,
    int Seconds = 0, DateTimeOffset? LastSeen = null);

internal sealed class DeviceConnection(TimeProvider clock)
{
    private static readonly TimeSpan LossDelay = TimeSpan.FromSeconds(10), NoticeInterval = TimeSpan.FromMinutes(5);
    private string? _peer, _name;
    private bool _online, _lossHandled, _notified, _returned;
    private DateTimeOffset? _lastSeen;
    private long? _lostAt, _lastNotice;

    public void Observe(bool enabled, string? peer, string? name, bool online)
    {
        if (peer != _peer)
        {
            (_peer, _online, _lastSeen, _lostAt, _lossHandled, _notified, _returned) = (peer, false, null, null, false, false, false);
        }
        if (_peer == null) return;
        _name = name;
        if (_online && (!online || !enabled)) _lastSeen = clock.GetLocalNow();
        if (!enabled)
        {
            (_online, _lostAt, _notified, _returned) = (false, null, false, false);
            return;
        }
        if (_online && !online)
        {
            _lostAt = clock.GetTimestamp();
            _lossHandled = false;
        }
        if (online && !_online)
        {
            _returned |= _notified;
            (_lostAt, _notified) = (null, false);
        }
        _online = online;
    }

    public DeviceConnectionStatus Status => _peer == null ? new()
        : _online ? new(_name, DeviceConnectionState.Connected)
        : _lostAt is { } lost && clock.GetElapsedTime(lost) <= LossDelay
            ? new(_name, DeviceConnectionState.Reconnecting, (int)clock.GetElapsedTime(lost).TotalSeconds)
            : new(_name, DeviceConnectionState.Offline, LastSeen: _lastSeen);

    public DeviceConnectionNotice? TakeNotice(bool enabled, bool mayDisturb)
    {
        if (!enabled)
        {
            _lossHandled = _lostAt.HasValue;
            _notified = _returned = false;
            return null;
        }
        if (_returned)
        {
            _returned = false;
            if (_online && mayDisturb) return DeviceConnectionNotice.Returned;
        }
        if (_lostAt is not { } lost || clock.GetElapsedTime(lost) <= LossDelay || _lossHandled) return null;
        _lossHandled = true;
        if (!mayDisturb || _lastNotice is { } last && clock.GetElapsedTime(last) < NoticeInterval) return null;
        _notified = true;
        _lastNotice = clock.GetTimestamp();
        return DeviceConnectionNotice.Lost;
    }
}
