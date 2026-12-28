using System.Collections.Concurrent;
using System.Runtime.InteropServices;
using System.Text;
using System.Windows;
using System.Windows.Interop;
using System.Windows.Media;
using System.Windows.Controls;
using System.Windows.Threading;
using Microsoft.Win32;
using Microsoft.Win32.SafeHandles;

namespace OwOWinDeployer.App.Services.Link.Input;

internal sealed partial class WindowsInput : IInputPlatform
{
    private static readonly int PacketSize = Marshal.SizeOf<NativeInput>();
    private readonly Dispatcher _dispatcher;
    private readonly Thread _thread;
    private readonly Hook _keyboardHook, _mouseHook;
    private readonly HashSet<(InputKind Kind, int Code)> _injected = [], _release = [];
    private readonly Dictionary<int, int> _physicalVirtualKeys = new();
    private DispatcherTimer? _poll;
    private InputController? _controller;
    private nint _keyboard, _mouse;
    private HwndSource? _park;
    private long _renew;
    private int? _integrity;
    private bool _locked, _asleep;
    private uint _lastHook;
    private WaitHandle? _moveTimer;
    private RegisteredWaitHandle? _moveWait;
    private static readonly int[] MouseKeys = [1, 2, 4, 5, 6];
    private sealed class MoveWaitHandle : WaitHandle
    {
        public MoveWaitHandle(nint handle) => SafeWaitHandle = new SafeWaitHandle(handle, ownsHandle: true);
    }

    private readonly bool _shared;
    // Windows asks the mouse hook about an injected wheel step from outside the call that injects it. Sent from the hook's
    // own thread, every step waits until the hook times out (300 ms) and Windows may then remove the hook.
    private readonly BlockingCollection<(uint Flags, int Delta)> _wheel = new();

    public WindowsInput(bool shared = false)
    {
        _shared = shared;
        _keyboardHook = KeyboardHook;
        _mouseHook = MouseHookProc;
        var dispatcher = new TaskCompletionSource<Dispatcher>(TaskCreationOptions.RunContinuationsAsynchronously);
        _thread = new Thread(() =>
        {
            try
            {
                dispatcher.SetResult(Dispatcher.CurrentDispatcher);
                Dispatcher.Run();
            }
            finally { Stop(); }
        }) { IsBackground = true, Name = "OwO input sharing" };
        _thread.SetApartmentState(ApartmentState.STA);
        _thread.Start();
        new Thread(() =>
        {
            foreach (var (flags, delta) in _wheel.GetConsumingEnumerable()) SendMouse(flags, unchecked((uint)delta));
        }) { IsBackground = true, Name = "OwO wheel" }.Start();
        _dispatcher = dispatcher.Task.GetAwaiter().GetResult();
    }

    public InputDesktop Desktop { get; private set; } = new();
    public Point Cursor => GetCursorPos(out var pixel) ? pixel.Point : default;
    public bool Blocked { get; private set; }
    public bool FullScreen { get; private set; }
    public void Post(Action action) => _dispatcher.BeginInvoke(DispatcherPriority.Input, action);
    public void Run(Action action) => _dispatcher.Invoke(action);

    public void ObserveSession(InputController controller)
    {
        _controller = controller;
        SystemEvents.SessionSwitch += OnSessionSwitch;
        SystemEvents.PowerModeChanged += OnPower;
    }

    private void OnSessionSwitch(object sender, SessionSwitchEventArgs e)
    {
        if (e.Reason is not (SessionSwitchReason.SessionLock or SessionSwitchReason.SessionUnlock)) return;
        Post(() =>
        {
            _locked = e.Reason == SessionSwitchReason.SessionLock;
            _controller?.Suspend(_locked || _asleep);
        });
    }

    private void OnPower(object sender, PowerModeChangedEventArgs e)
    {
        if (e.Mode is not (PowerModes.Suspend or PowerModes.Resume)) return;
        Post(() =>
        {
            _asleep = e.Mode == PowerModes.Suspend;
            _controller?.Suspend(_locked || _asleep);
        });
    }

