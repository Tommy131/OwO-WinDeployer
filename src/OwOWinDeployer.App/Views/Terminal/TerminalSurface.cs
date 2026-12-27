using System.Globalization;
using System.Windows;
using System.Windows.Input;
using System.Windows.Media;
using System.Windows.Threading;
using OwOWinDeployer.App.Services;

namespace OwOWinDeployer.App.Views.Terminal;

/// <summary>Renders a <see cref="VtScreen"/> as a monospaced grid and turns keyboard / wheel input into the
/// VT byte sequences a PTY expects. It owns no process — the host wires <see cref="Send"/> to the PTY's input
/// and <see cref="ViewportChanged"/> to the PTY resize. Two looks: a green-phosphor "hacker" palette (default)
/// or the plain theme palette.</summary>
public sealed class TerminalSurface : FrameworkElement
{
    private VtScreen? _screen;
    private bool _hacker = true;
    private readonly Typeface _typeface = new(new FontFamily("Cascadia Mono, Consolas, Consolas"),
        FontStyles.Normal, FontWeights.Normal, FontStretches.Normal);
    private const double FontSize = 14.0;
    /// <summary>Space between the edge of the element and the cell grid. The host cuts the surface to rounded
    /// corners, which would take the first character of the first and last row.</summary>
    internal const double Inset = 8;
    private double _cw = 8, _ch = 16;
    private int _cols = 80, _rows = 25;
    private long _lastVersion = -1;
    private int _scrollOffset;
    private bool _caretOn = true;
    private int _caretTick;
    private readonly DispatcherTimer _timer;
    private (int Col, int Row)? _selStart, _selEnd;
    private bool _selecting;
    private VtScreen.Frame? _lastFrame;

    /// <summary>VT input bytes to forward to the PTY (keystrokes, paste, control codes).</summary>
    public event Action<string>? Send;
    /// <summary>Raised when the pixel size maps to a new (cols, rows) cell grid.</summary>
    public event Action<int, int>? ViewportChanged;
    /// <summary>Raised when the user presses Ctrl+Shift+Esc to move keyboard focus out of the terminal.</summary>
    public event Action? LeaveFocusRequested;

    public bool HasSelection => _selStart.HasValue && _selEnd.HasValue && _selStart.Value != _selEnd.Value;

    public TerminalSurface()
    {
        ClipToBounds = true;
        Cursor = Cursors.IBeam;
        SnapsToDevicePixels = true;
        IsManipulationEnabled = true;
        Measure();
        _timer = new DispatcherTimer { Interval = TimeSpan.FromMilliseconds(33) };
        _timer.Tick += OnTick;
        Loaded += (_, _) => _timer.Start();
        Unloaded += (_, _) => _timer.Stop();
    }

    /// <summary>The cell of the terminal cursor, in element coordinates. The host keeps its input box there, so
    /// the input method opens its window at the cursor.</summary>
    internal Rect CursorCell { get; private set; }
    internal event Action? CursorCellChanged;

    public void SetScreen(VtScreen screen) { _screen = screen; _lastVersion = -1; _scrollOffset = 0; InvalidateVisual(); }

    public bool Hacker
    {
        get => _hacker;
        set { _hacker = value; InvalidateVisual(); }
    }

    private bool _transparentBg;
    /// <summary>When true the surface paints a transparent (still hit-testable) base so a backdrop layer
    /// (code-rain) shows through the empty cells; independent of the <see cref="Hacker"/> palette.</summary>
    public bool TransparentBg
    {
        get => _transparentBg;
        set { _transparentBg = value; InvalidateVisual(); }
    }

    private void Measure()
    {
        var dpi = VisualTreeHelper.GetDpi(this).PixelsPerDip;
        var ft = new FormattedText(new string('M', 10), CultureInfo.InvariantCulture, FlowDirection.LeftToRight,
            _typeface, FontSize, Brushes.White, dpi);
        _cw = Math.Max(1, ft.WidthIncludingTrailingWhitespace / 10);
        _ch = Math.Max(1, ft.Height);
    }

    private void OnTick(object? sender, EventArgs e)
    {
        if (_screen == null) return;
        var v = _screen.Version;
        // Snap to the bottom whenever new output arrives, so a streaming command stays in view.
        if (v != _lastVersion) { _scrollOffset = 0; _lastVersion = v; InvalidateVisual(); }
        if (++_caretTick >= 16) { _caretTick = 0; _caretOn = !_caretOn; if (InputFocused) InvalidateVisual(); }
    }

