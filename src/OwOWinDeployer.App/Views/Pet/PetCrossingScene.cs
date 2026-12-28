using System.Windows;

namespace OwOWinDeployer.App.Views.Pet;

internal sealed class PetCrossingScene(PetCrosses how, PetCrossing crossing, PetSide side,
    Rect work, Rect monitor, Point home, double pixels, bool flutter = false)
{
    internal readonly record struct Frame(Point Feet, PetPose Pose, bool Wings = false, double Beat = 0,
        Point? Earth = null, double Mound = 0, double Crumbs = 0);

    private bool Arriving => crossing == PetCrossing.Arrive;
    internal double Seconds => how switch { PetCrosses.Fly => Arriving ? 3.15 : 2.25, PetCrosses.Dig => 3.2, PetCrosses.Climb => 2.9, _ => 1.8 };
    private Vector Out => side switch
    {
        PetSide.Left => new(-1, 0), PetSide.Right => new(1, 0), PetSide.Up => new(0, -1), _ => new(0, 1),
    };
    private Point Edge => side switch
    {
        PetSide.Left => new(work.Left, Y(0.36)), PetSide.Right => new(work.Right, Y(0.36)),
        PetSide.Up => new(X(0.55), work.Top), _ => new(X(0.55), work.Bottom),
    };
    private Point Outside => Edge + Out * (210 * pixels);
    private double X(double fraction) => work.Left + work.Width * fraction;
    private double Y(double fraction) => work.Top + work.Height * fraction;

    internal Frame At(double seconds)
    {
        var t = Math.Clamp(seconds / Seconds, 0, 1);
        return how switch
        {
            PetCrosses.Fly => Fly(t),
            PetCrosses.Dig => Dig(t),
            PetCrosses.Climb => Climb(t),
            _ => Run(t),
        };
    }

    private Frame Fly(double t)
    {
        var beat = flutter ? t * 19 : 0.19 + t * 1.4;
        var lift = Math.Min(190 * pixels, work.Height * 0.34);
        if (!Arriving)
        {
            var hop = Fit(home - Out * (35 * pixels));
            if (t < 0.22) return new(Mix(home, hop, t / 0.22), Act(PetActs.Hop, t / 0.22));
            var p = Phase(t, 0.22, 1);
            var crest = Mix(hop, Edge, 0.5) - new Vector(0, lift);
            return Air(Arc(hop, crest, Outside, p), beat, Out.X, p);
        }

        var centre = Fit(home - new Vector(0, lift * 0.55));
        var rx = Math.Min(flutter ? 85 * pixels : 158 * pixels, work.Width * 0.22);
        var ry = Math.Min(flutter ? 50 * pixels : 82 * pixels, work.Height * 0.16);
        Point Circle(double p) => Fit(centre + new Vector(rx * Math.Cos(Math.Tau * p), ry * Math.Sin(Math.Tau * p)));
        if (t < 0.26) return Air(Arc(Outside, Edge - new Vector(0, lift * 0.65), Circle(0), t / 0.26), beat, -Out.X, t);
        if (t < 0.78)
        {
            var turn = Phase(t, 0.26, 0.78);
            return Air(Circle(turn), beat, -Math.Sin(Math.Tau * turn), turn);
        }
        if (t < 0.91) return Air(Mix(Circle(1), home, Phase(t, 0.78, 0.91)), beat, 0, 1);
        return new(home, Act(PetActs.Land, Phase(t, 0.91, 1)));
    }

    private Frame Air(Point at, double beat, double lean, double p)
    {
        var wave = flutter ? 9 * pixels * Math.Sin(Math.Tau * beat) * Math.Sin(Math.PI * p) : 0;
        return new(at + new Vector(0, wave), new() { Tilt = 12 * lean, LeftFoot = -3, RightFoot = -3 }, true, beat);
    }

    internal Point Tunnel
    {
        get
        {
            // Choose the end of the taskbar nearest the crossing, including vertical taskbars.
            if (work.Left > monitor.Left) return new(work.Left + 22 * pixels, Y(side == PetSide.Up ? 0.18 : 0.82));
            if (work.Right < monitor.Right) return new(work.Right - 22 * pixels, Y(side == PetSide.Up ? 0.18 : 0.82));
            var x = X(side == PetSide.Left ? 0.15 : side == PetSide.Right ? 0.85 : 0.55);
            return new(x, work.Top > monitor.Top ? Math.Min(work.Bottom, work.Top + 85 * pixels) : work.Bottom);
        }
    }

    private Frame Dig(double t)
    {
        var dirt = Fit(Tunnel, feet: false);
        var portal = Fit(Edge - Out * (18 * pixels), feet: false);
        var buried = dirt + new Vector(0, 165 * pixels);
        if (!Arriving)
        {
            if (t < 0.16)
            {
                var stuffing = Phase(t, 0, 0.16);
                var hands = 15 * Math.Abs(Math.Cos(Math.PI * stuffing * 2));
                return new(home, new() { Stretch = -0.07 * stuffing, Face = PetFace.Happy, PuffedCheeks = stuffing,
                    Mouth = 0.4 * (1 - stuffing), LeftWing = new(97, 81 + hands), RightWing = new(123, 81 + hands) });
            }
            if (t < 0.43)
            {
                var run = Trot(home, dirt, Phase(t, 0.16, 0.43), 4);
                return run with { Pose = run.Pose with { PuffedCheeks = 1, Face = PetFace.Happy } };
            }
            if (t >= 0.88)
            {
                var trail = Phase(t, 0.88, 1);
                var at = Mix(dirt, portal, trail);
                return new(at + new Vector(0, 165 * pixels), default, Earth: at, Mound: 1 - trail, Crumbs: 0.35 * (1 - trail));
            }
            var p = Phase(t, 0.43, 0.88);
            var scratch = Math.Sin(Math.Tau * p * 6);
            return new(Mix(dirt, buried, p * p), new() { Tilt = 10 * scratch, Stretch = -0.14,
                LeftWing = new(94, 143 + 12 * scratch), RightWing = new(126, 143 - 12 * scratch) },
                Earth: dirt, Mound: p, Crumbs: Math.Sin(Math.PI * p));
        }

        var peek = dirt + new Vector(0, 72 * pixels);
        if (t < 0.13)
        {
            var trail = Phase(t, 0, 0.13);
            var at = Mix(portal, dirt, trail);
            return new(at + new Vector(0, 165 * pixels), default, Earth: at, Mound: trail, Crumbs: Math.Sin(Math.PI * trail));
        }
        if (t < 0.25)
        {
            var p = Phase(t, 0.13, 0.25);
            return new(Mix(buried, peek, p), new() { Ears = p }, Earth: dirt, Mound: 1 + 0.05 * p, Crumbs: Math.Sin(Math.PI * p));
        }
        if (t < 0.43) return new(peek, Act(PetActs.LookAround, Phase(t, 0.25, 0.43)), Earth: dirt, Mound: 1.05);
        if (t < 0.61)
        {
            var p = Phase(t, 0.43, 0.61);
            return new(Arc(peek, dirt - new Vector(0, 85 * pixels), dirt, p), Act(PetActs.Hop, p),
                Earth: dirt, Mound: 1 - p, Crumbs: Math.Sin(Math.PI * p));
        }
        if (t < 0.73)
        {
            var p = Phase(t, 0.61, 0.73);
            return new(dirt, new() { Tilt = 14 * Math.Sin(Math.Tau * p * 3) * (1 - p), Ears = p },
                Earth: dirt, Crumbs: 1 - p);
        }
        return Trot(dirt, home, Phase(t, 0.73, 1), 5);
    }

    private Frame Climb(double t)
    {
        var ledge = Edge - Out * (54 * pixels);
        var up = Out.X == 0 ? new Vector(-work.Width * 0.2, 0) : new Vector(0, -work.Height * 0.25);
        var low = ledge - up;
        if (!Arriving)
        {
            if (t < 0.2)
            {
                var p = t / 0.2;
                return new(home, new() { Stretch = -0.22 * p, Tilt = 5 * Math.Sin(Math.Tau * p * 2), Tail = Math.Sin(Math.Tau * p * 3) });
            }
            if (t < 0.44) return Hop(home, low, Phase(t, 0.2, 0.44));
            if (t < 0.82) return Scramble(low, ledge, Phase(t, 0.44, 0.82));
            return Scramble(ledge, Outside, Phase(t, 0.82, 1));
        }
        if (t < 0.28) return Scramble(Outside, ledge, Phase(t, 0, 0.28), reaching: true);
        if (t < 0.55) return Scramble(ledge, low, Phase(t, 0.28, 0.55));
        var floor = Fit(low + new Vector(0, 75 * pixels));
        if (t < 0.68) return Hop(low, floor, Phase(t, 0.55, 0.68));
        if (t < 0.82) return new(floor, Act(PetActs.StretchOut, Phase(t, 0.68, 0.82)));
        return Trot(floor, home, Phase(t, 0.82, 1), 2);
    }

    private Frame Scramble(Point from, Point to, double p, bool reaching = false)
    {
        var claw = Math.Sin(Math.Tau * p * 3);
        var reach = reaching ? Math.Sin(Math.PI * p) : 0;
        return new(Mix(from, to, p), new() { Tilt = 18 * Out.X + 7 * claw,
            LeftWing = new(73 - 95 * Out.X * reach, 55 + 19 * claw - 120 * Math.Max(0, Out.Y) * reach),
            RightWing = new(147 - 30 * Out.X * reach, 55 - 19 * claw + 100 * Math.Max(0, -Out.Y) * reach),
            LeftFoot = 10 * Math.Max(0, claw), RightFoot = 10 * Math.Max(0, -claw), Tail = claw });
    }

    private Frame Run(double t)
    {
        var heel = side is PetSide.Up or PetSide.Down ? Edge - Out * (75 * pixels) : new(Edge.X, work.Bottom);
        var beyond = heel + Out * (210 * pixels);
        if (Arriving)
            return t < 0.52 ? Trot(beyond, heel, Phase(t, 0, 0.52), 4) : Hop(heel, home, Phase(t, 0.52, 1));
        return t < 0.48 ? Hop(home, heel, Phase(t, 0, 0.48)) : Trot(heel, beyond, Phase(t, 0.48, 1), 4);
    }

    private Frame Hop(Point from, Point to, double p) => new(Arc(from, Mix(from, to, 0.5) - new Vector(0, 105 * pixels), to, p), Act(PetActs.Hop, p));

    private static Frame Trot(Point from, Point to, double p, int steps)
    {
        var swing = Math.Sin(Math.Tau * steps * p);
        return new(Mix(from, to, p), new() { Tilt = 8 * Math.Sign(to.X - from.X) * Math.Sin(Math.PI * p),
            Rise = 7 * Math.Abs(swing), LeftFoot = 9 * Math.Max(0, swing), RightFoot = 9 * Math.Max(0, -swing), Tail = swing });
    }

    private Point Fit(Point p, bool feet = true) => new(
        Clamp(p.X, work.Left, work.Right, 38 * pixels),
        Math.Clamp(p.Y, Math.Min(work.Top + (feet ? 102 : 12) * pixels, work.Bottom), work.Bottom));
    private static double Clamp(double x, double low, double high, double margin) =>
        Math.Clamp(x, Math.Min(low + margin, (low + high) / 2), Math.Max(high - margin, (low + high) / 2));
    private static double Phase(double t, double a, double b) => Math.Clamp((t - a) / (b - a), 0, 1);
    private static Point Mix(Point a, Point b, double p) => a + (b - a) * p;
    private static Point Arc(Point a, Point b, Point c, double p) => Mix(Mix(a, b, p), Mix(b, c, p), p);
    private static PetPose Act(PetAct act, double p) => act.At(p * act.Seconds);
}
