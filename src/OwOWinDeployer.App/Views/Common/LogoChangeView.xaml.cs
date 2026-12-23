using System.Windows;
using System.Windows.Controls;
using System.Windows.Media;
using System.Windows.Media.Animation;

namespace OwOWinDeployer.App.Views.Common;

/// <summary>Tells somebody who knows the app by its old icon that this is still the same one. Without animations both
/// icons are simply there from the start.</summary>
public partial class LogoChangeView : UserControl
{
    public LogoChangeView()
    {
        InitializeComponent();
        Loaded += (_, _) => { if (SystemParameters.ClientAreaAnimation) Play(); };
    }

    /// <summary>Whether to show it: once, and only to somebody who has used an earlier version.</summary>
    /// <param name="firstRun">Nobody has used the app here before.</param>
    public static bool ShouldShow(AppSettings settings, bool firstRun) => !firstRun && !settings.LogoChangeSeen;

    private void Play()
    {
        // The old icon alone in the middle, long enough to be recognised; then it makes room.
        var before = (TransformGroup)Before.RenderTransform;
        Ease(before.Children[0], ScaleTransform.ScaleXProperty, 1.3, 1, 0.9, 0.55);
        Ease(before.Children[0], ScaleTransform.ScaleYProperty, 1.3, 1, 0.9, 0.55);
        Ease(before.Children[1], TranslateTransform.XProperty, 108, 0, 0.9, 0.55);
        Ease(Arrow, OpacityProperty, 0, 1, 1.3, 0.3);
        Ease(Arrow.RenderTransform, TranslateTransform.XProperty, -14, 0, 1.3, 0.35);

        // The box pops up, opens its eyes, gets its handle, and the beak snaps shut.
        Ease(Box, OpacityProperty, 0, 1, 1.45, 0.12);
        Pop(Box.RenderTransform, 0.55, 1.45, 0.5, 0.5);
        foreach (var eye in new[] { LeftEye, RightEye })
        {
            Ease(eye, OpacityProperty, 0, 1, 1.8, 0.05);
            Ease(eye.RenderTransform, ScaleTransform.ScaleYProperty, 0.02, 1, 1.8, 0.3);
        }
        Ease(Handle, OpacityProperty, 0, 1, 2.05, 0.08);
        Ease(Handle.RenderTransform, TranslateTransform.YProperty, -110, 0, 2.05, 0.45, new BounceEase { Bounces = 1, Bounciness = 4 });
        Ease(Beak, OpacityProperty, 0, 1, 2.5, 0.05);
        Pop(Beak.RenderTransform, 1.9, 2.5, 0.28, 0.6);
    }

    private static void Pop(Transform size, double from, double at, double seconds, double amplitude)
    {
        foreach (var direction in new[] { ScaleTransform.ScaleXProperty, ScaleTransform.ScaleYProperty }) Ease(size, direction, from, 1, at, seconds, new BackEase { Amplitude = amplitude });
    }

    /// <summary>Holds the first value until its time comes.</summary>
    private static void Ease(IAnimatable part, DependencyProperty what, double from, double to, double at, double seconds, EasingFunctionBase? how = null)
    {
        how ??= new CubicEase();
        how.EasingMode = EasingMode.EaseOut;
        part.BeginAnimation(what, new DoubleAnimationUsingKeyFrames
        {
            KeyFrames =
            {
                new DiscreteDoubleKeyFrame(from, KeyTime.FromTimeSpan(TimeSpan.Zero)), new DiscreteDoubleKeyFrame(from, KeyTime.FromTimeSpan(TimeSpan.FromSeconds(at))),
                new EasingDoubleKeyFrame(to, KeyTime.FromTimeSpan(TimeSpan.FromSeconds(at + seconds)), how),
            },
        });
    }
}
