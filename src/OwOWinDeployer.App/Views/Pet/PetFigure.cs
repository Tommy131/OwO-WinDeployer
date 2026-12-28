using System.Windows;
using System.Windows.Controls;
using System.Windows.Media;
using System.Windows.Shapes;
using OwOWinDeployer.App.Services.Pets;

namespace OwOWinDeployer.App.Views.Pet;

/// <summary>Draws a <see cref="PetDesign"/> in a <see cref="PetPose"/>. The arms are drawn by the owner, because at the
/// desk they reach over the keyboard that hides the rest of the body.</summary>
public sealed class PetFigure : Canvas
{
    public const double FigureWidth = 220, FigureHeight = 176, CenterX = 110, EyesY = 68, FeetY = 163;
    /// <summary>The height of the hands of a pet that hugs the pointer; it swings around this point.</summary>
    public const double GripY = 116;

    private static readonly Brush Sky = Frozen("#3FA2F7"), Star = Frozen("#F6A623"), Band = Frozen("#2B3240"), Cushion = Frozen("#FF6B8A"), Drool = Frozen("#90BFE3FF"), Spark = Frozen("#FF7A3D"), Cap = Frozen("#6C63C7"), CapDark = Frozen("#544BAA"), Wool = Frozen("#F6F1FF"), TearDrop = Frozen("#7CC4FF"), Love = Frozen("#FF5C86"), Crumb = Frozen("#C98A3D");

    private readonly ScaleTransform _size = new() { CenterX = CenterX, CenterY = 156 }, _mouthOpen = new(0, 0), _mouth = new(), _bubble = new(0, 0);
    private readonly ScaleTransform _puff = new(1, 1, CenterX, 85);
    private readonly RotateTransform _tilt = new() { CenterX = CenterX, CenterY = 150 }, _tail = new(), _leftEar = new(), _rightEar = new(), _leftSpin = new(), _rightSpin = new(), _swing = new() { CenterX = CenterX, CenterY = GripY };
    private readonly ScaleTransform _leftPupil = new(), _rightPupil = new();
    private readonly TranslateTransform _shift = new(), _leftFoot = new(), _rightFoot = new(), _look = new();
    private readonly RectangleGeometry _leftLid = new(), _rightLid = new();
    private readonly Canvas _body = new() { Width = FigureWidth, Height = FigureHeight };
    private readonly TextBlock[] _air = { InAir(), InAir(), InAir() };
    private readonly Floating[] _drifting = new Floating[3];
    private readonly double[] _drifted = new double[3];

    private PetDesign _design = null!;
    private UIElement _feet = null!, _eyesOpen = null!, _eyesClosed = null!, _eyesHappy = null!, _eyesDizzy = null!, _eyesTight = null!, _brows = null!, _tufts = null!, _cheeks = null!, _headphones = null!, _sleepBubble = null!, _tear = null!, _sadBrows = null!, _usualMouth = null!, _sadMouth = null!, _nightcap = null!;
    private readonly TranslateTransform _tearDown = new();
    private bool _showFeet;

    public PetFigure() : this(PetLibrary.Get(null)) { }

    public PetFigure(PetDesign design)
    {
        (Width, Height) = (FigureWidth, FigureHeight);
        _body.RenderTransform = new TransformGroup { Children = { _size, _tilt, _swing, _shift } };
        Children.Add(_body);
        Design = design;
    }

    public bool ShowFeet { set { _showFeet = value; _feet.Visibility = Show(value); } }

    /// <summary>What the face shows besides the pose.</summary>
    public bool Frowning { get; set; }
    public bool Blushing { get; set; }
    /// <summary>Wearing headphones.</summary>
    public bool Listening { get; set; }
    public bool WearsNightcap { get; set; }
    /// <summary>Shaken awake: tufts stand up, and the nightcap sits askew.</summary>
    public bool Ruffled { get; set; }

