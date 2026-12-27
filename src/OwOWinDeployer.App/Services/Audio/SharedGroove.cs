using System.Buffers.Binary;

namespace OwOWinDeployer.App.Services.Audio;

public enum BeatMessageKind : byte
{
    Beat = 1,
    Stop = 2,
    Ping = 3,
    Pong = 4,
}

/// <summary>A compact binary message for sharing beat state and estimating clock offset.
/// Never carries a song name or audio data. Untrusted bytes are rejected by <see cref="Parse"/>.</summary>
public sealed record BeatMessage(
    BeatMessageKind Kind,
    double SentAt,
    Groove Groove = default,
    double PingSentAt = 0)
{
    public const byte Version = 1;
    public const int HeaderSize = 2;
    public const int StopSize = HeaderSize + 8;
    public const int PingSize = HeaderSize + 8;
    public const int PongSize = HeaderSize + 16;
    public const int BeatSize = HeaderSize + 8 + 8 + 8 + 8 + 3;
    public const int MaxSize = BeatSize;

    public const double MinBpm = 20;
    public const double MaxBpm = 300;
    /// <summary>Months of music. Beyond this a count is nonsense, and too coarse to dance to.</summary>
    public const double MaxBeats = 1e8;

    private const byte FlagHasBeat = 1 << 0;
    private const byte FlagIsTaught = 1 << 1;
    private const byte FlagsMask = FlagHasBeat | FlagIsTaught;

    public static BeatMessage Beat(double sentAt, Groove groove) => new(BeatMessageKind.Beat, sentAt, groove);
    public static BeatMessage Stop(double sentAt) => new(BeatMessageKind.Stop, sentAt);
    public static BeatMessage Ping(double sentAt) => new(BeatMessageKind.Ping, sentAt);
    public static BeatMessage Pong(double pingSentAt, double repliedAt) => new(BeatMessageKind.Pong, repliedAt, default, pingSentAt);

    public byte[] Encode() => Kind switch
    {
        BeatMessageKind.Beat => EncodeBeat(),
        BeatMessageKind.Stop => EncodeTime(BeatMessageKind.Stop, SentAt),
        BeatMessageKind.Ping => EncodeTime(BeatMessageKind.Ping, SentAt),
        BeatMessageKind.Pong => EncodePong(),
        _ => throw new ArgumentOutOfRangeException(nameof(Kind), Kind, "Unknown message kind."),
    };

    private byte[] EncodeTime(BeatMessageKind kind, double time)
    {
        var bytes = new byte[HeaderSize + 8];
        bytes[0] = Version;
        bytes[1] = (byte)kind;
        BinaryPrimitives.WriteDoubleLittleEndian(bytes.AsSpan(2, 8), time);
        return bytes;
    }

    private byte[] EncodePong()
    {
        var bytes = new byte[PongSize];
        bytes[0] = Version;
        bytes[1] = (byte)BeatMessageKind.Pong;
        BinaryPrimitives.WriteDoubleLittleEndian(bytes.AsSpan(2, 8), PingSentAt);
        BinaryPrimitives.WriteDoubleLittleEndian(bytes.AsSpan(10, 8), SentAt);
        return bytes;
    }

    private byte[] EncodeBeat()
    {
        var bytes = new byte[BeatSize];
        bytes[0] = Version;
        bytes[1] = (byte)BeatMessageKind.Beat;
        BinaryPrimitives.WriteDoubleLittleEndian(bytes.AsSpan(2, 8), SentAt);
        BinaryPrimitives.WriteDoubleLittleEndian(bytes.AsSpan(10, 8), Groove.Beats);
        BinaryPrimitives.WriteDoubleLittleEndian(bytes.AsSpan(18, 8), Groove.Bpm);
        BinaryPrimitives.WriteDoubleLittleEndian(bytes.AsSpan(26, 8), Groove.Energy);
        bytes[34] = (byte)Groove.Mood;
        bytes[35] = (byte)Groove.Section;
        bytes[36] = (byte)((Groove.HasBeat ? FlagHasBeat : 0) | (Groove.IsTaught ? FlagIsTaught : 0));
        return bytes;
    }

    /// <summary>Parses untrusted bytes. Returns null for any invalid version, kind, length, range, NaN, infinity or enum.</summary>
    public static BeatMessage? Parse(ReadOnlySpan<byte> data)
    {
        if (data.Length < HeaderSize || data[0] != Version) return null;

        switch ((BeatMessageKind)data[1])
        {
            case BeatMessageKind.Stop:
            {
                if (data.Length != StopSize) return null;
                var sentAt = BinaryPrimitives.ReadDoubleLittleEndian(data.Slice(2, 8));
                return double.IsFinite(sentAt) ? Stop(sentAt) : null;
            }
            case BeatMessageKind.Ping:
            {
                if (data.Length != PingSize) return null;
                var sentAt = BinaryPrimitives.ReadDoubleLittleEndian(data.Slice(2, 8));
                return double.IsFinite(sentAt) ? Ping(sentAt) : null;
            }
            case BeatMessageKind.Pong:
            {
                if (data.Length != PongSize) return null;
                var pingSentAt = BinaryPrimitives.ReadDoubleLittleEndian(data.Slice(2, 8));
                var repliedAt = BinaryPrimitives.ReadDoubleLittleEndian(data.Slice(10, 8));
                return double.IsFinite(pingSentAt) && double.IsFinite(repliedAt) ? Pong(pingSentAt, repliedAt) : null;
            }
            case BeatMessageKind.Beat:
            {
                if (data.Length != BeatSize) return null;
                var sentAt = BinaryPrimitives.ReadDoubleLittleEndian(data.Slice(2, 8));
                var beats = BinaryPrimitives.ReadDoubleLittleEndian(data.Slice(10, 8));
                var bpm = BinaryPrimitives.ReadDoubleLittleEndian(data.Slice(18, 8));
                var energy = BinaryPrimitives.ReadDoubleLittleEndian(data.Slice(26, 8));
                var mood = (MusicMood)data[34];
                var section = (SongSection)data[35];
                var flags = data[36];

                if (!double.IsFinite(sentAt) || !double.IsFinite(beats) || beats is < 0 or > MaxBeats) return null;
                if (!double.IsFinite(bpm) || bpm is < MinBpm or > MaxBpm) return null;
                if (!double.IsFinite(energy) || energy is < 0 or > 1) return null;
                if (!Enum.IsDefined(mood) || !Enum.IsDefined(section)) return null;
                if ((flags & ~FlagsMask) != 0) return null;

                var groove = new Groove(beats, bpm, energy, mood, (flags & FlagHasBeat) != 0, (flags & FlagIsTaught) != 0, section);
                return Beat(sentAt, groove);
            }
            default:
                return null;
        }
    }
}

