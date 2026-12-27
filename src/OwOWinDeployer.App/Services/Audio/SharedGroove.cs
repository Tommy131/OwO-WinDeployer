using System.Buffers.Binary;

namespace OwOWinDeployer.App.Services.Audio;

public enum BeatMessageKind : byte { Beat = 1, Stop, Ping, Pong, Listening, NotListening }

/// <summary>Beat state and clock timing. A packet never identifies the song or carries audio.</summary>
public sealed record BeatMessage(BeatMessageKind Kind, double SentAt, Groove Groove = default,
    double PingSentAt = 0, double PingReceivedAt = 0)
{
    public const byte Version = 1;
    public const int HeaderSize = 2, StopSize = 10, PingSize = 10, PongSize = 26, BeatSize = 35, MaxSize = BeatSize;
    public const double MinBpm = 20, MaxBpm = 300, MaxBeats = 1e8, MaxTime = 1e9;

    public static BeatMessage Beat(double sentAt, Groove groove) =>
        new(BeatMessageKind.Beat, sentAt, groove with { IsTaught = false, Section = SongSection.Verse });

    public static BeatMessage Stop(double sentAt) => new(BeatMessageKind.Stop, sentAt);
    public static BeatMessage Interest(double sentAt, bool listening)
        => new(listening ? BeatMessageKind.Listening : BeatMessageKind.NotListening, sentAt);

    public static BeatMessage Ping(double sentAt) => new(BeatMessageKind.Ping, sentAt);
    public static BeatMessage Pong(double pingSentAt, double remoteReceivedAt, double repliedAt) =>
        new(BeatMessageKind.Pong, repliedAt, default, pingSentAt, remoteReceivedAt);

    private static int Size(BeatMessageKind kind) => kind switch
    {
        BeatMessageKind.Beat => BeatSize,
        BeatMessageKind.Stop => StopSize,
        BeatMessageKind.Ping or BeatMessageKind.Listening or BeatMessageKind.NotListening => PingSize,
        BeatMessageKind.Pong => PongSize,
        _ => 0,
    };

    public byte[] Encode()
    {
        var size = Size(Kind);
        if (size == 0) throw new ArgumentOutOfRangeException(nameof(Kind));
        var bytes = new byte[size];
        bytes[0] = Version;
        bytes[1] = (byte)Kind;
        Write(2, SentAt);
        if (Kind == BeatMessageKind.Pong)
        {
            Write(10, PingSentAt);
            Write(18, PingReceivedAt);
        }
        else if (Kind == BeatMessageKind.Beat)
        {
            Write(10, Groove.Beats);
            Write(18, Groove.Bpm);
            Write(26, Groove.Energy);
            bytes[34] = (byte)((byte)Groove.Mood | (Groove.HasBeat ? 0x80 : 0));
        }
        return bytes;

        void Write(int offset, double value) => BinaryPrimitives.WriteDoubleLittleEndian(bytes.AsSpan(offset), value);
    }

    private static double Read(ReadOnlySpan<byte> data, int offset) => BinaryPrimitives.ReadDoubleLittleEndian(data[offset..]);
    internal static bool ValidTime(double value) => value is >= 0 and <= MaxTime;
    internal static bool ValidGroove(Groove groove) => groove.Beats is >= 0 and <= MaxBeats
        && groove.Bpm is >= MinBpm and <= MaxBpm && groove.Energy is >= 0 and <= 1 && Enum.IsDefined(groove.Mood);

    public static BeatMessage? Parse(ReadOnlySpan<byte> data)
    {
        if (data.Length < HeaderSize || data[0] != Version) return null;
        var kind = (BeatMessageKind)data[1];
        if (data.Length != Size(kind)) return null;
        var sentAt = Read(data, 2);
        if (!ValidTime(sentAt)) return null;

        switch (kind)
        {
            case BeatMessageKind.Stop: return Stop(sentAt);
            case BeatMessageKind.Ping: return Ping(sentAt);
            case BeatMessageKind.Listening or BeatMessageKind.NotListening:
                return Interest(sentAt, kind == BeatMessageKind.Listening);
            case BeatMessageKind.Pong:
                var ping = Read(data, 10);
                var arrived = Read(data, 18);
                return ValidTime(ping) && ValidTime(arrived) && sentAt >= arrived
                    && sentAt - arrived <= ClockOffset.MaxDelay ? Pong(ping, arrived, sentAt) : null;
            case BeatMessageKind.Beat:
                var groove = new Groove(Read(data, 10), Read(data, 18), Read(data, 26),
                    (MusicMood)(data[34] & 0x7f), (data[34] & 0x80) != 0);
                return ValidGroove(groove) ? Beat(sentAt, groove) : null;
            default: return null;
        }
    }
}

/// <summary>Estimates remote minus local time. Each exchange bounds the offset even if its two delays differ.</summary>
public sealed class ClockOffset
{
    public const int WindowSize = 8;
    public const double MaxAge = 60, MaxDelay = 0.5;
    private readonly record struct Sample(double Low, double High, double At)
    {
        public double Delay => High - Low;
    }