    public PetDesign Design
    {
        get => _design;
        set { if (ReferenceEquals(value, _design)) return; _design = value; Build(); }
    }

    // ── building ─────────────────────────────────────────────────────────────
    private void Build()
    {
        var d = _design;
        _body.Children.Clear();
        (_tail.CenterX, _tail.CenterY) = (d.TailPivot.X, d.TailPivot.Y);
        (_leftEar.CenterX, _leftEar.CenterY) = (d.EarPivot.X, d.EarPivot.Y);
        (_rightEar.CenterX, _rightEar.CenterY) = (PetDesign.Mirror(d.EarPivot).X, d.EarPivot.Y);
        (_leftSpin.CenterX, _leftSpin.CenterY, _rightSpin.CenterX, _rightSpin.CenterY) = (d.LeftEye.X, d.LeftEye.Y, d.RightEye.X, d.RightEye.Y);

        (_leftPupil.CenterX, _leftPupil.CenterY, _rightPupil.CenterX, _rightPupil.CenterY) = (d.LeftEye.X, d.LeftEye.Y, d.RightEye.X, d.RightEye.Y);

        Add(Layer(PetPart.Tail, _tail));
        Add(_feet = Both(PetPart.Foot, _leftFoot, _rightFoot));
        Add(Both(PetPart.Ear, _leftEar, _rightEar));
        Add(Layer(PetPart.Body));

        var lids = new Canvas { Children = { Lid(d.LeftEye, _leftLid), Lid(d.RightEye, _rightLid) } };
        Add(_eyesOpen = new Canvas { Children = { Layer(PetPart.Eyes), Pupils(), lids } });
        // The standard eyes are drawn for a diameter of 48.
        var unit = d.EyeSize / 48;
        Add(_eyesClosed = d.Has(PetPart.EyesClosed) ? Layer(PetPart.EyesClosed) : AtEyes("M -17,0 Q 0,14 17,0", d.EyeLine, 5));
        Add(_eyesHappy = d.Has(PetPart.EyesHappy) ? Layer(PetPart.EyesHappy) : AtEyes("M -17,8 Q 0,-14 17,8", d.EyeLine, 6));
        const string spiral = "M 0,0 A 4,4 0 0 1 6,4 A 9,9 0 0 1 -9,4 A 12,12 0 0 1 3,-13 A 15,15 0 0 1 15,4";
        Add(_eyesDizzy = new Canvas { Children = { Layer(PetPart.Eyes), Eye(d.LeftEye, spiral, d.EyeDark, 4, _leftSpin), Eye(d.RightEye, spiral, d.EyeDark, 4, _rightSpin) } });
        Add(_eyesTight = new Canvas { Children = { Eye(d.LeftEye, "M -13,-11 L 9,0 L -13,11", d.EyeLine, 5.5, null), Eye(d.RightEye, "M 13,-11 L -9,0 L 13,11", d.EyeLine, 5.5, null) } });
        Add(_brows = d.Has(PetPart.Brows) ? Layer(PetPart.Brows) : new Canvas
        {
            Children = { Eye(d.LeftEye, "M -19,-24 L 17,-12", d.EyeDark, 7, null), Eye(d.RightEye, "M 19,-24 L -17,-12", d.EyeDark, 7, null) },
        });

        Add(_sadBrows = new Canvas
        {
            Children = { Eye(d.LeftEye, "M -20,-20 Q -4,-25 11,-33", d.EyeDark, 6, null), Eye(d.RightEye, "M 20,-20 Q 4,-25 -11,-33", d.EyeDark, 6, null) },
        });
        Add(_cheeks = Layer(PetPart.Cheeks, _puff));
        var open = Layer(PetPart.MouthOpen, _mouthOpen);
        var mouth = Layer(PetPart.Mouth, _mouth);
        // A mouth opens downwards from its upper edge.
        (_mouthOpen.CenterX, _mouthOpen.CenterY) = (CenterX, Top(PetPart.MouthOpen));
        (_mouth.CenterX, _mouth.CenterY) = (CenterX, Top(PetPart.Mouth));
        Add(open);
        Add(_usualMouth = mouth);
        Add(_sadMouth = Layer(PetPart.MouthSad));
        Add(Layer(PetPart.Front));
        Add(_headphones = Headphones());
        Add(_tufts = Tufts());
        Add(_nightcap = Nightcap());
        // From the outer corner of the left eye, down the cheek.
        var corner = new Point(d.LeftEye.X - d.EyeSize * 0.22, d.LeftEye.Y + d.EyeSize * 0.42);
        var drop = Geometry.Parse("M 0,-5 C 2,-1 4,1 4,4 C 4,7 2,8.5 0,8.5 C -2,8.5 -4,7 -4,4 C -4,1 -2,-1 0,-5 Z").Clone();
        drop.Transform = new TranslateTransform(corner.X, corner.Y);
        _tear = Draw(new PetShape(drop, TearDrop, Brushes.White, 1.2));
        _tear.RenderTransform = _tearDown;
        Add(_tear);
        var nose = new Point(114, Math.Max(80, Top(PetPart.Mouth) + 6));
        Add(_sleepBubble = new Ellipse { Width = 30, Height = 30, Fill = Drool, Stroke = Brushes.White, StrokeThickness = 2, RenderTransform = new TransformGroup { Children = { _bubble, new TranslateTransform(nose.X, nose.Y) } } });
        var air = new Canvas { IsHitTestVisible = false };
        // The things in the air belong around the head, wherever that is.
        SetTop(air, Math.Max(0, d.HeadTop - 28));
        foreach (var thing in _air) { (thing.Parent as Canvas)?.Children.Remove(thing); air.Children.Add(thing); }
        Add(air);
        ShowFeet = _showFeet;
        Display(default, default, 0);

        void Add(UIElement part) => _body.Children.Add(part);
        double Top(PetPart part) => d[part].Count == 0 ? 86 : d[part].Min(s => s.Outline.Bounds.Top);
        UIElement AtEyes(string path, Brush brush, double width) => new Canvas { Children = { Eye(d.LeftEye, path, brush, width, null), Eye(d.RightEye, path, brush, width, null) } };
        UIElement Eye(Point at, string path, Brush brush, double width, Transform? turn)
        {
            var outline = Geometry.Parse(path).Clone();
            outline.Transform = new MatrixTransform(unit, 0, 0, unit, at.X, at.Y);
            var shape = Draw(new PetShape(outline, null, brush, Math.Max(2.5, width * Math.Sqrt(unit))));
            if (turn != null) shape.RenderTransform = turn;
            return shape;
        }
        // Each shrinks towards its own eye.
        UIElement Pupils()
        {
            Canvas left = new() { RenderTransform = _leftPupil }, right = new() { RenderTransform = _rightPupil };
            foreach (var shape in d[PetPart.Pupils]) (shape.Outline.Bounds is var b && b.Left + b.Width / 2 < CenterX ? left : right).Children.Add(Draw(shape));
            return new Canvas { RenderTransform = _look, Children = { left, right } };
        }
        UIElement Lid(Point at, RectangleGeometry clip)
        {
            var size = d.EyeSize + 1;
            var lid = new Ellipse { Width = size, Height = size, Fill = d.LidFill, Clip = clip };
            SetLeft(lid, at.X - size / 2);
            SetTop(lid, at.Y - size / 2);
            return lid;
        }
        UIElement Nightcap()
        {
            // Drawn for a head that is 116 wide, with the middle of its upper edge at 0,0; the tip hangs to the right.
            var size = Math.Clamp((CenterX - d.HeadSide.X) / 58, 0.5, 1.2);
            var place = new MatrixTransform(size, 0, 0, size, CenterX, d.HeadTop + 6 * size);
            Path Piece(string path, Brush? fill, Brush? stroke, double width)
            {
                var outline = Geometry.Parse(path).Clone();
                outline.Transform = place;
                return Draw(new PetShape(outline, fill, stroke, width * size));
            }
            return new Canvas
            {
                Children =
                {
                    Piece("M -34,2 C -28,-30 -2,-46 30,-36 C 52,-29 62,-10 62,10 C 52,-6 42,-8 34,2 Z", Cap, Brushes.White, 3),
                    Piece("M -12,-26 L -4,-1 M 12,-37 L 18,-2 M 35,-33 L 38,-5", null, CapDark, 5),
                    Piece("M -38,3 Q 0,-13 38,3 Q 42,9 36,13 Q 0,-2 -36,13 Q -42,9 -38,3 Z", Wool, Brushes.White, 2),
                    Piece("M 54,14 A 8.5,8.5 0 1 1 71,14 A 8.5,8.5 0 1 1 54,14 Z", Wool, Cap, 1.5),
                },
            };
        }
        UIElement Tufts()
        {
            var strands = Geometry.Parse("M -24,8 L -35,-8 L -20,2 M -12,3 L -13,-17 L -4,1").Clone();
            strands.Transform = new TranslateTransform(CenterX - 14, d.HeadTop);
            return Draw(new PetShape(strands, null, d.LidFill, 5));
        }
        UIElement Headphones()
        {
            var (left, right) = (d.HeadSide, PetDesign.Mirror(d.HeadSide));
            var reach = CenterX - left.X;
            var size = Math.Clamp(reach / 58, 0.5, 1.2);   // fits the head
            var band = Geometry.Parse(FormattableString.Invariant($"M {left.X},{left.Y - 8} C {left.X},{d.HeadTop - 2} {left.X + reach * 0.45},{d.HeadTop - 5} {CenterX},{d.HeadTop - 5} C {right.X - reach * 0.45},{d.HeadTop - 5} {right.X},{d.HeadTop - 2} {right.X},{right.Y - 8}"));
            return new Canvas
            {
                Children =
                {
                    Draw(new PetShape(band, null, Brushes.White, 7 * size + 4)), Draw(new PetShape(band, null, Band, 7 * size)),
                    Cup(left, -1), Cup(right, 1),
                },
            };
            Canvas Cup(Point at, int side) => new()
            {
                Children =
                {
                    Draw(new PetShape(new RectangleGeometry(new Rect(at.X - (9 + side * 3) * size, at.Y - 15 * size, 18 * size, 30 * size), 8 * size, 8 * size), Cushion, Brushes.White, 2)),
                    Draw(new PetShape(new RectangleGeometry(new Rect(at.X - (7 - side * 4) * size, at.Y - 11 * size, 14 * size, 22 * size), 6 * size, 6 * size), Band, null, 0)),
                },
            };
        }
    }