    protected override void OnRenderSizeChanged(SizeChangedInfo info)
    {
        base.OnRenderSizeChanged(info);
        Measure();
        var (cols, rows) = CellGrid(info.NewSize);
        if (cols != _cols || rows != _rows) { _cols = cols; _rows = rows; ViewportChanged?.Invoke(cols, rows); }
        InvalidateVisual();
    }

    private (int cols, int rows) CellGrid(Size size) =>
        (Math.Max(2, (int)((size.Width - 2 * Inset) / _cw)), Math.Max(1, (int)((size.Height - 2 * Inset) / _ch)));

    protected override void OnDpiChanged(DpiScale oldDpi, DpiScale newDpi)
    {
        base.OnDpiChanged(oldDpi, newDpi);
        ReportSize();
        InvalidateVisual();
    }

    /// <summary>Force a viewport report from the current pixel size — the host calls this once after layout so
    /// the PTY starts at the true grid size (avoids a start-at-80 then resize that desyncs line wrapping).</summary>
    public void ReportSize()
    {
        if (ActualWidth < 1 || ActualHeight < 1) return;
        Measure();
        (_cols, _rows) = CellGrid(new Size(ActualWidth, ActualHeight));
        ViewportChanged?.Invoke(_cols, _rows);
    }

    // ── palette ─────────────────────────────────────────────────────────────────
    internal Color DefaultBg => _hacker ? Color.FromRgb(0x06, 0x0A, 0x06) : ResColor("CardBg", Color.FromRgb(0x1E, 0x1E, 0x1E));
    internal Color DefaultFg => _hacker ? Color.FromRgb(0x3D, 0xFF, 0x74) : ResColor("TextPrimary", Color.FromRgb(0xDD, 0xDD, 0xDD));
    private Color CursorColor => _hacker ? Color.FromRgb(0x8C, 0xFF, 0xB0) : ResColor("Accent", Color.FromRgb(0x4D, 0x9D, 0xFF));

    private static Color ResColor(string key, Color fallback)
        => Application.Current?.TryFindResource(key) is SolidColorBrush b ? b.Color : fallback;

    private static Color FromRgb(int rgb) => Color.FromRgb((byte)(rgb >> 16), (byte)(rgb >> 8), (byte)rgb);

