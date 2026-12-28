using System.Windows;
using OwOWinDeployer.App.Services.Audio;
using OwOWinDeployer.App.Services.Pets;

namespace OwOWinDeployer.App.Views.Pet;

/// <summary><c>Scared</c> has small pupils and raised brows, <c>Tight</c> squeezes the eyes shut.</summary>
public enum PetFace { Normal, Happy, Annoyed, Dizzy, Asleep, Sad, Scared, Tight }

/// <summary>Little things around the head: snoring, humming, seeing stars.</summary>
public enum Floating { None, Zs, Notes, Stars, Sparks, FallingNotes, Hearts, Shock, Crumbs }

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
    public double PuffedCheeks { get; set; }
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
    /// <summary>Degrees, clockwise, around the point where it is held: see <see cref="PetFigure.GripY"/>.</summary>
    public double Swing { get; set; }
    /// <summary>Where the thing in its hands is, on the body.</summary>
    public Point? Held { get; set; }
    /// <summary>How much of it is left, 0 … 1.</summary>
    public double HeldSize { get; set; }
    /// <summary>Degrees, clockwise.</summary>
    public double HeldTilt { get; set; }
}

/// <summary>A movement: a pose for every moment (in seconds) until it is over.</summary>
public sealed record PetAct(double Seconds, Func<double, PetPose> At)
{
    public PetAct Then(PetAct next) => new(Seconds + next.Seconds, t => t < Seconds ? At(t) : next.At(t - Seconds));
}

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

    private static Func<double, PetPose> Of(DanceMove move) => move switch
    {
        DanceMove.Rock => Rock, DanceMove.ArmsUp => ArmsUp, DanceMove.Clap => Clap, DanceMove.Step => Step, DanceMove.Bounce => Bounce,
        DanceMove.BangHead => BangHead, DanceMove.PumpFists => PumpFists, DanceMove.Float => Float, DanceMove.Listen => Listen,
        DanceMove.Remember => Remember, DanceMove.HoldHeart => HoldHeart, DanceMove.HugItself => HugItself, DanceMove.LookDown => LookDown, _ => Nod,
    };
    /// <summary>In a preview the dance changes after this many beats; with music <see cref="MusicFlow"/> decides.</summary>
    public const int DanceBeats = 8;

    /// <summary>1 on the beat, 0 between two.</summary>
    private static double Hit(double beats) => Math.Pow(0.5 + 0.5 * Math.Cos(2 * Math.PI * beats), 1.5);
    /// <summary>1 on one beat, -1 on the next.</summary>
    private static double Side(double beats) => Math.Cos(Math.PI * beats);

    /// <summary>Dancing. <paramref name="energy"/> chooses between swaying and jumping.</summary>
    public static PetPose Dancing(double beats, double energy) => Dancing(beats, energy, MusicMood.Unknown);

    /// <summary>One dance after the other, the way such music feels. As long as that is unknown, only the energy decides.</summary>
    public static PetPose Dancing(double beats, double energy, MusicMood mood)
    {
        var dances = Dances.For(mood, MusicFlow.LevelOf(mood, energy, -1));
        var turn = (int)Math.Floor(beats / (Dances.IsSlow(mood) ? 2 * DanceBeats : DanceBeats));
        return Dancing(beats, new Dance(dances[(turn % dances.Count + dances.Count) % dances.Count], mood));
    }

    public static PetPose Dancing(double beats, in Dance dance)
    {
        var (move, mood) = dance;
        var slow = Dances.IsSlow(mood);
        return Of(move)(beats) with
        {
            Floating = mood switch { MusicMood.Wild => Floating.Sparks, MusicMood.Sad => Floating.FallingNotes, _ => Floating.Notes },
            Tail = slow ? 0.5 * Side(beats / 2) : Side(beats),
            Ears = mood == MusicMood.Sad ? 0.8 : mood == MusicMood.Tender ? 0.5 : slow ? 0 : Hit(beats),
        };
    }

    private static PetPose Scaled(in PetPose pose, double by)
        => pose with { Tilt = pose.Tilt * by, Rise = pose.Rise * by, Slide = pose.Slide * by, Stretch = pose.Stretch * by };

    /// <summary>The dance of a session, on its way from the old one to the new one while that changes.</summary>
    private static PetPose Passing(in MusicScene scene)
    {
        var dance = Dancing(scene.Beats, scene.Dance);
        if (scene.OldShare > 0)
        {
            var old = Dancing(scene.Beats, scene.Old);
            Point? Wing(Point? a, Point? b, Point down, double share) => a == null && b == null ? null : Between(a ?? down, b ?? down, share);
            var mixed = Mix(dance, old, scene.OldShare);
            // Another face is put on behind closed eyes, as in a blink.
            var blink = dance.Face == old.Face ? 0 : Math.Clamp((BlinkShare - Math.Abs(scene.OldShare - 0.5)) / (BlinkShare - ShutShare), 0, 1);
            dance = mixed with
            {
                Face = blink >= 1 ? PetFace.Normal : mixed.Face, Lids = Math.Max(mixed.Lids, blink), Tear = 0,
                LeftWing = Wing(dance.LeftWing, old.LeftWing, LeftDown, scene.OldShare), RightWing = Wing(dance.RightWing, old.RightWing, RightDown, scene.OldShare),
            };
        }
        if (!scene.Weeps) dance = dance with { Tear = 0 };
        return Scaled(dance, 1 + scene.Lift);
    }
    /// <summary>How near the middle of a passage the eyes begin to close, and how near they are shut.</summary>
    private const double BlinkShare = 0.35, ShutShare = 0.12;

    // ── between songs ──
    /// <summary>Small nods while it is still finding out what the new song is like.</summary>
    private static PetPose Nodding(double beats) => new() { Tilt = 3 * Side(beats), Stretch = -0.04 * Hit(beats), Rise = -1.5 * Hit(beats), Ears = 0.4 };

    /// <summary>The music has paused: it holds still and looks out of the screen, waiting for more.</summary>
    private static readonly PetPose Waiting = new() { Tilt = 6, Ears = 0.5, Gaze = default(Vector) };

    /// <summary>The pose of a listening session. Its size follows <see cref="MusicScene.Amplitude"/>, so that one thing
    /// grows out of another: up to <see cref="MusicFlow.Nodding"/> a nod, above it more and more of the dance.</summary>
    public static PetPose Listening(in MusicScene scene, bool typing = false)
    {
        var rest = scene.Phase switch
        {
            MusicPhase.Waiting or MusicPhase.Finished => Waiting,
            MusicPhase.Listening => new PetPose { Ears = 0.9 },
            MusicPhase.Calming when scene.Mood is MusicMood.Sad or MusicMood.Tender => new PetPose { Face = PetFace.Sad, Lids = 0.3, Rise = -3, Ears = 0.6 },
            MusicPhase.Calming when MusicFlow.Hums(scene.Mood) => new PetPose { Face = PetFace.Happy },
            _ => default,
        };
        var share = Math.Clamp(scene.Amplitude / MusicFlow.Nodding, 0, 1);
        var more = typing ? 0 : Math.Clamp((scene.Amplitude - MusicFlow.Nodding) / (1 - MusicFlow.Nodding), 0, 1);
        var moving = typing ? Bobbing(scene.Beats) : Nodding(scene.Beats);
        if (more > 0) moving = Mix(moving, Passing(scene), more);
        if (scene.Phase == MusicPhase.Calming && share > 0) moving = moving with { Floating = Floating.Notes };
        return Mix(rest, moving, share);
    }

    /// <summary>Somewhere between two poses. What cannot be halfway changes in the middle.</summary>
    private static PetPose Mix(in PetPose from, in PetPose to, double share)
    {
        if (share <= 0) return from;
        if (share >= 1) return to;
        double Value(double a, double b) => a + (b - a) * share;
        var near = share < 0.5 ? from : to;
        // A wing that neither pose places stays with whoever shows the pet.
        Point? Wing(Point? a, Point? b, Point down) => a == null && b == null ? null : Between(a ?? down, b ?? down, share);
        return near with
        {
            Tilt = Value(from.Tilt, to.Tilt), Rise = Value(from.Rise, to.Rise), Stretch = Value(from.Stretch, to.Stretch), Slide = Value(from.Slide, to.Slide),
            Lids = Value(from.Lids, to.Lids), Tail = Value(from.Tail, to.Tail), Ears = Value(from.Ears, to.Ears), Tear = near.Tear,
            LeftWing = share < 0.15 ? from.LeftWing : Wing(from.LeftWing, to.LeftWing, LeftDown), RightWing = share < 0.15 ? from.RightWing : Wing(from.RightWing, to.RightWing, RightDown),
        };
    }

    /// <summary>Ears up: what is this?</summary>
    public static readonly PetAct Perk = new(1.2, t => new() { Ears = Plateau(t, 1.2), Stretch = 0.05 * Bell(t, 1.2), Tilt = -7 * Plateau(t, 1.2), Gaze = new Vector(-6, -3) });
    /// <summary>Which one is it going to be?</summary>
    public static readonly PetAct Puzzled = new(2.2, t => new() { Tilt = 10 * Plateau(t, 2.2), Lids = 0.3 * Plateau(t, 2.2), Ears = 0.5 * Wave(t) * Plateau(t, 2.2), Gaze = new Vector(7 * Wave(t / 1.1), -4), RightWing = Between(RightDown, new Point(150, 104), Plateau(t, 2.2)) });
    /// <summary>The closing gestures: a bow, applause, or holding the last moment.</summary>
    public static readonly PetAct Bow = new(2, t => new() { Face = PetFace.Happy, Rise = -11 * Plateau(t, 2), Stretch = -0.06 * Plateau(t, 2), Lids = 0.9 * Plateau(t, 2), LeftWing = Between(LeftDown, LeftOut, Plateau(t, 2)), RightWing = Between(RightDown, new Point(118, 118), Plateau(t, 2)) });
    public static readonly PetAct Applaud = new(2.2, t => new() { Face = PetFace.Happy, Rise = 4 * Math.Abs(Wave(t / 0.7)) * Plateau(t, 2.2), LeftWing = Between(LeftDown, new Point(101 - 14 * Math.Abs(Wave(t * 2)), 112), Plateau(t, 2.2)), RightWing = Between(RightDown, new Point(119 + 14 * Math.Abs(Wave(t * 2)), 112), Plateau(t, 2.2)) });
    public static readonly PetAct Linger = new(2.6, t => new() { Lids = Plateau(t, 2.6), Tilt = 8 * Plateau(t, 2.6), Rise = -2 * Plateau(t, 2.6), LeftWing = Between(LeftDown, new Point(94, 118), Plateau(t, 2.6)), RightWing = Between(RightDown, new Point(126, 118), Plateau(t, 2.6)) });

    public static PetAct Closing(MusicMood mood) => mood switch { MusicMood.Happy or MusicMood.Wild => Applaud, MusicMood.Sad or MusicMood.Tender => Linger, _ => Bow };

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

    // ── being picked up ──────────────────────────────────────────────────────
    /// <summary>How far a pet that hangs from the pointer is above its place, so that its feet are clear of the keyboard.</summary>
    public const double LiftHeight = 34;
    private static readonly Point GripLeft = new(102, PetFigure.GripY - 3), GripRight = new(118, PetFigure.GripY + 5);

    /// <summary>Hanging from the pointer and hugging it: startled first, then as nervous as the pet is.</summary>
    /// <param name="t">Seconds since it was picked up.</param>
    /// <param name="nerves">0 trusts the user … 1 is afraid.</param>
    /// <param name="speed">How fast it is carried, in units of the drawing per second.</param>
    /// <param name="flies">Has wings to beat.</param>
    public static PetPose Dangling(double t, double nerves, double speed, bool flies)
    {
        const double startled = 0.55;
        var pose = new PetPose { Rise = LiftHeight * Math.Min(1, t / 0.16), Gaze = new Vector(0, 8), LeftWing = GripLeft, RightWing = GripRight, Ears = 0.9 * nerves, Tail = nerves * Wave(t * 1.7) };
        if (t < startled)
        {
            // The arms fly up and grab what holds it.
            var grab = Math.Clamp((t - 0.15) / (startled - 0.15), 0, 1);
            var flap = (flies ? 26 : 12) * Wave(t * 7) * (1 - grab);
            return pose with
            {
                Face = PetFace.Scared, Floating = Floating.Shock, Mouth = 0.35 + 0.35 * nerves, Stretch = 0.12 * Bell(t, startled), Gaze = default(Vector), LeftFoot = 5 * Wave(t * 6), RightFoot = -5 * Wave(t * 6),
                LeftWing = Between(LeftUp + new Vector(0, flap), GripLeft, grab * grab), RightWing = Between(RightUp + new Vector(0, -flap), GripRight, grab * grab),
            };
        }
        var kick = 1.2 + nerves;
        pose.LeftFoot = 4 * Math.Max(0, Wave(t * kick));
        pose.RightFoot = 4 * Math.Max(0, -Wave(t * kick));
        // Too fast for anybody: eyes shut and hold on.
        if (speed > 900) return pose with { Face = PetFace.Tight, Stretch = 0.05, Slide = 0.7 * Wave(t * 11), Mouth = 0.15 };
        if (nerves < 0.3) return pose with { Face = PetFace.Happy, Tilt = 3 * Wave(t / 2.4) };
        // Now and then it looks how far down it is.
        var peek = t % 3.4 > 2.5;
        return pose with { Face = PetFace.Scared, Mouth = 0.22 * nerves, Slide = 0.9 * nerves * Wave(t * 11), Gaze = peek ? new Vector(5 * Wave(t * 1.1), 9) : new Vector(0, 6) };
    }

    /// <summary>Nothing wakes it at night, not even this.</summary>
    public static PetPose DanglingAsleep(double t) => Sleep(t) with { Rise = LiftHeight, Tilt = 4, LeftWing = LeftDown, RightWing = RightDown };

    /// <summary>Falls the last bit and lands on its feet.</summary>
    public static readonly PetAct Drop = new(0.6, t =>
    {
        const double falling = 0.2;
        if (t < falling) return new() { Face = PetFace.Scared, Rise = LiftHeight * (1 - t * t / (falling * falling)), LeftWing = LeftUp, RightWing = RightUp, Mouth = 0.4, Stretch = 0.05 };
        var down = (t - falling) / (0.6 - falling);
        return new() { Face = PetFace.Scared, Stretch = -0.17 * Math.Exp(-4 * down) * Math.Cos(9 * down) * (1 - down), LeftWing = Between(LeftOut, LeftDown, Math.Min(1, down * 1.6)), RightWing = Between(RightOut, RightDown, Math.Min(1, down * 1.6)) };
    });

    /// <summary>Shaken out of its sleep: down, cross for a while, and back to sleep in a huff.</summary>
    public static readonly PetAct Woken = Drop.Then(new(4.4, t =>
    {
        if (t < 2.4) return new() { Face = PetFace.Annoyed, Tilt = 4 * Wave(t * 3) * (1 - t / 2.4), Stretch = 0.05 * Bell(t, 2.4), Ears = Bell(t, 2.4), Tail = Wave(t * 3) };
        var down = Math.Min(1, (t - 2.4) / 0.6);
        return new() { Face = PetFace.Asleep, Rise = -12 * down, Tilt = 11 * down, Stretch = 0.07 * Wave((t - 2.4) / 0.9) };
    }));

    /// <summary>Not moving at all, then making sure that this is the ground, a deep breath with a hand on the heart, and all is well.</summary>
    public static readonly PetAct Relief = Drop.Then(new(3.1, t =>
    {
        if (t < 0.55) return new() { Face = PetFace.Scared, Gaze = default(Vector) };
        if (t < 1.1) return new() { Face = PetFace.Scared, Gaze = new Vector(7 * Wave((t - 0.55) / 0.55), 9), Tilt = 4 * Wave((t - 0.55) / 0.55) };
        if (t < 2.4)
        {
            var breath = (t - 1.1) / 1.3;
            var pat = Math.Abs(Wave((t - 1.1) * 1.5));
            return new() { Lids = 1, Mouth = breath > 0.45 ? 0.35 * Bell(breath - 0.45, 0.55) : 0, Stretch = breath < 0.45 ? 0.06 * Bell(breath, 0.9) : 0.06 - 0.11 * Bell(breath - 0.45, 1.1), RightWing = new Point(122 + 5 * pat, 114), Ears = 0.3 };
        }
        return new() { Face = PetFace.Happy, Tilt = 4 * Wave((t - 2.4) / 0.7) * (1 - (t - 2.4) / 0.7) };
    }));

    // ── being looked after ───────────────────────────────────────────────────
    private const double Eating = 2.6;

    /// <summary>Four bites, held with both hands.</summary>
    public static PetAct Eat(PetDesign pet)
    {
        var mouth = pet.MouthAt;
        return new(3.2, t =>
        {
            if (t >= Eating) return new() { Face = PetFace.Happy, Mouth = 0.1 * Math.Abs(Wave(t * 2)), Stretch = 0.03 * Bell(t - Eating, 0.6) };
            var bite = (int)(t / 0.65);
            var into = t / 0.65 - bite;
            var up = Bell(into, 0.6);                  // to the mouth for a bite, then it chews
            var food = mouth + new Vector(0, 25 - 9 * up);
            return new()
            {
                Mouth = into < 0.4 ? 0.8 * up : 0.18 + 0.18 * Wave(into * 3), Lids = 0.25, Gaze = new Vector(0, 8), Tilt = 1.5 * Wave(t / 1.3), Tail = Wave(t / 0.9), Floating = into > 0.35 ? Floating.Crumbs : Floating.None,
                Held = food, HeldSize = 1 - 0.25 * (into < 0.4 ? bite : bite + 1), LeftWing = food + new Vector(-19, 10), RightWing = food + new Vector(19, 10),
            };
        });
    }

    /// <summary>A long sip with the head back, and a satisfied sigh.</summary>
    public static PetAct Sip(PetDesign pet)
    {
        var mouth = pet.MouthAt;
        return new(3.3, t =>
        {
            if (t > 2.5) return new() { Face = PetFace.Happy, Mouth = 0.55 * Bell(t - 2.5, 0.8), Stretch = 0.03 * Bell(t - 2.5, 0.8) };
            var up = Plateau(t, 2.5);
            var cup = mouth + new Vector(0, 29 - 12 * up);
            return new()
            {
                Held = cup, HeldSize = 1, HeldTilt = -8 * up, Tilt = -7 * up, Lids = up > 0.8 ? 1 : 0.2, Mouth = up > 0.8 ? 0.12 + 0.1 * Math.Abs(Wave(t * 1.5)) : 0, Gaze = new Vector(0, 7),
                LeftWing = cup + new Vector(-19, 9), RightWing = cup + new Vector(19, 9),
            };
        });
    }

    /// <summary>Its favourite.</summary>
    public static readonly PetAct Savour = new(2.4, t => new()
    {
        Face = PetFace.Happy, Floating = Floating.Hearts, Tilt = 7 * Wave(t / 0.8) * (1 - t / 2.8), Rise = 9 * Math.Abs(Wave(t / 0.8)) * (1 - t / 2.4), Tail = Wave(t / 0.4),
        LeftWing = Between(LeftDown, new Point(84, 112), Plateau(t, 2.4)), RightWing = Between(RightDown, new Point(136, 112), Plateau(t, 2.4)),
    });

    /// <summary>Not that. A sniff, and away with it.</summary>
    public static PetAct PushAway(PetDesign pet)
    {
        var mouth = pet.MouthAt;
        return new(2.2, t =>
        {
            var from = mouth + new Vector(4, 24);
            if (t < 0.6) return new() { Held = from, HeldSize = 1, Gaze = new Vector(0, 8), Tilt = 3 * Bell(t, 0.6), RightWing = from + new Vector(19, 9), LeftWing = from + new Vector(-19, 9) };
            var share = Math.Min(1, (t - 0.6) / 0.5);
            var at = from + new Vector(74 * share, 4 * share);
            return new()
            {
                Face = PetFace.Annoyed, Tilt = -8 * Plateau(t - 0.6, 1.6), Gaze = new Vector(-9, -3), Held = t < 1.7 ? at : null, HeldSize = t < 1.35 ? 1 : Math.Max(0, 1 - (t - 1.35) / 0.35),
                RightWing = Between(at + new Vector(-17, 6), RightDown, Math.Clamp((t - 1.5) / 0.5, 0, 1)),
            };
        });
    }

    /// <summary>Shakes its head and pats its belly.</summary>
    public static readonly PetAct NoMore = new(2, t => new()
    {
        Face = t < 1 ? PetFace.Normal : PetFace.Happy, Lids = 0.35, Slide = t < 1 ? 4 * Wave(t * 3) * (1 - t) : 0, Stretch = -0.03 * Plateau(t, 2),
        LeftWing = Between(LeftDown, new Point(92, 126), Plateau(t, 2)), RightWing = Between(RightDown, new Point(126, 124 + 4 * Wave(t * 2.5)), Plateau(t, 2)),
    });

    /// <summary>A level up: one small hop and a few hearts, over before it gets in the way.</summary>
    public static readonly PetAct Proud = new(1.6, t => new()
    {
        Face = PetFace.Happy, Floating = Floating.Hearts, Rise = 9 * Bell(t, 0.7), Tilt = 4 * Wave(t / 0.8) * Plateau(t, 1.6), Tail = Wave(t / 0.5) * Plateau(t, 1.6), Ears = 0.6 * Bell(t, 1.6),
    });

    /// <summary>That is its song! Up with both arms, and round it goes.</summary>
    public static readonly PetAct Favourite = new(2.8, t => new()
    {
        Face = PetFace.Happy, Floating = Floating.Hearts, Mouth = 0.4 * Bell(t, 1.2), Rise = 14 * Math.Abs(Wave(t / 1.4)) * Plateau(t, 2.8), Tilt = 8 * Wave(t / 1.4) * Plateau(t, 2.8), Tail = Wave(t / 0.5) * Plateau(t, 2.8), Ears = 0.8 * Plateau(t, 2.8),
        LeftWing = Between(LeftDown, LeftUp, Plateau(t, 2.8)), RightWing = Between(RightDown, RightUp, Plateau(t, 2.8)),
    });

    /// <summary>A sad song that it loves: hands on the heart, eyes closed, a slow sway.</summary>
    public static readonly PetAct Touched = new(3.4, t => new()
    {
        Face = PetFace.Happy, Floating = Floating.Hearts, Lids = 0.8 * Plateau(t, 3.4), Tilt = 5 * Wave(t / 3.4), Stretch = -0.03 * Plateau(t, 3.4), Tail = 0.4 * Wave(t / 1.7), Ears = 0.4 * Plateau(t, 3.4),
        LeftWing = Between(LeftDown, new Point(98, 116), Plateau(t, 3.4)), RightWing = Between(RightDown, new Point(122, 116), Plateau(t, 3.4)),
    });

    /// <summary>Leans into the hand. Starts again as long as the stroking goes on.</summary>
    public static readonly PetAct Stroked = new(1.6, t => new() { Face = PetFace.Happy, Floating = Floating.Hearts, Tilt = 5 * Wave(t / 1.6), Stretch = -0.03 * Bell(t, 1.6), Tail = 0.6 * Wave(t / 0.8), Ears = 0.5 * Bell(t, 1.6) });

    /// <summary>Hangs its head.</summary>
    public static readonly PetAct Mope = new(3, t => new()
    {
        Face = PetFace.Sad, Rise = -5 * Plateau(t, 3), Tilt = -5 * Plateau(t, 3) + 1.5 * Wave(t / 3), Lids = 0.25 * Plateau(t, 3), Gaze = new Vector(-3, 7), Ears = 0.8 * Plateau(t, 3), Tear = t is > 1.2 and < 2.4 ? (t - 1.2) / 1.2 : 0,
    });

    /// <summary>Cannot believe its eyes. The hands stay free for typing.</summary>
    public static readonly PetAct Amazed = new(2.6, t => new()
    {
        Face = t < 0.9 ? PetFace.Scared : PetFace.Happy, Floating = Floating.Sparks, Mouth = 0.55 * Bell(t, 1.4), Stretch = 0.07 * Bell(t, 0.8), Rise = 5 * Math.Abs(Wave(t / 0.9)) * Plateau(t, 2.6), Gaze = new Vector(0, 7), Tail = Wave(t / 0.6), Ears = 0.7 * Bell(t, 1.2),
    });

    /// <summary>Has noticed something and must tell it: jumps up, then looks worried. The hands stay free for typing.</summary>
    public static readonly PetAct Alarm = new(3.6, t => new()
    {
        Face = t < 1.3 ? PetFace.Scared : t < 3 ? PetFace.Sad : PetFace.Normal, Floating = t < 1.3 ? Floating.Shock : Floating.None,
        Mouth = 0.4 * Bell(t, 0.9), Rise = 9 * Math.Abs(Wave(t / 0.7)) * Plateau(t, 1.4), Stretch = 0.08 * Bell(t, 0.6), Slide = t < 1.4 ? 2 * Wave(t * 4) * Plateau(t, 1.4) : 0, Tilt = t > 1.4 ? 4 * Wave((t - 1.4) / 1.1) * Plateau(t - 1.4, 2.2) : 0, Ears = 0.8 * Bell(t, 1.4),
    });

    /// <summary>Stars before the eyes, but not for long.</summary>
    public static readonly PetAct Tipsy = new(1.7, t => new() { Face = PetFace.Dizzy, Floating = Floating.Stars, Tilt = 9 * Wave(t / 0.85) * (1 - t / 1.7), Stretch = 0.02 * Wave(t / 0.4) });

    /// <summary>Follows the fingers with its eyes, faster and faster, then keels over, lies there and shakes itself awake.</summary>
    public static readonly PetAct Faint = new(5.4, t => t switch
    {
        < 1.3 => new() { Gaze = new Vector(9 * Wave(t * (1.5 + 2 * t)), 6), Tilt = 3 * Wave(t * (1.5 + 2 * t)), Ears = 0.5 * Plateau(t, 1.3) },
        < 2.1 => new() { Face = PetFace.Dizzy, Floating = Floating.Stars, Tilt = -14 * Wave((t - 1.3) / 0.8) },
        < 2.5 => new() { Face = PetFace.Dizzy, Floating = Floating.Stars, Tilt = 46 * Math.Pow((t - 2.1) / 0.4, 2), Rise = -16 * (t - 2.1) / 0.4 },
        < 4.2 => new() { Face = PetFace.Dizzy, Floating = Floating.Stars, Tilt = 46 - 5 * Bell(t - 2.5, 0.35), Rise = -16, Stretch = 0.015 * Wave((t - 2.5) / 0.85) },
        < 4.8 => new() { Lids = 0.6 * (4.8 - t) / 0.6, Tilt = 46 * (4.8 - t) / 0.6, Rise = -16 * (4.8 - t) / 0.6 },
        _ => new() { Tilt = 7 * Wave((t - 4.8) * 5) * (5.4 - t) / 0.6, Ears = 0.6 * Bell(t - 4.8, 0.6) },
    });

    /// <summary>A growling stomach.</summary>
    public static readonly PetAct Hungry = new(2.8, t => new()
    {
        Face = PetFace.Sad, Stretch = -0.03 * Plateau(t, 2.8), Tilt = 2 * Wave(t / 1.4), LeftWing = Between(LeftDown, new Point(94, 126), Plateau(t, 2.8)), RightWing = Between(RightDown, new Point(126, 126 + 3 * Wave(t * 1.8)), Plateau(t, 2.8)),
    });

    /// <summary>A dry throat.</summary>
    public static readonly PetAct Thirsty = new(2.8, t => new()
    {
        Lids = 0.4 * Plateau(t, 2.8), Mouth = (0.3 + 0.15 * Wave(t * 2.2)) * Plateau(t, 2.8), Tilt = -4 * Plateau(t, 2.8), RightWing = Between(RightDown, new Point(134 + 4 * Wave(t * 3), 108), Plateau(t, 2.8)),
    });
}
