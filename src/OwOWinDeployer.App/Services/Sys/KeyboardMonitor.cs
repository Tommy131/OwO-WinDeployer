using System.Runtime.InteropServices;
using System.Windows.Interop;
using System.Windows.Threading;

namespace OwOWinDeployer.App.Services.Sys;

public enum KeyHand { Left, Right }

/// <summary>One key press. <paramref name="Label"/> is null unless labels were asked for.</summary>
public readonly record struct KeyTap(KeyHand Hand, string? Label);

public readonly record struct LockKeys(bool Caps, bool Num, bool Scroll);

/// <summary>Notices key presses in every program, for the keyboard widget. It uses Raw Input rather than a
/// keyboard hook: it cannot delay, change or block what the user types.
///
/// Privacy: a press is turned into "left or right half of the keyboard" and forgotten. Which key it was leaves
/// this class only while <see cref="IncludeLabels"/> is on, and is never stored, logged or sent anywhere. Keep it
/// that way.</summary>
public sealed class KeyboardMonitor : IDisposable
{
    public event Action<KeyTap>? Tapped;
    public event Action<LockKeys>? LocksChanged;

    /// <summary>Longest gap between two repeats of a key that is held down. A longer one means its release was
    /// missed, for example because a window running as administrator had the focus.</summary>
    private const long RepeatGapMs = 1100;

    private readonly DispatcherTimer _lockPoll;
    private readonly long[] _downAt = new long[256];   // 0 = up; only used to skip repeats and find modifiers
    private HwndSource? _sink;
    private KeyHand _lastHand = KeyHand.Right;

    public KeyboardMonitor()
    {
        // Lock keys can also change without a key press here, e.g. from a remote desktop session.
        _lockPoll = new DispatcherTimer { Interval = TimeSpan.FromSeconds(1) };
        _lockPoll.Tick += (_, _) => ReadLocks();
    }

    public bool IncludeLabels { get; set; }
    public LockKeys Locks { get; private set; }
    public bool IsRunning => _sink != null;

    /// <summary>Returns false when Windows refuses the registration.</summary>
    public bool Start()
    {
        if (_sink != null) return true;
        var sink = new HwndSource(new HwndSourceParameters("OwOKeyboardMonitor") { ParentWindow = new IntPtr(-3), WindowStyle = 0 });   // HWND_MESSAGE
        if (!Register(RidevInputSink, sink.Handle)) { sink.Dispose(); return false; }
        sink.AddHook(OnMessage);
        _sink = sink;
        _lockPoll.Start();
        ReadLocks();
        return true;
    }

    public void Stop()
    {
        if (_sink == null) return;
        Register(RidevRemove, IntPtr.Zero);
        _sink.Dispose();
        _sink = null;
        _lockPoll.Stop();
        Array.Clear(_downAt);
    }

    public void Dispose() => Stop();

    private IntPtr OnMessage(IntPtr hwnd, int msg, IntPtr wParam, IntPtr lParam, ref bool handled)
    {
        if (msg != WmInput) return IntPtr.Zero;
        var size = (uint)Marshal.SizeOf<RawKeyboardInput>();
        if (GetRawInputData(lParam, RidInput, out var input, ref size, (uint)Marshal.SizeOf<RawInputHeader>()) == uint.MaxValue
            || input.Header.Type != RimTypeKeyboard) return IntPtr.Zero;
        OnKey(input.VirtualKey, input.ScanCode, (input.Flags & RiKeyE0) != 0, (input.Flags & RiKeyBreak) != 0);
        return IntPtr.Zero;   // DefWindowProc must still see WM_INPUT to clean up
    }

    private void OnKey(int vk, int scan, bool extended, bool released)
    {
        if (vk is <= 0 or >= 255) return;   // 255: part of an escape sequence, not a key
        if (released) { _downAt[vk] = 0; return; }

        var now = Environment.TickCount64;
        var repeat = _downAt[vk] != 0 && now - _downAt[vk] < RepeatGapMs;
        _downAt[vk] = now;
        if (repeat) return;

        _lastHand = KeyLayout.HandFor(scan, extended, _lastHand);
        Tapped?.Invoke(new KeyTap(_lastHand, IncludeLabels ? KeyLayout.Label(vk, Down(VkControl), Down(VkAlt), Down(VkShift), Down(VkLeftWin) || Down(VkRightWin)) : null));
        // The new lock state is visible only after the key message itself has been processed.
        if (vk is VkCaps or VkNum or VkScroll)
            Dispatcher.CurrentDispatcher.BeginInvoke(DispatcherPriority.Background, async () => { await Task.Delay(40); ReadLocks(); });
    }