    public bool Start(InputController controller)
    {
        _controller = controller;
        if (_locked || _asleep || !DefaultDesktop() || !Install()) return false;
        _integrity ??= Integrity(GetCurrentProcess());
        ReadScreens();
        ReadForeground();
        var buttons = 0;
        int[] mouseKeys = [1, 2, 4, 5, 6];
        for (var i = 0; i < mouseKeys.Length; i++)
            if (Down(mouseKeys[i])) buttons |= 2 << i;
        var keys = new List<int>();
        for (var scan = 1; scan <= 0x17F; scan++)
        {
            if (!InputPacket.IsScan(scan)) continue;
            if (KeyDown(scan)) keys.Add(scan);
        }
        controller.Seed(keys, buttons);
        _poll ??= MakePoll();
        _poll.Start();
        return true;
    }

    private static bool Down(int key) => (GetAsyncKeyState(key) & 0x8000) != 0;
    public bool ButtonDown(int button) => Down(MouseKeys[button - 1]);
    public bool KeyDown(int scan)
    {
        if (_physicalVirtualKeys.TryGetValue(scan, out var seen)) return Down(seen);
        var vk = KeypadVirtualKey(scan);
        if (vk == 0) vk = scan == InputPacket.PauseScan ? 0x13
            : (int)MapVirtualKey((uint)((scan & 0xFF) | (scan > 0xFF ? 0xE000 : 0)), 3);
        return vk != 0 && Down(vk);
    }

    internal static int KeypadVirtualKey(int scan) => scan switch
    {
        0x47 => 0x67, 0x48 => 0x68, 0x49 => 0x69,
        0x4B => 0x64, 0x4C => 0x65, 0x4D => 0x66,
        0x4F => 0x61, 0x50 => 0x62, 0x51 => 0x63, 0x52 => 0x60, 0x53 => 0x6E,
        _ => 0,
    };

    public bool StartMoveTimer(Action tick)
    {
        var handle = CreateWaitableTimerEx(0, 0, 2, 0x100002);
        if (handle == 0) return false;
        var timer = new MoveWaitHandle(handle);
        var due = -40_000L;
        if (!SetWaitableTimer(handle, ref due, 4, 0, 0, false)) { timer.Dispose(); return false; }
        _moveTimer = timer;
        _moveWait = ThreadPool.RegisterWaitForSingleObject(timer, (_, _) => tick(), null, Timeout.Infinite, false);
        return true;
    }

    public void StopMoveTimer()
    {
        _moveWait?.Unregister(null);
        _moveWait = null;
        _moveTimer?.Dispose();
        _moveTimer = null;
    }
    internal static int ScanOf(int virtualKey)
    {
        if (virtualKey == 0x13) return InputPacket.PauseScan;
        var scan = MapVirtualKey((uint)virtualKey, 4);
        return (int)(scan & 0xFF) | ((scan & 0xFF00) == 0xE000 ? 0x100 : 0);
    }

    private DispatcherTimer MakePoll()
    {
        var poll = new DispatcherTimer(DispatcherPriority.Input) { Interval = TimeSpan.FromMilliseconds(50) };
        poll.Tick += (_, _) =>
        {
            RetryReleases();
            if (_keyboard == 0) { if (_release.Count == 0) _poll?.Stop(); return; }
            ReadForeground();
            var last = new LastInput { Size = 8 };
            if (!Blocked && GetLastInputInfo(ref last) && MissedHook(_lastHook, last.Time, (uint)Environment.TickCount))
            {
                _lastHook = last.Time;
                if (_controller?.OutlivesMissedInput != true || !Install()) _controller?.SourceInterrupted();
                return;
            }
            if (Environment.TickCount64 - _renew < 1000) return;
            ReadScreens();
            // Windows silently removes timed-out hooks. Replace both, even if there has been no input.
            if (!Install()) _controller?.SourceInterrupted("不能监听键盘和鼠标");
        };
        return poll;
    }

    internal static bool MissedHook(uint hook, uint input, uint now)
        => unchecked((int)(input - hook)) > 0 && unchecked((int)(now - input)) >= 150;

