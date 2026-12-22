using System.Windows;
using System.Windows.Controls;
using System.Windows.Media;

namespace OwOWinDeployer.App.Views.Pet;

/// <summary>Shows an <see cref="OwlPose"/>. The wings are drawn by the owner, because at the desk they reach over the
/// keyboard that hides the rest of the body.</summary>
public partial class OwlFigure : UserControl
{
    public const double FigureWidth = 220, FigureHeight = 176, CenterX = 110, EyesY = 68, FeetY = 163;

    public OwlFigure() => InitializeComponent();

    public bool ShowFeet { set => Feet.Visibility = Show(value); }

    /// <summary>What the face shows besides the pose.</summary>
    public bool Frowning { get; set; }
    public bool Blushing { get; set; }

    /// <summary><paramref name="seconds"/> drives what moves by itself: spinning eyes and the things in the air.</summary>
    public void Display(in OwlPose pose, Vector gaze, double seconds)
    {
        // Volume stays the same: what grows taller gets thinner.
        (Size.ScaleX, Size.ScaleY) = (1 - pose.Stretch * 0.6, 1 + pose.Stretch);
        Tilt.Angle = pose.Tilt;
        Shift.Y = -pose.Rise;
        (LeftFoot.Y, RightFoot.Y) = (-pose.LeftFoot, -pose.RightFoot);
        (Gaze.X, Gaze.Y) = (gaze.X, gaze.Y);

        var closed = pose.Face == OwlFace.Asleep || pose.Face == OwlFace.Normal && pose.Lids > 0.94;
        EyesOpen.Visibility = Show(!closed && (pose.Face is OwlFace.Normal or OwlFace.Annoyed));
        EyesClosed.Visibility = Show(closed);
        EyesHappy.Visibility = Show(pose.Face == OwlFace.Happy);
        EyesDizzy.Visibility = Show(pose.Face == OwlFace.Dizzy);
        LeftLid.Rect = RightLid.Rect = new Rect(0, 0, 49, 49 * Math.Clamp(pose.Lids, 0, 1));
        Brows.Visibility = Show(pose.Face == OwlFace.Annoyed || pose.Face == OwlFace.Normal && Frowning);
        Cheeks.Visibility = Show(pose.Face is OwlFace.Happy or OwlFace.Annoyed || pose.Face == OwlFace.Normal && Blushing);
        LeftSpin.Angle = RightSpin.Angle = seconds * 270 % 360;

        (Mouth.ScaleX, Mouth.ScaleY) = (pose.Mouth, pose.Mouth);
        UpperBeak.ScaleY = 1 - 0.45 * pose.Mouth;
        SleepBubbleSize.ScaleX = SleepBubbleSize.ScaleY = Math.Clamp(pose.Bubble, 0, 1);
        Float(pose.Floating, seconds);
    }

    /// <summary>A place on the body in the coordinates of this element, wherever the body leans or jumps.</summary>
    public Point OnBody(Point place) => ((Canvas)Content).RenderTransform.Transform(place);

    private void Float(Floating what, double seconds)
    {
        Air.Visibility = Show(what != Floating.None);
        if (what == Floating.None) return;
        for (var i = 0; i < Air.Children.Count; i++)
        {
            var text = (TextBlock)Air.Children[i];
            var p = (seconds / 3.2 + i / 3.0) % 1;
            double x, y, size = 0.6 + 0.7 * p, visible = Math.Sin(Math.PI * p);
            switch (what)
            {
                case Floating.Zs:
                    (x, y) = (160 + 30 * p + 5 * Math.Sin(9 * p + i), 40 - 52 * p);
                    (text.Text, text.Foreground) = (i == 1 ? "Z" : "z", (Brush)Resources["Sky"]);
                    break;
                case Floating.Notes:
                    (x, y) = (i % 2 == 0 ? 176 + 22 * p : 40 - 22 * p, 44 - 46 * p);
                    (text.Text, text.Foreground) = (i == 1 ? "♫" : "♪", (Brush)Resources["Sky"]);
                    break;
                default:
                    var turn = 2 * Math.PI * (seconds * 0.55 + i / 3.0);
                    (x, y, size) = (CenterX + 56 * Math.Cos(turn), 22 + 11 * Math.Sin(turn), 0.95 + 0.2 * Math.Sin(turn));
                    visible = 0.7 + 0.3 * Math.Sin(turn);
                    (text.Text, text.Foreground) = ("★", (Brush)Resources["Beak"]);
                    break;
            }
            text.Opacity = visible;
            text.RenderTransform = new MatrixTransform(size, 0, 0, size, x - 8 * size, y - 14 * size);
        }
    }

    private static Visibility Show(bool on) => on ? Visibility.Visible : Visibility.Collapsed;
}
