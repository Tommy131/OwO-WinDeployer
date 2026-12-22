using System.Windows;

namespace OwOWinDeployer.App.Views.Pet;

public enum OwlFace { Normal, Happy, Annoyed, Dizzy, Asleep }

/// <summary>Little things around the head: snoring, humming, seeing stars.</summary>
public enum Floating { None, Zs, Notes, Stars }

/// <summary>One moment of the owl. Everything left at its default means "standing still, looking ahead". Places are in
/// the coordinates of <see cref="OwlFigure"/>.</summary>
public record struct OwlPose
{
    /// <summary>Degrees, clockwise.</summary>
    public double Tilt { get; set; }
    /// <summary>Upwards.</summary>
    public double Rise { get; set; }
    /// <summary>Share by which the body is taller (or, below zero, squashed).</summary>
    public double Stretch { get; set; }
    /// <summary>0 open … 1 closed.</summary>
    public double Lids { get; set; }
    /// <summary>0 closed … 1 wide open.</summary>
    public double Mouth { get; set; }
    /// <summary>Size of the bubble at the beak of a sleeper, 0 … 1.</summary>
    public double Bubble { get; set; }
    public double LeftFoot { get; set; }
    public double RightFoot { get; set; }
    /// <summary>Null leaves the eyes to whoever shows the owl.</summary>
    public Vector? Gaze { get; set; }
    /// <summary>Where the tip of a wing goes; null leaves it to whoever shows the owl.</summary>
    public Point? LeftWing { get; set; }
    public Point? RightWing { get; set; }
    public OwlFace Face { get; set; }
    public Floating Floating { get; set; }
}

/// <summary>A movement: a pose for every moment (in seconds) until it is over.</summary>
public sealed record OwlAct(double Seconds, Func<double, OwlPose> At);

/// <summary>Everything the owl can do on the spot. Pure functions of time, so they can be looked at frame by frame.</summary>
public static class OwlActs
{
    private static double Wave(double turns) => Math.Sin(2 * Math.PI * turns);
    /// <summary>0 at both ends, 1 in the middle.</summary>
    private static double Bell(double t, double seconds) => Math.Sin(Math.PI * Math.Clamp(t / seconds, 0, 1));
    /// <summary>Rises to 1 quickly, stays, and returns to 0 at the end.</summary>
    private static double Plateau(double t, double seconds) => Math.Clamp(Math.Min(t, seconds - t) / (seconds * 0.22), 0, 1) is var x ? x * x * (3 - 2 * x) : 0;
    private static Point Between(Point a, Point b, double share) => a + (b - a) * share;

    private static readonly Point LeftDown = new(52, 142), RightDown = new(168, 142), LeftUp = new(26, 42), RightUp = new(194, 42), LeftOut = new(-6, 92), RightOut = new(226, 92);

    // ── answers to clicks ────────────────────────────────────────────────────
    public static readonly OwlAct Hop = new(0.9, t => new()
    {
        Face = OwlFace.Happy, Rise = 16 * Math.Abs(Wave(t / 0.9)), Stretch = 0.05 * Wave(t / 0.45),
        LeftWing = Between(LeftDown, LeftOut, Math.Abs(Wave(t / 0.9))), RightWing = Between(RightDown, RightOut, Math.Abs(Wave(t / 0.9))),
    });
    public static readonly OwlAct WaveHello = new(1.3, t => new() { Face = OwlFace.Happy, Tilt = -4 * Plateau(t, 1.3), RightWing = Between(RightDown, new Point(202, 54 + 10 * Wave(t * 3)), Plateau(t, 1.3)) });
    public static readonly OwlAct Sway = new(1.1, t => new() { Face = OwlFace.Happy, Tilt = 9 * Wave(t / 0.55) * (1 - t / 1.1) });
    public static readonly OwlAct Giggle = new(0.9, t => new() { Face = OwlFace.Happy, Tilt = 6 * Wave(t * 4.5) * (1 - t / 0.9), Rise = 4 * Math.Abs(Wave(t * 4.5)) });
    public static readonly OwlAct Annoyed = new(1.7, t => new() { Face = OwlFace.Annoyed, Tilt = t < 0.6 ? 3 * Wave(t * 9) : 0, Stretch = 0.05 * Plateau(t, 1.7) });
    public static readonly OwlAct Forgive = new(1.4, t => new() { Face = OwlFace.Happy, Tilt = 7 * Plateau(t, 1.4) });
    public static readonly OwlAct Glance = new(0.8, t => new() { Tilt = 4 * Bell(t, 0.8), Gaze = default(Vector) });

