using System.Windows;
using System.Windows.Automation;
using System.Windows.Automation.Peers;
using System.Windows.Controls;
using System.Windows.Input;
using System.Windows.Media;
using System.Windows.Media.Animation;
using System.Windows.Shapes;
using OwOWinDeployer.App.Services.Pets;

namespace OwOWinDeployer.App.Views.Pet;

/// <summary>The pets on a stage: one in front, its neighbours smaller at its sides. Dragging, the arrow keys and a click on a
/// neighbour turn it; behind the last one the first one comes again.</summary>
public sealed class PetCarousel : Canvas
{
    private const double PetWidth = 299, PetHeight = 220, ClickSlack = 5;
    /// <summary>Where the feet are, as a share of the height.</summary>
    private const double Ground = 0.935;

    public static readonly DependencyProperty PetsProperty = DependencyProperty.Register(nameof(Pets), typeof(IReadOnlyList<PetCard>), typeof(PetCarousel), new PropertyMetadata(null, (d, _) => ((PetCarousel)d).Build()));
    public static readonly DependencyProperty IndexProperty = DependencyProperty.Register(nameof(Index), typeof(int), typeof(PetCarousel), new FrameworkPropertyMetadata(0, FrameworkPropertyMetadataOptions.BindsTwoWayByDefault, (d, _) => ((PetCarousel)d).TurnToIndex()));
    /// <summary>The place in the row that is in front. It may leave the row at both ends and is then wrapped.</summary>
    private static readonly DependencyProperty PlaceProperty = DependencyProperty.Register("Place", typeof(double), typeof(PetCarousel), new PropertyMetadata(0.0, (d, _) => ((PetCarousel)d).Arrange()));

    private sealed record Actor(PetDesign Design, Grid Frame, PetPreview Pet, ScaleTransform Size, TranslateTransform At);
    private readonly List<Actor> _actors = new();
    private double? _pressedAt;
    private double _pressedPlace;
    private bool _dragging;
    private int _greetings;

    public PetCarousel()
    {
        Behaviors.TouchInput.SetOwnDrag(this, true);
        Height = PetHeight + 14;
        Background = Brushes.Transparent;
        ClipToBounds = true;
        Focusable = true;
        Cursor = Cursors.Hand;
        SizeChanged += (_, _) => Arrange();
    }

    public IReadOnlyList<PetCard>? Pets { get => (IReadOnlyList<PetCard>?)GetValue(PetsProperty); set => SetValue(PetsProperty, value); }
    public int Index { get => (int)GetValue(IndexProperty); set => SetValue(IndexProperty, value); }
    private double Place { get => (double)GetValue(PlaceProperty); set { BeginAnimation(PlaceProperty, null); SetValue(PlaceProperty, value); } }
    private double Step => Math.Clamp(ActualWidth * 0.305, 120, 230);

    private void Build()
    {
        var pets = Pets ?? Array.Empty<PetCard>();
        // The list is made anew when something about a pet changes; the drawings can stay.
        if (pets.Select(p => p.Design).SequenceEqual(_actors.Select(a => a.Design))) return;
        Children.Clear();
        _actors.Clear();
        foreach (var card in pets)
        {
            var (size, at) = (new ScaleTransform(1, 1, PetWidth / 2, PetHeight * Ground), new TranslateTransform());
            var pet = new PetPreview { Design = card.Design, Width = PetWidth, Height = PetHeight, MayDance = false };
            var shadow = new Ellipse
            {
                Width = 150, Height = 20, HorizontalAlignment = HorizontalAlignment.Center, VerticalAlignment = VerticalAlignment.Top, Margin = new Thickness(0, PetHeight * Ground - 11, 0, 0),
                Fill = new RadialGradientBrush(Color.FromArgb(70, 0, 0, 0), Color.FromArgb(0, 0, 0, 0)),
            };
            var frame = new Grid { Width = PetWidth, Height = PetHeight, RenderTransform = new TransformGroup { Children = { size, at } }, Children = { shadow, pet } };
            _actors.Add(new Actor(card.Design, frame, pet, size, at));
            Children.Add(frame);
        }
        Place = Index;
        Arrange();
        Enliven();
    }

    /// <summary>The shortest way round.</summary>
    private double Offset(double index, double place)
    {
        double n = _actors.Count;
        if (n == 0) return 0;
        var o = (index - place) % n;
        return o > n / 2 ? o - n : o < -n / 2 ? o + n : o;
    }

