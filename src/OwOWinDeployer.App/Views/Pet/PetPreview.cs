using System.Windows;
using System.Windows.Controls;
using System.Windows.Media;
using OwOWinDeployer.App.Services.Pets;

namespace OwOWinDeployer.App.Views.Pet;

/// <summary>A pet standing in a card; it dances while the pointer is on it. A lively one breathes, blinks and looks at the
/// pointer instead, and can greet.</summary>
public sealed class PetPreview : Viewbox
{
    public static readonly DependencyProperty DesignProperty = DependencyProperty.Register(nameof(Design), typeof(PetDesign), typeof(PetPreview), new PropertyMetadata(null, (d, _) => ((PetPreview)d).Build()));

    private readonly Canvas _stage = new() { Width = 272, Height = 200, Background = Brushes.Transparent };
    private readonly PetArm _left = new(), _right = new();
    private readonly FrameLoop _loop;
    private PetFigure? _figure;
    private double _seconds, _greeted, _blinkAt = 2;
    private PetAct? _act;
    private Vector _gaze;
    private bool _isLively;
    private static readonly PetAct[] Greetings = { PetActs.WaveHello, PetActs.Hop, PetActs.Sway, PetActs.Giggle };

    public PetPreview()
    {
        Stretch = Stretch.Uniform;
        Child = _stage;
        _loop = new FrameLoop(ms => { _seconds += Math.Min(ms, 60) / 1000; if (_isLively) Live(ms); else Draw(PetActs.Dancing(_seconds * 2, 0.45)); });
        MouseEnter += (_, _) => { if (SystemParameters.ClientAreaAnimation && !_isLively && MayDance) _loop.Rate = FrameRate.Full; };
        MouseLeave += (_, _) => { if (!_isLively) Rest(); };
        // Nothing moves where nobody can see it.
        IsVisibleChanged += (_, _) => Wake();
        Loaded += (_, _) => Wake();
        Unloaded += (_, _) => Rest();
    }

    public PetDesign? Design { get => (PetDesign?)GetValue(DesignProperty); set => SetValue(DesignProperty, value); }

    /// <summary>Off for the ones in the background of the stage.</summary>
    public bool MayDance { get; set; } = true;

    public bool IsLively { get => _isLively; set { if (_isLively == value) return; _isLively = value; Rest(); Wake(); } }

    private void Wake()
    {
        if (_isLively && IsVisible && IsLoaded && SystemParameters.ClientAreaAnimation) _loop.Rate = _act != null ? FrameRate.Full : FrameRate.Calm;
        else if (!IsVisible) Rest();
    }

    /// <param name="choice">Which greeting; any number.</param>
    public void Greet(int choice)
    {
        if (!_isLively || !SystemParameters.ClientAreaAnimation) return;
        (_act, _greeted) = (Greetings[Math.Abs(choice % Greetings.Length)], _seconds);
        Wake();
    }

    private void Live(double ms)
    {
        if (_figure == null) return;
        if (_act != null && _seconds - _greeted >= _act.Seconds) { _act = null; Wake(); }
        var pose = PetActs.Fidget(_act?.At(_seconds - _greeted) ?? new PetPose { Stretch = 0.012 * Math.Sin(_seconds * 1.9) }, _seconds);
        if (_seconds > _blinkAt + 0.19) _blinkAt = _seconds + 2.2 + _seconds * 7 % 3;
        if (_seconds > _blinkAt) pose.Lids = Math.Max(pose.Lids, Math.Sin(Math.PI * (_seconds - _blinkAt) / 0.19));
        var to = pose.Gaze ?? DeskPet.Towards(System.Windows.Input.Mouse.GetPosition(_figure) - new Point(PetFigure.CenterX, PetFigure.EyesY));
        _gaze += (to - _gaze) * DeskPet.Step(ms, 90);
        Draw(pose, _gaze);
    }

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
        Wake();
    }

    private void Rest()
    {
        _loop.Rate = FrameRate.Off;
        _seconds = 0;
        (_act, _blinkAt, _gaze) = (null, 2, default);
        Draw(default);
    }

    private void Draw(PetPose pose, Vector gaze = default)
    {
        if (_figure == null) return;
        _figure.Display(pose, gaze, _act != null ? _seconds - _greeted : _seconds);
        _left.Reach(_figure.OnBody(_figure.Design.LeftShoulder.Outer), _figure.OnBody(_figure.Design.LeftShoulder.Inner), _figure.OnBody(pose.LeftWing ?? _figure.Design.HandRest));
        _right.Reach(_figure.OnBody(_figure.Design.RightShoulder.Outer), _figure.OnBody(_figure.Design.RightShoulder.Inner), _figure.OnBody(pose.RightWing ?? PetDesign.Mirror(_figure.Design.HandRest)));
    }
}
