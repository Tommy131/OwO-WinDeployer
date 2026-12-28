using System.Diagnostics;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Media;

namespace OwOWinDeployer.App.Views.Pet;

public sealed partial class PetTripWindow
{
    private enum TravelProp { None, Bundle, Book, Leaf, Button, Crumb, Surprise, Stars }
    private TravelPicture? _travelPicture;
    private Border? _caption;

    internal static double AskedSeconds(double crossingSeconds, bool called, bool arriving) =>
        called ? crossingSeconds * 0.66 + (arriving ? 0.58 : 0.31) : crossingSeconds + (arriving ? 0.60 : 0.70);

    private async Task AskedAsync(PetCrossingScene scene, PetMove move)
    {
        var arriving = Crossing == PetCrossing.Arrive;
        var bag = _figure.Design.Id switch { "owl" => TravelProp.Book, "cat" or "hamster" => TravelProp.None, _ => TravelProp.Bundle };
        var cheeks = _figure.Design.Id == "hamster" && !move.Called ? 1 : 0;
        if (!arriving)
        {
            TravelSay(move.Called ? "callHurry" : "sendGo");
            var pose = move.Called ? PetActs.Perk : _figure.Design.Id == "cat" ? PetActs.Glance : PetActs.WaveHello;
            var turn = _lines.TravelVariant("turn", 2) == 0 ? 1 : -1;
            await PlayTravel(move.Called ? 0.31 : 0.70, (p, ms) =>
            {
                Props(move.Called ? TravelProp.Surprise : bag);
                var frame = pose.At(p * pose.Seconds);
                if (turn < 0 && frame.RightWing is { } wave) frame = frame with { LeftWing = PetDesign.Mirror(wave), RightWing = null };
                Draw(frame with { PuffedCheeks = cheeks, Tilt = turn * (move.Called ? -9 * p : 13 * Math.Sin(Math.Tau * p)) }, ms);
            });
        }
        await PlayTravel(scene.Seconds * (move.Called ? 0.66 : 1), (p, ms) =>
        {
            Props(move.Called ? TravelProp.None : bag);
            var frame = scene.At(scene.Seconds * p);
            PaintCrossing(frame with { Pose = frame.Pose with { PuffedCheeks = cheeks,
                Face = cheeks > 0 ? PetFace.Happy : frame.Pose.Face } }, ms);
        });
        if (!arriving) return;
        var souvenir = TravelSay(move.Called ? "callHome" : "sendArrive");
        var land = _feet;
        await PlayTravel(move.Called ? 0.58 : 0.60, (p, ms) =>
        {
            var sign = CrossingSide == PetSide.Left ? -1 : 1;
            _feet = land + new Vector(move.Called ? -sign * 33 * Math.Sin(Math.PI * p) * (1 - p) * _pixels : 0, 0);
            MoveWindow();
            Props(move.Called ? souvenir switch
            {
                PetSouvenir.Leaf => TravelProp.Leaf, PetSouvenir.Button => TravelProp.Button, PetSouvenir.Crumb => TravelProp.Crumb, _ => TravelProp.None,
            } : p < 0.75 ? bag : TravelProp.None, putDown: !move.Called ? p : 0);
            var pose = move.Called ? PetActs.Land : PetActs.LookAround;
            Draw(pose.At(p * pose.Seconds) with { Tilt = move.Called ? -sign * 22 * Math.Sin(Math.PI * p) : 0,
                PuffedCheeks = cheeks * (1 - p), Face = cheeks > 0 ? PetFace.Happy : PetFace.Normal }, ms);
        });
    }

    // One desktop lets go before the other shows it: the pet is never seen twice.
    private const double CarryOut = 0.18, CarryGap = 0.3;