    private bool Install()
    {
        var module = GetModuleHandle(0);
        var keyboard = SetWindowsHookEx(13, _keyboardHook, module, 0);
        var mouse = SetWindowsHookEx(14, _mouseHook, module, 0);
        if (keyboard == 0 || mouse == 0)
        {
            if (keyboard != 0) UnhookWindowsHookEx(keyboard);
            if (mouse != 0) UnhookWindowsHookEx(mouse);
            return false;
        }
        var keyboardAlive = _keyboard == 0 || UnhookWindowsHookEx(_keyboard);
        var mouseAlive = _mouse == 0 || UnhookWindowsHookEx(_mouse);
        _keyboard = keyboard;
        _mouse = mouse;
        _renew = Environment.TickCount64;
        _lastHook = (uint)Environment.TickCount;
        if (_shared) InputShare.SetKeyHook(true);
        if ((!keyboardAlive || !mouseAlive) && _controller?.OutlivesMissedInput != true) _controller?.SourceInterrupted();
        return true;
    }

    public void Stop()
    {
        StopMoveTimer();
        Unpark();
        if (_keyboard != 0) UnhookWindowsHookEx(_keyboard);
        if (_mouse != 0) UnhookWindowsHookEx(_mouse);
        _keyboard = _mouse = 0;
        if (_shared) InputShare.SetKeyHook(false);
        _physicalVirtualKeys.Clear();
        _release.UnionWith(_injected);
        _injected.Clear();
        RetryReleases();
        if (_release.Count == 0) _poll?.Stop();
    }

    public void Dispose()
    {
        SystemEvents.SessionSwitch -= OnSessionSwitch;
        SystemEvents.PowerModeChanged -= OnPower;
        _dispatcher.BeginInvokeShutdown(DispatcherPriority.Send);
        _thread.Join();
        _wheel.CompleteAdding();
    }

    private nint KeyboardHook(int code, nint message, nint data)
    {
        if (code >= 0)
        {
            var key = Marshal.PtrToStructure<KeyHook>(data);
            _lastHook = key.Time;
            if (key.VirtualKey != 0x13 && key.Extra != InputShare.Marker && AltGrControl(key.Scan, key.Flags)
                && _controller?.SuppressAltGrControl == true) return 1;
            var scan = HookScan((int)key.VirtualKey, (int)key.Scan, key.Flags);
            // Windows can synthesize more events (for example AltGr) from a tagged keystroke.
            if (InputShare.IsPhysical(key.Extra, key.Flags, 0x10) && InputPacket.IsScan(scan))
            {
                var down = (key.Flags & 0x80) == 0;
                if (down) _physicalVirtualKeys[scan] = (int)key.VirtualKey;
                else _physicalVirtualKeys.Remove(scan);
                if (_controller?.Key(scan, down, key.VirtualKey == 0x4C) == true) return 1;
            }
            if (_shared && key.Extra != InputShare.Marker && !((key.Flags & 0x10) != 0 && InputShare.ControlledByPeer))
                InputShare.PublishHookKey((int)key.VirtualKey, scan, (key.Flags & 0x80) != 0);
        }
        return CallNextHookEx(0, code, message, data);
    }

    /// <summary>The hook marks the right Shift and Num Lock as extended keys. No keyboard sends them that way, and
    /// Windows would not recognise them on the other computer.</summary>
    internal static int HookScan(int virtualKey, int scan, uint flags) => virtualKey switch
    {
        0x13 => InputPacket.PauseScan,
        0xA1 => 0x36,
        0x90 => 0x45,
        _ => scan | ((flags & 1) != 0 ? 0x100 : 0),
    };

    private nint MouseHookProc(int code, nint message, nint data)
    {
        if (code >= 0 && _controller is { } controller)
        {
            var mouse = Marshal.PtrToStructure<MouseHook>(data);
            _lastHook = mouse.Time;
            if (InputShare.IsPhysical(mouse.Extra, mouse.Flags, 1)
                || (int)message is 0x20A or 0x20E && InputShare.WheelIsForPeer(mouse.Extra, controller.Sending))
            {
                var button = (int)(mouse.Data >> 16);
                var point = mouse.Pixel.Point;
                var suppress = (int)message switch
                {
                    0x200 => controller.MouseMove(point),
                    0x201 => controller.Button(1, true, point),
                    0x202 => controller.Button(1, false, point),
                    0x204 => controller.Button(2, true, point),
                    0x205 => controller.Button(2, false, point),
                    0x207 => controller.Button(3, true, point),
                    0x208 => controller.Button(3, false, point),
                    0x20B => controller.Button(3 + button, true, point),
                    0x20C => controller.Button(3 + button, false, point),
                    0x20A or 0x20E => controller.Wheel((short)button, (int)message == 0x20E),
                    _ => false,
                };
                if (suppress) return 1;
            }
        }
        return CallNextHookEx(0, code, message, data);
    }

