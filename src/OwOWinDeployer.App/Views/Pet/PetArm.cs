using System.Windows;
using System.Windows.Controls;
using System.Windows.Media;
using System.Windows.Shapes;
using OwOWinDeployer.App.Services.Pets;

namespace OwOWinDeployer.App.Views.Pet;

/// <summary>A wing or a front leg, from the shoulder to wherever its tip is.</summary>
public sealed class PetArm : Canvas
{
    /// <summary>Shortest and longest, for each unit of thickness: a small pet has short arms.</summary>
    private const double MinLength = 1.9, MaxLength = 3.58;

    private readonly Path _limb = new() { StrokeThickness = 2, StrokeLineJoin = PenLineJoin.Round };
    private readonly Path _hand = new();
    private readonly Path _marks = new() { StrokeThickness = 2.8, StrokeStartLineCap = PenLineCap.Round, StrokeEndLineCap = PenLineCap.Round };
    private double _radius = 9.5, _bulge = 1;

    public PetArm()
    {
        Children.Add(_limb);
        Children.Add(_marks);
        Children.Add(_hand);
    }

    public void Wear(PetDesign design)
    {
        (_limb.Fill, _limb.Stroke, _hand.Fill, _marks.Stroke) = (design.ArmFill, design.ArmStroke, design.HandFill, design.ArmMarks);
        (_radius, _bulge) = (design.ArmWidth / 2, design.ArmBulge);
    }

    /// <summary><paramref name="outer"/> and <paramref name="inner"/> are the ends of the shoulder; a wing bulges
    /// towards the outer one. A tip out of reach is only pointed at.</summary>
    public void Reach(Point outer, Point inner, Point tip)
    {
        var shoulder = outer + (inner - outer) / 2;
        var along = tip - shoulder;
        var length = Math.Clamp(along.Length, MinLength * 2 * _radius, MaxLength * 2 * _radius);
        if (along.Length < 0.01) along = new Vector(0, 1);
        along.Normalize();
        tip = shoulder + along * length;

        var side = new Vector(along.Y, -along.X);
        if (side * (outer - inner) < 0) side = -side;
        var bulge = Math.Min(Math.Clamp(26 - length * 0.16, 12, 20), length * 0.33) * _bulge;
        var sweep = Vector.CrossProduct(side, along) > 0 ? SweepDirection.Clockwise : SweepDirection.Counterclockwise;

        var shape = new StreamGeometry();
        using (var c = shape.Open())
        {
            c.BeginFigure(outer, isFilled: true, isClosed: true);
            c.QuadraticBezierTo(outer + (tip - outer) * 0.5 + side * bulge, tip + side * _radius, true, true);
            c.ArcTo(tip - side * _radius, new Size(_radius, _radius), 0, false, sweep, true, true);
            c.QuadraticBezierTo(inner + (tip - inner) * 0.5 - side * 4, inner, true, true);
            var round = (outer - inner).Length * 0.52;
            c.ArcTo(outer, new Size(round, round), 0, false, sweep, true, true);
        }
        shape.Freeze();
        _limb.Data = shape;
        _marks.Data = _marks.Stroke == null ? null : Bars();
        if (_hand.Fill == null) { _hand.Data = null; return; }
        var hand = new EllipseGeometry(tip + along * _radius * 0.12, _radius * 0.8, _radius * 0.8);
        hand.Freeze();
        _hand.Data = hand;

        // Arcs that hang towards the tip, like the edges of feathers.
        Geometry Bars()
        {
            var bars = new StreamGeometry();
            using (var c = bars.Open())
                for (var i = 0; i < 3; i++)
                {
                    var share = 0.28 + 0.22 * i;
                    var middle = shoulder + along * (length * share) + side * (bulge * 0.5 * Math.Sin(Math.PI * share));
                    var half = side * (_radius * 0.62);
                    c.BeginFigure(middle - half, false, false);
                    c.QuadraticBezierTo(middle + along * 7, middle + half, true, true);
                }
            bars.Freeze();
            return bars;
        }
    }
}
