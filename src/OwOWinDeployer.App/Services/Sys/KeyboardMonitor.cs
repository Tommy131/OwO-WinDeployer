using OwOWinDeployer.App.Services.Link.Typing;
using System.Runtime.InteropServices;
using System.Windows.Interop;
using System.Windows.Threading;
using OwOWinDeployer.App.Services.Link.Input;

namespace OwOWinDeployer.App.Services.Sys;

/// <summary>Coarse areas of the keyboard. Few on purpose, and <see cref="KeyLayout.PlaceOf"/> narrows them down only a
/// little for keys that write text: more would let an onlooker guess what is being typed from the places that light
/// up.</summary>
public enum KeyZone { Left, Middle, Right, Space }

/// <summary>One key press. <paramref name="Press"/> is a running number that says which release belongs to it.
/// <paramref name="IsText"/> tells keys that write something from shortcuts and control keys, for measuring the typing
/// speed. <paramref name="Label"/> is null unless labels were asked for. <paramref name="Spot"/> is the same number when
/// the same key is pressed again within a few seconds, and says nothing about which key it is; 0 is unknown.
/// <paramref name="Place"/> narrows the area down, see <see cref="KeyLayout.PlaceOf"/>.</summary>
public readonly record struct KeyTap(KeyZone Zone, int Press, string? Label, bool IsText = false, int Spot = 0, KeyPlace? Place = null);

/// <summary>A block of caps on the small keyboard of the pet, as the user sees a keyboard: row 0 is the one with the
/// space bar, row 3 the top one; column 0 is on the left, 8 on the right.</summary>
public readonly record struct KeyPlace(int FromRow, int ToRow, int FromColumn, int ToColumn)
{
    public static KeyPlace Cap(int row, int column) => new(row, row, column, column);
    public bool Contains(int row, int column) => row >= FromRow && row <= ToRow && column >= FromColumn && column <= ToColumn;

    /// <summary>All that is known from the area alone.</summary>
    public static KeyPlace Of(KeyZone zone) => zone switch
    {
        KeyZone.Space => new(0, 0, 3, 5), KeyZone.Left => new(1, 3, 0, 2), KeyZone.Middle => new(1, 3, 3, 5), _ => new(1, 3, 6, 8),
    };
}

/// <summary>Numbers for the keys in use, so that pressing one again can be shown in the same place. The numbers just
/// count up, and a key that rests is forgotten: with a lasting number for every key, somebody watching long enough
/// could work out what is being typed.</summary>
public sealed class KeySpots
{
    public const int ForgetAfterMs = 3000;
    private readonly Dictionary<int, (int Spot, long UsedAt)> _spots = new();
    private int _last;

    /// <summary>The number of a key that is pressed, or let go, at this time.</summary>
    public int Use(int key, long now)
    {
        foreach (var old in _spots.Where(s => now - s.Value.UsedAt > ForgetAfterMs).Select(s => s.Key).ToList()) _spots.Remove(old);
        var spot = _spots.TryGetValue(key, out var known) ? known.Spot : ++_last;
        _spots[key] = (spot, now);
        return spot;
    }

    public int Count => _spots.Count;
    public void Clear() => _spots.Clear();
}

public readonly record struct LockKeys(bool Caps, bool Num, bool Scroll);

/// <summary>Notices key presses in every program, for the keyboard widget. It uses Raw Input rather than a
/// keyboard hook: it cannot delay, change or block what the user types. Only while keyboard and mouse sharing runs do
/// the keys come from its hook, see <see cref="InputShare.KeyHookRunning"/>.
///
/// Privacy: a press is turned into a rough <see cref="KeyPlace"/> (exact only for keys that write nothing) and forgotten three seconds after its release at
/// the latest (<see cref="KeySpots"/>). Which key it was leaves this class only while <see cref="IncludeLabels"/> is on, and is never stored, logged or sent anywhere.
/// Keep it that way.</summary>
public sealed class KeyboardMonitor : IDisposable
{
    internal static KeyboardMonitor Widget { get; } = new();
    /// <summary>A key went down, repeats left out; true if it writes text.</summary>
    internal event Action<bool>? KeyDown;
    public event Action<KeyTap>? Tapped;
    /// <summary>What kind of key went down, repeats included. Never which one.</summary>
    internal event Action<TypingKey>? Pressed;
    private static readonly HashSet<KeyboardMonitor> Listeners = [];
    private static KeyboardMonitor? _receiver;
    public event Action<LockKeys>? LocksChanged;

