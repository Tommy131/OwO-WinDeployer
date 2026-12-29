using System.Windows;

namespace OwOWinDeployer.App.Services.Link.Input;

internal enum InputRole { Local, Sending, Receiving }
internal enum InputEffect { Send, Park, Place, Inject, Relinquish, LockLocal, Role, Lost, Blocked, CarriedOut, CarriedIn, CarryMoved, CarryDropped, CarryCancelled }
internal readonly record struct InputAction(InputEffect Effect, InputPacket Packet = default, Point Point = default);
internal readonly record struct InputShortcut(int Key, int Modifiers)
{
    public static InputShortcut Default => new(0x58, 3);
    public bool Valid => Key == 0 && Modifiers == 0 || InputPacket.IsScan(Key) && Key != 1
        && Modifier(Key) == 0 && Modifiers is >= 0 and <= 15
        && (Modifiers != 0 || Key is >= 0x3B and <= 0x44 or 0x57 or 0x58)
        && !(Key is 0x53 or 0x153 && (Modifiers & 3) == 3);

    public static int Modifier(int key) => key switch
    {
        0x1D or 0x11D => 1,
        0x38 or 0x138 => 2,
        0x2A or 0x36 => 4,
        0x15B or 0x15C => 8,
        _ => 0,
    };
}

internal sealed class InputState(TimeProvider clock, Action<InputAction> emit)
{
    private static readonly TimeSpan Heartbeat = TimeSpan.FromMilliseconds(250);
    // Wi-Fi can pause for a second or two, for example while it looks for other networks. That is no reason to let go.
    private static readonly TimeSpan Silence = TimeSpan.FromSeconds(3), EscapesWithin = TimeSpan.FromSeconds(1);
    private static readonly TimeSpan StallAfter = TimeSpan.FromMilliseconds(400);
    /// <summary>So far, in points and within a fifth of a second, a mouse has to move to take this computer back. A desk
    /// that shakes moves it less.</summary>
    internal const double Nudge = 8;
    private readonly HashSet<int> _physicalKeys = [], _detachedKeys = [], _remoteKeys = [];
    private int _physicalButtons, _detachedButtons, _remoteButtons, _escapes;
    private bool _ready, _winsTie, _carrying, _localCarry, _swallowLeft, _departedCarry;
    private bool _releasedCarry;
    private uint _lease, _nextLease;
    private long _heard, _sent, _escapeStarted, _began;
    private TimeSpan _slowest;
    private Point _home, _position, _park;
    /// <summary>Where the pointer really rests while parked. Windows may put it a pixel beside <see cref="_park"/>; measured
    /// from there, every event would carry that pixel along and the other pointer would creep away.</summary>
    private Point _rest;
    private InputScreen _parkScreen;
    private bool _parked;
    private long _jitterAt;
    private double _jitter;
    private InputEdge _entry;

    public InputRole Role { get; private set; }
    /// <summary>The other computer has not answered for a moment. Movement then waits here and goes out in one piece, instead
    /// of piling up on the way.</summary>
    public bool Stalled => Role == InputRole.Sending && clock.GetElapsedTime(_heard) >= StallAfter;
    /// <summary>Told why control ended, unless the user ended it on purpose. In Chinese, for the log.</summary>
    public Action<string>? Ended { get; set; }
    public bool MayCarry => Role == InputRole.Local && _physicalButtons == 2 && !_localCarry;
    public bool HasPhysicalHolds => _physicalKeys.Count != 0 || _detachedKeys.Count != 0 || _physicalButtons != 0 || _detachedButtons != 0;
    public void Reconcile(Func<int, bool> keyDown, Func<int, bool> buttonDown, int changingKey = 0)
    {
        if (Role != InputRole.Local) return;
        if (changingKey == 0) _physicalKeys.RemoveWhere(key => !keyDown(key));
        else _physicalKeys.RemoveWhere(key => key != changingKey && !keyDown(key));
        _detachedKeys.RemoveWhere(key => key != changingKey && !keyDown(key));
        for (var button = 1; button <= 5; button++)
        {
            var bit = 1 << button;
            if (((_physicalButtons | _detachedButtons) & bit) == 0 || buttonDown(button)) continue;
            // Windows was told that the button is up, or never heard of the press, so it cannot say when the pet is let go.
            if (button == 1 && _localCarry && _swallowLeft) continue;
            _physicalButtons &= ~bit;
            _detachedButtons &= ~bit;
            if (button == 1) { _swallowLeft = false; if (_localCarry) Stop(); }
        }
    }