    internal static bool AltGrControl(uint scan, uint flags)
        => scan == 0x21D || scan == 0x1D && (flags & 0x10) != 0 && (flags & 1) == 0;

    public bool Park(Point point)
    {
        var created = _park == null;
        _park ??= new HwndSource(new HwndSourceParameters("OwO cursor parking")
        {
            Width = 3, Height = 3, WindowStyle = unchecked((int)0x80000000),
            ExtendedWindowStyle = 0x08000080, // No activation or taskbar entry.
            UsesPerPixelOpacity = true,
        });
        if (created)
        {
            _park.RootVisual = new Border { Background = new SolidColorBrush(Color.FromArgb(1, 0, 0, 0)) };
            _park.AddHook(NoCursor);
        }
        if (!SetWindowPos(_park.Handle, new nint(-1), (int)point.X - 1, (int)point.Y - 1, 3, 3, 0x50))
            return false;
        var placed = SetCursorPos((int)point.X, (int)point.Y);
        if (placed) SetCursor(0);
        return placed;
    }

    private static nint NoCursor(nint window, int message, nint wParam, nint lParam, ref bool handled)
    {
        if (message != 0x20) return 0;
        SetCursor(0);
        handled = true;
        return 1;
    }

    public void Unpark() { _park?.Dispose(); _park = null; }

    public bool Place(Point point)
    {
        var left = GetSystemMetrics(76);
        var top = GetSystemMetrics(77);
        var width = GetSystemMetrics(78);
        var height = GetSystemMetrics(79);
        if (width <= 0 || height <= 0 || !DefaultDesktop()) return false;
        // Address the center of the pixel in SendInput's normalized virtual desktop.
        return SendMouse(0xC001, x: (int)((point.X - left + .5) * 65536 / width),
            y: (int)((point.Y - top + .5) * 65536 / height));
    }

    public bool Inject(InputPacket packet, bool receiving)
    {
        var tracked = receiving && packet.Kind is InputKind.Key or InputKind.Button;
        var id = (packet.Kind, packet.A);
        if (receiving && (packet.Kind == InputKind.Wheel || packet.B != 0))
        {
            ReadForeground();
            if (Blocked || packet.Kind != InputKind.Key && GetCursorPos(out var point)
                && !WindowAllowsInput(WindowFromPoint(point))) return false;
        }
        if (tracked && packet.B == 0 && !_injected.Contains(id)) return true;
        if (packet.Kind == InputKind.Wheel)
        {
            _wheel.Add((packet.B == 0 ? 0x800u : 0x1000u, packet.A));
            return true;
        }
        var sent = Apply(packet.Kind, packet.A, packet.B);
        if (tracked && sent && packet.B != 0) _injected.Add(id);
        if (tracked && packet.B == 0 && _injected.Remove(id) && !sent) _release.Add(id);
        return sent;
    }

    public void Relinquish(InputPacket packet)
    {
        var id = (packet.Kind, packet.A);
        _injected.Remove(id);
        _release.Remove(id);
    }

    public bool IsLockKey(int scan)
    {
        if (scan == InputPacket.PauseScan) return false;
        var thread = GetWindowThreadProcessId(GetForegroundWindow(), out _);
        return MapVirtualKeyEx((uint)((scan & 0xFF) | (scan > 0xFF ? 0xE000 : 0)), 3, GetKeyboardLayout(thread)) == 0x4C;
    }

    public void Lock() => LockWorkStation();

    private void RetryReleases()
    {
        if (_release.Count == 0 || !DefaultDesktop()) return;
        _release.RemoveWhere(key => Apply(key.Kind, key.Code, 0));
    }

