using System.Windows;
using System.Windows.Controls;
using System.Windows.Media;
using System.Windows.Media.Animation;
using System.Windows.Threading;
using OwOWinDeployer.App.Services.Sys;

namespace OwOWinDeployer.App.Views.Pet;

/// <summary>The typing owl. Nothing moves unless a key is pressed, apart from a blink now and then. When Windows
/// is set to show no animations, only the still poses change.</summary>
public partial class OwlPet : UserControl
{
    private readonly TypingPace _pace = new(DateTime.UtcNow);
    private readonly DispatcherTimer _tick;
    private readonly Random _random = new();
    private DateTime _nextBlink = DateTime.UtcNow.AddSeconds(4);

    public OwlPet()
    {
        InitializeComponent();
        _tick = new DispatcherTimer { Interval = TimeSpan.FromMilliseconds(400) };
        _tick.Tick += (_, _) => Update();
        IsVisibleChanged += (_, e) => { if (e.NewValue is true) _tick.Start(); else _tick.Stop(); };
        // The window can close without hiding first; a running timer would keep the control alive.
        Unloaded += (_, _) => _tick.Stop();
    }

    private static bool Animate => SystemParameters.ClientAreaAnimation;

    public PetMood Mood { get; private set; }

    public bool CapsLock { set => Brows.Visibility = Show(value); }

    public void Tap(KeyHand hand)
    {
        _pace.Tap(DateTime.UtcNow);
        Update();
        if (!Animate) return;
        var left = hand == KeyHand.Left;
        // The wing starts raised and strikes at once, so the movement does not lag behind the key.
        (left ? LeftWing : RightWing).BeginAnimation(TranslateTransform.YProperty, Ease(-16, 0, 110));
        (left ? LeftKey : RightKey).BeginAnimation(OpacityProperty, Ease(1, 0, 220));
        Body.BeginAnimation(ScaleTransform.ScaleYProperty, Ease(0.965, 1, 140));
    }

    private void Update()
    {
        var now = DateTime.UtcNow;
        SetMood(_pace.At(now));
        if (Mood == PetMood.Asleep || now < _nextBlink) return;
        _nextBlink = now.AddSeconds(3 + _random.NextDouble() * 5);
        if (Animate) Lids.BeginAnimation(ScaleTransform.ScaleYProperty, Ease(0.08, 1, 180));
    }

    public void SetMood(PetMood mood)
    {
        Mood = mood;
        var asleep = mood == PetMood.Asleep;
        EyesOpen.Visibility = Show(!asleep);
        EyesClosed.Visibility = Snore.Visibility = Show(asleep);
        Cheeks.Visibility = Show(mood == PetMood.Excited);
        Gaze.Y = mood is PetMood.Typing or PetMood.Excited ? 7 : 0;   // looks at the keyboard
    }

    private static Visibility Show(bool on) => on ? Visibility.Visible : Visibility.Collapsed;

    private static DoubleAnimation Ease(double from, double to, int ms)
        => new(from, to, TimeSpan.FromMilliseconds(ms)) { EasingFunction = new QuadraticEase { EasingMode = EasingMode.EaseIn }, FillBehavior = FillBehavior.Stop };
}