    private void Arrange()
    {
        for (var i = 0; i < _actors.Count; i++)
        {
            var (_, frame, _, size, at) = _actors[i];
            var offset = Offset(i, Place);
            var far = Math.Abs(offset);
            var scale = far <= 1 ? 1 - 0.4 * far : 0.6 - 0.16 * Math.Min(1, far - 1);
            size.ScaleX = size.ScaleY = scale;
            at.X = ActualWidth / 2 - PetWidth / 2 + Math.Sign(offset) * Step * (Math.Min(1, far) + 0.62 * Math.Clamp(far - 1, 0, 1));
            at.Y = -9 * Math.Min(1, far);         // further back on the floor
            frame.Opacity = far <= 1 ? 1 - 0.5 * far : 0.5 * Math.Max(0, 2 - far);
            frame.Visibility = far < 1.98 ? Visibility.Visible : Visibility.Hidden;
            SetZIndex(frame, 100 - (int)(far * 10));
        }
    }

    private void TurnToIndex()
    {
        if (_actors.Count == 0) return;
        var to = Place + Offset(Index, Place);
        if (!SystemParameters.ClientAreaAnimation || !IsLoaded) Place = to;
        else BeginAnimation(PlaceProperty, new DoubleAnimation(to, TimeSpan.FromMilliseconds(380)) { EasingFunction = new CubicEase { EasingMode = EasingMode.EaseOut } });
        Enliven();
        if (UIElementAutomationPeer.FromElement(this) is { } peer) peer.RaiseAutomationEvent(AutomationEvents.LiveRegionChanged);
    }

    private void Enliven()
    {
        for (var i = 0; i < _actors.Count; i++) _actors[i].Pet.IsLively = i == Index;
        if (IsLoaded) Greet(0);
    }

    private void Greet(int choice) { if (Index >= 0 && Index < _actors.Count) _actors[Index].Pet.Greet(choice); }

    private void Turn(int by) { if (_actors.Count > 0) Index = ((Index + by) % _actors.Count + _actors.Count) % _actors.Count; }

    protected override void OnKeyDown(KeyEventArgs e)
    {
        switch (e.Key)
        {
            case Key.Left: Turn(-1); break;
            case Key.Right: Turn(1); break;
            case Key.Home: Index = 0; break;
            case Key.End: Index = Math.Max(0, _actors.Count - 1); break;
            case Key.Space: Greet(++_greetings); break;
            default: base.OnKeyDown(e); return;
        }
        e.Handled = true;
    }

    protected override void OnMouseLeftButtonDown(MouseButtonEventArgs e)
    {
        Focus();
        (_pressedAt, _pressedPlace, _dragging) = (e.GetPosition(this).X, Place, false);
        CaptureMouse();
        e.Handled = true;
    }

    protected override void OnMouseMove(MouseEventArgs e)
    {
        if (_pressedAt is not { } from) return;
        var way = e.GetPosition(this).X - from;
        if (!_dragging && Math.Abs(way) < ClickSlack) return;
        _dragging = true;
        Place = _pressedPlace - way / Step;
    }

    protected override void OnMouseLeftButtonUp(MouseButtonEventArgs e)
    {
        if (_pressedAt == null) return;
        var (at, dragged) = (e.GetPosition(this).X - ActualWidth / 2, _dragging);
        LetGo(settle: dragged);
        if (dragged) return;
        // Beside the one in front stand its neighbours.
        if (Math.Abs(at) < Step * 0.55) Greet(++_greetings); else Turn(Math.Sign(at));
    }

    protected override void OnLostMouseCapture(MouseEventArgs e) => LetGo(settle: _dragging);

    private void LetGo(bool settle)
    {
        if (_pressedAt == null) return;
        (_pressedAt, _dragging) = (null, false);
        ReleaseMouseCapture();
        if (!settle || _actors.Count == 0) return;
        // A short pull is meant as one step.
        var way = Place - _pressedPlace;
        var nearest = Math.Abs(way) is > 0.18 and < 0.5 ? _pressedPlace + Math.Sign(way) : Math.Round(Place);
        var index = ((int)Math.Round(nearest) % _actors.Count + _actors.Count) % _actors.Count;
        if (index == Index) TurnToIndex(); else Index = index;
    }

    protected override AutomationPeer OnCreateAutomationPeer() => new Peer(this);

    private sealed class Peer(PetCarousel owner) : FrameworkElementAutomationPeer(owner)
    {
        protected override AutomationControlType GetAutomationControlTypeCore() => AutomationControlType.Group;
        protected override string GetClassNameCore() => nameof(PetCarousel);
        protected override bool IsControlElementCore() => true;
        protected override bool IsContentElementCore() => true;
    }
}
