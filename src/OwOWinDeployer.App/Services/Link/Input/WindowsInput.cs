using System.Runtime.InteropServices;
using System.Text;
using System.Windows;
using System.Windows.Interop;
using System.Windows.Media;
using System.Windows.Controls;
using System.Windows.Threading;
using Microsoft.Win32;

namespace OwOWinDeployer.App.Services.Link.Input;

internal sealed partial class WindowsInput : IInputPlatform
{
    private static readonly int PacketSize = Marshal.SizeOf<NativeInput>();
    private readonly Dispatcher _dispatcher;
    private readonly Thread _thread;
    private readonly Hook _keyboardHook, _mouseHook;
    private readonly HashSet<(InputKind Kind, int Code)> _injected = [], _release = [];
    private DispatcherTimer? _poll;
    private InputController? _controller;
    private nint _keyboard, _mouse;
    private HwndSource? _park;
    private long _renew;
    private int? _integrity;
    private bool _locked, _asleep;

    public WindowsInput()
    {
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
            var vk = MapVirtualKey((uint)((scan & 0xFF) | (scan > 0xFF ? 0xE000 : 0)), 3);
            if (vk != 0 && Down((int)vk)) keys.Add(scan);
        }
        controller.Seed(keys, buttons);
        _poll ??= MakePoll();
        _poll.Start();
        return true;
    }

    private static bool Down(int key) => (GetAsyncKeyState(key) & 0x8000) != 0;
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
            if (Environment.TickCount64 - _renew < 1000) return;
            ReadScreens();
            // Windows silently removes timed-out hooks. Replace both, even if there has been no input.
            if (!Install()) _controller?.SourceInterrupted();
        };
        return poll;
    }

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
        if (!keyboardAlive || !mouseAlive) _controller?.SourceInterrupted();
        return true;
    }

    public void Stop()
    {
        Unpark();
        if (_keyboard != 0) UnhookWindowsHookEx(_keyboard);
        if (_mouse != 0) UnhookWindowsHookEx(_mouse);
        _keyboard = _mouse = 0;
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
    }

    private nint KeyboardHook(int code, nint message, nint data)
    {
        if (code >= 0)
        {
            var key = Marshal.PtrToStructure<KeyHook>(data);
            var scan = key.VirtualKey == 0x13 ? InputPacket.PauseScan
                : (int)key.Scan | ((key.Flags & 1) != 0 ? 0x100 : 0);
            // Windows can synthesize more events (for example AltGr) from a tagged keystroke.
            if (InputShare.IsPhysical(key.Extra, key.Flags, 0x10)
                && _controller?.Key(scan, (key.Flags & 0x80) == 0, key.VirtualKey == 0x4C) == true) return 1;
        }
        return CallNextHookEx(0, code, message, data);
    }

    private nint MouseHookProc(int code, nint message, nint data)
    {
        if (code >= 0 && _controller is { } controller)
        {
            var mouse = Marshal.PtrToStructure<MouseHook>(data);
            if (InputShare.IsPhysical(mouse.Extra, mouse.Flags, 1))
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

    public bool Park(Point point)
    {
        _park ??= new HwndSource(new HwndSourceParameters("OwO cursor parking")
        {
            Width = 3, Height = 3, WindowStyle = unchecked((int)0x80000000),
            ExtendedWindowStyle = 0x08000080, // No activation or taskbar entry.
            UsesPerPixelOpacity = true,
        });
        _park.RootVisual = new Border { Background = new SolidColorBrush(Color.FromArgb(1, 0, 0, 0)) };
        _park.AddHook(NoCursor);
        if (!SetWindowPos(_park.Handle, new nint(-1), (int)point.X - 1, (int)point.Y - 1, 3, 3, 0x50))
            return false;
        var placed = Place(point);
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
            if (Blocked) return false;
        }
        if (tracked && packet.B == 0 && !_injected.Contains(id)) return true;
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
        if (kind == InputKind.Wheel)
            return SendMouse(value == 0 ? 0x800u : 0x1000u, unchecked((uint)code));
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
        GetWindowThreadProcessId(foreground, out var pid);
        if (pid != (uint)Environment.ProcessId)
        {
            var process = OpenProcess(0x1000, false, pid);
            if (process == 0) Blocked = true;
            else
            {
                try { Blocked = Integrity(process) is not { } level || _integrity is not { } own || level > Math.Min(own, 0x2FFF); }
                finally { CloseHandle(process); }
            }
        }
        if (DwmGetWindowAttribute(foreground, 9, out var area, Marshal.SizeOf<Rectangle>()) != 0
            && !GetWindowRect(foreground, out area)) return;
        if (area.Right <= area.Left || area.Bottom <= area.Top) return;
        var window = area.Bounds;
        var screen = Desktop.ScreenAt(new(window.Left + window.Width / 2, window.Top + window.Height / 2)).Bounds;
        FullScreen = window.Contains(screen) && (!IsZoomed(foreground) || (GetWindowLong(foreground, -16) & 0x00C00000) == 0);
    }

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
