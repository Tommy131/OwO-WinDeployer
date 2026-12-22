using System.Windows;
using System.Windows.Media;
using OwOWinDeployer.App.Services.Sys;

namespace OwOWinDeployer.App.Views.Pet;

/// <summary>The little keyboard in front of the pet, facing it: the space bar is next to the pet, and what the user
/// types with the left hand is on the right. It knows places, not keys: a press pushes down a random cap of the block
/// it is given, and the same one again while the same key stays in use.</summary>
public sealed class KeyboardBoard : FrameworkElement
{
    public const double BoardWidth = 196, BoardHeight = 72;
    private const double Edge = 8, CapWidth = 20, RowHeight = 14, Depth = 4.5, MinDownMs = 110;
    private const int Columns = 9, Rows = 3;

    // Part of the drawing, like the colours of the pet.
    private static readonly Brush Case = Frozen("#BFD4F2"), CaseSide = Frozen("#7F9FD0"), CaseEdge = Frozen("#0B3F97"), Well = Frozen("#9DB8E0"), CapSide = Frozen("#86A3D0");
    private static readonly Color Up = (Color)ColorConverter.ConvertFromString("#FFFFFF"), Down = (Color)ColorConverter.ConvertFromString("#5DB2FA");
    private static readonly Pen CasePen = FrozenPen(CaseEdge, 2);

    /// <summary><paramref name="row"/> and <paramref name="column"/> as in <see cref="KeyPlace"/>.</summary>
    private sealed class Cap(Rect place, int row, int column)
    {
        public readonly Rect Place = place;
        public readonly int Row = row, Column = column;
        public double Pushed;                      // 0 up … 1 down
        public double DownFor;                     // ms since it was pressed
        public readonly HashSet<int> HeldBy = new();
        public int Spot;                           // the key it stands for at the moment, see KeyTap.Spot
        public long UsedAt;                        // running number of the last press
        public bool ShouldBeDown => HeldBy.Count > 0 || DownFor < MinDownMs;
    }

    private readonly List<Cap> _caps = new();
    private readonly Random _random = new();
    private long _presses;

    public KeyboardBoard()
    {
        Width = BoardWidth;
        Height = BoardHeight;
        // The row of the space bar is next to the pet, and the left side of the user is on the right.
        for (var row = 0; row <= Rows; row++)
            for (var column = 0; column < Columns; column++)
            {
                if (row == 0 && column is 3 or 5) continue;               // under the space bar
                var wide = row == 0 && column == 4 ? 3 : 1;
                var left = Edge + (Columns - 1 - column - wide / 2) * CapWidth;
                _caps.Add(new Cap(new Rect(left, Edge + row * RowHeight, wide * CapWidth, RowHeight), row, column) { DownFor = MinDownMs });
            }
    }

    /// <summary>Push down a cap of the place, or of the area if that is all there is, until <see cref="Release"/> is
    /// called with the same number. The same <paramref name="spot"/> means the same cap. Returns where a wing should hit,
    /// in this element's coordinates.</summary>
    public Point Press(KeyZone zone, int press, int spot = 0, KeyPlace? place = null)
    {
        var block = place ?? KeyPlace.Of(zone);
        var cap = spot != 0 ? _caps.FirstOrDefault(c => c.Spot == spot && block.Contains(c.Row, c.Column)) : null;
        if (cap == null)
        {
            // One of those that rested longest, so that keys used together get caps of their own.
            var resting = _caps.Where(c => block.Contains(c.Row, c.Column)).OrderBy(c => c.HeldBy.Count).ThenBy(c => c.UsedAt).ToList();
            cap = resting[_random.Next((resting.Count + 1) / 2)];
            cap.Spot = spot;
        }
        cap.UsedAt = ++_presses;
        cap.HeldBy.Add(press);
        cap.DownFor = 0;
        // Struck again before it came up: start higher, so that every stroke can be seen.
        cap.Pushed = Math.Min(cap.Pushed, 0.3);
        return new Point(cap.Place.X + cap.Place.Width / 2, cap.Place.Y - 3);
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
