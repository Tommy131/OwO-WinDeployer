using System.IO;
using System.Text.Json;
using System.Threading.Channels;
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
    internal bool Returning { get; private set; }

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
            case InputEffect.CarriedIn:
                Returning = action.Packet.A != 0;
                try { CarriedIn?.Invoke(action.Point); }
                finally { Returning = false; }
                break;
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

    /// <summary>Smooth scrolling in mouse software (Logi Options+ for example) replaces the wheel with injected events. While
    /// the pointer is on the other computer they go there too. On the receiving side they stay unknown: that software may
    /// just as well be smoothing the wheel this app injected.</summary>
    internal static bool WheelIsForPeer(nuint extra, bool sending) => sending && extra != Marker;
    private static volatile InputStatus _status = new(InputRole.Local, "", null);
    private static volatile int _routing;
    public static bool KeysGoToPeer => _routing == (int)InputRole.Sending;
    public static bool ControlledByPeer => _routing == (int)InputRole.Receiving;
    internal static void SetRouting(InputRole role) => _routing = (int)role;
    public static event Action? KeysGoToPeerChanged;
    public static event Action? ControlledByPeerChanged;
    public static InputCarry Carry { get; } = new();
    internal static event Action<int, bool>? PeerKey;

    /// <summary>Windows passes no keys to a keyboard hook while the same program also receives keyboard raw input, and
    /// the hooks of other programs get none either. So while the hook runs it is the only source of keys.</summary>
    internal static bool KeyHookRunning => _keyHook;
    private static volatile bool _keyHook;
    internal static event Action? KeyHookChanged;
    /// <summary>A key that stays on this computer: virtual key, scan code, released. Raised on the hook's thread.</summary>
    internal static event Action<int, int, bool>? HookKey;
    internal static void PublishHookKey(int virtualKey, int scan, bool released) => HookKey?.Invoke(virtualKey, scan, released);
    internal static void SetKeyHook(bool running)
    {
        if (_keyHook == running) return;
        _keyHook = running;
        KeyHookChanged?.Invoke();
    }

    internal static void PublishKey(int scan, bool down) => PeerKey?.Invoke(scan, down);

    internal static void Publish(InputStatus status)
    {
        var old = _status;
        _status = status;
        if ((old.Role == InputRole.Sending) != (status.Role == InputRole.Sending)) KeysGoToPeerChanged?.Invoke();
        if ((old.Role == InputRole.Receiving) != (status.Role == InputRole.Receiving)) ControlledByPeerChanged?.Invoke();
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
    bool KeyDown(int scan);
    bool ButtonDown(int button);
    bool StartMoveTimer(Action tick) => false;
    void StopMoveTimer() { }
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
    private readonly Channel<(LinkDevice Peer, byte[] Bytes)> _outgoing =
        Channel.CreateBounded<(LinkDevice, byte[])>(new BoundedChannelOptions(256) { SingleReader = true, SingleWriter = true });
    private LinkDevice? _peer;
    private Task _save = Task.CompletedTask;
    private volatile InputPreferences _preferences;
    private volatile InputStatus _status = new(InputRole.Local, "", null);
    private bool _ready, _suspended, _disposed, _drainQueued, _failed, _wasBlocked;
    private uint _sent, _received;
    private InputPacket _move, _wheel, _tilt;
    private long _lastMove;
    private int _tickPending;
    private int _incoming;
    private bool _recording;
    private Point _lastLocal;
    private long _lastReconcile;
    private volatile int _edge;
    private volatile LinkDevice? _activePeer;
    private readonly bool _shared;

    public InputController(DeviceHub hub, IInputPlatform platform, TimeProvider clock, string root,
        Action<Action> ui, InputCarry carry, bool shared = false)
    {
        _hub = hub;
        _platform = platform;
        _clock = clock;
        _carry = carry;
        _shared = shared;
        _ui = ui;
        _file = Path.Combine(root, "devices-input.json");
        _preferences = InputPreferences.Load(_file, clock.GetUtcNow());
        _state = new(clock, Enqueue) { PetHeld = carry.IsCarrying, Ended = text => ui(() => Log?.Invoke(text)) };
        _timer = clock.CreateTimer(_ => QueueTick(), null, Timeout.InfiniteTimeSpan, Timeout.InfiniteTimeSpan);
        _ = Task.Run(WriteInputAsync);
        _hub.Opened += Opened;
        _hub.Closed += Closed;
        _hub.Received += Received;
        if (hub.Devices.FirstOrDefault(p => p.Active.Contains(InputShare.Feature)) is { } peer) Opened(peer, InputShare.Feature);
    }

    /// <summary>Gets a line whenever control ends by itself.</summary>
    internal Action<string>? Log { get; set; }
    public InputPreferences Preferences => _preferences;
    public InputStatus Status => _status;
    private bool Permitted => _peer?.InputPermission.IsCancellationRequested == false;
    internal InputEdge? ActiveEdge => _activePeer is { } peer && !peer.InputPermission.IsCancellationRequested
        ? (InputEdge)_edge : null;
    public event Action? Changed;
    public event Action<InputStatus>? StatusChanged;

    internal void CancelCarry() => _platform.Post(() => { _state.RefuseCarry(); Drain(); });

    public void RecordShortcut(bool recording) => _platform.Post(() =>
    {
        _recording = recording;
        ApplyPreferences();
        if (recording) { _state.Interrupt(why: "正在设置快捷键"); Drain(); }
    });

    /// <summary>Some input got past the hooks, for example a touch on the screen, or Windows removed them. New hooks are
    /// enough, unless something is held down on this keyboard or mouse: then its release may be what was missed.</summary>
    internal bool OutlivesMissedInput => _state.Role == InputRole.Receiving || _state.Role == InputRole.Sending && !_state.HasPhysicalHolds;

    public void SourceInterrupted(string why = "按着键时漏掉了键盘或鼠标的输入") => _platform.Post(() =>
    {
        if (_disposed) return;
        var active = _state.Role != InputRole.Local;
        _state.Interrupt(why: why);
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
            _activePeer = peer;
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
            _activePeer = null;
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
                if (_ready) { _state.Interrupt(why: "中间漏收了数据"); Drain(); }
                _received = sequence;
                return;
            }
            _received = sequence;
            if (packet.Kind == InputKind.Layout) ReadLayout(peer, packet);
            else if (!_ready && packet.Kind == InputKind.Enter)
                Send(new(InputKind.Blocked, packet.Lease, 1));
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
        // Keep writes ordered without blocking the thread that services Windows hooks.
        _save = _save.ContinueWith(_ =>
        {
            try { LinkState.Write(_file, JsonSerializer.SerializeToUtf8Bytes(preferences)); }
            catch (Exception ex) when (ex is IOException or UnauthorizedAccessException)
            {
                _platform.Post(() => { if (!_disposed) SetStatus(message: "devices.saveFailed"); });
            }
        }, TaskScheduler.Default);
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
        _edge = (int)_state.Edge;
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
            _state.Interrupt(blocked: true, why: "电脑锁屏或睡眠");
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
        var blocked = _platform.Blocked || _recording;
        if (_state.Role == InputRole.Sending)
        {
            _state.CheckParking(_platform.Cursor);
            if (_state.Role != InputRole.Sending) return false;
        }
        var edge = _state.Role == InputRole.Local && !blocked
            && _state.Desktop.TryCross(_state.Edge, _lastLocal, point, out _, retry: true);
        if (edge) Reconcile();
        var suppress = _state.Move(_lastLocal, point, _platform.FullScreen,
            edge && _state.MayCarry && _carry.IsCarrying(), blocked);
        _lastLocal = _state.Desktop.Nearest(point);
        return suppress;
    }

    public bool Key(int key, bool down, bool? lockKey = null)
    {
        if (!Permitted) return false;
        if (down && key == _state.Shortcut.Key && _state.Role == InputRole.Local) Reconcile(key);
        return _state.Key(key, down, _lastLocal, _platform.FullScreen, _platform.Blocked || _recording, lockKey);
    }

    internal bool SuppressAltGrControl => Permitted && _state.Role == InputRole.Sending;
    public bool Button(int button, bool down, Point point) => Permitted && _state.Button(button, down, point);
    public bool Wheel(int delta, bool horizontal) => Permitted && _state.Wheel(delta, horizontal);
    internal bool Sending => _state.Role == InputRole.Sending;

    private void Enqueue(InputAction action)
    {
        if (_shared && action.Effect == InputEffect.Role) InputShare.SetRouting((InputRole)action.Packet.A);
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
        if (_state.Role == InputRole.Sending) _state.CheckParking(_platform.Cursor);
        if (_state.Role == InputRole.Local && _state.HasPhysicalHolds
            && _clock.GetElapsedTime(_lastReconcile) >= TimeSpan.FromSeconds(2)) Reconcile();
        if (!_wasBlocked && blocked && _state.Role != InputRole.Local) _state.Interrupt(blocked: true, why: "当前窗口不接受输入");
        _wasBlocked = blocked;
        _state.Tick();
        Drain();
        if (MayFlush) FlushMove();
    }

    private bool MayFlush => _clock.GetElapsedTime(_lastMove) >= MoveInterval && !_state.Stalled;

    private void Reconcile(int changingKey = 0)
    {
        _lastReconcile = _clock.GetTimestamp();
        _state.Reconcile(_platform.KeyDown, _platform.ButtonDown, changingKey);
    }

    private void QueueTick()
    {
        if (Interlocked.Exchange(ref _tickPending, 1) != 0) return;
        _platform.Post(() => { Interlocked.Exchange(ref _tickPending, 0); Tick(); });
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
                case InputEffect.Send when packet.Kind == InputKind.Wheel:
                    if (!_failed) MergeWheel(packet);
                    break;
                case InputEffect.Send:
                    if (packet.Kind is InputKind.Leave or InputKind.Return or InputKind.Blocked) _move = _wheel = _tilt = default;
                    else FlushMove();
                    if (!_failed && (!injectionFailed || packet.Kind != InputKind.Enter)) Send(packet);
                    break;
                case InputEffect.Park:
                    var parked = _platform.Park(action.Point);
                    var rest = _platform.Cursor;
                    parked &= (rest - action.Point).LengthSquared <= 1;
                    _state.Parked(parked, rest);
                    injectionFailed |= !parked;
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
                    _platform.StopMoveTimer();
                    var interval = role == InputRole.Sending && !_platform.StartMoveTimer(QueueTick) ? MoveInterval : IdleInterval;
                    if (_ready) _timer.Change(interval, interval);
                    SetStatus(role, role == InputRole.Local ? _status.Message : null);
                    break;
                case InputEffect.Lost: SetStatus(message: "input.lost"); break;
                case InputEffect.Blocked: SetStatus(message: packet.A == 2 ? "input.busy" : "input.blocked"); break;
                default: _ui(() => _carry.Notify(action)); break;
            }
        }
        if (!injectionFailed && MayFlush) FlushMove();
        if (injectionFailed && _state.Role != InputRole.Local)
        {
            _state.Interrupt(blocked: true, why: "Windows 没有接受输入");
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

    // Fine wheels report hundreds of small steps a second. Like movement, they travel together.
    private void MergeWheel(InputPacket packet)
    {
        ref var waiting = ref packet.B == 0 ? ref _wheel : ref _tilt;
        var total = waiting.A + packet.A;
        if (total is < short.MinValue or > short.MaxValue) { FlushMove(); total = packet.A; }
        waiting = packet with { A = total };
    }

    private void FlushMove()
    {
        if (_move.Kind == default && _wheel.Kind == default && _tilt.Kind == default) return;
        var (move, wheel, tilt) = (_move, _wheel, _tilt);
        _move = _wheel = _tilt = default;
        _lastMove = _clock.GetTimestamp();
        if (_failed) return;
        if (move.A != 0 || move.B != 0) Send(move);
        if (wheel.A != 0) Send(wheel);
        if (tilt.A != 0) Send(tilt);
    }

    private void Send(InputPacket packet)
    {
        if (_peer is { } peer && !peer.InputPermission.IsCancellationRequested
            && !_outgoing.Writer.TryWrite((peer, packet.Encode(++_sent)))) _failed = true;
    }

    private async Task WriteInputAsync()
    {
        await foreach (var (peer, bytes) in _outgoing.Reader.ReadAllAsync())
        {
            if (peer.InputPermission.IsCancellationRequested || _hub.TrySendInput(peer.Fingerprint, bytes, peer.InputPermission)) continue;
            _platform.Post(() =>
            {
                if (_disposed || _peer?.InputPermission != peer.InputPermission || !Permitted) return;
                _failed = true;
                Stop(lost: true);
            });
        }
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
        _platform.StopMoveTimer();
        _timer.Change(Timeout.InfiniteTimeSpan, Timeout.InfiniteTimeSpan);
        _move = _wheel = _tilt = default;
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
        _outgoing.Writer.TryComplete();
        _save.GetAwaiter().GetResult();
        _platform.Dispose();
    }
}