/// <summary>Estimates <c>remoteTime - localTime</c> from ping/pong round trips.
/// Prefers the sample with the smallest delay among recent samples and resets after a clock jump.</summary>
public sealed class ClockOffset
{
    public const int WindowSize = 8;
    public const double MaxAge = 60.0;
    public const double JumpThreshold = 0.5;

    private readonly record struct Sample(double Offset, double Delay, double At);
    private readonly Queue<Sample> _samples = new(WindowSize);
    private Sample? _pendingJump;

    public bool HasOffset { get; private set; }
    public double Offset { get; private set; }
    public double BestDelay { get; private set; }
    public int SampleCount => _samples.Count;

    public double ToLocal(double remoteTime) => remoteTime - Offset;
    public double ToRemote(double localTime) => localTime + Offset;

    public void Reset()
    {
        _samples.Clear();
        _pendingJump = null;
        HasOffset = false;
        Offset = 0;
        BestDelay = 0;
    }

    /// <summary>Records one round trip. Returns false for non-finite inputs or a negative delay.</summary>
    public bool AddSample(double sentAt, double remoteAt, double receivedAt)
    {
        if (!double.IsFinite(sentAt) || !double.IsFinite(remoteAt) || !double.IsFinite(receivedAt)) return false;
        var delay = receivedAt - sentAt;
        if (delay < 0) return false;

        var offset = remoteAt - (sentAt + receivedAt) * 0.5;
        if (!double.IsFinite(offset)) return false;

        var sample = new Sample(offset, delay, receivedAt);

        if (HasOffset && Math.Abs(offset - Offset) > JumpThreshold)
        {
            // A low-delay jump cannot be jitter (error is bounded by delay/2); otherwise wait for one confirming sample.
            var lowDelay = delay < Math.Abs(offset - Offset) && delay <= JumpThreshold;
            var confirmed = _pendingJump is { } prev && Math.Abs(offset - prev.Offset) <= JumpThreshold;
            if (!lowDelay && !confirmed)
            {
                _pendingJump = sample;
                return true;
            }

            _samples.Clear();
            if (confirmed && _pendingJump is { } p) _samples.Enqueue(p);
        }

        _pendingJump = null;
        Prune(receivedAt);
        while (_samples.Count >= WindowSize) _samples.Dequeue();
        _samples.Enqueue(sample);
        Recompute();
        return true;
    }

