using System.Windows;
using System.Windows.Media;

namespace OwOWinDeployer.App.Views.Pet;

/// <summary>Draws a wing from the shoulder to wherever its tip is.</summary>
public static class WingShape
{
    private const double TipRadius = 9.5, MinLength = 36, MaxLength = 68;

    /// <summary><paramref name="outer"/> and <paramref name="inner"/> are the ends of the shoulder; the wing bulges
    /// towards the outer one. A tip out of reach is only pointed at.</summary>
    public static Geometry Build(Point outer, Point inner, Point tip)
    {
        var shoulder = outer + (inner - outer) / 2;
        var along = tip - shoulder;
        var length = Math.Clamp(along.Length, MinLength, MaxLength);
        if (along.Length < 0.01) along = new Vector(0, 1);
        along.Normalize();
        tip = shoulder + along * length;

        var side = new Vector(along.Y, -along.X);
        if (side * (outer - inner) < 0) side = -side;
        var bulge = Math.Min(Math.Clamp(26 - length * 0.16, 12, 20), length * 0.33);
        var sweep = Vector.CrossProduct(side, along) > 0 ? SweepDirection.Clockwise : SweepDirection.Counterclockwise;

        var shape = new StreamGeometry();
        using (var c = shape.Open())
        {
            c.BeginFigure(outer, isFilled: true, isClosed: true);
            c.QuadraticBezierTo(outer + (tip - outer) * 0.5 + side * bulge, tip + side * TipRadius, true, true);
            c.ArcTo(tip - side * TipRadius, new Size(TipRadius, TipRadius), 0, false, sweep, true, true);
            c.QuadraticBezierTo(inner + (tip - inner) * 0.5 - side * 4, inner, true, true);
            c.ArcTo(outer, new Size(12.5, 12.5), 0, false, sweep, true, true);
        }
        shape.Freeze();
        return shape;
    }
}
