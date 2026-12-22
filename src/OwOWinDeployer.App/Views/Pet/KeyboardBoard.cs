using System.Globalization;
using System.Windows;
using System.Windows.Media;
using OwOWinDeployer.App.Services.Sys;

namespace OwOWinDeployer.App.Views.Pet;

/// <summary>The drawn keyboard. The caps are painted once per layout into one visual; pressed keys go into a second
/// one on top, so typing repaints only a few caps.</summary>
public sealed class KeyboardBoard : FrameworkElement
{
    public const double Unit = 16, Padding = 7;
    public const double BoardWidth = KeyMap.Width * Unit + 2 * Padding, BoardHeight = KeyMap.Height * Unit + 2 * Padding + 2;
    private const double FadeMs = 160;

    // Part of the drawing, like the colours of the owl.
    private static readonly Brush Case = Frozen("#BFD4F2"), CaseEdge = Frozen("#0B3F97"), CapSide = Frozen("#8FAAD2"), ModifierSide = Frozen("#6F8FC2"),
        Cap = Frozen("#FFFFFF"), Modifier = Frozen("#DCE8FA"), Ink = Frozen("#0B3F97"), Lit = Frozen("#1B7FE0"), LitInk = Frozen("#FFFFFF"),
        LampOff = Frozen("#7F98BE"), LampOn = Frozen("#19C37D");
    private static readonly Pen CasePen = FrozenPen(CaseEdge, 2);
    private static readonly Typeface Face = new(new FontFamily("Segoe UI, Segoe UI Symbol"), FontStyles.Normal, FontWeights.SemiBold, FontStretches.Normal);

    private readonly DrawingVisual _caps = new(), _pressed = new();
    /// <summary>Lit keys: null while held, afterwards the time left to fade out.</summary>
    private readonly Dictionary<int, double?> _lit = new();
    private Dictionary<int, KeyCap> _keys = new();
    private IntPtr _layout;
    private bool _iso;
    private LockKeys _locks;

    public KeyboardBoard()
    {
        Width = BoardWidth;
        Height = BoardHeight;
        AddVisualChild(_caps);
        AddVisualChild(_pressed);
        Loaded += (_, _) => PaintCaps();
        SetLayout(IntPtr.Zero, false);
    }

    protected override int VisualChildrenCount => 2;
    protected override Visual GetVisualChild(int index) => index == 0 ? _caps : _pressed;

    public bool HasLitKeys => _lit.Count > 0;
    public bool IsFading => _lit.Values.Any(v => v != null);
    public bool IsLit(int key) => _lit.ContainsKey(key);

    public void SetLayout(IntPtr layout, bool iso)
    {
        if (_keys.Count > 0 && layout == _layout && iso == _iso) return;
        (_layout, _iso) = (layout, iso);
        _keys = KeyMap.Build(iso).ToDictionary(k => k.Id);
        PaintCaps();
    }

    public void SetLocks(LockKeys locks)
    {
        if (locks == _locks) return;
        _locks = locks;
        PaintCaps();
    }

    /// <summary>Where a wing should touch the key, in this element's coordinates; null for keys the board does not
    /// have, such as media keys.</summary>
    public Point? TouchPoint(int key)
        => _keys.TryGetValue(key, out var cap) ? new Point(Padding + (cap.Bounds.X + cap.Bounds.Width / 2) * Unit, Padding + cap.Bounds.Y * Unit - 5) : null;   // just above, so the legend stays readable

    public void Press(int key) { if (_keys.ContainsKey(key)) { _lit[key] = null; PaintPressed(); } }
    public void Release(int key) { if (_lit.ContainsKey(key)) _lit[key] = FadeMs; }
    public void ReleaseAll() { _lit.Clear(); PaintPressed(); }

    /// <summary>Advance the fading of released keys.</summary>
    public void Advance(double ms)
    {
        if (!IsFading) return;
        foreach (var (key, left) in _lit.ToArray())
            if (left is { } time) { if (time <= ms) _lit.Remove(key); else _lit[key] = time - ms; }
        PaintPressed();
    }

    private void PaintCaps()
    {
        using var dc = _caps.RenderOpen();
        dc.DrawRoundedRectangle(Case, CasePen, new Rect(1, 1, BoardWidth - 2, BoardHeight - 2), 9, 9);
        foreach (var key in _keys.Values) Paint(dc, key, pressed: false);
        // The lamps of a real keyboard, above the number pad.
        var x = Padding + (KeyMap.NumpadX + 0.75) * Unit;
        foreach (var on in new[] { _locks.Num, _locks.Caps, _locks.Scroll })
        {
            dc.DrawEllipse(on ? LampOn : LampOff, null, new Point(x, Padding + Unit / 2), 2.6, 2.6);
            x += 1.25 * Unit;
        }
    }

    private void PaintPressed()
    {
        using var dc = _pressed.RenderOpen();
        foreach (var (id, left) in _lit)
        {
            if (!_keys.TryGetValue(id, out var key)) continue;
            dc.PushOpacity(left is { } time ? time / FadeMs : 1);
            Paint(dc, key, pressed: true);
            dc.Pop();
        }
    }

    private void Paint(DrawingContext dc, KeyCap key, bool pressed)
    {
        const double gap = 0.7, depth = 2.2;
        Geometry Shape(double bottom, double top)
        {
            Geometry Part(Rect u) => new RectangleGeometry(new Rect(Padding + u.X * Unit + gap, Padding + u.Y * Unit + gap + top, u.Width * Unit - 2 * gap, u.Height * Unit - 2 * gap - top - bottom), 2.4, 2.4);
            return key.Extra is { } extra ? Geometry.Combine(Part(key.Bounds), Part(extra), GeometryCombineMode.Union, null) : Part(key.Bounds);
        }
        // A pressed cap sits lower: its side disappears.
        dc.DrawGeometry(pressed ? Lit : key.IsModifier ? ModifierSide : CapSide, null, Shape(0, 0));
        dc.DrawGeometry(pressed ? Lit : key.IsModifier ? Modifier : Cap, null, pressed ? Shape(0, depth / 2) : Shape(depth, 0));

        var legend = key.Legend ?? KeyMap.Legend(key.Id, _layout);
        if (legend.Length == 0) return;
        var text = new FormattedText(legend, CultureInfo.InvariantCulture, FlowDirection.LeftToRight, Face, legend.Length == 1 ? 8.5 : legend.Length == 2 ? 6.5 : 5.5,
            pressed ? LitInk : Ink, VisualTreeHelper.GetDpi(this).PixelsPerDip);
        var b = key.Bounds;
        dc.DrawText(text, new Point(Padding + (b.X + b.Width / 2) * Unit - text.Width / 2, Padding + (b.Y + b.Height / 2) * Unit - text.Height / 2 + (pressed ? depth / 2 - 0.5 : -depth / 2)));
    }

    private static Brush Frozen(string hex) { var b = (Brush)new BrushConverter().ConvertFromString(hex)!; b.Freeze(); return b; }
    private static Pen FrozenPen(Brush brush, double width) { var p = new Pen(brush, width); p.Freeze(); return p; }
}
