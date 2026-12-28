using System.Windows;

namespace OwOWinDeployer.App.Services.Link.Input;

public enum InputEdge { Left, Right, Top, Bottom }

internal readonly record struct InputScreen(Rect Bounds, double ScaleX = 1, double ScaleY = 1);

internal sealed class InputDesktop
{
    private readonly InputScreen[] _screens;
    private readonly Segment[][] _edges;
    private readonly record struct Segment(double Across, double Start, double End, double Scale)
    {
        public double Length => (End - Start + 1) / Scale;
    }

    public InputDesktop(params InputScreen[] screens)
    {
        _screens = screens.Length == 0 ? [new(new Rect(0, 0, 1, 1))] : screens;
        _edges = Enum.GetValues<InputEdge>().Select(BuildEdge).ToArray();
    }

    public static InputEdge Opposite(InputEdge edge) => (InputEdge)((int)edge ^ 1);
    public static bool Vertical(InputEdge edge) => edge is InputEdge.Left or InputEdge.Right;
    private static bool Positive(InputEdge edge) => edge is InputEdge.Right or InputEdge.Bottom;
    private static double Along(InputEdge edge, Point point) => Vertical(edge) ? point.Y : point.X;
    private static double Across(InputEdge edge, Point point) => Vertical(edge) ? point.X : point.Y;
    private static Point MakePoint(InputEdge edge, double across, double along)
        => Vertical(edge) ? new(across, along) : new(along, across);

    private Segment[] BuildEdge(InputEdge edge)
    {
        var vertical = Vertical(edge);
        var spans = _screens.Select(s => new Segment(
            vertical ? Positive(edge) ? s.Bounds.Right - 1 : s.Bounds.Left : Positive(edge) ? s.Bounds.Bottom - 1 : s.Bounds.Top,
            vertical ? s.Bounds.Top : s.Bounds.Left, vertical ? s.Bounds.Bottom - 1 : s.Bounds.Right - 1,
            vertical ? s.ScaleY : s.ScaleX)).ToArray();
        var cuts = spans.SelectMany(s => new[] { s.Start, s.End + 1 }).Distinct().Order().ToArray();
        var result = new List<Segment>();
        for (var i = 0; i + 1 < cuts.Length; i++)
        {
            var candidates = spans.Where(s => s.Start <= cuts[i] && s.End >= cuts[i + 1] - 1);
            var outer = candidates.OrderBy(s => Positive(edge) ? -s.Across : s.Across).FirstOrDefault();
            if (outer == default) continue;
            var start = Math.Max(cuts[i], outer.Start + 40);
            var end = Math.Min(cuts[i + 1] - 1, outer.End - 40);
            if (start <= end) result.Add(outer with { Start = start, End = end });
        }
        return result.ToArray();
    }

    public bool TryCross(InputEdge edge, Point previous, Point point, out int fraction, bool retry = false)
    {
        fraction = 0;
        var across = Across(edge, point);
        if (!(retry && previous == point)
            && (Positive(edge) ? across <= Across(edge, previous) : across >= Across(edge, previous))) return false;
        var along = Along(edge, point);
        var spans = _edges[(int)edge];
        var offset = 0d;
        foreach (var span in spans)
        {
            if (along >= span.Start && along <= span.End && (Positive(edge) ? across >= span.Across : across <= span.Across))
            {
                fraction = (int)Math.Round((offset + (along - span.Start + .5) / span.Scale)
                    / spans.Sum(s => s.Length) * InputPacket.EdgeUnits);
                return true;
            }
            offset += span.Length;
        }
        return false;
    }

    public Point AtEdge(InputEdge edge, int fraction)
    {
        var spans = _edges[(int)edge];
        if (spans.Length == 0) return Nearest(_screens[0].Bounds.Location);
        var offset = fraction / (double)InputPacket.EdgeUnits * spans.Sum(s => s.Length);
        foreach (var span in spans)
        {
            if (offset <= span.Length || span == spans[^1])
                return Nearest(MakePoint(edge, span.Across + (Positive(edge) ? -3 : 3),
                    Math.Min(span.End, span.Start + Math.Floor(offset * span.Scale))));
            offset -= span.Length;
        }
        return Nearest(_screens[0].Bounds.Location);
    }

    public InputScreen ScreenAt(Point point)
        => _screens.MinBy(s => (Clamp(point, s.Bounds) - point).LengthSquared);

    public Point Nearest(Point point) => Clamp(point, ScreenAt(point).Bounds);

    private static Point Clamp(Point point, Rect rect) => new(
        Math.Clamp(point.X, rect.Left, rect.Right - 1), Math.Clamp(point.Y, rect.Top, rect.Bottom - 1));

    public Point InBounds(Point point) => new(
        Math.Clamp(point.X, _screens.Min(s => s.Bounds.Left), _screens.Max(s => s.Bounds.Right) - 1),
        Math.Clamp(point.Y, _screens.Min(s => s.Bounds.Top), _screens.Max(s => s.Bounds.Bottom) - 1));
}
