using System.Windows;
using OwOWinDeployer.App.Services.Audio;
using OwOWinDeployer.App.Services.Pets;

namespace OwOWinDeployer.App.Views.Pet;

public enum PetFace { Normal, Happy, Annoyed, Dizzy, Asleep, Sad }

/// <summary>Little things around the head: snoring, humming, seeing stars.</summary>
public enum Floating { None, Zs, Notes, Stars, Sparks, FallingNotes }

/// <summary>One moment of the pet. Everything left at its default means "standing still, looking ahead". Places are in
/// the coordinates of <see cref="PetFigure"/>.</summary>
public record struct PetPose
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
    /// <summary>Sideways, to the right.</summary>
    public double Slide { get; set; }
    /// <summary>-1 … 1; not every pet has one.</summary>
    public double Tail { get; set; }
    /// <summary>-1 … 1.</summary>
    public double Ears { get; set; }
    /// <summary>A tear on its way down, 0 … 1; 0 is none.</summary>
    public double Tear { get; set; }
    public double LeftFoot { get; set; }
    public double RightFoot { get; set; }
    /// <summary>Null leaves the eyes to whoever shows the pet.</summary>
    public Vector? Gaze { get; set; }
    /// <summary>Where the tip of a wing goes; null leaves it to whoever shows the pet.</summary>
    public Point? LeftWing { get; set; }
    public Point? RightWing { get; set; }
    public PetFace Face { get; set; }
    public Floating Floating { get; set; }
}

/// <summary>A movement: a pose for every moment (in seconds) until it is over.</summary>
public sealed record PetAct(double Seconds, Func<double, PetPose> At);

/// <summary>Everything the pet can do on the spot. Pure functions of time, so they can be looked at frame by frame.</summary>
public static class PetActs
{
    private static double Wave(double turns) => Math.Sin(2 * Math.PI * turns);
    /// <summary>0 at both ends, 1 in the middle.</summary>
    private static double Bell(double t, double seconds) => Math.Sin(Math.PI * Math.Clamp(t / seconds, 0, 1));
    /// <summary>Rises to 1 quickly, stays, and returns to 0 at the end.</summary>
    private static double Plateau(double t, double seconds) => Math.Clamp(Math.Min(t, seconds - t) / (seconds * 0.22), 0, 1) is var x ? x * x * (3 - 2 * x) : 0;
    private static Point Between(Point a, Point b, double share) => a + (b - a) * share;

    private static readonly Point LeftDown = new(52, 142), RightDown = new(168, 142), LeftUp = new(26, 42), RightUp = new(194, 42), LeftOut = new(-6, 92), RightOut = new(226, 92);

    // ── answers to clicks ────────────────────────────────────────────────────
    public static readonly PetAct Hop = new(0.9, t => new()
    {
        Face = PetFace.Happy, Rise = 16 * Math.Abs(Wave(t / 0.9)), Stretch = 0.05 * Wave(t / 0.45),
        LeftWing = Between(LeftDown, LeftOut, Math.Abs(Wave(t / 0.9))), RightWing = Between(RightDown, RightOut, Math.Abs(Wave(t / 0.9))),
    });
    public static readonly PetAct WaveHello = new(1.3, t => new() { Face = PetFace.Happy, Tilt = -4 * Plateau(t, 1.3), RightWing = Between(RightDown, new Point(202, 54 + 10 * Wave(t * 3)), Plateau(t, 1.3)) });
    public static readonly PetAct Sway = new(1.1, t => new() { Face = PetFace.Happy, Tilt = 9 * Wave(t / 0.55) * (1 - t / 1.1) });
    public static readonly PetAct Giggle = new(0.9, t => new() { Face = PetFace.Happy, Tilt = 6 * Wave(t * 4.5) * (1 - t / 0.9), Rise = 4 * Math.Abs(Wave(t * 4.5)) });
    public static readonly PetAct Annoyed = new(1.7, t => new() { Face = PetFace.Annoyed, Tilt = t < 0.6 ? 3 * Wave(t * 9) : 0, Stretch = 0.05 * Plateau(t, 1.7) });
    public static readonly PetAct Forgive = new(1.4, t => new() { Face = PetFace.Happy, Tilt = 7 * Plateau(t, 1.4) });
    public static readonly PetAct Glance = new(0.8, t => new() { Tilt = 4 * Bell(t, 0.8), Gaze = default(Vector) });