    /// <summary>A key went up; the number is the <see cref="KeyTap.Press"/> of its press.</summary>
    public event Action<int>? Released;

    private readonly DispatcherTimer _lockPoll, _releaseCheck;
    /// <summary>The keys held right now, with the time they went down. Needed to skip repeats and find modifiers.</summary>
    private readonly Dictionary<int, (long Since, int Press)> _held = new();
    private readonly KeySpots _spots = new();
    private HwndSource? _sink;
    private int _presses;
    private bool _altGr, _fromHook;

    public KeyboardMonitor()
    {
        // Lock keys can also change without a key press here, e.g. from a remote desktop session.
        _lockPoll = new DispatcherTimer { Interval = TimeSpan.FromSeconds(1) };
        _lockPoll.Tick += (_, _) => { ReadLocks(); };
        // A release is missed when a window running as administrator comes to the front while the key is held.
        _releaseCheck = new DispatcherTimer { Interval = TimeSpan.FromMilliseconds(250) };
        _releaseCheck.Tick += (_, _) => DropReleased();
    }

    public bool IncludeLabels { get; set; }
    public LockKeys Locks { get; private set; }
    public bool IsRunning => Listeners.Contains(this);

    /// <summary>Returns false when Windows refuses the registration.</summary>
    public bool Start()
    {
        if (IsRunning) return true;
        if (_receiver is { } receiver)
        {
            Listeners.Add(this);
            Locks = receiver.Locks;
            return true;
        }
        var sink = new HwndSource(new HwndSourceParameters("OwOKeyboardMonitor") { ParentWindow = new IntPtr(-3), WindowStyle = 0 });   // HWND_MESSAGE
        _sink = sink;
        if (!ChooseSource()) { _sink = null; sink.Dispose(); return false; }
        sink.AddHook(OnMessage);
        InputShare.KeyHookChanged += OnKeyHookChanged;
        InputShare.HookKey += OnHookKey;
        InputShare.PeerKey += OnPeerKey;
        _receiver = this;
        Listeners.Add(this);
        _lockPoll.Start();
        ReadLocks();
        return true;
    }

    public void Stop()
    {
        if (!Listeners.Remove(this) || Listeners.Count != 0 || _receiver is not { } receiver) return;
        _receiver = null;
        receiver.CloseReceiver();
    }

    private bool ChooseSource()
    {
        if (_sink == null) return true;
        _fromHook = InputShare.KeyHookRunning;
        if (!_fromHook) return Register(RidevInputSink, _sink.Handle);
        Register(RidevRemove, IntPtr.Zero);
        return true;
    }

    private void OnKeyHookChanged() => _lockPoll.Dispatcher.BeginInvoke(ChooseSource);

    private void OnHookKey(int vk, int scan, bool released) => _lockPoll.Dispatcher.BeginInvoke(DispatcherPriority.Input, () =>
    {
        if (_sink == null || !_fromHook) return;
        OnKey(PlainModifier(vk), scan == InputPacket.PauseScan ? 0x21D : scan == 0x21D ? KeyLayout.LeftCtrl : scan, released);
    });

    /// <summary>The hook tells left and right modifiers apart, raw input does not.</summary>
    internal static int PlainModifier(int vk) => vk switch { 0xA0 or 0xA1 => 0x10, 0xA2 or 0xA3 => 0x11, 0xA4 or 0xA5 => 0x12, _ => vk };

    private void CloseReceiver()
    {
        InputShare.KeyHookChanged -= OnKeyHookChanged;
        InputShare.HookKey -= OnHookKey;
        Register(RidevRemove, IntPtr.Zero);
        InputShare.PeerKey -= OnPeerKey;
        _sink?.Dispose();
        _sink = null;
        _lockPoll.Stop();
        _releaseCheck.Stop();
        _held.Clear();
        _spots.Clear();
    }

