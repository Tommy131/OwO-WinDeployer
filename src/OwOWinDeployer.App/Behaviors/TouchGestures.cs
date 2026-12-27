using System.Windows;
using System.Windows.Controls;

namespace OwOWinDeployer.App.Behaviors;

/// <summary>What a finger means. Only decisions, so that they can be tested without a touch screen.</summary>
public static class TouchGestures
{
    public enum Press { Tap, Drag, LongPress }
    public enum OnPet { Undecided, Stroke, Lift }

    /// <summary>The size a finger can hit.</summary>
    public const double Finger = 44;
    /// <summary>A finger that rests moves more than a mouse does.</summary>
    public const double Slop = 10;
    public static readonly TimeSpan LongAfter = TimeSpan.FromMilliseconds(600);

    public static Press Judge(double farthest, TimeSpan held)
        => farthest >= Slop ? Press.Drag : held >= LongAfter ? Press.LongPress : Press.Tap;

    /// <summary>A finger cannot move over the pet without pressing, so the first way it goes decides: sideways is a
    /// hand that strokes, up or down takes it by the scruff.</summary>
    public static OnPet Judge(Vector moved)
        => moved.Length < Slop ? OnPet.Undecided : Math.Abs(moved.Y) > Math.Abs(moved.X) ? OnPet.Lift : OnPet.Stroke;

    /// <summary>Which target a tap beside all of them meant: every one reacts within at least 44×44 around its middle,
    /// and where two such areas overlap the nearer one wins. -1 for none.</summary>
    public static int Pick(Point at, IReadOnlyList<Rect> targets)
    {
        var (best, nearest) = (-1, double.MaxValue);
        for (var i = 0; i < targets.Count; i++)
        {
            var t = targets[i];
            var wide = t;
            wide.Inflate(Math.Max(0, (Finger - t.Width) / 2), Math.Max(0, (Finger - t.Height) / 2));
            if (!wide.Contains(at)) continue;
            var away = new Vector(Math.Max(Math.Max(t.Left - at.X, at.X - t.Right), 0), Math.Max(Math.Max(t.Top - at.Y, at.Y - t.Bottom), 0)).Length;
            if (away < nearest) (best, nearest) = (i, away);
        }
        return best;
    }

    /// <summary>A scrolling area only takes a finger in the directions it can move, so that the one around it gets the rest.</summary>
    public static PanningMode Panning(double scrollableWidth, double scrollableHeight) => (scrollableWidth > 0, scrollableHeight > 0) switch
    {
        (true, true) => PanningMode.Both,
        (true, false) => PanningMode.HorizontalOnly,
        (false, true) => PanningMode.VerticalOnly,
        _ => PanningMode.None,
    };

    /// <summary>By how much the area around takes over, when the inner one is at its end: the part of the overshoot
    /// that is new, if the outer one can still move that way (positive: towards its start).</summary>
    public static double HandOver(double overshoot, double taken, double offset, double scrollable)
    {
        var more = overshoot - taken;
        return more > 0 ? Math.Min(more, offset) : Math.Max(more, offset - scrollable);
    }

    /// <summary>How far the on-screen keyboard covers a field, all in the same units.</summary>
    public static double Covered(double fieldBottom, double screenBottom, double keyboardHeight)
        => keyboardHeight <= 0 ? 0 : Math.Max(0, fieldBottom + 8 - (screenBottom - keyboardHeight));
}