    // ── dizziness ────────────────────────────────────────────────────────────
    /// <summary>The eyes go round after the pointer, but the pet still holds on.</summary>
    public static readonly PetAct Woozy = new(1.2, t => new() { Tilt = 6 * Wave(t / 0.6), Gaze = new Vector(9 * Math.Cos(t * 12), 9 * Math.Sin(t * 12)), Lids = 0.25 });
    public static readonly PetAct Dizzy = new(4, t => new()
    {
        Face = PetFace.Dizzy, Floating = Floating.Stars, Tilt = 11 * Wave(t / 1.1) * (1 - t / 5), Rise = -4 * Plateau(t, 4), Stretch = 0.02 * Wave(t / 0.55),
    });

    // ── passing the time ─────────────────────────────────────────────────────
    public static readonly PetAct LookAround = new(3.4, t => new() { Gaze = new Vector(9 * Wave(t / 3.4), -2 * Bell(t, 3.4)), Tilt = 6 * Wave(t / 3.4) });
    public static readonly PetAct Yawn = new(2.8, t => new()
    {
        Mouth = Plateau(t, 2.8), Lids = 0.75 * Plateau(t, 2.8), Tilt = -6 * Plateau(t, 2.8), Stretch = 0.04 * Plateau(t, 2.8), RightWing = Between(RightDown, new Point(140, 104 + 3 * Wave(t * 2.5)), Plateau(t, 2.8)),
    });
    public static readonly PetAct StretchOut = new(2.6, t => new()
    {
        Lids = 0.85 * Plateau(t, 2.6), Stretch = 0.08 * Plateau(t, 2.6), Rise = 5 * Plateau(t, 2.6), Tilt = 3 * Wave(t / 1.3) * Plateau(t, 2.6),
        LeftWing = Between(LeftDown, LeftUp, Plateau(t, 2.6)), RightWing = Between(RightDown, RightUp, Plateau(t, 2.6)),
    });
    public static readonly PetAct Hum = new(5.2, t => new() { Face = PetFace.Happy, Floating = Floating.Notes, Tilt = 7 * Wave(t / 1.3), Rise = 3 * Math.Abs(Wave(t / 1.3)) });
    public static readonly PetAct Dance = new(4.2, t => new()
    {
        Face = PetFace.Happy, Floating = Floating.Notes, Tilt = 8 * Wave(t / 0.7), Rise = 7 * Math.Abs(Wave(t / 0.7)),
        LeftWing = Between(LeftDown, LeftUp, 0.5 + 0.5 * Wave(t / 0.7)), RightWing = Between(RightDown, RightUp, 0.5 - 0.5 * Wave(t / 0.7)),
    });
    /// <summary>In the order of <see cref="PetDesign.Antics"/>.</summary>
    public static readonly PetAct[] Antics = { LookAround, Yawn, StretchOut, Hum, Dance };

    /// <summary>Something to do when bored; two times out of three one of its favourites.</summary>
    public static PetAct Antic(PetDesign pet, Random random)
        => Antics[pet.Likes.Count > 0 && random.Next(3) > 0 ? Array.IndexOf(PetDesign.Antics, pet.Likes[random.Next(pet.Likes.Count)]) : random.Next(Antics.Length)];

