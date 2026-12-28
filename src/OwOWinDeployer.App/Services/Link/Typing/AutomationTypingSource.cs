using System.Diagnostics;
using System.Runtime.InteropServices;
using System.Text;
using System.Windows;
using System.Windows.Automation;
using System.Windows.Automation.Text;

namespace OwOWinDeployer.App.Services.Link.Typing;

internal readonly record struct TypingTarget(nint Window, int Process);
internal readonly record struct TypingRead(TypingSnapshot? Snapshot, string? Unsupported = null, bool Deferred = false);
internal interface ITypingSource
{
    TypingTarget Target();
    bool IsInteractive();
    TypingRead Read(TypingTarget target);
}

internal static class TypingPrivacy
{
    private static readonly HashSet<string> Excluded = new(StringComparer.OrdinalIgnoreCase)
    {
        "1password", "1password-beta", "bitwarden", "keepass", "keepassxc", "keeperpasswordmanager",
        "dashlane", "lastpass", "enpass", "nordpass", "protonpass", "roboform", "roboform-editor",
        "windowsterminal", "openconsole", "conhost", "cmd", "powershell", "pwsh", "mintty", "wezterm-gui",
        "alacritty", "kitty", "putty", "mobaxterm", "tabby", "mstsc", "msrdc", "msrdcw", "vmconnect",
        "anydesk", "teamviewer", "rustdesk", "wfreerdp", "vncviewer", "tvnviewer", "parsecd", "remotedesktop",
        "wfica32", "moonlight", "sunloginclient", "todesk", "todesk_client", "termius", "mremoteng",
        "securecrt", "xshell", "royalts", "ultraviewer_desktop", "nxplayer.bin", "nomachine", "hyper", "warp",
        "ghostty", "conemu", "conemu64", "windowsterminalpreview", "keepass2", "strongbox", "passwordsafe", "pwsafe",
        "logonui", "consent", "credentialuibroker", "windowsinternal.composableshell.experiences.textinput.inputapp",
    };

    internal static bool WindowAllowed(bool own, string process, string windowClass, uint? affinity)
        => !own && affinity == 0 && process.Length != 0 && windowClass.Length != 0 && !Excluded.Contains(process)
           && windowClass is not ("ConsoleWindowClass" or "CASCADIA_HOSTING_WINDOW_CLASS" or "TscShellContainerClass"
               or "RAIL_WINDOW" or "TSSHELLWND" or "Credential Dialog Xaml Host");

    internal static bool? PasswordStyle(string kind, int? style)
        => style is not { } value || kind.Length == 0 ? null
            : !kind.Equals("Button", StringComparison.OrdinalIgnoreCase)
                && !kind.Equals("Static", StringComparison.OrdinalIgnoreCase)
                && !kind.Equals("ComboBox", StringComparison.OrdinalIgnoreCase)
                && !kind.Equals("ListBox", StringComparison.OrdinalIgnoreCase)
                && !kind.Equals("ScrollBar", StringComparison.OrdinalIgnoreCase)
                && (value & 0x20) != 0;

    internal static bool Readable(bool document, bool readOnlyStyle, bool? value, bool? text)
        => !readOnlyStyle && value != true && text != true && (!document || text == false || value == false);

    internal static bool TerminalName(string value)
        => value.Contains("xterm", StringComparison.OrdinalIgnoreCase)
           || value.Contains("terminal", StringComparison.OrdinalIgnoreCase);

    internal static bool TerminalPath<T>(T node, Func<T, (string Class, string Id)> names, Func<T, T?> parent) where T : class
    {
        try
        {
            T? current = node;
            for (var depth = 0; depth <= 6 && current != null; depth++)
            {
                var (kind, id) = names(current);
                if (TerminalName(kind) || TerminalName(id)) return true;
                if (depth < 6) current = parent(current);
            }
            return false;
        }
        catch (Exception) { return true; }
    }

    internal static bool FieldAllowed(bool? password, bool? nativePassword) => password == false && nativePassword == false;
}

internal sealed class AutomationTypingSource : ITypingSource
{
    private const int MaxRead = 8192;
    private readonly PasswordFields _passwords = new();

    public bool IsInteractive()
    {
        const uint readObjects = 1;
        var desktop = OpenInputDesktop(0, false, readObjects);
        if (desktop == 0) return false;
        try
        {
            var name = new StringBuilder(64);
            return GetUserObjectInformation(desktop, 2, name, 128, out _)
                && name.ToString().Equals("Default", StringComparison.OrdinalIgnoreCase);
        }
        finally { CloseDesktop(desktop); }
    }

