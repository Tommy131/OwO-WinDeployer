using System.IO;
using System.Text.Json;
using System.Windows;

namespace OwOWinDeployer.App.Services.Link.Input;

public sealed class InputCarry
{
    // The provider runs on the input thread. The events run on the app dispatcher.
    public Func<bool>? IsCarryingPet { get; set; }
    public event Action<InputEdge, double>? CarriedOut;
    public event Action<Point>? CarriedIn;
    public event Action<Point>? CarryMoved;
    public event Action<Point>? CarryDropped;
    public event Action? CarryCancelled;

    internal bool IsCarrying()
    {
        try { return IsCarryingPet?.Invoke() == true; }
        catch (Exception) { return false; }
    }

    internal void Notify(InputAction action)
    {
        switch (action.Effect)
        {
            case InputEffect.CarriedOut:
                CarriedOut?.Invoke((InputEdge)action.Packet.B, action.Packet.Position / (double)InputPacket.EdgeUnits);
                break;
            case InputEffect.CarriedIn: CarriedIn?.Invoke(action.Point); break;
            case InputEffect.CarryMoved: CarryMoved?.Invoke(action.Point); break;
            case InputEffect.CarryDropped: CarryDropped?.Invoke(action.Point); break;
            case InputEffect.CarryCancelled: CarryCancelled?.Invoke(); break;
        }
    }
}

public static class InputShare
{
    internal const string Feature = "input";
    internal const uint Marker = 0x4F574F49;
    internal static bool IsPhysical(nuint extra, uint flags, uint injectedFlag)
        => extra != Marker && (flags & injectedFlag) == 0;
    private static volatile InputStatus _status = new(InputRole.Local, "", null);
    public static bool KeysGoToPeer => _status.Role == InputRole.Sending;
    public static bool ControlledByPeer => _status.Role == InputRole.Receiving;
    public static event Action? KeysGoToPeerChanged;
    public static event Action? ControlledByPeerChanged;
    public static InputCarry Carry { get; } = new();
    internal static event Action<int, bool>? PeerKey;
    internal static void PublishKey(int scan, bool down) => PeerKey?.Invoke(scan, down);

    internal static void Publish(InputStatus status)
    {
        var old = _status;
        _status = status;
        if ((old.Role == InputRole.Sending) != KeysGoToPeer) KeysGoToPeerChanged?.Invoke();
        if ((old.Role == InputRole.Receiving) != ControlledByPeer) ControlledByPeerChanged?.Invoke();
    }
}

internal sealed record InputStatus(InputRole Role, string Peer, string? Message);
internal sealed record InputPreferences(InputShortcut Shortcut, bool AvoidFullScreen = true, string Peer = "",
    InputEdge Edge = InputEdge.Right, long Revision = 0, bool PeerAuthored = false)
{
    public static InputPreferences Default => new(InputShortcut.Default);
    public static bool ValidRevision(long revision, DateTimeOffset now)
        => revision > 0 && revision <= now.ToUnixTimeMilliseconds() + 86_400_000;

    public static InputPreferences Load(string file, DateTimeOffset now)
    {
        try
        {
            using var stream = File.OpenRead(file);
            if (stream.Length <= 2048 && JsonSerializer.Deserialize<InputPreferences>(stream) is { } settings
                && settings.Shortcut.Valid && Enum.IsDefined(settings.Edge) && settings.Peer is not null
                && (settings.Peer == "" && settings.Revision == 0
                    || LinkIdentity.ValidFingerprint(settings.Peer) && ValidRevision(settings.Revision, now))) return settings;
        }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException or JsonException) { }
        return Default;
    }
}

internal interface IInputPlatform : IDisposable
{
    void Post(Action action);
    void Run(Action action);
    bool Start(InputController controller);
    void Stop();
    InputDesktop Desktop { get; }
    bool Blocked { get; }
    bool FullScreen { get; }
    Point Cursor { get; }
    bool Park(Point point);
    bool Place(Point point);
    bool Inject(InputPacket packet, bool receiving);
    void Relinquish(InputPacket packet);
    bool IsLockKey(int scan);
    void Lock();
    void Unpark();
}