    private void Prune(double now)
    {
        while (_samples.Count > 0)
        {
            var oldest = _samples.Peek();
            if (now >= oldest.At && now - oldest.At > MaxAge) _samples.Dequeue();
            else break;
        }
    }

    private void Recompute()
    {
        if (_samples.Count == 0)
        {
            HasOffset = false;
            return;
        }

        var best = _samples.Peek();
        foreach (var s in _samples)
            if (s.Delay < best.Delay) best = s;

        HasOffset = true;
        Offset = best.Offset;
        BestDelay = best.Delay;
    }
}

/// <summary>Decides when a <see cref="BeatMessage"/> is worth sending: immediately on start, stop, mood, section,
/// flag or noticeable tempo change; otherwise about once a second; never more than about 8 per second.</summary>
public sealed class GrooveSender
{
    public const double KeepAliveInterval = 1.0;
    public const double MinInterval = 0.125;
    public const double BpmChange = 2.0;

    private bool _hasSent;
    private double _lastSentAt;
    private Groove? _lastGroove;

    public void Reset()
    {
        _hasSent = false;
        _lastSentAt = 0;
        _lastGroove = null;
    }

    public BeatMessage? Update(double now, Groove? groove)
    {
        if (!double.IsFinite(now)) return null;

        if (!_hasSent)
        {
            if (groove is not { } first) return null;
            return SendBeat(now, first);
        }

        // If time moved backwards, treat it as a fresh session instead of stalling forever.
        if (now < _lastSentAt)
            return groove is { } fresh ? SendBeat(now, fresh) : SendStop(now);

        if (now - _lastSentAt < MinInterval) return null;

        if (groove is not { } current)
            return _lastGroove != null ? SendStop(now) : null;

        if (_lastGroove is not { } prev || Changed(prev, current) || now - _lastSentAt >= KeepAliveInterval)
            return SendBeat(now, current);

        return null;
    }

    private BeatMessage SendBeat(double now, Groove groove)
    {
        _hasSent = true;
        _lastSentAt = now;
        _lastGroove = groove;
        return BeatMessage.Beat(now, groove);
    }

    private BeatMessage SendStop(double now)
    {
        _hasSent = true;
        _lastSentAt = now;
        _lastGroove = null;
        return BeatMessage.Stop(now);
    }

    private static bool Changed(Groove prev, Groove next) =>
        prev.Mood != next.Mood
        || prev.Section != next.Section
        || prev.HasBeat != next.HasBeat
        || prev.IsTaught != next.IsTaught
        || Math.Abs(next.Bpm - prev.Bpm) >= BpmChange;
}

