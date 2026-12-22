using System.Windows;
using System.Windows.Media;
using OwOWinDeployer.App.Services.Sys;

namespace OwOWinDeployer.App.Views.Pet;

/// <summary>The little keyboard in front of the pet, facing it: the space bar is next to the pet, and what the user
/// types with the left hand is on the right. It knows areas, not keys: a press pushes down one or two random caps of
/// its area.</summary>
public sealed class KeyboardBoard : FrameworkElement
{
    public const double BoardWidth = 196, BoardHeight = 72;
    private const double Edge = 8, CapWidth = 20, RowHeight = 14, Depth = 4.5, MinDownMs = 110;
    private const int Columns = 9, Rows = 3;

    // Part of the drawing, like the colours of the pet.
    private static readonly Brush Case = Frozen("#BFD4F2"), CaseSide = Frozen("#7F9FD0"), CaseEdge = Frozen("#0B3F97"), Well = Frozen("#9DB8E0"), CapSide = Frozen("#86A3D0");
    private static readonly Color Up = (Color)ColorConverter.ConvertFromString("#FFFFFF"), Down = (Color)ColorConverter.ConvertFromString("#5DB2FA");
    private static readonly Pen CasePen = FrozenPen(CaseEdge, 2);

    private sealed class Cap(Rect place, KeyZone zone)
    {
        public readonly Rect Place = place;
        public readonly KeyZone Zone = zone;
        public double Pushed;                      // 0 up … 1 down
        public double DownFor;                     // ms since it was pressed
        public readonly HashSet<int> HeldBy = new();
        public bool ShouldBeDown => HeldBy.Count > 0 || DownFor < MinDownMs;
    }

    private readonly List<Cap> _caps = new();
    private readonly Random _random = new();

    public KeyboardBoard()
    {
        Width = BoardWidth;
        Height = BoardHeight;
        _caps.Add(new Cap(new Rect(Edge + 2 * CapWidth, Edge, 5 * CapWidth, RowHeight - 1), KeyZone.Space) { DownFor = MinDownMs });
        for (var row = 0; row < Rows; row++)
            for (var column = 0; column < Columns; column++)
                _caps.Add(new Cap(new Rect(Edge + column * CapWidth, Edge + (row + 1) * RowHeight, CapWidth, RowHeight),
                    column < 3 ? KeyZone.Right : column < 6 ? KeyZone.Middle : KeyZone.Left) { DownFor = MinDownMs });
    }

    /// <summary>Push down random caps of the area until <see cref="Release"/> is called with the same number. Returns
    /// where a wing should hit, in this element's coordinates.</summary>
    public Point Press(KeyZone zone, int press)
    {
        var free = _caps.Where(c => c.Zone == zone && c.HeldBy.Count == 0).OrderBy(_ => _random.Next()).ToList();
        if (free.Count == 0) free = _caps.Where(c => c.Zone == zone).ToList();
        var chosen = free.Take(_random.Next(3) == 0 ? 2 : 1).ToList();
        foreach (var cap in chosen) { cap.HeldBy.Add(press); cap.DownFor = 0; }
        var target = chosen[0].Place;
        return new Point(target.X + target.Width / 2, target.Y - 3);
    }

    public void Release(int press) { foreach (var cap in _caps) cap.HeldBy.Remove(press); }
    public void ReleaseAll() { foreach (var cap in _caps) { cap.HeldBy.Clear(); cap.DownFor = MinDownMs; } }

    public int PushedCount => _caps.Count(c => c.Pushed > 0.5);
    public bool IsMoving => _caps.Any(c => c.Pushed > 0 != c.ShouldBeDown || c.Pushed is > 0 and < 1);

    /// <summary>Move the caps; they go down faster than they come up.</summary>
    public void Advance(double ms)
    {
        var changed = false;
        foreach (var cap in _caps)
        {
            var before = cap.Pushed;
            cap.DownFor += ms;
            cap.Pushed = cap.ShouldBeDown ? Math.Min(1, cap.Pushed + ms / 35) : Math.Max(0, cap.Pushed - ms / 110);
            changed |= cap.Pushed != before;
        }
        if (changed) InvalidateVisual();
    }

    protected override void OnRender(DrawingContext dc)
    {
        // Seen a little from above, so the front side of the case shows.
        dc.DrawRoundedRectangle(CaseSide, CasePen, new Rect(1, 4, BoardWidth - 2, BoardHeight - 5), 9, 9);
        dc.DrawRoundedRectangle(Case, null, new Rect(2, 2, BoardWidth - 4, BoardHeight - 9), 8, 8);
        dc.DrawRoundedRectangle(null, CasePen, new Rect(1, 1, BoardWidth - 2, BoardHeight - 2), 9, 9);
        foreach (var cap in _caps)
        {
            var at = new Rect(cap.Place.X + 1, cap.Place.Y + 0.5, cap.Place.Width - 2, cap.Place.Height - 1);
            var sink = Depth * 0.75 * cap.Pushed;
            dc.DrawRoundedRectangle(Well, null, at, 3, 3);
            dc.DrawRoundedRectangle(CapSide, null, new Rect(at.X, at.Y + sink, at.Width, at.Height - sink), 3, 3);
            var top = new SolidColorBrush(Color.FromRgb(Mix(Up.R, Down.R, cap.Pushed), Mix(Up.G, Down.G, cap.Pushed), Mix(Up.B, Down.B, cap.Pushed)));
            dc.DrawRoundedRectangle(top, null, new Rect(at.X, at.Y + sink, at.Width, at.Height - Depth), 3, 3);
        }
    }

    private static byte Mix(byte a, byte b, double share) => (byte)(a + (b - a) * share);
    private static Brush Frozen(string hex) { var b = (Brush)new BrushConverter().ConvertFromString(hex)!; b.Freeze(); return b; }
    private static Pen FrozenPen(Brush brush, double width) { var p = new Pen(brush, width); p.Freeze(); return p; }
}