internal sealed class InputController : IDisposable
{
    private static readonly TimeSpan MoveInterval = TimeSpan.FromMilliseconds(4);
    private static readonly TimeSpan IdleInterval = TimeSpan.FromMilliseconds(50);
    private readonly DeviceHub _hub;
    private readonly IInputPlatform _platform;
    private readonly TimeProvider _clock;
    private readonly InputState _state;
    private readonly InputCarry _carry;
    private readonly Action<Action> _ui;
    private readonly string _file;
    private readonly Queue<InputAction> _effects = new();
    private readonly ITimer _timer;
    private LinkDevice? _peer;
    private volatile InputPreferences _preferences;
    private volatile InputStatus _status = new(InputRole.Local, "", null);
    private bool _ready, _suspended, _disposed, _drainQueued, _failed, _wasBlocked;
    private uint _sent, _received;
    private InputPacket _move;
    private long _lastMove;
    private int _tickPending;
    private int _incoming;
    private bool _recording;
    private Point _lastLocal;

    public InputController(DeviceHub hub, IInputPlatform platform, TimeProvider clock, string root,
        Action<Action> ui, InputCarry carry)
    {
        _hub = hub;
        _platform = platform;
        _clock = clock;
        _carry = carry;
        _ui = ui;
        _file = Path.Combine(root, "devices-input.json");
        _preferences = InputPreferences.Load(_file, clock.GetUtcNow());
        _state = new(clock, Enqueue);
        _timer = clock.CreateTimer(_ =>
        {
            if (Interlocked.Exchange(ref _tickPending, 1) != 0) return;
            _platform.Post(() =>
            {
                Interlocked.Exchange(ref _tickPending, 0);
                Tick();
            });
        }, null, Timeout.InfiniteTimeSpan, Timeout.InfiniteTimeSpan);
        _hub.Opened += Opened;
        _hub.Closed += Closed;
        _hub.Received += Received;
        if (hub.Devices.FirstOrDefault(p => p.Active.Contains(InputShare.Feature)) is { } peer) Opened(peer, InputShare.Feature);
    }

    public InputPreferences Preferences => _preferences;
    public InputStatus Status => _status;
    private bool Permitted => _peer?.InputPermission.IsCancellationRequested == false;
    public event Action? Changed;
    public event Action<InputStatus>? StatusChanged;

    public void RecordShortcut(bool recording) => _platform.Post(() =>
    {
        _recording = recording;
        ApplyPreferences();
        if (recording) { _state.Interrupt(); Drain(); }
    });

    public void SourceInterrupted() => _platform.Post(() =>
    {
        if (_disposed) return;
        var active = _state.Role != InputRole.Local;
        _state.Interrupt();
        Drain();
        Stop(lost: false);
        if (active) SetStatus(message: "input.lost");
        Start();
    });

    private void Opened(LinkDevice peer, string feature)
    {
        if (feature != InputShare.Feature) return;
        _platform.Post(() =>
        {
            if (_disposed || peer.InputPermission.IsCancellationRequested) return;
            _peer = peer;
            _sent = _received = 0;
            _failed = false;
            ApplyPreferences();
            Start();
            SendLayout();
        });
    }

    private void Closed(LinkDevice peer, string feature)
    {
        if (feature != InputShare.Feature) return;
        _platform.Post(() =>
        {
            if (_disposed) return;
            Stop(lost: !peer.Online);
            _peer = null;
        });
    }

    private void Received(LinkDevice peer, string feature, byte[] bytes)
    {
        if (feature != InputShare.Feature || !InputPacket.TryDecode(bytes, out var sequence, out var packet)) return;
        if (Interlocked.Increment(ref _incoming) > 256)
        {
            Interlocked.Decrement(ref _incoming);
            return;
        }
        _platform.Post(() =>
        {
            Interlocked.Decrement(ref _incoming);
            if (_disposed || _peer is not { } current || current.Fingerprint != peer.Fingerprint || sequence <= _received
                || current.InputPermission != peer.InputPermission || peer.InputPermission.IsCancellationRequested) return;
            if (_received != 0 && sequence != _received + 1)
            {
                if (_ready) { _state.Interrupt(); Drain(); }
                _received = sequence;
                return;
            }
            _received = sequence;
            if (packet.Kind == InputKind.Layout) ReadLayout(peer, packet);
            else if (_ready)
            {
                _state.Receive(packet, _platform.Blocked, _platform.FullScreen,
                    packet.Kind == InputKind.Key && _platform.IsLockKey(packet.A));
                Drain();
            }
        });
    }

    public void SetEdge(string fingerprint, InputEdge edge)
    {
        if (!Enum.IsDefined(edge) || !LinkIdentity.ValidFingerprint(fingerprint)) return;
        _platform.Post(() =>
        {
            var old = Preferences;
            var now = _clock.GetUtcNow().ToUnixTimeMilliseconds();
            var revision = old.Peer == fingerprint ? Math.Max(now, old.Revision + 1) : now;
            if (Save(old with { Edge = edge, Peer = fingerprint, Revision = revision, PeerAuthored = false }))
                SendLayout();
        });
    }

