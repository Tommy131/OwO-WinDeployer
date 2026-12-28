using System.Windows;
using System.Windows.Automation;
using System.Windows.Automation.Peers;
using System.Windows.Controls;
using System.Windows.Input;
using System.Windows.Media;
using System.Windows.Media.Animation;
using OwOWinDeployer.App.Services.Pets;

namespace OwOWinDeployer.App.Views.Pet;

/// <summary>The pets in their homes on a stage: one in front, its neighbours smaller at its sides. Who is out is not drawn. Dragging, the arrow keys and a click on a
/// neighbour turn it; behind the last one the first one comes again.</summary>
public sealed class PetCarousel : Canvas
{
    private const double StageHeight = 430, ClickSlack = 5, Behind = 0.4;
    // The figure in its preview, and the preview itself.
    private static readonly Rect Preview = new(26, 24, 272, 200);
    private static readonly Rect Field = PetHomeArt.Field;
    private const double Ground = 365;

    public static readonly DependencyProperty PetsProperty = DependencyProperty.Register(nameof(Pets), typeof(IReadOnlyList<PetCard>), typeof(PetCarousel), new PropertyMetadata(null, (d, _) => ((PetCarousel)d).Build()));
    public static readonly DependencyProperty IndexProperty = DependencyProperty.Register(nameof(Index), typeof(int), typeof(PetCarousel), new FrameworkPropertyMetadata(0, FrameworkPropertyMetadataOptions.BindsTwoWayByDefault, (d, _) => ((PetCarousel)d).TurnToIndex()));
    /// <summary>What to show of the homes, in the order of <see cref="Pets"/>.</summary>
    public static readonly DependencyProperty HomesProperty = DependencyProperty.Register(nameof(Homes), typeof(IReadOnlyList<PetHomeLook>), typeof(PetCarousel), new PropertyMetadata(null, (d, _) => ((PetCarousel)d).Furnish()));
    /// <summary>The place in the row that is in front. It may leave the row at both ends and is then wrapped.</summary>
    private static readonly DependencyProperty PlaceProperty = DependencyProperty.Register("Place", typeof(double), typeof(PetCarousel), new PropertyMetadata(0.0, (d, _) => ((PetCarousel)d).Arrange()));

    private sealed record Actor(PetDesign Design, Canvas Frame, PetHomePicture Home, PetPreview Pet, ScaleTransform Size, TranslateTransform At);
    private readonly List<Actor> _actors = new();
    private double? _pressedAt;
    private double _pressedPlace;
    private bool _dragging;
    private int _greetings;

    public PetCarousel()
    {
        Behaviors.TouchInput.SetOwnDrag(this, true);
        Height = StageHeight;
        Background = Brushes.Transparent;
        ClipToBounds = true;
        Focusable = true;
        Cursor = Cursors.Hand;
        SizeChanged += (_, _) => Arrange();
    }

    public IReadOnlyList<PetCard>? Pets { get => (IReadOnlyList<PetCard>?)GetValue(PetsProperty); set => SetValue(PetsProperty, value); }
    public IReadOnlyList<PetHomeLook>? Homes { get => (IReadOnlyList<PetHomeLook>?)GetValue(HomesProperty); set => SetValue(HomesProperty, value); }
    public int Index { get => (int)GetValue(IndexProperty); set => SetValue(IndexProperty, value); }
    private double Place { get => (double)GetValue(PlaceProperty); set { BeginAnimation(PlaceProperty, null); SetValue(PlaceProperty, value); } }
    private double Step => Math.Clamp(ActualWidth / 2 - 70, 170, 402);
    /// <summary>In a narrow window the home in front gets smaller too.</summary>
    private double Fit => Math.Clamp((ActualWidth - 24) / Field.Width, 0.5, 1);

    private void Build()
    {
        var pets = Pets ?? Array.Empty<PetCard>();
        // The list is made anew when something about a pet changes; the drawings can stay.
        if (pets.Select(p => p.Design).SequenceEqual(_actors.Select(a => a.Design))) return;
        Children.Clear();
        _actors.Clear();
        foreach (var card in pets)
        {
            var (size, at) = (new ScaleTransform(1, 1, PetHomeArt.Middle - Field.X, Ground - Field.Y), new TranslateTransform());
            var (art, home) = (PetHomeArt.Of(card.Design.Id), new PetHomePicture(card.Design));
            var pet = new PetPreview { Design = card.Design, Width = Preview.Width * art.PetSize, Height = Preview.Height * art.PetSize, MayDance = false };
            SetLeft(pet, PetHomeArt.Middle - Field.X - (PetFigure.CenterX + Preview.X) * art.PetSize);
            SetTop(pet, art.Feet - Field.Y - (PetFigure.FeetY + 1 + Preview.Y) * art.PetSize);
            var frame = new Canvas { Width = Field.Width, Height = Field.Height, RenderTransform = new TransformGroup { Children = { size, at } }, Children = { home, pet } };
            _actors.Add(new Actor(card.Design, frame, home, pet, size, at));
            Children.Add(frame);
        }
        Furnish();
        Place = Index;
        Arrange();
        Enliven();
    }

    private void Furnish()
    {
        for (var i = 0; i < _actors.Count; i++)
        {
            var look = Homes is { } homes && i < homes.Count ? homes[i] : PetHomeLook.Empty;
            _actors[i].Home.Look = look;
            _actors[i].Pet.Visibility = look.Place == PetPlace.Home ? Visibility.Visible : Visibility.Hidden;
        }
    }

    /// <summary>In another language or theme.</summary>
    public void Redraw() { foreach (var actor in _actors) actor.Home.Redraw(); }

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
            var (_, frame, _, _, size, at) = _actors[i];
            var offset = Offset(i, Place);
            var far = Math.Abs(offset);
            var scale = far <= 1 ? Fit + (Behind - Fit) * far : Behind - 0.1 * Math.Min(1, far - 1);
            size.ScaleX = size.ScaleY = scale;
            at.X = ActualWidth / 2 - (PetHomeArt.Middle - Field.X) + Math.Sign(offset) * Step * (Math.Min(1, far) + 0.62 * Math.Clamp(far - 1, 0, 1));
            at.Y = StageHeight - Field.Height - 32 * Math.Min(1, far);         // further back on the floor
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
        for (var i = 0; i < _actors.Count; i++) _actors[i].Pet.IsLively = _actors[i].Home.IsLively = i == Index;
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