    protected override void OnRender(DrawingContext dc)
    {
        var dpi = VisualTreeHelper.GetDpi(this).PixelsPerDip;
        var bg = DefaultBg;
        var fg = DefaultFg;
        // Transparent (but hit-testable) base when a backdrop is behind, so the code-rain shows through empty
        // cells; otherwise an opaque background in the current palette.
        dc.DrawRectangle(_transparentBg ? Brushes.Transparent : new SolidColorBrush(bg), null, new Rect(0, 0, ActualWidth, ActualHeight));
        if (_screen == null) return;

        var frame = _screen.Snapshot(_scrollOffset);
        var cols = frame.Cols; var rows = frame.Rows;
        TrackCursor(frame);
        dc.PushTransform(new TranslateTransform(Inset, Inset));   // the background above still fills the element

        for (var r = 0; r < rows; r++)
        {
            var y = r * _ch;
            var c = 0;
            while (c < cols)
            {
                var cell = frame.Cells[r * cols + c];
                if ((cell.Flags & VtCell.WideCont) != 0) { c++; continue; }   // covered by its lead cell
                var (cf, cb) = Resolve(cell, fg, bg);
                if ((cell.Flags & VtCell.Wide) != 0)
                {
                    // Draw each double-width glyph individually at its exact grid x so glyph advance
                    // (which may not be exactly 2×_cw) never accumulates drift along the row.
                    var wx = c * _cw;
                    if (cb != bg) dc.DrawRectangle(new SolidColorBrush(cb), null, new Rect(wx, y, 2 * _cw + 0.5, _ch + 0.5));
                    var wft = new FormattedText(cell.Ch.ToString(), CultureInfo.InvariantCulture, FlowDirection.LeftToRight,
                        _typeface, FontSize, new SolidColorBrush(cf), dpi);
                    if ((cell.Flags & VtCell.Bold) != 0) wft.SetFontWeight(FontWeights.Bold);
                    if ((cell.Flags & VtCell.Underline) != 0) wft.SetTextDecorations(TextDecorations.Underline);
                    dc.DrawText(wft, new Point(wx, y));
                    c += 2;
                    continue;
                }
                // Coalesce a run of same-attribute narrow cells into one draw.
                var start = c;
                var run = new System.Text.StringBuilder();
                while (c < cols)
                {
                    var n = frame.Cells[r * cols + c];
                    if ((n.Flags & (VtCell.Wide | VtCell.WideCont)) != 0) break;
                    var (nf, nb) = Resolve(n, fg, bg);
                    if (nf != cf || nb != cb || (n.Flags & VtCell.Underline) != (cell.Flags & VtCell.Underline)) break;
                    run.Append(n.Ch == '\0' ? ' ' : n.Ch);
                    c++;
                }
                var x = start * _cw;
                var w = (c - start) * _cw;
                if (cb != bg) dc.DrawRectangle(new SolidColorBrush(cb), null, new Rect(x, y, w + 0.5, _ch + 0.5));
                var text = run.ToString();
                if (text.Trim().Length > 0)
                {
                    var ft = new FormattedText(text, CultureInfo.InvariantCulture, FlowDirection.LeftToRight,
                        _typeface, FontSize, new SolidColorBrush(cf), dpi);
                    if ((cell.Flags & VtCell.Bold) != 0) ft.SetFontWeight(FontWeights.Bold);
                    if ((cell.Flags & VtCell.Underline) != 0) ft.SetTextDecorations(TextDecorations.Underline);
                    dc.DrawText(ft, new Point(x, y));
                }
            }
        }

        if (frame.CursorVisible && InputFocused && _caretOn)
        {
            var cx = frame.CursorX * _cw;
            var cy = frame.CursorY * _ch;
            var idx = frame.CursorY * cols + frame.CursorX;
            var cw = idx >= 0 && idx < frame.Cells.Length && (frame.Cells[idx].Flags & VtCell.Wide) != 0 ? 2 * _cw : _cw;
            dc.DrawRectangle(new SolidColorBrush(CursorColor) { Opacity = 0.6 }, null, new Rect(cx, cy, cw, _ch));
        }

        _lastFrame = frame;
        if (HasSelection)
        {
            var ((sc, sr), (ec, er)) = NormalizeSelection(_selStart!.Value, _selEnd!.Value);
            var selBrush = new SolidColorBrush(ResColor("Accent", Color.FromRgb(0x4D, 0x9D, 0xFF))) { Opacity = 0.35 };
            for (var r = Math.Max(0, sr); r <= Math.Min(rows - 1, er); r++)
            {
                var c0 = r == sr ? sc : 0;
                var c1 = r == er ? ec : cols - 1;
                if (c1 >= c0)
                    dc.DrawRectangle(selBrush, null, new Rect(c0 * _cw, r * _ch, (c1 - c0 + 1) * _cw, _ch));
            }
        }

        dc.Pop();
    }

    private void TrackCursor(VtScreen.Frame frame)
    {
        var (viewCols, viewRows) = CellGrid(new Size(ActualWidth, ActualHeight));
        var (col, row) = CursorPlace(frame, _scrollOffset, viewCols, viewRows);
        var cell = new Rect(Inset + col * _cw, Inset + row * _ch, _cw, _ch);
        if (cell == CursorCell) return;
        CursorCell = cell;
        CursorCellChanged?.Invoke();
    }

    /// <summary>Column and row of the cursor in the view, also while a program hides it: full-screen programs do
    /// that and still expect input there. Scrolled back past the cursor, the place stays on the last row.</summary>
    internal static (int Col, int Row) CursorPlace(VtScreen.Frame frame, int scrollOffset, int viewCols, int viewRows)
    {
        // A position restored after the window has shrunk can lie outside the grid.
        var col = Math.Clamp(frame.CursorX, 0, frame.Cols - 1);
        var row = Math.Clamp(frame.CursorY, 0, frame.Rows - 1) + Math.Clamp(scrollOffset, 0, frame.Scrollback);
        // On the second half of a double-width character, take the first.
        if (row < frame.Rows && col > 0 && (frame.Cells[row * frame.Cols + col].Flags & VtCell.WideCont) != 0) col--;
        return (Math.Min(col, viewCols - 1), Math.Min(row, viewRows - 1));
    }