    public void Dispose() => Stop();

    private IntPtr OnMessage(IntPtr hwnd, int msg, IntPtr wParam, IntPtr lParam, ref bool handled)
    {
        if (msg != WmInput || _fromHook) return IntPtr.Zero;
        var size = (uint)Marshal.SizeOf<RawKeyboardInput>();
        if (GetRawInputData(lParam, RidInput, out var input, ref size, (uint)Marshal.SizeOf<RawInputHeader>()) == uint.MaxValue
            || input.Header.Type != RimTypeKeyboard || input.ExtraInformation == InputShare.Marker
            || InputShare.KeysGoToPeer || InputShare.ControlledByPeer && input.Header.Device == IntPtr.Zero) return IntPtr.Zero;
        OnKey(input.VirtualKey, KeyLayout.IdOf(input.ScanCode, (input.Flags & RiKeyE0) != 0, (input.Flags & RiKeyE1) != 0), (input.Flags & RiKeyBreak) != 0);
        return IntPtr.Zero;   // DefWindowProc must still see WM_INPUT to clean up
    }

    private void OnPeerKey(int scan, bool down)
    {
        var key = scan == InputPacket.PauseScan ? 0x21D : scan;
        OnKey(KeyLayout.VirtualKeyOf(key), key, !down, fromPeer: true);
    }

    private void OnKey(int vk, int key, bool released, bool fromPeer = false)
    {
        if (vk is <= 0 or >= 255) return;   // 255: part of an escape sequence, not a key
        if (released) { Release(key); return; }

        var now = Environment.TickCount64;
        var rightAlt = Held(KeyLayout.RightAlt, KeyLayout.RightAlt);
        var ctrlHeld = Held(KeyLayout.LeftCtrl, 0x11D) || rightAlt && _altGr;
        var winHeld = Held(0x15B, 0x15C);
        var shiftHeld = Held(0x2A, 0x36);
        var altHeld = Held(0x38, KeyLayout.RightAlt);
        var activity = ClassifyTypingKey(vk, ctrlHeld, altHeld, shiftHeld, winHeld, rightAlt);
        if (!fromPeer && activity is { } signal)
            foreach (var listener in Listeners.ToArray()) listener.Pressed?.Invoke(signal);
        if (!_held.TryAdd(key, (now, _presses + 1))) return;   // auto-repeat
        _presses++;
        _releaseCheck.Start();
        // AltGr arrives as left Ctrl immediately followed by right Alt; the Ctrl was never pressed.
        if (key == KeyLayout.RightAlt)
        {
            var syntheticCtrl = _held.TryGetValue(KeyLayout.LeftCtrl, out var ctrl) && now - ctrl.Since < 20;
            _altGr = syntheticCtrl || fromPeer && LayoutUsesAltGr();
            if (syntheticCtrl) Release(KeyLayout.LeftCtrl);
        }

        var shortcut = winHeld || ctrlHeld != altHeld;
        var text = !shortcut && KeyLayout.WritesText(vk);
        var spot = _spots.Use(key, now);
        foreach (var listener in Listeners.ToArray())
        {
            listener.KeyDown?.Invoke(text);
            if (listener.Tapped is not { } tapped) continue;
            var label = listener.IncludeLabels
                ? KeyLayout.Label(vk, Held(KeyLayout.LeftCtrl, 0x11D), Held(0x38, KeyLayout.RightAlt), Held(0x2A, 0x36), Held(0x15B, 0x15C), GetKeyboardLayout(GetWindowThreadProcessId(GetForegroundWindow(), IntPtr.Zero)))
                : null;
            tapped(new KeyTap(KeyLayout.ZoneOf(key), _presses, label, text, spot, KeyLayout.PlaceOf(key)));
        }
        // The new lock state is visible only after the key message itself has been processed.
        if (vk is VkCaps or VkNum or VkScroll)
            Dispatcher.CurrentDispatcher.BeginInvoke(DispatcherPriority.Background, async () => { await Task.Delay(40); ReadLocks(); });
    }