    // ── music ────────────────────────────────────────────────────────────────
    /// <summary>A way of dancing: a pose for every point of the beat. Whole numbers are on the beat.</summary>
    private static readonly Func<double, PetPose>
        Nod = b => new() { Tilt = 5 * Side(b), Stretch = -0.06 * Hit(b), Rise = -2 * Hit(b) },
        Rock = b => new() { Face = PetFace.Happy, Tilt = 9 * Side(b), Slide = 5 * Side(b), Rise = 2 * (1 - Hit(b)) },
        ArmsUp = b => new() { Face = PetFace.Happy, Tilt = 6 * Side(b), Rise = 5 * (1 - Hit(b)), LeftWing = Between(LeftDown, LeftUp, 0.5 + 0.5 * Side(b)), RightWing = Between(RightDown, RightUp, 0.5 - 0.5 * Side(b)) },
        Clap = b => new() { Face = PetFace.Happy, Tilt = 3 * Side(b), Stretch = -0.04 * Hit(b), LeftWing = Between(new(28, 92), new(101, 112), Hit(b)), RightWing = Between(new(192, 92), new(119, 112), Hit(b)) },
        Step = b => new() { Tilt = 7 * Side(b / 2), Slide = 13 * Side(b / 2), Rise = 6 * (1 - Hit(b)), LeftWing = new Point(34, 122), RightWing = new Point(186, 122) },
        Bounce = b => new() { Face = PetFace.Happy, Rise = 15 * (1 - Hit(b)), Stretch = 0.05 - 0.13 * Hit(b), LeftWing = Between(LeftDown, LeftUp, 1 - Hit(b)), RightWing = Between(RightDown, RightUp, 1 - Hit(b)) };
    /// <summary>For each mood. Quiet music is danced at half the speed.</summary>
    private static readonly Func<double, PetPose>
        BangHead = b => new() { Face = PetFace.Annoyed, Tilt = 4 * Side(b), Rise = 4 - 11 * Hit(b), Stretch = 0.04 - 0.15 * Hit(b), LeftWing = new Point(34, 118), RightWing = new Point(186, 118) },
        PumpFists = b => new() { Face = PetFace.Happy, Tilt = 5 * Side(b), Rise = 8 * (1 - Hit(b)), LeftWing = Between(new(16, 88), new(30, 58), Hit(b)), RightWing = Between(new(204, 88), new(190, 58), Hit(b)) },
        Float = b => new() { Lids = 1, Tilt = 7 * Side(b / 2), Slide = 4 * Side(b / 2), Rise = 2 + 2 * Side(b) },
        Listen = b => new() { Face = PetFace.Happy, Tilt = 5 + 4 * Side(b / 2), Rise = 1.5 * Side(b), LeftWing = new Point(84, 120), RightWing = new Point(136, 120) },
        HugItself = b => new() { Face = PetFace.Sad, Lids = 0.2, Tilt = 6 * Side(b / 2), Rise = -5, Stretch = -0.02 + 0.015 * Side(b), Gaze = new Vector(0, 6), LeftWing = new Point(94, 118), RightWing = new Point(126, 118), Tear = Falling(b, 12) },
        HoldHeart = b => new() { Face = PetFace.Sad, Lids = 0.3, Tilt = 6 * Side(b / 2), Rise = -2, Gaze = new Vector(3 * Side(b / 2), 3), LeftWing = new Point(100, 114), RightWing = new Point(134, 128), Tear = Falling(b, 24) },
        Remember = b => new() { Lids = 1, Tilt = 8 * Side(b / 2), Slide = 3 * Side(b / 2), Rise = -2 + 1.5 * Side(b), LeftWing = new Point(92, 118), RightWing = new Point(128, 118) },
        LookDown = b => new() { Face = PetFace.Sad, Lids = 0.26, Tilt = -5 + 3 * Side(b / 2), Rise = -7, Gaze = new Vector(-4, 7), Tear = Falling(b, 16) };

    /// <summary>A tear every so many beats, on its way for three of them.</summary>
    private static double Falling(double beats, double every) => ((beats % every + every) % every) is var at && at < 3 ? at / 3 : 0;

    private static readonly Func<double, PetPose>[] Calm = { Rock, Nod }, Lively = { Nod, ArmsUp, Step, Clap, Rock }, Wild = { Bounce, ArmsUp, Clap, Step };
    /// <summary>The dance changes after this many beats.</summary>
    public const int DanceBeats = 8;

    /// <summary>1 on the beat, 0 between two.</summary>
    private static double Hit(double beats) => Math.Pow(0.5 + 0.5 * Math.Cos(2 * Math.PI * beats), 1.5);
    /// <summary>1 on one beat, -1 on the next.</summary>
    private static double Side(double beats) => Math.Cos(Math.PI * beats);

