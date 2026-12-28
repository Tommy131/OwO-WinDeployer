using System.Buffers.Binary;
using System.Text;

namespace OwOWinDeployer.App.Services.Link.Typing;

internal readonly record struct TypingMessage(Guid Run, uint Sequence, string Text, bool Ended = false)
{
    internal const string Feature = "typing";
    internal const int Limit = 300, Header = 22, MaxBytes = Header + Limit * 4;
    private static readonly UTF8Encoding Utf8 = new(false, true);
    private static readonly UTF8Encoding Output = new(false);

    public byte[] Encode()
    {
        var bytes = new byte[Header + Output.GetByteCount(Text)];
        bytes[0] = 1;
        bytes[1] = Ended ? (byte)1 : (byte)0;
        Run.TryWriteBytes(bytes.AsSpan(2));
        BinaryPrimitives.WriteUInt32BigEndian(bytes.AsSpan(18), Sequence);
        Output.GetBytes(Text, bytes.AsSpan(Header));
        return bytes;
    }

    public static bool TryRead(ReadOnlySpan<byte> bytes, out TypingMessage message)
    {
        message = default;
        if (bytes.Length is < Header or > MaxBytes || bytes[0] != 1 || bytes[1] > 1
            || bytes[1] == 1 && bytes.Length != Header) return false;
        var id = new Guid(bytes.Slice(2, 16));
        var sequence = BinaryPrimitives.ReadUInt32BigEndian(bytes[18..]);
        if (id == Guid.Empty || sequence == 0) return false;
        string text;
        try { text = Utf8.GetString(bytes[Header..]); }
        catch (DecoderFallbackException) { return false; }
        if (text.EnumerateRunes().Count() > Limit) return false;
        var clean = new StringBuilder(text.Length);
        foreach (var c in text)
        {
            if (c is '\u0085' or '\u2028' or '\u2029') clean.Append('\n');
            else if (c is not ('\u061c' or '\u200e' or '\u200f' or >= '\u202a' and <= '\u202e' or >= '\u2066' and <= '\u2069')
                && (!char.IsControl(c) || c is '\r' or '\n')) clean.Append(c);
        }
        text = clean.ToString();
        message = new(id, sequence, text, bytes[1] == 1);
        return true;
    }
}

internal sealed class TypingInbox
{
    private Guid _run;
    private uint _sequence;
    private bool _ended;
    private long _changed;
    public string? Text { get; private set; }

    public bool Receive(TypingMessage message, long now)
    {
        if (message.Run == _run && (_ended || message.Sequence <= _sequence)) return false;
        (_run, _sequence, _ended) = (message.Run, message.Sequence, message.Ended);
        var next = message.Ended || message.Text.Length == 0 ? null : message.Text;
        if (next == Text) return false;
        (Text, _changed) = (next, now);
        return true;
    }

    public double Opacity(long now) => Math.Clamp((6000 - (now - _changed)) / 500d, 0, 1);

    public bool Expire(long now)
    {
        if (Text == null || now - _changed < 6000) return false;
        Text = null;
        return true;
    }

    public void Clear() => (Text, _run, _sequence, _ended) = (null, Guid.Empty, 0, false);
}


internal sealed class TypingPending
{
    private readonly object _gate = new();
    private (Guid Peer, TypingMessage Message)? _latest;
    private (Guid Peer, Guid Run) _ended, _newest;
    private uint _sequence;
    private long _shownAt = -65;

    public bool HasUpdate { get { lock (_gate) return _latest != null; } }

    public bool Offer(Guid peer, TypingMessage message)
    {
        lock (_gate)
        {
            var key = (peer, message.Run);
            if (_ended == key) return false;
            if (message.Ended)
            {
                _ended = key;
                if (_newest.Peer == peer && _newest != key) return false;
            }
            if (_newest == key && message.Sequence <= _sequence) return false;
            (_newest, _sequence) = (key, message.Sequence);
            var empty = _latest == null;
            _latest = (peer, message);
            return empty;
        }
    }

    public (Guid Peer, TypingMessage Message)? Take(long now)
    {
        lock (_gate)
        {
            if (_latest is not { } next || now - _shownAt < 65) return null;
            _latest = null;
            _shownAt = now;
            return next;
        }
    }

    public void Clear()
    {
        lock (_gate) { _latest = null; _ended = _newest = default; _sequence = 0; }
    }
}

internal sealed class TypingPauseState
{
    public bool Failed { get; set; }
    public bool Paused(bool saved) => Failed || saved;
    public bool Next(bool saved) => !Paused(saved);
}


internal static class TypingCadence
{
    internal static readonly TimeSpan Busy = TimeSpan.FromMilliseconds(65), Idle = TimeSpan.FromSeconds(1);

    internal static TimeSpan Interval(bool active, long sinceKey, bool showing, bool pending)
        => active && sinceKey < 8000 || showing || pending ? Busy : Idle;
}


internal sealed class TypingEndState
{
    private Guid _run;

    public void Remember(TypingMessage message)
    {
        if (!message.Ended) _run = message.Run;
        else if (_run == message.Run) _run = Guid.Empty;
    }

    public Guid Take()
    {
        var run = _run;
        _run = Guid.Empty;
        return run;
    }
}
