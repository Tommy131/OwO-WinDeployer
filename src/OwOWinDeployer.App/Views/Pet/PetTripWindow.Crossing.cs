using System.Diagnostics;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Media;
using OwOWinDeployer.Core.I18n;

namespace OwOWinDeployer.App.Views.Pet;

public sealed partial class PetTripWindow
{
    internal PetSide CrossingSide { get; init; }
    internal Rect CrossingMonitor { get; init; }
    internal Point? CarriedPointer { get; set; }
    internal Dangle CarrySwing { get; init; } = new();
    internal PetMove? Move { get; init; }
    internal bool Narrate { get; init; }
    internal bool? CarryScene { get; init; } // True on the leaving edge, false for the landing.
    internal bool CarryPop { get; init; }
    internal bool CarryDizzy { get; init; }
    private PetCrossingScene? _scene;
    private Canvas? _bodyLayer;
    private CrossingEarth? _earth;
    private bool Flutters => _figure.Design.Id is "budgie" or "budgie-blue";

    private void BeginCrossing(PetCrossing direction)
    {
        _scene = new(_figure.Design.Crosses, direction, CrossingSide, _ground, CrossingMonitor, _home(), _pixels, Flutters);
        if (_figure.Design.Crosses == PetCrosses.Dig)
        {
            _bodyLayer = new() { Width = StageWidth, Height = StageHeight };
            foreach (var part in new UIElement[] { _figure, _luggage, _leftWing, _rightWing })
            {
                _stage.Children.Remove(part);
                _bodyLayer.Children.Add(part);
            }
            _stage.Children.Insert(0, _bodyLayer);
            _stage.Children.Insert(1, _earth = new() { Width = StageWidth, Height = StageHeight });
        }
        PaintCrossing(_scene.At(0), 0);
    }

    private async Task CrossAsync()
    {
        var scene = _scene!;
        if (Move is { Explicit: true } move)
        {
            PrepareCaption(move);
            await AskedAsync(scene, move);
            return;
        }
        var clock = Stopwatch.StartNew();
        var waking = WakeForDeparture ? 0.3 : 0;
        var chirped = false;
        while (true)
        {
            var ms = await FrameAsync();
            var t = clock.Elapsed.TotalSeconds;
            if (!SystemParameters.ClientAreaAnimation || t >= scene.Seconds + waking) return;
            if (t < waking)
            {
                Draw(PetActs.WakeUp.At(t / waking * PetActs.WakeUp.Seconds), ms);
                continue;
            }
            if (Flutters && _figure.Design.Crosses == PetCrosses.Fly && !chirped && t > 0.65)
            {
                chirped = true;
                _bubble.Say(Localizer.T("pets.follow.chirp"), new Point(StageWidth / 2, Headroom + _figure.Design.HeadTop), StageWidth);
            }
            PaintCrossing(scene.At(t - waking), ms);
        }
    }

    private void PaintCrossing(PetCrossingScene.Frame frame, double ms)
    {
        (_feet, _flying, _flap) = (frame.Feet, frame.Wings, frame.Beat);
        MoveWindow();
        if (_earth != null && _bodyLayer != null)
        {
            var earth = frame.Earth is { } at ? new Point(
                MarginX + PetFigure.CenterX + (at.X - _feet.X) / _pixels,
                Headroom + PetFigure.FeetY + (at.Y - _feet.Y) / _pixels) : (Point?)null;
            _bodyLayer.Clip = earth is { } dirt ? new RectangleGeometry(new Rect(0, 0, StageWidth, Math.Clamp(dirt.Y, 0, StageHeight))) : null;
            _earth.Show(earth, frame.Mound, frame.Crumbs, _seconds);
        }
        Draw(frame.Pose, ms);
    }

    private async Task DangleAsync()
    {
        var last = CarriedPointer!.Value;
        var shown = CarryPop ? -1 : 0.0;
        var clock = Stopwatch.StartNew();
        if (CarryPop) Opacity = 0;
        while (true)
        {
            var ms = await FrameAsync();
            if (!SystemParameters.ClientAreaAnimation) return;
            if (shown < 0 && clock.Elapsed.TotalSeconds >= CarryGap)
            {
                shown = clock.Elapsed.TotalSeconds;
                Opacity = 1;
                PrepareCaption(new(PetMoveReason.Carried, PetSide.Right));
                TravelSay("carryThrough");
            }
            var at = CarriedPointer ?? last;
            CarrySwing.Move((at - last) / _pixels, ms);
            last = at;
            _feet = at + new Vector(0, (PetFigure.FeetY - PetFigure.GripY + PetActs.LiftHeight) * _pixels);
            MoveWindow();
            if (CarryPop && shown >= 0) Props(TravelProp.Stars, Math.Clamp(1 - (clock.Elapsed.TotalSeconds - shown) / 0.52, 0, 1));
            Draw(PetActs.Dangling(_seconds, 0.3, CarrySwing.Speed, _flies) with { Swing = CarrySwing.Angle }, ms);
        }
    }

    private sealed class CrossingEarth : FrameworkElement
    {
        private static readonly Brush Soil = Frozen(136, 88, 52), Speck = Frozen(206, 164, 112);
        private Point? _at;
        private double _mound, _crumbs, _seconds;

        internal void Show(Point? at, double mound, double crumbs, double seconds)
        {
            (_at, _mound, _crumbs, _seconds) = (at, mound, crumbs, seconds);
            InvalidateVisual();
        }

        protected override void OnRender(DrawingContext dc)
        {
            if (_at is not { } at) return;
            if (_mound > 0)
                dc.DrawEllipse(Soil, null, at + new Vector(0, 2), 61 * _mound, 23 * _mound);
            if (_crumbs <= 0) return;
            for (var i = 0; i < 10; i++)
            {
                var age = (_seconds * 2.8 + i / 10.0) % 1;
                var dx = (i % 5 + 2) * 11 * (i % 2 == 0 ? 1 : -1);
                dc.DrawEllipse(i % 3 == 0 ? Speck : Soil, null,
                    at + new Vector(dx * age, -8 - 180 * age * (1 - age)), 4 * _crumbs, 2.7 * _crumbs);
            }
        }

        private static Brush Frozen(byte r, byte g, byte b)
        {
            var brush = new SolidColorBrush(Color.FromRgb(r, g, b));
            brush.Freeze();
            return brush;
        }
    }
}