    private async Task FinishCarryAsync(bool leaving)
    {
        PrepareCaption(new(PetMoveReason.Carried, CrossingSide));
        if (leaving)
        {
            TravelSay("carryEdge");
            var sideways = CrossingSide is PetSide.Left or PetSide.Right;
            await PlayTravel(CarryOut, (p, ms) =>
            {
                var squeeze = Math.Sin(Math.PI * p);
                Draw(new PetPose { Stretch = (sideways ? 0.62 : -0.62) * squeeze, Face = PetFace.Tight, Swing = CarrySwing.Angle * (1 - p) }, ms);
                Opacity = 1 - p * p;
            });
            return;
        }
        TravelSay("carryDrop");
        var home = _home();
        var how = _figure.Design.Crosses;
        var height = Math.Clamp((_ground.Bottom - home.Y) / _pixels, 45, 145) * _pixels;
        var mentioned = false;
        await PlayTravel(1.05, (p, ms) =>
        {
            var pose = CarryLanding(how, p);
            var fall = Math.Min(1, p / 0.56);
            _feet = home - new Vector(0, height * (1 - fall * fall));
            if (CarryDizzy && !mentioned && p > 0.63)
            {
                mentioned = true;
                TravelSay("carryAgain");
            }
            _flying = how == PetCrosses.Fly && p < 0.56;
            _flap = p * 11;
            MoveWindow();
            Draw(pose, ms);
        });
    }

    internal static PetPose CarryLanding(PetCrosses how, double p)
    {
        if (how == PetCrosses.Dig)
        {
            var bounce = Math.Clamp((p - 0.54) / 0.39, 0, 1);
            return new() { Tilt = 360 * Math.Min(p / 0.72, 1), Stretch = -0.28 * Math.Sin(Math.PI * p),
                Rise = 28 * (1 - bounce) * Math.Abs(Math.Sin(Math.Tau * bounce)), Face = p is > 0.72 and < 0.98 ? PetFace.Dizzy : PetFace.Normal };
        }
        if (how == PetCrosses.Fly)
            return new() { Tilt = p > 0.56 ? 12 * (1 - p) * Math.Sin(70 * p) : 7 * Math.Sin(28 * p), Ears = Math.Sin(48 * p) * (1 - p) };
        return new() { Stretch = -0.17 * Math.Max(0, Math.Sin(Math.PI * Math.Clamp((p - 0.52) / 0.35, 0, 1))),
            Gaze = how == PetCrosses.Climb ? new Vector(7 * Math.Sin(Math.PI * p), 0) : default };
    }

    private async Task PlayTravel(double duration, Action<double, double> paint)
    {
        var clock = Stopwatch.StartNew();
        while (true)
        {
            var ms = await FrameAsync();
            if (!SystemParameters.ClientAreaAnimation) throw new OperationCanceledException();
            var p = Math.Min(1, clock.Elapsed.TotalSeconds / duration);
            paint(p, ms);
            if (p == 1) return;
        }
    }

    private PetSouvenir TravelSay(string group)
    {
        var (text, item) = _lines.Travel(group);
        _bubble.Say(text, new Point(StageWidth / 2, Headroom + _figure.Design.HeadTop), StageWidth);
        return item;
    }

    private void PrepareCaption(PetMove move)
    {
        if (PetCrossingWords.NarrationGroup(move, _figure.Design.Crosses, Narrate, _random.Next(2) == 0) is not { } group) return;
        var text = new TextBlock { Text = _lines.Travel(group, caption: true).Text, MaxWidth = StageWidth - 68, TextWrapping = TextWrapping.Wrap, TextAlignment = TextAlignment.Center, FontSize = 11 };
        text.SetResourceReference(TextBlock.ForegroundProperty, "TextPrimary");
        _caption = new() { Child = text, Padding = new Thickness(8, 4, 8, 4), CornerRadius = Skin.Radius(8), BorderThickness = new Thickness(1), IsHitTestVisible = false };
        _caption.SetResourceReference(Border.BackgroundProperty, "CardBg");
        _caption.SetResourceReference(Border.BorderBrushProperty, "BorderSoft");
        Canvas.SetLeft(_caption, 34);
        _stage.Children.Add(_caption);
        PlaceCaption();
    }