    /// <param name="cursor">Where the pointer is now.</param>
    public void Parked(bool success, Point cursor)
    {
        _parked = Role == InputRole.Sending && success;
        _rest = cursor;
    }

    public void RefuseCarry() { if (_carrying || _localCarry) Stop(why: "宠物不能过去"); }
    public void CheckParking(Point cursor)
    {
        if (!_parked || Role != InputRole.Sending) return;
        if ((cursor - _park).LengthSquared <= 1) { _rest = cursor; return; }
        _parked = false;
        if (Desktop.Nearest(_park) != _park) Stop(why: "屏幕布局变了");
        else Effect(InputEffect.Park, _park);
    }
    public InputEdge Edge { get; set; }
    /// <summary>Whether the left button holds the pet on this computer. Asked at the screen edge.</summary>
    public Func<bool> PetHeld { get; set; } = () => false;
    public InputDesktop Desktop { get; set; } = new();
    public InputShortcut Shortcut { get; set; } = InputShortcut.Default;
    public bool AvoidFullScreen { get; set; } = true;

    public void Open(bool winsTie) { _ready = true; _winsTie = winsTie; }

    public void Seed(IEnumerable<int> keys, int buttons)
    {
        _physicalKeys.UnionWith(keys);
        _physicalButtons = buttons;
    }

    public void Close(bool lost)
    {
        var active = Role != InputRole.Local || _localCarry;
        Stop(notify: false, why: lost ? "两台电脑的连接断了" : "键鼠共享关闭或暂停");
        if (lost && active) Effect(InputEffect.Lost);
        _ready = false;
        _physicalKeys.Clear();
        _detachedKeys.Clear();
        _physicalButtons = 0;
        _detachedButtons = 0;
        _swallowLeft = false;
    }

    public void Interrupt(bool blocked = false, string why = "")
    {
        if (blocked && Role != InputRole.Local) Effect(InputEffect.Blocked);
        Stop(blocked: blocked, why: why);
    }

    public bool Move(Point previous, Point point, bool fullScreen, bool pet, bool blocked = false)
    {
        if (!_ready) return false;
        if (Role == InputRole.Receiving)
        {
            if (_jitter == 0 || clock.GetElapsedTime(_jitterAt) > TimeSpan.FromMilliseconds(200))
            {
                _jitter = 0;
                _jitterAt = clock.GetTimestamp();
            }
            var screen = Desktop.ScreenAt(previous);
            var delta = point - previous;
            _jitter += new Vector(delta.X / screen.ScaleX, delta.Y / screen.ScaleY).Length;
            if (_jitter >= Nudge) { Stop(why: "这台电脑自己的鼠标动了"); return false; }
            return true;
        }
        if (Role == InputRole.Sending)
        {
            if (!_parked) return true;
            var dx = Fixed((point.X - _rest.X) / _parkScreen.ScaleX);
            var dy = Fixed((point.Y - _rest.Y) / _parkScreen.ScaleY);
            if (dx != 0 || dy != 0) Send(InputKind.Move, dx, dy);
            return true;
        }
        var carrying = _physicalButtons == 2 && (pet || _localCarry);
        if (!blocked && (_physicalButtons == 0 || carrying) && !(AvoidFullScreen && fullScreen)
            && Desktop.TryCross(Edge, previous, point, out var fraction, retry: true))
        {
            Start(Desktop.AtEdge(Edge, fraction), fraction, carrying);
            return true;
        }
        if (_localCarry) Effect(InputEffect.CarryMoved, point);
        return false;
    }

    private static int Fixed(double value) => (int)Math.Clamp(Math.Round(value * 16),
        -InputPacket.MoveLimit, InputPacket.MoveLimit);

    public bool Button(int button, bool down, Point point)
    {
        if (!_ready || button is < 1 or > 5) return false;
        var bit = 1 << button;
        var wasDown = (_physicalButtons & bit) != 0;
        if (down) _physicalButtons |= bit;
        else _physicalButtons &= ~bit;
        if (Role == InputRole.Receiving) Stop(keepButton: down ? button : 0, why: "这台电脑按了鼠标键");
        if (button == 1 && down && _localCarry && _swallowLeft)
        {
            // The release was missed, for example on a secure screen. This press is a new one.
            _swallowLeft = _localCarry = false;
            _detachedButtons &= ~bit;
            Effect(InputEffect.CarryDropped, point);
            Send(InputKind.CarryEnd);
            return false;
        }
        if (button == 1 && !down && _swallowLeft)
        {
            _swallowLeft = false;
            if (Role == InputRole.Sending && _carrying)
            {
                Send(InputKind.Button, 1, 0);
                _carrying = false;
                _departedCarry = false;
                _releasedCarry = true;
            }
            if (_localCarry)
            {
                _localCarry = false;
                Effect(InputEffect.CarryDropped, point);
                Send(InputKind.CarryEnd);
            }
            _detachedButtons &= ~bit;
            return true;
        }
        if (!down && (_detachedButtons & bit) != 0)
        {
            _detachedButtons &= ~bit;
            return true;
        }
        if (Role != InputRole.Sending) return false;
        if (wasDown != down) Send(InputKind.Button, button, down ? 1 : 0);
        return true;
    }