    private static bool LayoutUsesAltGr()
    {
        var layout = GetKeyboardLayout(GetWindowThreadProcessId(GetForegroundWindow(), IntPtr.Zero));
        foreach (var character in "@€[]{}\\|")
        {
            var mapped = VkKeyScanEx(character, layout);
            if (mapped != -1 && (mapped & 0x600) == 0x600) return true;
        }
        return false;
    }

    [DllImport("user32.dll", EntryPoint = "VkKeyScanExW", CharSet = CharSet.Unicode)]
    private static extern short VkKeyScanEx(char character, IntPtr layout);

    internal static TypingKey? ClassifyTypingKey(int vk, bool ctrl, bool alt, bool shift, bool win, bool rightAlt)
    {
        // Ignore modifiers alone, including the synthetic Ctrl before AltGr.
        if (vk is 0x10 or 0x11 or 0x12 or 0x5B or 0x5C or >= 0xA0 and <= 0xA5) return null;
        // Win+Space and Ctrl+Space change the input method and paste nothing.
        if (vk == 0x20 && (win || ctrl) && !alt) return null;
        var altGr = ctrl && alt && rightAlt;
        if (win || (ctrl || alt) && !altGr || vk == 0x2D && shift) return TypingKey.Shortcut;
        return vk switch
        {
            0x0D => TypingKey.Enter,
            0x08 or 0x2E => TypingKey.Delete,
            0xE5 or 0xE7 => TypingKey.Text,
            _ when KeyLayout.WritesText(vk) => TypingKey.Text,
            _ => TypingKey.Navigation,
        };
    }

    private bool Held(int left, int right) => _held.ContainsKey(left) || _held.ContainsKey(right);

    private void Release(int key)
    {
        if (!_held.Remove(key, out var held)) return;
        if (_held.Count == 0) _releaseCheck.Stop();
        _spots.Use(key, Environment.TickCount64);   // counts from the release, however long it was held
        foreach (var listener in Listeners.ToArray()) listener.Released?.Invoke(held.Press);
    }

    private void DropReleased()
    {
        var before = Environment.TickCount64 - 100;
        foreach (var (key, held) in _held.ToArray())
            if (held.Since < before && (GetAsyncKeyState(KeyLayout.VirtualKeyOf(key)) & 0x8000) == 0) Release(key);
    }

    private void ReadLocks()
    {
        static bool On(int vk) => (GetKeyState(vk) & 1) != 0;
        var now = new LockKeys(On(VkCaps), On(VkNum), On(VkScroll));
        if (now == Locks) return;
        Locks = now;
        foreach (var listener in Listeners.ToArray())
        {
            listener.Locks = now;
            listener.LocksChanged?.Invoke(now);
        }
    }

    // ── Win32 ────────────────────────────────────────────────────────────────
    private const int WmInput = 0x00FF, VkCaps = 0x14, VkNum = 0x90, VkScroll = 0x91;
    private const uint RidInput = 0x10000003, RimTypeKeyboard = 1, RidevRemove = 0x1, RidevInputSink = 0x100;
    private const ushort RiKeyBreak = 1, RiKeyE0 = 2, RiKeyE1 = 4;

    [StructLayout(LayoutKind.Sequential)]
    private struct RawInputDevice { public ushort UsagePage, Usage; public uint Flags; public IntPtr Target; }

    [StructLayout(LayoutKind.Sequential)]
    private struct RawInputHeader { public uint Type, Size; public IntPtr Device, WParam; }

    // RAWINPUT with its keyboard member; 8 bytes of padding because the native union is sized for the mouse.
    [StructLayout(LayoutKind.Sequential)]
    private struct RawKeyboardInput
    {
        public RawInputHeader Header;
        public ushort ScanCode, Flags, Reserved, VirtualKey;
        public uint Message, ExtraInformation;
        private readonly ulong _padding;
    }

    private static bool Register(uint flags, IntPtr target)
        => RegisterRawInputDevices(new[] { new RawInputDevice { UsagePage = 1, Usage = 6, Flags = flags, Target = target } }, 1, (uint)Marshal.SizeOf<RawInputDevice>());