    private (Color fg, Color bg) Resolve(VtCell cell, Color defFg, Color defBg)
    {
        var f = cell.Fg < 0 ? defFg : FromRgb(cell.Fg);
        var b = cell.Bg < 0 ? defBg : FromRgb(cell.Bg);
        if ((cell.Flags & VtCell.Inverse) != 0) return (b, f);
        // A program that sets the ground as well knows what it does.
        return (cell.Bg < 0 ? Readable(f, b) : f, b);
    }

    private const double LeastContrast = 4.5;
    private static readonly Dictionary<(Color, Color), Color> Darker = new();

    /// <summary>Programs choose their colours for a black screen: yellow or light grey cannot be read on a white one. There
    /// the text gets darker, in the same hue, until it can.</summary>
    internal static Color Readable(Color text, Color ground)
    {
        if (Luminance(ground) < 0.4) return text;
        if (Darker.TryGetValue((text, ground), out var known)) return known;
        var found = text;
        for (var share = 1.0; Contrast(found, ground) < LeastContrast && share > 0; share -= 0.02)
            found = Color.FromRgb((byte)(text.R * share), (byte)(text.G * share), (byte)(text.B * share));
        // A picture drawn with coloured text has any number of colours.
        if (Darker.Count > 4000) Darker.Clear();
        return Darker[(text, ground)] = found;
    }

    private static double Contrast(Color a, Color b)
    {
        double x = Luminance(a), y = Luminance(b);
        return (Math.Max(x, y) + 0.05) / (Math.Min(x, y) + 0.05);
    }

    private static double Luminance(Color c)
    {
        static double Part(byte v) { var x = v / 255.0; return x <= 0.04045 ? x / 12.92 : Math.Pow((x + 0.055) / 1.055, 2.4); }
        return 0.2126 * Part(c.R) + 0.7152 * Part(c.G) + 0.0722 * Part(c.B);
    }

    // ── input ────────────────────────────────────────────────────────────────
    // Keyboard + IME text is captured by a hidden TextBox in the host view (a bare FrameworkElement has no
    // TSF text store, so IME-composed CJK never commits to it). The view forwards that TextBox's committed
    // text via SendText and its key events via HandleKey. This surface is not focusable: with the focus on it,
    // the input method has no text field and opens its window in the corner of the screen.

    /// <summary>True while the host's hidden input box holds focus — the cursor is drawn only then.</summary>
    public bool InputFocused
    {
        get => _inputFocused;
        set { if (_inputFocused != value) { _inputFocused = value; InvalidateVisual(); } }
    }
    private bool _inputFocused;

    /// <summary>Raised on click so the host can move keyboard/IME focus to its hidden input box.</summary>
    public event Action? FocusRequested;

    protected override void OnMouseDown(MouseButtonEventArgs e)
    {
        FocusRequested?.Invoke();
        if (e.ChangedButton == MouseButton.Left && _lastFrame is { } frame)
        {
            var pt = e.GetPosition(this);
            var cell = PointToCell(pt, frame.Cols, frame.Rows);
            if (e.ClickCount == 2)
            {
                SelectWord(frame, cell.Col, cell.Row);
                _selecting = false;
            }
            else
            {
                _selStart = _selEnd = cell;
                _selecting = true;
                CaptureMouse();
            }
            InvalidateVisual();
            e.Handled = true;
        }
        else if (e.ChangedButton == MouseButton.Right)
        {
            // Let ContextMenu open on right-click.
            base.OnMouseDown(e);
            return;
        }
        else
        {
            e.Handled = true;
        }
        base.OnMouseDown(e);
    }

    protected override void OnMouseMove(MouseEventArgs e)
    {
        if (_selecting && _lastFrame is { } frame)
        {
            var cell = PointToCell(e.GetPosition(this), frame.Cols, frame.Rows);
            if (_selEnd != cell)
            {
                _selEnd = cell;
                InvalidateVisual();
            }
            e.Handled = true;
        }
        base.OnMouseMove(e);
    }

    protected override void OnMouseUp(MouseButtonEventArgs e)
    {
        if (_selecting)
        {
            _selecting = false;
            ReleaseMouseCapture();
            e.Handled = true;
        }
        base.OnMouseUp(e);
    }

