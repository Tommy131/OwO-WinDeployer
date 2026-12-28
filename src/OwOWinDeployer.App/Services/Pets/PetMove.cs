using System.Windows;

namespace OwOWinDeployer.App.Services.Pets;

internal enum PetSide : byte { Left, Right, Up, Down }
internal enum PetCrosses { Run, Fly, Dig, Climb }
internal enum PetMoveReason : byte { Typed, Asked, Carried }
internal enum PetPeerAccess { Offline, LocalDisabled, RemoteDisabled, Open }

// The coordinator raises these on the UI thread, with points in local screen pixels.
internal interface IPetCarry
{
    Func<bool>? IsCarryingPet { get; set; }
    event Action<PetSide, double>? CarriedOut;
    event Action<Point>? CarriedIn;
    event Action<Point>? CarryMoved;
    event Action<Point>? CarryDropped;
    event Action? CarryCancelled;
}

internal readonly record struct PetMove(PetMoveReason Reason, PetSide Side, bool Quick = false, bool Called = false)
{
    internal bool Explicit => Reason != PetMoveReason.Typed;
    internal bool Carried => Reason == PetMoveReason.Carried;
    internal bool NeedsReady => Explicit || Quick;
    internal TimeSpan Pause => TimeSpan.FromSeconds(Quick ? 15 : 60);
    internal PetSide Entry => Side switch
    {
        PetSide.Left => PetSide.Right, PetSide.Right => PetSide.Left,
        PetSide.Up => PetSide.Down, _ => PetSide.Up,
    };

    internal byte[] Encode() => [(byte)Reason, (byte)Side, (byte)(Called ? 2 : Quick ? 1 : 0)];

    internal static PetMove? Read(ReadOnlySpan<byte> bytes) =>
        bytes.Length == 3 && bytes[0] <= (byte)PetMoveReason.Carried && bytes[1] <= (byte)PetSide.Down
        && (bytes[2] == 0 || bytes[2] == 1 && bytes[0] == (byte)PetMoveReason.Typed
            || bytes[2] == 2 && bytes[0] == (byte)PetMoveReason.Asked)
            ? new((PetMoveReason)bytes[0], (PetSide)bytes[1], bytes[2] == 1, bytes[2] == 2) : null;
}

internal sealed class PetTyping(TimeProvider clock)
{
    internal static readonly TimeSpan QuietFor = TimeSpan.FromSeconds(3);
    private readonly Queue<long> _text = new(5);
    private long? _listeningSince, _lastKey, _lastText;
    internal bool Listening => _listeningSince.HasValue;

    internal void Listen(bool allowedAndRunning)
    {
        if (allowedAndRunning) _listeningSince ??= clock.GetTimestamp();
        else { _listeningSince = _lastKey = _lastText = null; _text.Clear(); }
    }

    internal void Press(bool text, bool routed)
    {
        if (!Listening || routed) return;
        _lastKey = clock.GetTimestamp();
        if (!text) return;
        if (_text.Count == 5) _text.Dequeue();
        _text.Enqueue(_lastKey.Value);
        _lastText = _lastKey;
    }

    internal bool Burst(bool routed) => Listening && !routed && _text.Count == 5
        && clock.GetElapsedTime(_text.Peek()) <= TimeSpan.FromSeconds(4);

    internal bool StillTyping(bool routed) => Burst(routed) && _lastText is { } stamp
        && clock.GetElapsedTime(stamp) <= TimeSpan.FromSeconds(1);

    internal bool Quiet() => Listening && (_lastKey ?? _listeningSince) is { } stamp
        && clock.GetElapsedTime(stamp) >= QuietFor;
}
