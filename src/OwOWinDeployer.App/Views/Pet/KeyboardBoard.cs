using System.Globalization;
using System.Windows;
using System.Windows.Media;
using OwOWinDeployer.App.Services.Sys;

namespace OwOWinDeployer.App.Views.Pet;

/// <summary>The drawn keyboard, turned towards the owl: seen by the user it is upside down, with the space bar at the
/// top and the left-hand keys on the right. The caps are painted once per layout into one visual; pressed keys go into a second
/// one on top, so typing repaints only a few caps.</summary>
public sealed class KeyboardBoard : FrameworkElement
{
    /// <summary>Size of a key unit. Flatter than wide, because the keyboard lies on a desk in front of the owl.</summary>
    public const double Unit = 17, RowUnit = 13, Padding = 7;
    public const double BoardWidth = KeyMap.Width * Unit + 2 * Padding, BoardHeight = KeyMap.Height * RowUnit + 2 * Padding + 2;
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
    private bool _iso, _capsLock;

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

    /// <summary>The small lamp in the Caps Lock key.</summary>
    public void SetCapsLock(bool on)
    {
        if (on == _capsLock) return;
        _capsLock = on;
        PaintCaps();
    }

    /// <summary>Turns a place on the keyboard by 180° and scales it to this element.</summary>
    private static Rect Place(Rect key)
        => new(Padding + (KeyMap.Width - key.Right) * Unit, Padding + (KeyMap.Height - key.Bottom) * RowUnit, key.Width * Unit, key.Height * RowUnit);

    /// <summary>Where a wing should touch the key, in this element's coordinates; null for keys the board does not
    /// have, such as media keys. It is just above the key, so the legend stays readable.</summary>
    public Point? TouchPoint(int key) => _keys.TryGetValue(key, out var cap) && Place(cap.Bounds) is var at ? new Point(at.X + at.Width / 2, at.Y - 6) : null;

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
        var caps = Place(_keys[0x3A].Bounds);
        dc.DrawEllipse(_capsLock ? LampOn : LampOff, null, new Point(caps.Left + 4.5, caps.Top + caps.Height / 2 - 1), 1.7, 1.5);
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
        const double gap = 0.7;
        var place = Place(key.Bounds);
        var small = place.Height < RowUnit;
        var depth = small ? 1.1 : 2.2;
        Geometry Shape(double bottom, double top)
        {
            Geometry Part(Rect r) => new RectangleGeometry(new Rect(r.X + gap, r.Y + gap + top, r.Width - 2 * gap, r.Height - 2 * gap - top - bottom), small ? 1.4 : 2.4, small ? 1.4 : 2.4);
            return key.Extra is { } extra ? Geometry.Combine(Part(place), Part(Place(extra)), GeometryCombineMode.Union, null) : Part(place);
        }
        // The side of a cap is seen from the front, so it stays at the bottom. A pressed cap sits lower: its side disappears.
        dc.DrawGeometry(pressed ? Lit : key.IsModifier ? ModifierSide : CapSide, null, Shape(0, 0));
        dc.DrawGeometry(pressed ? Lit : key.IsModifier ? Modifier : Cap, null, pressed ? Shape(0, depth / 2) : Shape(depth, 0));

        var legend = key.Legend ?? KeyMap.Legend(key.Id, _layout);
        if (legend.Length == 0) return;
        var text = new FormattedText(legend, CultureInfo.InvariantCulture, FlowDirection.LeftToRight, Face, small ? 5 : legend.Length == 1 ? 8.5 : legend.Length == 2 ? 6.5 : 5.5,
            pressed ? LitInk : Ink, VisualTreeHelper.GetDpi(this).PixelsPerDip);
        var middle = new Point(place.X + place.Width / 2, place.Y + place.Height / 2 + (pressed ? depth / 2 - 0.5 : -depth / 2));
        dc.PushTransform(new RotateTransform(180, middle.X, middle.Y));
        dc.DrawText(text, new Point(middle.X - text.Width / 2, middle.Y - text.Height / 2));
        dc.Pop();
    }

    private static Brush Frozen(string hex) { var b = (Brush)new BrushConverter().ConvertFromString(hex)!; b.Freeze(); return b; }
    private static Pen FrozenPen(Brush brush, double width) { var p = new Pen(brush, width); p.Freeze(); return p; }
}