    public bool Wheel(int delta, bool horizontal)
    {
        if (!_ready) return false;
        if (Role == InputRole.Receiving) Stop(why: "这台电脑滚了滚轮");
        if (Role != InputRole.Sending) return false;
        if (delta != 0) Send(InputKind.Wheel, delta, horizontal ? 1 : 0);
        return true;
    }

    public bool Key(int key, bool down, Point point, bool fullScreen, bool blocked = false, bool? lockKey = null)
    {
        if (!_ready || !InputPacket.IsScan(key)) return false;
        var fresh = down && _physicalKeys.Add(key);
        if (!down) _physicalKeys.Remove(key);
        var modifiers = Modifiers(_physicalKeys);
        var receiving = Role == InputRole.Receiving;
        if (receiving) Stop(keepKey: down ? key : 0, why: "这台电脑按了键盘");

        if (fresh && Secure(key, modifiers, lockKey))
        {
            if (Role != InputRole.Sending) return false;
            Stop();
            if (key is 0x53 or 0x153)
            {
                // The actual secure-attention key continues to Windows.
                _detachedKeys.Remove(key);
                return false;
            }
            Effect(InputEffect.LockLocal);
            return true;
        }

        if (fresh && key == 1 && (Role == InputRole.Sending || _localCarry))
        {
            if (_escapes == 0 || clock.GetElapsedTime(_escapeStarted) >= EscapesWithin)
            {
                _escapes = 0;
                _escapeStarted = clock.GetTimestamp();
            }
            if (++_escapes == 3)
            {
                Stop();
                _detachedKeys.Add(key);
                return true;
            }
        }

        if (!receiving && fresh && key == Shortcut.Key && modifiers == Shortcut.Modifiers)
        {
            if (Role == InputRole.Sending || _localCarry) Stop();
            else if (!blocked && _physicalButtons == 0 && !(AvoidFullScreen && fullScreen)) Start(point, InputPacket.EdgeUnits / 2, false, key);
            else return false;
            _detachedKeys.Add(key);
            return true;
        }

        if (_detachedKeys.Contains(key))
        {
            if (!down) _detachedKeys.Remove(key);
            return true;
        }
        if (Role != InputRole.Sending) return false;
        Send(InputKind.Key, key, down ? 1 : 0);
        return true;
    }

    private static int Modifiers(HashSet<int> keys)
    {
        var modifiers = 0;
        foreach (var key in keys) modifiers |= InputShortcut.Modifier(key);
        return modifiers;
    }

    private static bool Secure(int key, int modifiers, bool? lockKey)
        => (lockKey ?? key == 0x26) && (modifiers & 8) != 0 || key is 0x53 or 0x153 && (modifiers & 3) == 3;

    private void Start(Point point, int fraction, bool carry, int trigger = 0)
    {
        _home = Desktop.Nearest(point);
        _parkScreen = Desktop.ScreenAt(_home);
        var bounds = _parkScreen.Bounds;
        _park = new((int)(bounds.Left + bounds.Width / 2), (int)(bounds.Top + bounds.Height / 2));
        _nextLease = (_nextLease % 0x7FFFFFFF) + 1;
        _lease = _nextLease | (_winsTie ? 0u : 0x80000000u);
        _parked = false;
        _heard = _sent = _began = clock.GetTimestamp();
        _slowest = default;
        _escapes = 0;
        _carrying = carry;
        _releasedCarry = false;
        foreach (var key in _physicalKeys)
            if (key != trigger && _detachedKeys.Add(key)) Inject(InputKind.Key, key, 0);
        if (carry)
        {
            if (!_localCarry) Inject(InputKind.Button, 1, 0);
            _localCarry = false;
            _swallowLeft = true;
            _departedCarry = true;
            Effect(InputEffect.CarriedOut, packet: new(InputKind.Enter, A: fraction, B: (int)Edge));
        }
        SetRole(InputRole.Sending);
        Effect(InputEffect.Park, _park);
        Send(InputKind.Enter, fraction | (carry ? 65536 : 0), (int)Edge);
    }