    private void PlaceCaption()
    {
        if (_caption != null) Canvas.SetTop(_caption, _ground.Bottom - _feet.Y >= 43 * _pixels
            ? Headroom + PetFigure.FeetY + 2 : Headroom + PetFigure.FeetY - 43);
    }

    private void Props(TravelProp prop, double strength = 1, double putDown = 0)
    {
        if (_travelPicture == null)
        {
            _travelPicture = new() { Width = 100, Height = 90, IsHitTestVisible = false };
            Canvas.SetLeft(_travelPicture, MarginX + PetFigure.CenterX - 10);
            Canvas.SetTop(_travelPicture, Headroom + 43 + 61 * putDown);
            _stage.Children.Insert(_stage.Children.IndexOf(_bubble), _travelPicture);
        }
        Canvas.SetTop(_travelPicture, Headroom + (prop is TravelProp.Surprise or TravelProp.Stars ? -10 : 43 + 61 * putDown));
        _travelPicture.Update(prop, strength);
    }

    private sealed class TravelPicture : FrameworkElement
    {
        private TravelProp _prop;
        private double _strength;
        internal void Update(TravelProp prop, double strength) { (_prop, _strength) = (prop, strength); InvalidateVisual(); }

        protected override void OnRender(DrawingContext dc)
        {
            if (_strength <= 0) return;
            dc.PushOpacity(_strength);
            switch (_prop)
            {
                case TravelProp.Bundle:
                    dc.DrawLine(new Pen(Brushes.SaddleBrown, 4), new(12, 72), new(66, 12));
                    dc.DrawEllipse(Brushes.IndianRed, new Pen(Brushes.Maroon, 1), new(67, 29), 14, 17);
                    break;
                case TravelProp.Book:
                    dc.DrawRoundedRectangle(Brushes.SteelBlue, new Pen(Brushes.Navy, 1), new Rect(16, 33, 25, 30), 2, 2);
                    dc.DrawLine(new Pen(Brushes.OldLace, 3), new(19, 59), new(38, 59));
                    break;
                case TravelProp.Button:
                    dc.DrawEllipse(Brushes.MediumPurple, new Pen(Brushes.Indigo, 1), new(32, 54), 9, 9);
                    dc.DrawEllipse(Brushes.Indigo, null, new(29, 54), 1.5, 1.5);
                    dc.DrawEllipse(Brushes.Indigo, null, new(35, 54), 1.5, 1.5);
                    break;
                case TravelProp.Leaf:
                    dc.DrawEllipse(Brushes.OliveDrab, new Pen(Brushes.DarkGreen, 1), new(34, 52), 13, 6);
                    dc.DrawLine(new Pen(Brushes.DarkGreen, 1), new(19, 57), new(42, 51));
                    break;
                case TravelProp.Crumb:
                    dc.DrawEllipse(Brushes.Peru, new Pen(Brushes.SaddleBrown, 1), new(31, 55), 7, 5);
                    break;
                case TravelProp.Surprise:
                    dc.DrawRoundedRectangle(Brushes.Goldenrod, null, new Rect(24, 0, 5, 18), 2, 2);
                    dc.DrawEllipse(Brushes.Goldenrod, null, new(26.5, 23), 2.5, 2.5);
                    break;
                case TravelProp.Stars:
                    for (var i = 0; i < 6; i++)
                    {
                        var angle = i * Math.Tau / 6;
                        var r = 45 * (1 - _strength) + 10;
                        var star = new Point(15 + r * Math.Cos(angle), 42 + r * Math.Sin(angle));
                        var pen = new Pen(Brushes.Goldenrod, 2);
                        dc.DrawLine(pen, star - new Vector(4, 0), star + new Vector(4, 0));
                        dc.DrawLine(pen, star - new Vector(0, 4), star + new Vector(0, 4));
                    }
                    break;
            }
            dc.Pop();
        }
    }
}