    public void SetFullScreen(bool avoid) => _platform.Post(() => Save(Preferences with { AvoidFullScreen = avoid }));
    public void SetShortcut(InputShortcut shortcut)
    {
        if (shortcut.Valid) _platform.Post(() => Save(Preferences with { Shortcut = shortcut }));
    }

    private bool Save(InputPreferences preferences)
    {
        if (_disposed) return false;
        try { LinkState.Write(_file, JsonSerializer.SerializeToUtf8Bytes(preferences)); }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException)
        {
            SetStatus(message: "devices.saveFailed");
            return false;
        }
        _preferences = preferences;
        ApplyPreferences();
        _ui(() => Changed?.Invoke());
        return true;
    }

    private void ApplyPreferences()
    {
        _state.Edge = Preferences.Peer == _peer?.Fingerprint ? Preferences.Edge
            : _peer == null || string.CompareOrdinal(_hub.Fingerprint, _peer.Fingerprint) < 0 ? InputEdge.Right : InputEdge.Left;
        _state.Shortcut = _recording ? default : Preferences.Shortcut;
        _state.AvoidFullScreen = Preferences.AvoidFullScreen;
    }

    private void ReadLayout(LinkDevice peer, InputPacket packet)
    {
        if (!InputPreferences.ValidRevision(packet.Revision, _clock.GetUtcNow())) return;
        var old = Preferences;
        if (old.Peer == peer.Fingerprint && (packet.Revision < old.Revision || packet.Revision == old.Revision
            && (old.PeerAuthored || string.CompareOrdinal(_hub.Fingerprint, peer.Fingerprint) < 0))) return;
        Save(old with
        {
            Peer = peer.Fingerprint, Edge = InputDesktop.Opposite((InputEdge)packet.A),
            Revision = packet.Revision, PeerAuthored = true,
        });
    }

    private void SendLayout()
    {
        var preferences = Preferences;
        if (_peer?.Fingerprint == preferences.Peer && preferences.Revision > 0 && !preferences.PeerAuthored)
        {
            FlushMove();
            Send(new(InputKind.Layout, A: (int)preferences.Edge, Revision: preferences.Revision));
        }
    }

    public void Suspend(bool value) => _platform.Post(() =>
    {
        if (_disposed) return;
        _suspended = value;
        if (value)
        {
            _state.Interrupt(blocked: true);
            Drain();
            Stop(lost: false);
        }
        else Start();
    });

    private void Start()
    {
        if (_disposed || _ready || _peer == null || _peer.InputPermission.IsCancellationRequested || _suspended || _failed) return;
        _ready = _platform.Start(this);
        if (!_ready)
        {
            SetStatus(message: "input.unavailable");
            _timer.Change(TimeSpan.FromSeconds(1), TimeSpan.FromSeconds(1));
            return;
        }
        _state.Desktop = _platform.Desktop;
        _lastLocal = _platform.Cursor;
        _state.Open(string.CompareOrdinal(_hub.Fingerprint, _peer.Fingerprint) < 0);
        _timer.Change(IdleInterval, IdleInterval);
        if (_status.Message == "input.unavailable") SetStatus();
    }

    public void Seed(IEnumerable<int> keys, int buttons) => _state.Seed(keys, buttons);

    public bool MouseMove(Point point)
    {
        if (!Permitted) return false;
        var suppress = _state.Move(_lastLocal, point, _platform.FullScreen, _state.MayCarry && _carry.IsCarrying(),
            _platform.Blocked || _recording);
        _lastLocal = point;
        return suppress;
    }

    public bool Key(int key, bool down, bool? lockKey = null)
        => Permitted && _state.Key(key, down, _lastLocal, _platform.FullScreen, _platform.Blocked || _recording, lockKey);
    public bool Button(int button, bool down, Point point) => Permitted && _state.Button(button, down, point);
    public bool Wheel(int delta, bool horizontal) => Permitted && _state.Wheel(delta, horizontal);

    private void Enqueue(InputAction action)
    {
        _effects.Enqueue(action);
        if (_drainQueued) return;
        _drainQueued = true;
        _platform.Post(Drain);
    }

    private void Tick()
    {
        if (_disposed) return;
        if (!_ready) { Start(); return; }
        var blocked = _platform.Blocked;
        _state.Desktop = _platform.Desktop;
        if (!_wasBlocked && blocked && _state.Role != InputRole.Local) _state.Interrupt(blocked: true);
        _wasBlocked = blocked;
        _state.Tick();
        Drain();
        if (_clock.GetElapsedTime(_lastMove) >= MoveInterval) FlushMove();
    }

    private void Drain()
    {
        _drainQueued = false;
        var injectionFailed = false;
        while (_effects.TryDequeue(out var action))
        {
            var packet = action.Packet;
            switch (action.Effect)
            {
                case InputEffect.Send when packet.Kind == InputKind.Move:
                    if (!_failed) MergeMove(packet);
                    break;
                case InputEffect.Send:
                    if (packet.Kind is InputKind.Leave or InputKind.Return or InputKind.Blocked) _move = default;
                    else FlushMove();
                    if (!_failed && (!injectionFailed || packet.Kind != InputKind.Enter)) Send(packet);
                    break;
                case InputEffect.Park:
                    injectionFailed |= !_platform.Park(action.Point);
                    break;
                case InputEffect.Place:
                    if (_status.Role == InputRole.Receiving && !Permitted) break;
                    injectionFailed |= !_platform.Place(action.Point);
                    _lastLocal = action.Point;
                    break;
                case InputEffect.Inject:
                    var receiving = _status.Role == InputRole.Receiving;
                    if (receiving && !Permitted && (packet.Kind == InputKind.Wheel || packet.B != 0)) break;
                    var injected = _platform.Inject(packet, receiving);
                    injectionFailed |= !injected;
                    if (receiving && packet.Kind == InputKind.Key && (injected || packet.B == 0))
                        _ui(() => InputShare.PublishKey(packet.A, packet.B != 0));
                    break;
                case InputEffect.Relinquish:
                    _platform.Relinquish(packet);
                    if (packet.Kind == InputKind.Key) _ui(() => InputShare.PublishKey(packet.A, false));
                    break;
                case InputEffect.LockLocal: _platform.Lock(); break;
                case InputEffect.Role:
                    var role = (InputRole)packet.A;
                    if (role != InputRole.Sending) _platform.Unpark();
                    var interval = role == InputRole.Local ? IdleInterval : MoveInterval;
                    if (_ready) _timer.Change(interval, interval);
                    SetStatus(role, role == InputRole.Local ? _status.Message : null);
                    break;
                case InputEffect.Lost: SetStatus(message: "input.lost"); break;
                case InputEffect.Blocked: SetStatus(message: "input.blocked"); break;
                default: _ui(() => _carry.Notify(action)); break;
            }
        }
        if (injectionFailed && _state.Role != InputRole.Local)
        {
            _state.Interrupt(blocked: true);
            Drain();
        }
        if (_failed && _ready) Stop(lost: true);
    }

    private void MergeMove(InputPacket packet)
    {
        _move = packet with
        {
            A = Math.Clamp(_move.A + packet.A, -InputPacket.MoveLimit, InputPacket.MoveLimit),
            B = Math.Clamp(_move.B + packet.B, -InputPacket.MoveLimit, InputPacket.MoveLimit),
        };
    }

    private void FlushMove()
    {
        if (_move.Kind != InputKind.Move) return;
        var move = _move;
        _move = default;
        _lastMove = _clock.GetTimestamp();
        if (!_failed && (move.A != 0 || move.B != 0)) Send(move);
    }

    private void Send(InputPacket packet)
    {
        if (_peer is { } peer && !_hub.TrySendInput(peer.Fingerprint, packet.Encode(++_sent))) _failed = true;
    }

    private void SetStatus(InputRole? role = null, string? message = null)
    {
        var value = new InputStatus(role ?? _status.Role, _peer?.Name ?? "", message);
        if (value == _status) return;
        _status = value;
        _ui(() => { StatusChanged?.Invoke(value); Changed?.Invoke(); });
    }

    private void Stop(bool lost)
    {
        var ready = _ready;
        _ready = false;
        _timer.Change(Timeout.InfiniteTimeSpan, Timeout.InfiniteTimeSpan);
        _move = default;
        _state.Close(lost);
        Drain();
        if (ready) _platform.Stop();
    }

    public void Dispose()
    {
        _hub.Opened -= Opened;
        _hub.Closed -= Closed;
        _hub.Received -= Received;
        _platform.Run(() =>
        {
            _disposed = true;
            _state.Interrupt();
            Drain();
            Stop(lost: false);
        });
        _timer.Dispose();
        _platform.Dispose();
    }
}