    private static bool Apply(InputKind kind, int code, int value)
    {
        if (kind == InputKind.Key)
        {
            // SendInput has an E0 flag, but needs VK_PAUSE for this E1 key.
            var pause = code == InputPacket.PauseScan;
            var input = new NativeInput
            {
                Type = 1,
                Value = new()
                {
                    Key = new()
                    {
                        Scan = pause ? (ushort)0 : (ushort)(code & 0xFF), Extra = InputShare.Marker,
                        VirtualKey = pause ? (ushort)0x13 : (ushort)0,
                        Flags = (uint)((pause ? 0 : 8 | (code > 0xFF ? 1 : 0)) | (value == 0 ? 2 : 0)),
                    },
                },
            };
            return SendInput(1, ref input, PacketSize) == 1;
        }
        if (kind != InputKind.Button || code is < 1 or > 5) return false;
        var flag = code switch { 1 => 2u, 2 => 8u, 3 => 32u, _ => 128u };
        return SendMouse(value != 0 ? flag : flag << 1, code >= 4 ? (uint)(code - 3) : 0);
    }

    private static bool SendMouse(uint flags, uint data = 0, int x = 0, int y = 0)
    {
        var input = new NativeInput
        {
            Value = new() { Mouse = new() { X = x, Y = y, Flags = flags, Data = data, Extra = InputShare.Marker } },
        };
        return SendInput(1, ref input, PacketSize) == 1;
    }

    private void ReadScreens()
    {
        var screens = new List<InputScreen>();
        EnumDisplayMonitors(0, 0, (nint monitor, nint _, ref Rectangle area, nint _) =>
        {
            if (area.Right <= area.Left || area.Bottom <= area.Top) return true;
            var ok = GetDpiForMonitor(monitor, 0, out var x, out var y) == 0 && x > 0 && y > 0;
            screens.Add(new(area.Bounds, ok ? x / 96d : 1, ok ? y / 96d : 1));
            return true;
        }, 0);
        Desktop = new(screens.ToArray());
    }

    private void ReadForeground()
    {
        var foreground = GetForegroundWindow();
        Blocked = !DefaultDesktop();
        FullScreen = false;
        if (Blocked || foreground == 0 || foreground == GetShellWindow()) return;
        Blocked = !WindowAllowsInput(foreground);
        if (DwmGetWindowAttribute(foreground, 9, out var area, Marshal.SizeOf<Rectangle>()) != 0
            && !GetWindowRect(foreground, out area)) return;
        if (area.Right <= area.Left || area.Bottom <= area.Top) return;
        var window = area.Bounds;
        var screen = Desktop.ScreenAt(new(window.Left + window.Width / 2, window.Top + window.Height / 2)).Bounds;
        FullScreen = window.Contains(screen) && (!IsZoomed(foreground) || (GetWindowLong(foreground, -16) & 0x00C00000) == 0);
    }

    private bool WindowAllowsInput(nint window)
    {
        if (window == 0) return true;
        GetWindowThreadProcessId(window, out var pid);
        if (pid == 0) return true;   // It was closed just now.
        if (pid == (uint)Environment.ProcessId) return IntegrityAllows(_integrity, _integrity);
        var process = OpenProcess(0x1000, false, pid);
        // The program of a window that is just closing may be gone already.
        if (process == 0) return !IsWindow(window);
        try { return IntegrityAllows(_integrity, Integrity(process)); }
        finally { CloseHandle(process); }
    }

    internal static bool IntegrityAllows(int? own, int? target)
        => own is { } current && target is { } level && level <= Math.Min(current, 0x2FFF);

    private static bool DefaultDesktop()
    {
        var desktop = OpenInputDesktop(0, false, 1);
        if (desktop == 0) return false;
        try
        {
            var name = new StringBuilder(32);
            return GetUserObjectInformation(desktop, 2, name, 64, out _) && name.ToString() == "Default";
        }
        finally { CloseDesktop(desktop); }
    }

    private static int? Integrity(nint process)
    {
        if (!OpenProcessToken(process, 8, out var token)) return null;
        try
        {
            GetTokenInformation(token, 25, 0, 0, out var size);
            if (size is < 16 or > 256) return null;
            var buffer = Marshal.AllocHGlobal(size);
            try
            {
                if (!GetTokenInformation(token, 25, buffer, size, out _)) return null;
                var sid = Marshal.ReadIntPtr(buffer);
                var count = Marshal.ReadByte(GetSidSubAuthorityCount(sid));
                return count == 0 ? null : Marshal.ReadInt32(GetSidSubAuthority(sid, (uint)count - 1));
            }
            finally { Marshal.FreeHGlobal(buffer); }
        }
        finally { CloseHandle(token); }
    }
}