/// <summary>Continues the beat count from the latest received <see cref="BeatMessage"/> using its tempo and clock offset.
/// Small differences are smoothed so <see cref="Groove.Beats"/> never runs backwards within a song; large ones jump.</summary>
public sealed class GrooveFollower
{
    public const double Timeout = 3.0;
    public const double JumpBeats = 2.0;

    private readonly ClockOffset? _clock;
    private bool _hasMsg;
    private bool _active;
    private double _lastMsgSentAt;
    private double _lastReceivedAt;
    private double _msgSentAt;
    private double _msgBeats;
    private double _msgBpm;
    private Groove _groove;
    private double _beats;
    private double _lastSteppedAt;

    public GrooveFollower(ClockOffset? clock = null) => _clock = clock;

    private bool HasClock => _clock is { HasOffset: true };

    public void Reset()
    {
        _hasMsg = false;
        _active = false;
        _lastMsgSentAt = 0;
        _lastReceivedAt = 0;
        _msgSentAt = 0;
        _msgBeats = 0;
        _msgBpm = 0;
        _groove = default;
        _beats = 0;
        _lastSteppedAt = 0;
    }

    /// <summary>Applies a received beat or stop message. Returns false if ignored (wrong kind, invalid time, or stale).</summary>
    public bool Receive(BeatMessage message, double receivedAt)
    {
        if (message.Kind is not (BeatMessageKind.Beat or BeatMessageKind.Stop)) return false;
        if (!double.IsFinite(receivedAt) || !double.IsFinite(message.SentAt)) return false;

        var timedOut = !_hasMsg || receivedAt - _lastReceivedAt >= Timeout;
        var restarted = _hasMsg && _lastMsgSentAt - message.SentAt > Timeout;
        if (!timedOut && !restarted && message.SentAt <= _lastMsgSentAt) return false;

        _hasMsg = true;
        _lastMsgSentAt = message.SentAt;
        _lastReceivedAt = receivedAt;

        if (message.Kind == BeatMessageKind.Stop)
        {
            _active = false;
            return true;
        }

        var remoteNow = HasClock ? _clock!.ToRemote(receivedAt) : message.SentAt;
        var expected = message.Groove.Beats + (remoteNow - message.SentAt) * (message.Groove.Bpm / 60.0);
        if (!double.IsFinite(expected)) return false;
        expected = Math.Max(0, expected);

        var snap = !_active || timedOut || restarted || Math.Abs(expected - _beats) >= JumpBeats;
        _active = true;
        _groove = message.Groove;
        _msgSentAt = message.SentAt;
        _msgBeats = message.Groove.Beats;
        _msgBpm = message.Groove.Bpm;

        if (snap)
        {
            _beats = expected;
            _lastSteppedAt = receivedAt;
        }

        return true;
    }

    /// <summary>Returns the current extrapolated <see cref="Groove"/> at local time <paramref name="now"/>, or null if stopped or timed out.</summary>
    public Groove? At(double now)
    {
        if (!_active || !_hasMsg || !double.IsFinite(now)) return null;
        if (now - _lastReceivedAt >= Timeout) return null;

        var dt = Math.Max(0, now - _lastSteppedAt);
        var advance = dt * (_msgBpm / 60.0);
        var remoteNow = HasClock ? _clock!.ToRemote(now) : _msgSentAt + (now - _lastReceivedAt);
        var target = _msgBeats + (remoteNow - _msgSentAt) * (_msgBpm / 60.0);

        if (double.IsFinite(target))
        {
            var next = _beats + advance;
            var error = target - next;
            if (Math.Abs(error) >= JumpBeats)
            {
                _beats = target;
            }
            else if (advance > 0)
            {
                // Clamp below to -0.5 * advance so the count stays strictly monotonic while converging smoothly.
                var correction = Math.Clamp(error * Math.Min(1.0, dt * 3.0), -advance * 0.5, advance * 0.5);
                _beats = next + correction;
            }
        }
        else
        {
            _beats += advance;
        }

        if (now > _lastSteppedAt) _lastSteppedAt = now;
        return _groove with { Beats = _beats };
    }
}