    public TypingTarget Target()
    {
        var window = GetForegroundWindow();
        GetWindowThreadProcessId(window, out var process);
        return new(window, (int)process);
    }

    public TypingRead Read(TypingTarget target)
    {
        if (target.Window == 0 || target.Process <= 0 || target.Process == Environment.ProcessId || target != Target() || !IsInteractive()) return default;
        try
        {
            using var process = Process.GetProcessById(target.Process);
            var program = process.ProcessName;
            if (!TypingPrivacy.WindowAllowed(false, program, WindowClass(target.Window),
                    GetWindowDisplayAffinity(target.Window, out var affinity) ? affinity : null)) return default;

            var thread = GetWindowThreadProcessId(target.Window, out _);
            var gui = new GuiThreadInfo { Size = Marshal.SizeOf<GuiThreadInfo>() };
            if (!GetGUIThreadInfo(thread, ref gui) || gui.Focus == 0) return default;
            var element = AutomationElement.FocusedElement;
            if (element == null || element.Current.ProcessId != target.Process || !element.Current.HasKeyboardFocus) return default;
            var localHandle = (nint)element.Current.NativeWindowHandle;
            var kind = element.Current.ControlType;
            var runtimeId = element.GetRuntimeId();
            if (runtimeId is not { Length: > 0 and <= 64 }) return default;
            var id = string.Join(".", runtimeId);
            var password = element.GetCurrentPropertyValue(AutomationElement.IsPasswordProperty, true) as bool?;
            var focusStyle = NativeStyle(gui.Focus);
            var elementStyle = localHandle == 0 ? focusStyle : NativeStyle(localHandle);
            var nativeFocus = TypingPrivacy.PasswordStyle(focusStyle.Kind, focusStyle.Style);
            var nativeElement = TypingPrivacy.PasswordStyle(elementStyle.Kind, elementStyle.Style);
            if (_passwords.Exclude(target, id, password == true || nativeFocus == true || nativeElement == true,
                    window => IsWindow(window.Window) && GetWindowThreadProcessId(window.Window, out var owner) != 0 && owner == window.Process)
                || !TypingPrivacy.FieldAllowed(password, nativeFocus)
                || !TypingPrivacy.FieldAllowed(password, nativeElement)) return default;
            if (kind != ControlType.Edit && kind != ControlType.Document || IsTerminal(element)) return default;

            var field = target.Window.ToString() + ":" + id;
            var nativeEdit = IsNativeEdit(elementStyle.Kind);
            var single = kind == ControlType.Edit && (!nativeEdit || (elementStyle.Style & 4) == 0);
            var readOnly = IsNativeEdit(focusStyle.Kind) && (focusStyle.Style & 0x800) != 0
                || nativeEdit && (elementStyle.Style & 0x800) != 0;
            var value = element.TryGetCurrentPattern(ValuePattern.Pattern, out var valuePattern) ? (ValuePattern)valuePattern : null;
            if (readOnly || value?.Current.IsReadOnly == true) return default;
            TypingSnapshot? snapshot = null;
            if (element.TryGetCurrentPattern(TextPattern.Pattern, out var textPattern))
            {
                var pattern = (TextPattern)textPattern;
                var selection = pattern.GetSelection();
                if (selection.Length > 1 || selection.Length == 1 && selection[0].CompareEndpoints(TextPatternRangeEndpoint.Start,
                        selection[0], TextPatternRangeEndpoint.End) != 0) return new(null, Deferred: true);
                if (selection.Length != 1) return new(null, program);
                if (!TypingPrivacy.Readable(kind == ControlType.Document, readOnly, value?.Current.IsReadOnly,
                        selection[0].GetAttributeValue(TextPattern.IsReadOnlyAttribute) as bool?)) return default;
                var document = pattern.DocumentRange;
                var text = document.GetText(MaxRead + 1);
                var prefix = document.Clone();
                prefix.MoveEndpointByRange(TextPatternRangeEndpoint.End, selection[0], TextPatternRangeEndpoint.Start);
                var caret = prefix.GetText(MaxRead + 1);
                if (text.Length <= MaxRead && text.StartsWith(caret, StringComparison.Ordinal))
                    snapshot = new(field, text, caret.Length, single);
            }
            else if (value?.Current.Value is { Length: <= MaxRead } content)
                snapshot = new(field, content, null, single);
            if (target != Target() || !IsInteractive() || !element.Current.HasKeyboardFocus
                || element.GetCurrentPropertyValue(AutomationElement.IsPasswordProperty, true) is not false
                || !GetWindowDisplayAffinity(target.Window, out affinity) || affinity != 0) return default;
            return snapshot == null ? new(null, program) : new(snapshot);
        }
        catch (Exception ex) when (ex is COMException or InvalidOperationException or ArgumentException or System.ComponentModel.Win32Exception)
        { return default; }
    }