    [DllImport("user32.dll", SetLastError = true)]
    private static extern bool RegisterRawInputDevices(RawInputDevice[] devices, uint count, uint size);

    [DllImport("user32.dll", SetLastError = true)]
    private static extern uint GetRawInputData(IntPtr rawInput, uint command, out RawKeyboardInput data, ref uint size, uint headerSize);

    [DllImport("user32.dll")]
    private static extern short GetKeyState(int vk);

    [DllImport("user32.dll")]
    private static extern short GetAsyncKeyState(int vk);

    [DllImport("user32.dll")]
    private static extern IntPtr GetForegroundWindow();

    [DllImport("user32.dll")]
    private static extern uint GetWindowThreadProcessId(IntPtr hwnd, IntPtr processId);

    [DllImport("user32.dll")]
    private static extern IntPtr GetKeyboardLayout(uint thread);
}

/// <summary>Facts about keys that need no live keyboard.</summary>
public static class KeyLayout
{
    public const int LeftCtrl = 0x1D, RightAlt = 0x138;

    /// <summary>Identifies a key by its position: the scan code, +0x100 for E0 and +0x200 for E1 keys. Num Lock may or
    /// may not be reported as extended.</summary>
    public static int IdOf(int scan, bool e0, bool e1) => scan == 0x45 ? scan : scan | (e0 ? 0x100 : 0) | (e1 ? 0x200 : 0);

    /// <summary>The virtual key that tells left and right modifiers apart, for asking whether the key is down.</summary>
    public static int VirtualKeyOf(int key) => key == 0x21D ? 0x13 : (int)MapVirtualKey((uint)(key & 0xFF | ((key & 0x100) != 0 ? 0xE000 : 0)), 3);

    /// <summary>Letters, digits, punctuation and the space bar.</summary>
    public static bool WritesText(int vk) => vk is 0x20 or (>= 0x30 and <= 0x39) or (>= 0x41 and <= 0x5A) or (>= 0x60 and <= 0x6F) or (>= 0xBA and <= 0xC0) or (>= 0xDB and <= 0xDF) or 0xE2;

    /// <summary>The area the key is in. Scan codes name positions, so this holds for QWERTZ and AZERTY too.</summary>
    public static KeyZone ZoneOf(int key) => key switch
    {
        0x39 => KeyZone.Space,
        0x01 or 0x29 or (>= 0x02 and <= 0x04) or (>= 0x0F and <= 0x12) or 0x3A or (>= 0x1E and <= 0x20) or 0x2A or 0x56 or (>= 0x2C and <= 0x2E)
            or 0x1D or 0x38 or 0x15B or (>= 0x3B and <= 0x3E) => KeyZone.Left,
        (>= 0x05 and <= 0x08) or (>= 0x13 and <= 0x16) or (>= 0x21 and <= 0x24) or (>= 0x2F and <= 0x32) or (>= 0x3F and <= 0x42) => KeyZone.Middle,
        _ => KeyZone.Right,   // the rest of the letters, Enter, arrows, number pad…
    };