    private (int Col, int Row) PointToCell(Point p, int cols, int rows)
    {
        var col = Math.Clamp((int)((p.X - Inset) / _cw), 0, Math.Max(0, cols - 1));
        var row = Math.Clamp((int)((p.Y - Inset) / _ch), 0, Math.Max(0, rows - 1));
        return (col, row);
    }

    private static ((int Col, int Row) Start, (int Col, int Row) End) NormalizeSelection((int Col, int Row) a, (int Col, int Row) b)
        => a.Row < b.Row || (a.Row == b.Row && a.Col <= b.Col) ? (a, b) : (b, a);

    private void SelectWord(VtScreen.Frame frame, int col, int row)
    {
        static bool IsWord(char ch) => char.IsLetterOrDigit(ch) || ch is '_' or '-' or '.' or '/';
        var baseIdx = row * frame.Cols;
        if (baseIdx + col >= frame.Cells.Length) return;
        if (!IsWord(frame.Cells[baseIdx + col].Ch)) { _selStart = _selEnd = (col, row); return; }
        var l = col; while (l > 0 && IsWord(frame.Cells[baseIdx + l - 1].Ch)) l--;
        var r = col; while (r + 1 < frame.Cols && IsWord(frame.Cells[baseIdx + r + 1].Ch)) r++;
        _selStart = (l, row);
        _selEnd = (r, row);
    }

    public void SelectAll()
    {
        if (_lastFrame is not { } frame) return;
        _selStart = (0, 0);
        _selEnd = (Math.Max(0, frame.Cols - 1), Math.Max(0, frame.Rows - 1));
        InvalidateVisual();
    }

    public void ClearSelection()
    {
        if (!HasSelection && !_selStart.HasValue) return;
        _selStart = _selEnd = null;
        InvalidateVisual();
    }

    public string GetSelectedText()
    {
        if (!HasSelection || _lastFrame is not { } frame) return "";
        var ((sc, sr), (ec, er)) = NormalizeSelection(_selStart!.Value, _selEnd!.Value);
        var sb = new System.Text.StringBuilder();
        for (var r = Math.Max(0, sr); r <= Math.Min(frame.Rows - 1, er); r++)
        {
            var c0 = r == sr ? sc : 0;
            var c1 = r == er ? ec : frame.Cols - 1;
            var line = new System.Text.StringBuilder();
            for (var c = Math.Max(0, c0); c <= Math.Min(frame.Cols - 1, c1); c++)
            {
                var cell = frame.Cells[r * frame.Cols + c];
                if ((cell.Flags & VtCell.WideCont) != 0) continue;
                line.Append(cell.Ch == '\0' ? ' ' : cell.Ch);
            }
            if (r > sr) sb.AppendLine();
            sb.Append(line.ToString().TrimEnd());
        }
        return sb.ToString();
    }

    public void CopySelection()
    {
        var text = GetSelectedText();
        if (string.IsNullOrEmpty(text)) return;
        try { Clipboard.SetText(text); } catch { /* clipboard busy */ }
    }

    protected override void OnMouseWheel(MouseWheelEventArgs e)
    {
        ScrollHistory(e.Delta > 0 ? 3 : -3);
        e.Handled = true;
    }

    private void ScrollHistory(int lines)
    {
        _scrollOffset = Math.Max(0, _scrollOffset + lines);
        if (_screen != null) _scrollOffset = Math.Min(_scrollOffset, _screen.Snapshot(_scrollOffset).Scrollback + 3);
        _lastVersion = _screen?.Version ?? _lastVersion;   // don't let the timer immediately snap us back this tick
        InvalidateVisual();
    }

    // ── a finger pulls the history ───────────────────────────────────────────
    private double _pulled;
    private bool _panned;

    protected override void OnManipulationStarting(ManipulationStartingEventArgs e)
    {
        (_pulled, _panned) = (0, false);
        e.ManipulationContainer = this;
        e.Mode = ManipulationModes.TranslateY;
        e.Handled = true;
    }

    protected override void OnManipulationDelta(ManipulationDeltaEventArgs e)
    {
        e.Handled = true;
        _panned |= Math.Abs(e.CumulativeManipulation.Translation.Y) >= Behaviors.TouchGestures.Slop;
        if (!_panned) return;
        _pulled += e.DeltaManipulation.Translation.Y;
        var lines = (int)(_pulled / _ch);
        if (lines == 0) return;
        _pulled -= lines * _ch;
        ScrollHistory(lines);   // pulled down, older lines come into view
    }