    // ── dizziness ────────────────────────────────────────────────────────────
    /// <summary>The eyes go round after the pointer, but the owl still holds on.</summary>
    public static readonly OwlAct Woozy = new(1.2, t => new() { Tilt = 6 * Wave(t / 0.6), Gaze = new Vector(9 * Math.Cos(t * 12), 9 * Math.Sin(t * 12)), Lids = 0.25 });
    public static readonly OwlAct Dizzy = new(4, t => new()
    {
        Face = OwlFace.Dizzy, Floating = Floating.Stars, Tilt = 11 * Wave(t / 1.1) * (1 - t / 5), Rise = -4 * Plateau(t, 4), Stretch = 0.02 * Wave(t / 0.55),
    });

    // ── passing the time ─────────────────────────────────────────────────────
    public static readonly OwlAct LookAround = new(3.4, t => new() { Gaze = new Vector(9 * Wave(t / 3.4), -2 * Bell(t, 3.4)), Tilt = 6 * Wave(t / 3.4) });
    public static readonly OwlAct Yawn = new(2.8, t => new()
    {
        Mouth = Plateau(t, 2.8), Lids = 0.75 * Plateau(t, 2.8), Tilt = -6 * Plateau(t, 2.8), Stretch = 0.04 * Plateau(t, 2.8), RightWing = Between(RightDown, new Point(140, 104 + 3 * Wave(t * 2.5)), Plateau(t, 2.8)),
    });
    public static readonly OwlAct StretchOut = new(2.6, t => new()
    {
        Lids = 0.85 * Plateau(t, 2.6), Stretch = 0.08 * Plateau(t, 2.6), Rise = 5 * Plateau(t, 2.6), Tilt = 3 * Wave(t / 1.3) * Plateau(t, 2.6),
        LeftWing = Between(LeftDown, LeftUp, Plateau(t, 2.6)), RightWing = Between(RightDown, RightUp, Plateau(t, 2.6)),
    });
    public static readonly OwlAct Hum = new(5.2, t => new() { Face = OwlFace.Happy, Floating = Floating.Notes, Tilt = 7 * Wave(t / 1.3), Rise = 3 * Math.Abs(Wave(t / 1.3)) });
    public static readonly OwlAct Dance = new(4.2, t => new()
    {
        Face = OwlFace.Happy, Floating = Floating.Notes, Tilt = 8 * Wave(t / 0.7), Rise = 7 * Math.Abs(Wave(t / 0.7)),
        LeftWing = Between(LeftDown, LeftUp, 0.5 + 0.5 * Wave(t / 0.7)), RightWing = Between(RightDown, RightUp, 0.5 - 0.5 * Wave(t / 0.7)),
    });
    public static readonly OwlAct[] Antics = { LookAround, Yawn, StretchOut, Hum, Dance };

    // ── sleep ────────────────────────────────────────────────────────────────
    /// <summary>Fighting sleep: the head sinks lower each time and snaps up again. Repeats every four seconds.</summary>
    public static OwlPose NodOff(double t)
    {
        const double cycle = 4, sinking = 3.4;
        var at = t % cycle;
        var depth = Math.Min(1, 0.55 + 0.25 * Math.Floor(t / cycle));
        if (at < sinking)
        {
            var p = at / sinking;
            p *= p;
            return new() { Lids = 0.3 + 0.68 * p, Tilt = 15 * depth * p, Rise = -12 * depth * p, Gaze = new Vector(0, 5 * p) };
        }
        var jerk = Bell(at - sinking, cycle - sinking);
        return new() { Lids = 0.1, Tilt = -4 * jerk, Rise = 5 * jerk, Gaze = default(Vector) };
    }

    public static OwlPose Sleep(double t) => new()
    {
        Face = OwlFace.Asleep, Floating = Floating.Zs, Rise = -12, Tilt = 11 + 1.5 * Wave(t / 7.6), Stretch = 0.03 * Wave(t / 3.8), Bubble = 0.55 + 0.45 * Wave(t / 3.8 - 0.1),
    };

    /// <summary>Startled out of sleep.</summary>
    public static readonly OwlAct WakeUp = new(0.7, t => new()
    {
        Rise = 24 * Bell(t, 0.42), Stretch = 0.08 * Bell(t, 0.3), Tilt = 4 * Wave(t * 5) * (1 - t / 0.7), Gaze = default(Vector),
        LeftWing = Between(LeftDown, LeftUp, Bell(t, 0.6)), RightWing = Between(RightDown, RightUp, Bell(t, 0.6)),
    });

    /// <summary>Touching down in front of the keyboard.</summary>
    public static readonly OwlAct Land = new(0.6, t => new()
    {
        Face = OwlFace.Happy, Stretch = -0.12 * Bell(t, 0.35), LeftWing = Between(LeftOut, LeftDown, Math.Min(1, t / 0.5)), RightWing = Between(RightOut, RightDown, Math.Min(1, t / 0.5)),
    });
}