    private readonly Queue<Sample> _samples = new(WindowSize);
    private double _lastAt;
    public bool HasOffset => _samples.Count != 0;
    public double Offset { get; private set; }
    public double BestDelay { get; private set; }
    public int SampleCount => _samples.Count;
    public double ToLocal(double remoteTime) => remoteTime - Offset;
    public double ToRemote(double localTime) => localTime + Offset;

    public void Reset()
    {
        _samples.Clear();
        Offset = BestDelay = 0;
    }

    internal void Expire(double now)
    {
        if (HasOffset && now - _lastAt > MaxAge) Reset();
    }

    public bool AddSample(double sentAt, double remoteAt, double receivedAt) =>
        AddSample(sentAt, remoteAt, remoteAt, receivedAt);

    public bool AddSample(double sentAt, double remoteReceivedAt, double remoteSentAt, double receivedAt)
    {
        if (!BeatMessage.ValidTime(sentAt) || !BeatMessage.ValidTime(remoteReceivedAt)
            || !BeatMessage.ValidTime(remoteSentAt) || !BeatMessage.ValidTime(receivedAt)
            || remoteSentAt < remoteReceivedAt || receivedAt - sentAt > MaxDelay) return false;

        var sample = new Sample(remoteSentAt - receivedAt, remoteReceivedAt - sentAt, receivedAt);
        if (sample.Delay < -1e-7 || HasOffset && receivedAt < _lastAt) return false;
        while (_samples.TryPeek(out var oldest) && (receivedAt - oldest.At > MaxAge || _samples.Count >= WindowSize))
            _samples.Dequeue();

        _samples.Enqueue(sample);
        _lastAt = receivedAt;
        var best = sample;
        var (low, high) = (sample.Low, sample.High);
        foreach (var other in _samples)
        {
            low = Math.Max(low, other.Low);
            high = Math.Min(high, other.High);
            if (other.Delay < best.Delay) best = other;
        }
        // Drift can make old intervals disagree. Prefer the shortest exchange, newest on ties.
        Offset = low <= high + 1e-7 ? low + (high - low) * 0.5 : best.Low + best.Delay * 0.5;
        BestDelay = Math.Max(0, best.Delay);
        return true;
    }
}

public sealed class GrooveSender
{
    public const double KeepAliveInterval = 1, MinInterval = 0.125;
    private Groove? _lastGroove;
    private double _lastSentAt = double.NegativeInfinity;

    public BeatMessage? Update(double now, Groove? groove)
    {
        if (!BeatMessage.ValidTime(now) || now - _lastSentAt < MinInterval) return null;
        if (groove is { } current && !BeatMessage.ValidGroove(current)) groove = null;
        if (groove == null && _lastGroove == null) return null;
        if (groove is { } latest && _lastGroove is { } prior && now - _lastSentAt < KeepAliveInterval
            && latest.Mood == prior.Mood && latest.HasBeat == prior.HasBeat
            && Math.Abs(latest.Bpm - prior.Bpm) < 2 && Math.Abs(latest.Energy - prior.Energy) < 0.15) return null;

        (_lastSentAt, _lastGroove) = (now, groove);
        return groove is { } music ? BeatMessage.Beat(now, music) : BeatMessage.Stop(now);
    }
}

public sealed class GrooveFollower(ClockOffset? clock = null)
{
    public const double Timeout = 3;
    private const double MaxPacketAge = 0.5, MaxAhead = 0.25, JumpBeats = 2;
    private BeatMessage? _last;
    private double _receivedAt, _lastBeats;
    private bool _shown;

    public bool Receive(BeatMessage message, double receivedAt)
    {
        if (message.Kind is not (BeatMessageKind.Beat or BeatMessageKind.Stop)
            || !BeatMessage.ValidTime(receivedAt) || !BeatMessage.ValidTime(message.SentAt)
            || message.Kind == BeatMessageKind.Beat && !BeatMessage.ValidGroove(message.Groove)
            || _last != null && (message.SentAt <= _last.SentAt || receivedAt < _receivedAt)) return false;

        if (clock is { HasOffset: true }
            && receivedAt - clock.ToLocal(message.SentAt) is < -MaxAhead or > MaxPacketAge) return false;

        if (_last?.Kind != BeatMessageKind.Beat || receivedAt - _receivedAt >= Timeout) _shown = false;
        (_last, _receivedAt) = (message, receivedAt);
        return true;
    }

    public Groove? At(double now)
    {
        if (_last is not { Kind: BeatMessageKind.Beat } beat || !BeatMessage.ValidTime(now)
            || now < _receivedAt || now - _receivedAt >= Timeout) return null;

        var localSentAt = _receivedAt;
        if (clock != null)
        {
            if (!clock.HasOffset) return null;
            localSentAt = clock.ToLocal(beat.SentAt);
            if (_receivedAt - localSentAt is < -MaxAhead or > MaxPacketAge) return null;
        }

        var groove = beat.Groove;
        var target = Math.Clamp(groove.Beats + (now - localSentAt) * groove.Bpm / 60, 0, BeatMessage.MaxBeats);
        // Briefly hold a small backwards correction. A new song can reset the count.
        if (_shown && _lastBeats - target < JumpBeats) target = Math.Max(_lastBeats, target);
        (_lastBeats, _shown) = (target, true);
        return groove with { Beats = target };
    }
}
