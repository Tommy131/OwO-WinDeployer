using System.ComponentModel;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Media;
using System.Windows.Media.Animation;
using System.Windows.Threading;
using OwOWinDeployer.Core.I18n;

namespace OwOWinDeployer.App.Views.Tools;

public partial class PetsView : UserControl
{
    private const double TwoColumns = 680;
    private PetsViewModel? _vm;
    private PetDesign? _litPet;
    private string _language = Localizer.Current;

    public PetsView()
    {
        InitializeComponent();
        var listen = new DispatcherTimer { Interval = TimeSpan.FromSeconds(1) };
        listen.Tick += (_, _) => _vm?.Listen();
        // The view-model outlives this view.
        Loaded += (_, _) =>
        {
            Attach();
            _vm?.Listen();
            listen.Start();
            Dispatcher.BeginInvoke(() => { if (IsLoaded && _vm?.CanChooseHome == true) _vm.ChooseHomeCommand.Execute(null); },
                DispatcherPriority.Background);
        };
        Unloaded += (_, _) => { listen.Stop(); if (_vm != null) _vm.PropertyChanged -= OnChanged; ThemeManager.ThemeChanged -= Light; _vm = null; };
        About.SizeChanged += (_, e) => { if (e.WidthChanged) Reflow(e.NewSize.Width >= TwoColumns); };
    }

    private void Attach()
    {
        if (_vm != null || DataContext is not PetsViewModel vm) return;
        _vm = vm;
        vm.PropertyChanged += OnChanged;
        ThemeManager.ThemeChanged += Light;
        Light();
    }

    private void OnChanged(object? sender, PropertyChangedEventArgs e)
    {
        switch (e.PropertyName)
        {
            case nameof(PetsViewModel.Picked) when _litPet != _vm?.Picked?.Design: Light(); break;
            case nameof(PetsViewModel.Says): Pop(); break;
            case nameof(PetsViewModel.IsMineTab): Scroll.ScrollToTop(); break;
            case nameof(PetsViewModel.TogetherText) when _language != Localizer.Current: _language = Localizer.Current; Stage.Redraw(); break;
        }
    }

    /// <summary>The stage takes on the colour of the pet, faint enough for the text on it.</summary>
    private void Light()
    {
        if (_vm?.Picked is not { } card) return;
        _litPet = card.Design;
        var tone = card.Design.Tone;
        byte near = ThemeManager.IsDark ? (byte)72 : (byte)64, far = ThemeManager.IsDark ? (byte)14 : (byte)10;
        Glow.Background = new RadialGradientBrush(Color.FromArgb(near, tone.R, tone.G, tone.B), Color.FromArgb(far, tone.R, tone.G, tone.B)) { Center = new Point(0.5, 0.42), GradientOrigin = new Point(0.5, 0.42), RadiusX = 0.62, RadiusY = 0.72 };
Floor.Fill = new RadialGradientBrush(Color.FromArgb((byte)(near * 1.5), tone.R, tone.G, tone.B), Color.FromArgb(0, tone.R, tone.G, tone.B));
        if (SystemParameters.ClientAreaAnimation) Glow.BeginAnimation(OpacityProperty, new DoubleAnimation(0.35, 1, TimeSpan.FromMilliseconds(380)));
    }

    private void Pop()
    {
        if (!SystemParameters.ClientAreaAnimation) return;
        var size = new ScaleTransform(1, 1);
        Speech.RenderTransform = size;
        var grow = new DoubleAnimation(0.85, 1, TimeSpan.FromMilliseconds(260)) { EasingFunction = new BackEase { Amplitude = 0.4, EasingMode = EasingMode.EaseOut } };
        size.BeginAnimation(ScaleTransform.ScaleXProperty, grow);
        size.BeginAnimation(ScaleTransform.ScaleYProperty, grow);
        Speech.BeginAnimation(OpacityProperty, new DoubleAnimation(0, 1, TimeSpan.FromMilliseconds(200)));
    }

    private void Reflow(bool beside)
    {
        Second.Width = beside ? new GridLength(1, GridUnitType.Star) : new GridLength(0);
        Grid.SetColumn(Journal, beside ? 1 : 0);
        Grid.SetRow(Journal, beside ? 0 : 1);
        Journal.Margin = beside ? new Thickness(16, 0, 0, 0) : new Thickness(0, 16, 0, 0);
    }
}