    /// <summary>Dancing. <paramref name="energy"/> chooses between swaying and jumping.</summary>
    public static PetPose Dancing(double beats, double energy)
    {
        var dances = energy < 0.3 ? Calm : energy < 0.62 ? Lively : Wild;
        var bar = (int)Math.Floor(beats / DanceBeats);
        return dances[(bar % dances.Length + dances.Length) % dances.Length](beats) with { Floating = Floating.Notes, Tail = Side(beats), Ears = Hit(beats) };
    }

    /// <summary>Dancing the way the music feels. As long as that is unknown, only the energy decides.</summary>
    public static PetPose Dancing(double beats, double energy, MusicMood mood)
    {
        if (mood == MusicMood.Unknown) return Dancing(beats, energy);
        Func<double, PetPose>[] dances = mood switch
        {
            MusicMood.Happy => energy > 0.7 ? new[] { Bounce, Clap, ArmsUp, Step } : new[] { Clap, ArmsUp, Rock, Step, Bounce },
            MusicMood.Wild => new[] { BangHead, PumpFists, Bounce, BangHead },
            MusicMood.Calm => new[] { Float, Listen },
            MusicMood.Tender => new[] { Remember, HoldHeart },
            _ => new[] { HugItself, LookDown },
        };
        var quiet = mood is MusicMood.Calm or MusicMood.Tender or MusicMood.Sad;
        // Quiet dances last longer.
        var bar = (int)Math.Floor(beats / (quiet ? 2 * DanceBeats : DanceBeats));
        return dances[(bar % dances.Length + dances.Length) % dances.Length](beats) with
        {
            Floating = mood switch { MusicMood.Wild => Floating.Sparks, MusicMood.Sad => Floating.FallingNotes, _ => Floating.Notes },
            Tail = quiet ? 0.5 * Side(beats / 2) : Side(beats), Ears = mood == MusicMood.Sad ? 0.8 : mood == MusicMood.Tender ? 0.5 : quiet ? 0 : Hit(beats),
        };
    }

    /// <summary>The hands are busy typing, but the rest keeps the beat.</summary>
    public static PetPose Bobbing(double beats) => new() { Tilt = 3 * Side(beats), Stretch = -0.03 * Hit(beats), Tail = Side(beats), Ears = Hit(beats) };

    /// <summary>What tail and ears do by themselves now and then.</summary>
    public static PetPose Fidget(PetPose pose, double seconds)
    {
        const double swish = 1.8, twitch = 0.45;
        double tail = seconds % 6.5, ears = (seconds + 3) % 8;
        if (pose.Tail == 0 && tail < swish) pose.Tail = Wave(tail / 0.9) * Bell(tail, swish);
        if (pose.Ears == 0 && ears < twitch) pose.Ears = Bell(ears, twitch);
        return pose;
    }

    // ── sleep ────────────────────────────────────────────────────────────────
    /// <summary>Fighting sleep: the head sinks lower each time and snaps up again. Repeats every four seconds.</summary>
    public static PetPose NodOff(double t)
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

    public static PetPose Sleep(double t) => new()
    {
        Face = PetFace.Asleep, Floating = Floating.Zs, Rise = -12, Tilt = 11 + 1.5 * Wave(t / 7.6), Stretch = 0.03 * Wave(t / 3.8), Bubble = 0.55 + 0.45 * Wave(t / 3.8 - 0.1),
    };

    /// <summary>Startled out of sleep.</summary>
    public static readonly PetAct WakeUp = new(0.7, t => new()
    {
        Rise = 24 * Bell(t, 0.42), Stretch = 0.08 * Bell(t, 0.3), Tilt = 4 * Wave(t * 5) * (1 - t / 0.7), Gaze = default(Vector),
        LeftWing = Between(LeftDown, LeftUp, Bell(t, 0.6)), RightWing = Between(RightDown, RightUp, Bell(t, 0.6)),
    });

    /// <summary>Touching down in front of the keyboard.</summary>
    public static readonly PetAct Land = new(0.6, t => new()
    {
        Face = PetFace.Happy, Stretch = -0.12 * Bell(t, 0.35), LeftWing = Between(LeftOut, LeftDown, Math.Min(1, t / 0.5)), RightWing = Between(RightOut, RightDown, Math.Min(1, t / 0.5)),
    });
}
