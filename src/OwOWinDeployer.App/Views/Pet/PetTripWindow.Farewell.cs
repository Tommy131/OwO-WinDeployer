using System.Windows;
using System.Windows.Controls;
using System.Windows.Media;
using System.Windows.Shapes;
using OwOWinDeployer.App.Services.Pets;

namespace OwOWinDeployer.App.Views.Pet;

/// <summary>The last trip: the program closes, and the pet leaves the way it is. Each takes three to four seconds, because
/// somebody is waiting; a click ends it at once.</summary>
public sealed partial class PetTripWindow
{
    /// <summary>Set for a pet that does not come back.</summary>
    public Farewell? Farewell { get; init; }
    /// <summary>Friends leave with a heart.</summary>
    public bool IsFriend { get; init; }

    private readonly SnackPicture _luggage = new() { Width = 44, Height = 44, Visibility = Visibility.Collapsed };

    private async Task LeaveAsync(Farewell how)
    {
        switch (how)
        {
            case Services.Pets.Farewell.Nightcap: await GoodNightAsync(); break;
            case Services.Pets.Farewell.Loop: await LoopAsync(); break;
            case Services.Pets.Farewell.Drift: await DriftAsync(); break;
            case Services.Pets.Farewell.Hoard: await HoardAsync(); break;
            case Services.Pets.Farewell.Aloof: await StrutAsync(); break;
            case Services.Pets.Farewell.Asleep: await FadeAsleepAsync(); break;
            default: await WaveAsync(); break;
        }
    }

    private Floating Love => IsFriend ? Floating.Hearts : Floating.None;
    private Point Above(double x) => new(x, _ground.Top - StageHeight * _pixels);
    /// <summary>1 towards the side of the screen with more room.</summary>
    private int Roomier => _feet.X < _ground.Left + _ground.Width / 2 ? 1 : -1;

    /// <summary>Plays a pose for every moment, 0 … 1, and may move the pet meanwhile.</summary>
    private async Task ActAsync(double seconds, Func<double, PetPose> at, Action<double>? move = null)
    {
        for (double t = 0; t < seconds;)
        {
            var ms = await FrameAsync();
            t = Math.Min(seconds, t + ms / 1000);
            move?.Invoke(t / seconds);
            if (move != null) MoveWindow();
            Draw(at(t / seconds), ms);
        }
    }

    // ── the owl: a wave, the nightcap, and a dignified flight ────────────────
    private async Task GoodNightAsync()
    {
        Say("bye");
        await ActAsync(1.0, p => PetActs.WaveHello.At(p * 1.3) with { Floating = Love });
        _figure.WearsNightcap = true;
        await ActAsync(0.45, p => new() { Lids = 0.5, Stretch = -0.06 * Math.Sin(Math.PI * p), LeftWing = new Point(60, 40), RightWing = new Point(160, 40) });
        var there = Above(_feet.X + Roomier * 420 * _pixels);
        await FlyAsync(() => there);
    }

    // ── the green budgie: a loop, out, and back for a last word ──────────────
    private async Task LoopAsync()
    {
        await CrouchAsync(0.16);
        var (from, side, radius) = (_feet, Roomier, 105 * _pixels);
        _flying = true;
        await ActAsync(1.0, p =>
        {
            // A tilt turns around the feet. Upside down the head would stick out of the window, so it turns around its middle,
            // and lifts the lower wing clear of the edge.
            const double middle = 60, wing = 36;
            var angle = side * 2 * Math.PI * p;
            return new() { Face = PetFace.Happy, Tilt = side * 360 * p, Slide = -middle * Math.Sin(angle), Rise = middle * (1 - Math.Cos(angle)) + wing * Math.Abs(Math.Sin(angle)), Floating = Floating.Notes };
        }, p =>
        {
            _flap += 0.11;
            var turn = 2 * Math.PI * p;
            _feet = from + new Vector(side * radius * Math.Sin(turn), -radius * (1 - Math.Cos(turn)));
        });
        var gone = Above(_feet.X + side * 240 * _pixels);
        await DashAsync(gone, 0.42);
        // Back to about where it was, because that is where the user still looks.
        _feet.X = from.X + side * 60 * _pixels;
        await DashAsync(new Point(from.X, from.Y - 70 * _pixels), 0.4);
        Say("bye");
        await ActAsync(0.95, p => new() { Face = PetFace.Happy, Rise = 5 * Math.Sin(p * 18), Mouth = 0.4 * Math.Abs(Math.Sin(p * 20)), Floating = Love }, _ => _flap += 0.09);
        await DashAsync(Above(_feet.X - side * 120 * _pixels), 0.36);
        _flying = false;
    }

    private Task DashAsync(Point to, double seconds)
    {
        var from = _feet;
        var lean = Math.Clamp((to.X - from.X) / (200 * _pixels), -1, 1);
        return ActAsync(seconds, _ => new() { Face = PetFace.Happy, Tilt = 16 * lean, Stretch = 0.08 }, p => { _flap += 0.16; _feet = from + (to - from) * (p * p * (3 - 2 * p)); });
    }