    public void Receive(InputPacket packet, bool blocked, bool fullScreen = false, bool? lockKey = null)
    {
        if (!_ready) return;
        if (packet.Kind == InputKind.Enter)
        {
            Enter(packet, blocked);
            return;
        }
        if (packet.Lease != _lease) return;
        if (Role == InputRole.Local)
        {
            if (packet.Kind == InputKind.CarryEnd && _departedCarry)
            {
                _departedCarry = false;
                if (packet.A == 1) Effect(InputEffect.CarryCancelled);
            }
            return;
        }
        if (Role == InputRole.Sending)
        {
            switch (packet.Kind)
            {
                case InputKind.Reply:
                    Hear();
                    break;
                case InputKind.Return:
                    // The pet can also have been picked up over there.
                    var carrying = packet.A >= 0 && packet.Carrying;
                    var target = packet.A >= 0 ? Desktop.AtEdge(_entry, packet.Position) : _home;
                    Stop(notify: false, target: target, returnCarry: carrying, why: packet.A >= 0 ? "" : "另一台电脑那边有人动了键盘或鼠标");
                    if (carrying) _swallowLeft = (_physicalButtons & 2) != 0;
                    if (carrying && !_swallowLeft)
                    {
                        _localCarry = false;
                        Effect(InputEffect.CarryDropped, target);
                        Send(InputKind.CarryEnd);
                    }
                    break;
                case InputKind.Blocked:
                    Effect(InputEffect.Blocked, packet: packet);
                    Stop(notify: false, why: packet.A == 2 ? "另一台电脑正在被使用" : "另一台电脑的当前窗口不接受输入");
                    break;
            }
            return;
        }
        if (packet.Kind == InputKind.Leave) { Stop(notify: false); return; }
        if (blocked) { Stop(blocked: true, why: "当前窗口不接受输入"); return; }
        switch (packet.Kind)
        {
            case InputKind.Heartbeat:
                Hear();
                Send(InputKind.Reply);
                break;
            case InputKind.Move:
                MoveRemote(packet, fullScreen);
                break;
            case InputKind.Key:
                if (packet.B != 0)
                {
                    if (Secure(packet.A, Modifiers(_remoteKeys), lockKey)) { Stop(blocked: true, why: "系统保留的快捷键"); break; }
                    _remoteKeys.Add(packet.A);
                }
                else if (!_remoteKeys.Remove(packet.A)) break;
                Effect(InputEffect.Inject, packet: packet);
                break;
            case InputKind.Button:
                if (_carrying && packet.A == 1)
                {
                    if (packet is { A: 1, B: 0 })
                    {
                        _carrying = false;
                        Effect(InputEffect.CarryDropped, Desktop.Nearest(_position));
                    }
                    break;
                }
                var bit = 1 << packet.A;
                if (((_remoteButtons & bit) != 0) == (packet.B != 0)) break;
                _remoteButtons ^= bit;
                Effect(InputEffect.Inject, packet: packet);
                break;
            case InputKind.Wheel:
                Effect(InputEffect.Inject, packet: packet);
                break;
        }
    }

    private void Enter(InputPacket packet, bool blocked)
    {
        if (blocked || Role == InputRole.Receiving || Role == InputRole.Sending && _winsTie || _physicalButtons != 0
            || _physicalKeys.Count != 0 && Role == InputRole.Local || _localCarry)
        {
            Effect(InputEffect.Send, packet: new(InputKind.Blocked, packet.Lease, blocked ? 1 : 2));
            return;
        }
        var returning = _departedCarry && packet.Carrying;
        if (Role == InputRole.Local && packet.Carrying) _departedCarry = false;
        Stop();
        _lease = packet.Lease;
        _entry = InputDesktop.Opposite((InputEdge)packet.B);
        _position = Desktop.AtEdge(_entry, packet.Position);
        _heard = _began = clock.GetTimestamp();
        _slowest = default;
        _jitter = 0;
        _jitterAt = _heard;
        _carrying = packet.Carrying;
        SetRole(InputRole.Receiving);
        Effect(InputEffect.Place, _position);
        if (_carrying) Effect(InputEffect.CarriedIn, _position, new(default, A: returning ? 1 : 0));
        Send(InputKind.Reply);
    }