    private Canvas Layer(PetPart part, Transform? moved = null)
    {
        var layer = new Canvas();
        foreach (var shape in _design[part]) layer.Children.Add(Draw(shape));
        if (moved != null) layer.RenderTransform = moved;
        return layer;
    }

    /// <summary>A part that is drawn once for the left and appears on both sides.</summary>
    private Canvas Both(PetPart part, Transform left, Transform right)
    {
        var mirrored = Layer(part);
        mirrored.RenderTransform = new TransformGroup { Children = { new MatrixTransform(-1, 0, 0, 1, FigureWidth, 0), right } };
        return new Canvas { Children = { Layer(part, left), mirrored } };
    }

    private static Path Draw(PetShape shape) => new()
    {
        Data = shape.Outline, Fill = shape.Fill, Stroke = shape.Stroke, StrokeThickness = shape.Width,
        StrokeStartLineCap = PenLineCap.Round, StrokeEndLineCap = PenLineCap.Round, StrokeLineJoin = PenLineJoin.Round,
    };

    private static TextBlock InAir() => new() { FontSize = 20, FontWeight = FontWeights.Bold, FontFamily = new FontFamily("Segoe UI Symbol") };

    // ── showing a pose ───────────────────────────────────────────────────────
    /// <summary><paramref name="seconds"/> drives what moves by itself: the tail, spinning eyes and the things in the air.</summary>
    public void Display(in PetPose pose, Vector gaze, double seconds)
    {
        // Volume stays the same: what grows taller gets thinner.
        (_size.ScaleX, _size.ScaleY) = (1 - pose.Stretch * 0.6, 1 + pose.Stretch);
        _tilt.Angle = pose.Tilt;
        _swing.Angle = pose.Swing;
        (_shift.X, _shift.Y) = (pose.Slide, -pose.Rise);
        (_leftFoot.Y, _rightFoot.Y) = (-pose.LeftFoot, -pose.RightFoot);
        // Poses describe the look for pupils that move by 9.
        (_look.X, _look.Y) = (gaze.X * _design.Look / 9, gaze.Y * _design.Look / 9);
        _tail.Angle = _design.TailSwing * Math.Clamp(pose.Tail, -1, 1);
        _leftEar.Angle = _design.EarSwing * Math.Clamp(pose.Ears, -1, 1);
        _rightEar.Angle = -_leftEar.Angle;

        var closed = pose.Face == PetFace.Asleep || pose.Face == PetFace.Normal && pose.Lids > 0.94;
        _eyesOpen.Visibility = Show(!closed && (pose.Face is PetFace.Normal or PetFace.Annoyed or PetFace.Sad or PetFace.Scared));
        _eyesClosed.Visibility = Show(closed);
        _eyesHappy.Visibility = Show(pose.Face == PetFace.Happy);
        _eyesDizzy.Visibility = Show(pose.Face == PetFace.Dizzy);
        _eyesTight.Visibility = Show(pose.Face == PetFace.Tight);
        _leftPupil.ScaleX = _leftPupil.ScaleY = _rightPupil.ScaleX = _rightPupil.ScaleY = pose.Face == PetFace.Scared ? 0.68 : 1;
        var size = _design.EyeSize + 1;
        _leftLid.Rect = _rightLid.Rect = new Rect(0, 0, size, size * Math.Clamp(pose.Lids, 0, 1));
        _brows.Visibility = Show(pose.Face == PetFace.Annoyed || pose.Face == PetFace.Normal && Frowning);
        _sadBrows.Visibility = Show(pose.Face is PetFace.Sad or PetFace.Scared);
        var frowns = pose.Face == PetFace.Sad && _design.Has(PetPart.MouthSad);
        (_usualMouth.Visibility, _sadMouth.Visibility) = (Show(!frowns), Show(frowns));
        _cheeks.Visibility = Show(pose.Face is PetFace.Happy or PetFace.Annoyed || pose.Face == PetFace.Normal && Blushing);
        (_puff.ScaleX, _puff.ScaleY) = (1 + 0.18 * pose.PuffedCheeks, 1 + 0.55 * pose.PuffedCheeks);
        _headphones.Visibility = Show(Listening);
        _nightcap.Visibility = Show(WearsNightcap);
        _nightcap.RenderTransform = Ruffled ? new RotateTransform(26, CenterX, _design.HeadTop + 14) : Transform.Identity;
        _tufts.Visibility = Show(Ruffled);
        _leftSpin.Angle = _rightSpin.Angle = pose.Face == PetFace.Dizzy ? seconds * 270 % 360 : 0;

        (_mouthOpen.ScaleX, _mouthOpen.ScaleY) = (pose.Mouth, pose.Mouth);
        _mouth.ScaleY = 1 - 0.45 * pose.Mouth;
        _bubble.ScaleX = _bubble.ScaleY = Math.Clamp(pose.Bubble, 0, 1);
        _tear.Visibility = Show(pose.Tear > 0);
        _tearDown.Y = 24 * pose.Tear * pose.Tear;
        _tear.Opacity = Math.Min(1, 4 * (1 - pose.Tear));
        Float(pose.Floating, seconds);
    }