    protected override void OnManipulationInertiaStarting(ManipulationInertiaStartingEventArgs e)
    {
        e.TranslationBehavior.DesiredDeceleration = 0.002;
        e.Handled = true;
    }

    protected override void OnManipulationCompleted(ManipulationCompletedEventArgs e)
    {
        // A tap: hand it on as a click, which takes the focus.
        if (!_panned && !e.IsInertial) e.Cancel();
        e.Handled = true;
    }

    /// <summary>Forward committed text (regular typing OR an IME commit) to the shell. Called by the host view
    /// from its hidden input box; ESC is dropped (it arrives via the Escape key as a VT sequence instead).</summary>
    public void SendText(string text)
    {
        if (!string.IsNullOrEmpty(text) && text != "\x1b") Send?.Invoke(text);
    }

    /// <summary>Translate a key into the VT byte sequence the shell expects (arrows, Home/End, Ctrl+letter,
    /// paste, scrollback paging). Returns true and marks the event handled when it consumed the key. Public so
    /// the host's hidden input box can route its key events here while keeping this surface display-only.</summary>
    public bool HandleKey(KeyEventArgs e)
    {
        var ctrl = (Keyboard.Modifiers & ModifierKeys.Control) != 0;
        var shift = (Keyboard.Modifiers & ModifierKeys.Shift) != 0;
        var alt = (Keyboard.Modifiers & ModifierKeys.Alt) != 0;

        // Shift+PageUp/Down scroll the scrollback instead of going to the shell.
        if (shift && e.Key is Key.PageUp or Key.PageDown)
        {
            _scrollOffset = Math.Max(0, _scrollOffset + (e.Key == Key.PageUp ? _rows - 1 : -(_rows - 1)));
            _lastVersion = _screen?.Version ?? _lastVersion;
            InvalidateVisual(); e.Handled = true; return true;
        }

        if (ctrl && !alt)
        {
            // Leave Ctrl+K to the global search shortcut and Ctrl+Shift+Esc to exit the terminal.
            if (e.Key == Key.K) { e.Handled = false; return false; }
            if (e.Key == Key.Escape && shift) { LeaveFocusRequested?.Invoke(); e.Handled = true; return true; }
            if (e.Key == Key.V) { PasteFromClipboard(); e.Handled = true; return true; }
            if (e.Key == Key.C && shift) { CopySelection(); e.Handled = true; return true; }
            if (e.Key == Key.C && HasSelection) { CopySelection(); ClearSelection(); e.Handled = true; return true; }
            if (e.Key >= Key.A && e.Key <= Key.Z) { Send?.Invoke(((char)(e.Key - Key.A + 1)).ToString()); e.Handled = true; return true; }
        }

        string? seq = e.Key switch
        {
            Key.Enter => "\r",
            Key.Back => "\x7f",
            Key.Tab => "\t",
            Key.Escape => "\x1b",
            Key.Up => "\x1b[A",
            Key.Down => "\x1b[B",
            Key.Right => "\x1b[C",
            Key.Left => "\x1b[D",
            Key.Home => "\x1b[H",
            Key.End => "\x1b[F",
            Key.Insert => "\x1b[2~",
            Key.Delete => "\x1b[3~",
            Key.PageUp => "\x1b[5~",
            Key.PageDown => "\x1b[6~",
            _ => null,
        };
        if (seq != null) { Send?.Invoke(seq); e.Handled = true; return true; }
        return false;
    }

    public void PasteFromClipboard() => Paste();

    private void Paste()
    {
        try
        {
            if (!Clipboard.ContainsText()) return;
            var raw = Clipboard.GetText();
            var lines = raw.Replace("\r\n", "\n").Replace('\r', '\n').Split('\n');
            if (lines.Length > 1)
            {
                var body = OwOWinDeployer.Core.I18n.Localizer.Format("term.pasteMultiLineBody", lines.Length);
                if (!Dialogs.ConfirmDanger(body,
                        OwOWinDeployer.Core.I18n.Localizer.T("term.pasteMultiLineTitle"),
                        OwOWinDeployer.Core.I18n.Localizer.T("term.menu.paste")))
                    return;
            }
            var t = raw.Replace("\r\n", "\r").Replace('\n', '\r');
            Send?.Invoke(t);
        }
        catch { /* clipboard busy */ }
    }
}