    private void MoveRemote(InputPacket packet, bool fullScreen)
    {
        var screen = Desktop.ScreenAt(_position);
        var next = _position + new Vector(packet.A * screen.ScaleX / 16, packet.B * screen.ScaleY / 16);
        var pick = _remoteButtons == 2 && !_carrying;
        if ((_remoteButtons == 0 || pick) && !(AvoidFullScreen && fullScreen)
            && Desktop.TryCross(_entry, _position, next, out var fraction, retry: pick) && (!pick || PetHeld()))
        {
            if (pick)
            {
                _remoteButtons = 0;
                Inject(InputKind.Button, 1, 0);
                _carrying = true;
            }
            if (_carrying) Effect(InputEffect.CarriedOut, packet: new(InputKind.Enter, A: fraction, B: (int)_entry));
            Stop(returnPosition: fraction | (_carrying ? 65536 : 0), returnCarry: _carrying);
            return;
        }
        _position = Desktop.InBounds(next);
        var point = Desktop.Nearest(_position);
        Effect(InputEffect.Place, point);
        if (_carrying) Effect(InputEffect.CarryMoved, point);
    }

    private void Hear()
    {
        if (clock.GetElapsedTime(_heard) is var gap && gap > _slowest) _slowest = gap;
        _heard = clock.GetTimestamp();
    }

    public void Tick()
    {
        if (Role == InputRole.Local) return;
        if (clock.GetElapsedTime(_heard) >= Silence)
        {
            Stop(why: $"{Silence.TotalSeconds:0} 秒没有收到另一台电脑的回应");
            Effect(InputEffect.Lost);
        }
        else if (Role == InputRole.Sending && clock.GetElapsedTime(_sent) >= Heartbeat)
        {
            Send(InputKind.Heartbeat);
            _sent = clock.GetTimestamp();
        }
    }

    private void Stop(bool notify = true, bool blocked = false, int returnPosition = -1, Point? target = null,
        bool returnCarry = false, int keepKey = 0, int keepButton = 0, string why = "")
    {
        var was = Role;
        if (was != InputRole.Local && why.Length != 0)
            Ended?.Invoke($"键鼠共享：{(was == InputRole.Sending ? "控制另一台电脑" : "被另一台电脑控制")}时中断，原因：{why}；"
                + $"持续 {clock.GetElapsedTime(_began).TotalSeconds:0} 秒，两次回应最多隔了 {_slowest.TotalMilliseconds:0} 毫秒");
        if (was == InputRole.Sending)
        {
            if (notify) Send(InputKind.Leave);
            _detachedKeys.UnionWith(_physicalKeys);
            _detachedButtons |= _physicalButtons;
            Effect(InputEffect.Place, Desktop.Nearest(target ?? _home));
        }
        else if (was == InputRole.Receiving)
        {
            foreach (var key in _remoteKeys) Release(InputKind.Key, key, keepKey);
            _remoteKeys.Clear();
            for (var button = 1; button <= 5; button++)
                if ((_remoteButtons & (1 << button)) != 0) Release(InputKind.Button, button, keepButton);
            _remoteButtons = 0;
            if (notify) Send(blocked ? InputKind.Blocked : InputKind.Return, blocked ? 1 : returnPosition);
        }
        if (returnCarry && was == InputRole.Sending)
        {
            _localCarry = true;
            _departedCarry = false;
            Effect(InputEffect.CarriedIn, target ?? _home, new(default, A: _carrying || _releasedCarry ? 1 : 0));
        }
        else if (returnCarry && was == InputRole.Receiving) _departedCarry = true;
        else if (!returnCarry && (_carrying || _localCarry || _departedCarry))
        {
            if (notify && _localCarry) Send(InputKind.CarryEnd, 1);
            Effect(InputEffect.CarryCancelled);
            _localCarry = _departedCarry = false;
        }
        _carrying = false;
        _releasedCarry = false;
        SetRole(InputRole.Local);
    }

    private void SetRole(InputRole role)
    {
        if (Role == role) return;
        if (role == InputRole.Sending) _entry = Edge;
        Role = role;
        Effect(InputEffect.Role, packet: new(default, A: (int)role));
    }

    private void Send(InputKind kind, int a = 0, int b = 0) => Effect(InputEffect.Send, packet: new(kind, _lease, a, b));
    private void Inject(InputKind kind, int a, int b) => Effect(InputEffect.Inject, packet: new(kind, _lease, a, b));
    private void Release(InputKind kind, int code, int kept)
        => Effect(code == kept ? InputEffect.Relinquish : InputEffect.Inject, packet: new(kind, _lease, code));
    private void Effect(InputEffect effect, Point point = default, InputPacket packet = default) => emit(new(effect, packet, point));
}