    /// <summary>A place on the body in the coordinates of this element, wherever the body leans or jumps.</summary>
    public Point OnBody(Point place) => _body.RenderTransform.Transform(place);

    private static bool IsMusic(Floating what) => what is Floating.Notes or Floating.Sparks or Floating.FallingNotes;

    private void Float(Floating what, double seconds)
    {
        for (var i = 0; i < _air.Length; i++)
        {
            var text = _air[i];
            text.Visibility = Show(what != Floating.None);
            if (what == Floating.None) { _drifting[i] = what; continue; }
            var p = (seconds / 3.2 + i / 3.0) % 1;
            // With other music each note first ends its way; the next one is of the new kind.
            if (!(IsMusic(what) && IsMusic(_drifting[i])) || p < _drifted[i]) _drifting[i] = what;
            _drifted[i] = p;
            double x, y, size = 0.6 + 0.7 * p, visible = Math.Sin(Math.PI * p);
            switch (_drifting[i])
            {
                case Floating.Zs:
                    (x, y) = (160 + 30 * p + 5 * Math.Sin(9 * p + i), 40 - 52 * p);
                    (text.Text, text.Foreground) = (i == 1 ? "Z" : "z", Sky);
                    break;
                case Floating.Notes:
                    (x, y) = (i % 2 == 0 ? 176 + 22 * p : 40 - 22 * p, 44 - 46 * p);
                    (text.Text, text.Foreground) = (i == 1 ? "♫" : "♪", Sky);
                    break;
                case Floating.Sparks:
                    (x, y) = (i % 2 == 0 ? 182 + 16 * p : 34 - 16 * p, 58 - 50 * p);
                    (text.Text, text.Foreground) = (i == 1 ? "♬" : "⚡", Spark);
                    break;
                case Floating.FallingNotes:
                    (x, y, size) = (i % 2 == 0 ? 182 + 8 * Math.Sin(5 * p) : 34 + 8 * Math.Sin(5 * p), 20 + 70 * p, 0.9);
                    (text.Text, text.Foreground) = ("♪", Sky);
                    break;
                case Floating.Hearts:
                    (x, y) = (i % 2 == 0 ? 172 + 14 * p + 4 * Math.Sin(7 * p) : 48 - 14 * p + 4 * Math.Sin(7 * p), 40 - 46 * p);
                    (text.Text, text.Foreground) = ("♥", Love);
                    break;
                case Floating.Shock:
                    (x, y, size, visible) = (i == 1 ? 180 : 193, i == 1 ? 22 : 28, i == 1 ? 1.8 : 1.3, i == 2 ? 0 : 1);
                    (text.Text, text.Foreground) = ("!", Spark);
                    break;
                case Floating.Crumbs:
                    p = (seconds * 1.9 + i / 3.0) % 1;
                    (x, y, size, visible) = (CenterX + (i - 1) * 16 + 10 * (i - 1) * p, 74 + 34 * p * p, 0.55, 1 - p);
                    (text.Text, text.Foreground) = ("•", Crumb);
                    break;
                default:
                    var turn = 2 * Math.PI * (seconds * 0.55 + i / 3.0);
                    (x, y, size) = (CenterX + 56 * Math.Cos(turn), 22 + 11 * Math.Sin(turn), 0.95 + 0.2 * Math.Sin(turn));
                    visible = 0.7 + 0.3 * Math.Sin(turn);
                    (text.Text, text.Foreground) = ("★", Star);
                    break;
            }
            text.Opacity = visible;
            text.RenderTransform = new MatrixTransform(size, 0, 0, size, x - 8 * size, y - 14 * size);
        }
    }

    private static Visibility Show(bool on) => on ? Visibility.Visible : Visibility.Collapsed;
    private static Brush Frozen(string hex) { var b = (Brush)new BrushConverter().ConvertFromString(hex)!; b.Freeze(); return b; }
}
