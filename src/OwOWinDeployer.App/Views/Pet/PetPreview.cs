using System.Windows;
using System.Windows.Controls;
using System.Windows.Media;
using OwOWinDeployer.App.Services.Pets;

namespace OwOWinDeployer.App.Views.Pet;

/// <summary>A pet standing in a card; it dances while the pointer is on it.</summary>
public sealed class PetPreview : Viewbox
{
    public static readonly DependencyProperty DesignProperty = DependencyProperty.Register(nameof(Design), typeof(PetDesign), typeof(PetPreview), new PropertyMetadata(null, (d, _) => ((PetPreview)d).Build()));

    private readonly Canvas _stage = new() { Width = 272, Height = 200, Background = Brushes.Transparent };
    private readonly PetArm _left = new(), _right = new();
    private readonly FrameLoop _loop;
    private PetFigure? _figure;
    private double _seconds;

    public PetPreview()
    {
        Stretch = Stretch.Uniform;
        Child = _stage;
        _loop = new FrameLoop(ms => { _seconds += Math.Min(ms, 60) / 1000; Draw(PetActs.Dancing(_seconds * 2, 0.45)); });
        MouseEnter += (_, _) => { if (SystemParameters.ClientAreaAnimation) _loop.Rate = FrameRate.Full; };
        MouseLeave += (_, _) => Rest();
        Unloaded += (_, _) => Rest();
    }

    public PetDesign? Design { get => (PetDesign?)GetValue(DesignProperty); set => SetValue(DesignProperty, value); }

    private void Build()
    {
        _stage.Children.Clear();
        _figure = null;
        if (Design is not { } design) return;
        _figure = new PetFigure(design) { ShowFeet = true };
        foreach (var arm in new[] { _left, _right }) arm.Wear(design);
        foreach (var part in new FrameworkElement[] { _figure, _left, _right })
        {
            Canvas.SetLeft(part, 26);
            Canvas.SetTop(part, 24);
            _stage.Children.Add(part);
        }
        Rest();
    }

    private void Rest()
    {
        _loop.Rate = FrameRate.Off;
        _seconds = 0;
        Draw(default);
    }

    private void Draw(PetPose pose)
    {
        if (_figure == null) return;
        _figure.Display(pose, default, _seconds);
        _left.Reach(_figure.OnBody(_figure.Design.LeftShoulder.Outer), _figure.OnBody(_figure.Design.LeftShoulder.Inner), _figure.OnBody(pose.LeftWing ?? _figure.Design.HandRest));
        _right.Reach(_figure.OnBody(_figure.Design.RightShoulder.Outer), _figure.OnBody(_figure.Design.RightShoulder.Inner), _figure.OnBody(pose.RightWing ?? PetDesign.Mirror(_figure.Design.HandRest)));
    }
}