    // ── the blue budgie: carried away like a feather ─────────────────────────
    private async Task DriftAsync()
    {
        Say("bye");
        await ActAsync(0.7, p => new() { Lids = p, Tilt = -4 * p, Floating = Love });
        var feathers = Enumerable.Range(0, 4).Select(i => new Path
        {
            Data = Geometry.Parse("M 0,0 C 7,3 9,14 2,24 C -4,15 -5,6 0,0 Z M 0,2 L 2,30"), Fill = _figure.Design.ArmFill, Stroke = Brushes.White, StrokeThickness = 1.5, Opacity = 0, IsHitTestVisible = false,
        }).ToList();
        feathers.ForEach(f => _stage.Children.Add(f));
        var (from, side) = (_feet, Roomier);
        await ActAsync(2.3, p => new()
        {
            Lids = 1, Tilt = 13 * Math.Sin(p * 7.5), Stretch = 0.02 * Math.Sin(p * 9), LeftFoot = -3, RightFoot = -3, LeftWing = new Point(4, 104 + 8 * Math.Sin(p * 7.5)), RightWing = new Point(216, 104 - 8 * Math.Sin(p * 7.5)),
        }, p =>
        {
            _feet = from + new Vector(side * (46 * Math.Sin(p * 7.5) + 90 * p) * _pixels, -250 * p * p * _pixels - 26 * p * _pixels);
            _figure.Opacity = _leftWing.Opacity = _rightWing.Opacity = 1 - Math.Pow(p, 2.4);
            for (var i = 0; i < feathers.Count; i++)
            {
                // Each lets go a little later and sways down on its own.
                var own = Math.Clamp((p - 0.08 - 0.13 * i) / 0.55, 0, 1);
                feathers[i].Opacity = own is > 0 and < 1 ? Math.Sin(Math.PI * own) : 0;
                feathers[i].RenderTransform = new TransformGroup { Children = { new RotateTransform(50 * Math.Sin(own * 7 + i)), new TranslateTransform(StageWidth / 2 - 48 + 32 * i + 16 * Math.Sin(own * 8 + 2 * i), Headroom + 96 + 66 * own) } };
            }
        });
    }

    // ── the hamster: not without the supplies ────────────────────────────────
    private async Task HoardAsync()
    {
        _luggage.Kind = _figure.Design.Menu.FirstOrDefault(s => _figure.Design.TasteOf(s) == Taste.Loved, _figure.Design.Menu[0]);
        PetPose Carrying(PetPose pose) => pose with { Held = new Point(110, 116), HeldSize = 1, LeftWing = new Point(91, 126), RightWing = new Point(129, 126) };
        Say("bye");
        // Nobody looking?
        await ActAsync(1.05, p => Carrying(new() { Face = PetFace.Scared, Gaze = new Vector(9 * Math.Sin(p * 11), 0), Tilt = 5 * Math.Sin(p * 11), Floating = p > 0.5 ? Love : Floating.None }));
        _carrying = Carrying;
        await JumpDownAsync();
        await RunToAsync(Nearby(120, 170));
        await JumpAsync(() => new Point(_feet.X, Hidden));
        // Up to the eyes once more: nothing left behind?
        await RiseAsync(118 * _pixels, 0.2);
        await ActAsync(0.5, p => new() { Gaze = new Vector(9 * Math.Sin(p * 9), -2), Ears = Math.Sin(p * 12) });
        await RiseAsync(-118 * _pixels, 0.14);
    }

    // ── the cat: leaves without a look back. Almost ──────────────────────────
    private async Task StrutAsync()
    {
        Say("bye");
        await ActAsync(0.8, p => new() { Face = PetFace.Annoyed, Tilt = -7 * Math.Min(1, p * 4), Gaze = new Vector(-9, -4), Tail = Math.Sin(p * 9) });
        await JumpDownAsync();
        var side = Roomier;
        var from = _feet;
        PetPose Walk(double p) => new() { Lids = 0.35, Tilt = 5 * Math.Sin(p * 13) + 3 * side, Rise = 3 * Math.Abs(Math.Sin(p * 13)), Gaze = new Vector(9 * side, -3), LeftFoot = Math.Max(0, 7 * Math.Sin(p * 13)), RightFoot = Math.Max(0, -7 * Math.Sin(p * 13)), Tail = 0.5 + 0.5 * Math.Sin(p * 13) };
        await ActAsync(0.6, Walk, p => _feet.X = from.X + side * 78 * _pixels * p);
        await ActAsync(0.75, p => new() { Face = p is > 0.3 and < 0.85 ? PetFace.Happy : PetFace.Normal, Gaze = new Vector(-9 * side, -6), Tilt = -6 * side * Math.Sin(Math.PI * p), Tail = Math.Sin(p * 8), Floating = p > 0.25 ? Floating.Hearts : Floating.None });
        await JumpAsync(() => new Point(_feet.X + side * 1.2 * _pixels, Hidden), 60);
    }

    // ── everybody else ───────────────────────────────────────────────────────
    private async Task WaveAsync()
    {
        Say("bye");
        await ActAsync(1.15, p => PetActs.WaveHello.At(p * 1.3) with { Floating = Love });
        if (_flies)
        {
            var there = Above(_feet.X + Roomier * 420 * _pixels);
            await FlyAsync(() => there);
            return;
        }
        await JumpDownAsync();
        await JumpAsync(() => new Point(_feet.X + Roomier * 60 * _pixels, Hidden));
    }

    /// <summary>At night nobody wakes it: it dreams on somewhere else.</summary>
    private async Task FadeAsleepAsync()
    {
        _figure.WearsNightcap = true;
        Say("dream");
        await ActAsync(2.2, p => PetActs.Sleep(_seconds), p => _stage.Opacity = 1 - Math.Pow(p, 3));
    }

    private Func<PetPose, PetPose>? _carrying;

    /// <summary>What it takes along, in front of the body and behind the hands.</summary>
    private void Pack(in PetPose pose)
    {
        _luggage.Visibility = pose.Held != null ? Visibility.Visible : Visibility.Collapsed;
        if (pose.Held is not { } held) return;
        var at = _figure.OnBody(held);
        Canvas.SetLeft(_luggage, MarginX + at.X - 22);
        Canvas.SetTop(_luggage, Headroom + at.Y - 22);
    }
}