    private bool Down(int vk) => _downAt[vk] != 0 && Environment.TickCount64 - _downAt[vk] < 10_000;

    private void ReadLocks()
    {
        static bool On(int vk) => (GetKeyState(vk) & 1) != 0;
        var now = new LockKeys(On(VkCaps), On(VkNum), On(VkScroll));
        if (now == Locks) return;
        Locks = now;
        LocksChanged?.Invoke(now);
    }

    // ── Win32 ────────────────────────────────────────────────────────────────
    private const int WmInput = 0x00FF, VkShift = 0x10, VkControl = 0x11, VkAlt = 0x12, VkCaps = 0x14, VkLeftWin = 0x5B, VkRightWin = 0x5C, VkNum = 0x90, VkScroll = 0x91;
    private const uint RidInput = 0x10000003, RimTypeKeyboard = 1, RidevRemove = 0x1, RidevInputSink = 0x100;
    private const ushort RiKeyBreak = 1, RiKeyE0 = 2;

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
}

/// <summary>Facts about keys that need no live keyboard.</summary>
public static class KeyLayout
{
    /// <summary>Which half of a standard keyboard the key is on. Scan codes name positions, so this holds for
    /// QWERTZ and AZERTY too. The space bar belongs to both and goes to the other hand.</summary>
    public static KeyHand HandFor(int scan, bool extended, KeyHand previous)
    {
        if (scan == 0x39) return previous == KeyHand.Left ? KeyHand.Right : KeyHand.Left;
        if (extended) return scan == 0x5B ? KeyHand.Left : KeyHand.Right;   // left Windows key; the rest is arrows, right Ctrl/Alt…
        return scan is (>= 0x01 and <= 0x06) or (>= 0x0F and <= 0x14) or 0x1D or (>= 0x1E and <= 0x22) or 0x29 or 0x2A
            or (>= 0x2C and <= 0x30) or 0x38 or 0x3A or (>= 0x3B and <= 0x3F) or 0x56 ? KeyHand.Left : KeyHand.Right;
    }

    private static readonly Dictionary<int, string> Names = new()
    {
        [0x08] = "⌫", [0x09] = "Tab", [0x0D] = "Enter", [0x10] = "Shift", [0x11] = "Ctrl", [0x12] = "Alt", [0x13] = "Pause", [0x14] = "Caps",
        [0x1B] = "Esc", [0x20] = "Space", [0x21] = "PgUp", [0x22] = "PgDn", [0x23] = "End", [0x24] = "Home", [0x25] = "←", [0x26] = "↑",
        [0x27] = "→", [0x28] = "↓", [0x2C] = "PrtSc", [0x2D] = "Ins", [0x2E] = "Del", [0x5B] = "Win", [0x5C] = "Win", [0x5D] = "Menu",
        [0x6A] = "*", [0x6B] = "+", [0x6D] = "-", [0x6E] = ".", [0x6F] = "/", [0x90] = "Num", [0x91] = "Scroll",
    };

    /// <summary>What to show for a key together with the held modifiers, such as "Ctrl + Shift + S".</summary>
    public static string Label(int vk, bool ctrl, bool alt, bool shift, bool win)
    {
        var parts = new List<string>(5);
        if (ctrl) parts.Add("Ctrl");
        if (win) parts.Add("Win");
        if (alt) parts.Add("Alt");
        if (shift) parts.Add("Shift");
        if (Name(vk) is var name && !parts.Contains(name)) parts.Add(name);
        return string.Join(" + ", parts);
    }

    private static string Name(int vk)
    {
        if (vk is (>= 'A' and <= 'Z') or (>= '0' and <= '9')) return ((char)vk).ToString();
        if (vk is >= 0x60 and <= 0x69) return ((char)('0' + vk - 0x60)).ToString();
        if (vk is >= 0x70 and <= 0x87) return $"F{vk - 0x6F}";
        if (Names.TryGetValue(vk, out var name)) return name;
        var c = MapVirtualKey((uint)vk, 2) & 0x7FFF;   // VK → character of the current layout, without the dead-key bit
        return c > 32 ? char.ToUpperInvariant((char)c).ToString() : "•";
    }

    [DllImport("user32.dll", EntryPoint = "MapVirtualKeyW")]
    private static extern uint MapVirtualKey(uint code, uint mapType);
}