    /// <summary>Where a key is shown. Keys that write nothing have a cap of their own, near their real place. For
    /// letters, digits and punctuation only left, middle or right and the upper or lower half are told, and the middle row
    /// belongs to both halves: with a cap for every letter, the small keyboard would spell out passwords.</summary>
    public static KeyPlace PlaceOf(int key)
    {
        switch (key)
        {
            case LeftCtrl: return KeyPlace.Cap(0, 0);
            case 0x15B: return KeyPlace.Cap(0, 1);                                  // left Win
            case 0x38: return KeyPlace.Cap(0, 2);                                   // left Alt
            case 0x39: return KeyPlace.Of(KeyZone.Space);
            case RightAlt or 0x14B: return KeyPlace.Cap(0, 6);                      // …, left arrow
            case 0x15C or 0x15D or 0x150: return KeyPlace.Cap(0, 7);                // right Win, Menu, down arrow
            case 0x11D or 0x14D: return KeyPlace.Cap(0, 8);                         // right Ctrl, right arrow
            case 0x2A: return KeyPlace.Cap(1, 0);                                   // left Shift
            case 0x148: return KeyPlace.Cap(1, 7);                                  // up arrow
            case 0x36: return KeyPlace.Cap(1, 8);                                   // right Shift
            case 0x3A: return KeyPlace.Cap(2, 0);                                   // Caps Lock
            case 0x1C or 0x11C: return KeyPlace.Cap(2, 8);                          // Enter
            case 0x01 or 0x0F: return KeyPlace.Cap(3, 0);                           // Esc, Tab
            case 0x0E or 0x153: return KeyPlace.Cap(3, 8);                          // Backspace, Delete
            case >= 0x3B and <= 0x44 or 0x57 or 0x58:                               // F1 … F12
                var number = key switch { 0x57 => 11, 0x58 => 12, _ => key - 0x3A };
                return KeyPlace.Cap(3, 1 + (number - 1) * 7 / 12);
            case 0x147 or 0x149 or 0x14F or 0x151 or 0x152 or 0x137 or 0x45 or 0x46 or 0x21D: return new(2, 3, 7, 8);   // Home, End, Num Lock …
            case >= 0x47 and <= 0x53 or 0x37 or 0x135: return new(1, 3, 6, 7);      // number pad
        }
        var upper = key is 0x29 or >= 0x02 and <= 0x0D or >= 0x10 and <= 0x1B;
        var (from, to) = ZoneOf(key) switch { KeyZone.Left => (1, 2), KeyZone.Middle => (3, 5), _ => (6, 7) };
        return upper ? new(2, 3, from, to) : new(1, 2, from, to);
    }

    private static readonly Dictionary<int, string> Names = new()
    {
        [0x08] = "⌫", [0x09] = "Tab", [0x0D] = "Enter", [0x10] = "Shift", [0x11] = "Ctrl", [0x12] = "Alt", [0x13] = "Pause", [0x14] = "Caps",
        [0x1B] = "Esc", [0x20] = "Space", [0x21] = "PgUp", [0x22] = "PgDn", [0x23] = "End", [0x24] = "Home", [0x25] = "←", [0x26] = "↑",
        [0x27] = "→", [0x28] = "↓", [0x2C] = "PrtSc", [0x2D] = "Ins", [0x2E] = "Del", [0x5B] = "Win", [0x5C] = "Win", [0x5D] = "Menu",
        [0x6A] = "*", [0x6B] = "+", [0x6D] = "-", [0x6E] = ".", [0x6F] = "/", [0x90] = "Num", [0x91] = "Scroll",
    };

    /// <summary>What to show for a key together with the held modifiers, such as "Ctrl + Shift + S".</summary>
    public static string Label(int vk, bool ctrl, bool alt, bool shift, bool win, IntPtr layout)
    {
        var parts = new List<string>(5);
        if (ctrl) parts.Add("Ctrl");
        if (win) parts.Add("Win");
        if (alt) parts.Add("Alt");
        if (shift) parts.Add("Shift");
        if (Name(vk, layout) is var name && !parts.Contains(name)) parts.Add(name);
        return string.Join(" + ", parts);
    }

    private static string Name(int vk, IntPtr layout)
    {
        if (vk is (>= 'A' and <= 'Z') or (>= '0' and <= '9')) return ((char)vk).ToString();
        if (vk is >= 0x60 and <= 0x69) return ((char)('0' + vk - 0x60)).ToString();
        if (vk is >= 0x70 and <= 0x87) return $"F{vk - 0x6F}";
        if (Names.TryGetValue(vk, out var name)) return name;
        return Character((uint)vk, layout);
    }

    private static string Character(uint vk, IntPtr layout)
    {
        var c = MapVirtualKeyEx(vk, 2, layout) & 0x7FFF;   // virtual key → character, without the dead-key bit
        return c <= 32 ? "•" : c == 'ß' ? "ß" : char.ToUpperInvariant((char)c).ToString();
    }

    [DllImport("user32.dll", EntryPoint = "MapVirtualKeyExW")]
    private static extern uint MapVirtualKeyEx(uint code, uint mapType, IntPtr layout);

    [DllImport("user32.dll", EntryPoint = "MapVirtualKeyW")]
    private static extern uint MapVirtualKey(uint code, uint mapType);
}