    internal static bool FullScreen(IReadOnlyList<DesktopMonitor> monitors)
    {
        if (UserPresence.FullScreenActivity) return true;
        var window = GetForegroundWindow();
        if (window == 0 || window == GetShellWindow() || WindowClass(window) is "Progman" or "WorkerW"
            || !GetWindowRect(window, out var rect)) return false;
        var windowBounds = new Rect(rect.Left, rect.Top, Math.Max(0, rect.Right - rect.Left), Math.Max(0, rect.Bottom - rect.Top));
        return monitors.Any(m => CoversScreen(windowBounds, m.Bounds, IsZoomed(window), (GetWindowLong(window, -16) & 0x00C00000) != 0));
    }

    internal static bool CoversScreen(Rect window, Rect screen, bool maximized, bool caption)
        => !(maximized && caption) && window.Contains(screen);

    private static string WindowClass(nint hwnd)
    {
        var buffer = new StringBuilder(128);
        return GetClassName(hwnd, buffer, buffer.Capacity) == 0 ? "" : buffer.ToString();
    }

    private static (string Kind, int? Style) NativeStyle(nint hwnd)
    {
        var kind = WindowClass(hwnd);
        var style = GetWindowLong(hwnd, -16);
        return (kind, style == 0 && Marshal.GetLastPInvokeError() != 0 ? null : style);
    }

    private static bool IsTerminal(AutomationElement element)
        => TypingPrivacy.TerminalPath(element, node => (node.Current.ClassName, node.Current.AutomationId),
            TreeWalker.RawViewWalker.GetParent);

    private static bool IsNativeEdit(string kind)
        => kind.Equals("Edit", StringComparison.OrdinalIgnoreCase) || kind.StartsWith("RichEdit", StringComparison.OrdinalIgnoreCase)
           || kind.StartsWith("WindowsForms10.EDIT.", StringComparison.OrdinalIgnoreCase);

    [StructLayout(LayoutKind.Sequential)]
    private struct RectData { public int Left, Top, Right, Bottom; }
    [StructLayout(LayoutKind.Sequential)]
    private struct GuiThreadInfo
    {
        public int Size, Flags;
        public nint Active, Focus, Capture, MenuOwner, MoveSize, Caret;
        public RectData CaretRect;
    }
    [DllImport("user32.dll")] private static extern nint OpenInputDesktop(uint flags, bool inherit, uint access);
    [DllImport("user32.dll")] private static extern bool CloseDesktop(nint desktop);
    [DllImport("user32.dll", CharSet = CharSet.Unicode)]
    private static extern bool GetUserObjectInformation(nint handle, int index, StringBuilder value, uint length, out uint needed);
    [DllImport("user32.dll")] private static extern nint GetForegroundWindow();
    [DllImport("user32.dll")] private static extern nint GetShellWindow();
    [DllImport("user32.dll")] private static extern uint GetWindowThreadProcessId(nint hwnd, out uint process);
    [DllImport("user32.dll")] private static extern bool GetGUIThreadInfo(uint thread, ref GuiThreadInfo info);
    [DllImport("user32.dll")] private static extern bool GetWindowDisplayAffinity(nint hwnd, out uint affinity);
    [DllImport("user32.dll")] private static extern bool GetWindowRect(nint hwnd, out RectData rect);
    [DllImport("user32.dll", CharSet = CharSet.Unicode)] private static extern int GetClassName(nint hwnd, StringBuilder name, int count);
    [DllImport("user32.dll")] private static extern bool IsZoomed(nint hwnd);
    [DllImport("user32.dll")] private static extern bool IsWindow(nint hwnd);
    [DllImport("user32.dll", EntryPoint = "GetWindowLongW", SetLastError = true)] private static extern int GetWindowLong(nint hwnd, int index);
}


internal sealed class PasswordFields
{
    private readonly Dictionary<TypingTarget, HashSet<string>> _windows = new();
    private readonly object _gate = new();

    public bool Exclude(TypingTarget window, string field, bool password, Func<TypingTarget, bool> exists)
    {
        lock (_gate)
        {
            foreach (var gone in _windows.Keys.Where(key => !exists(key)).ToArray()) _windows.Remove(gone);
            if (!_windows.TryGetValue(window, out var fields))
            {
                if (_windows.Count >= 64) return true;
                if (!password) return false;
                _windows.Add(window, fields = []);
            }
            if (password && fields.Count < 256) fields.Add(field);
            return password || fields.Count >= 256 || fields.Contains(field);
        }
    }
}
