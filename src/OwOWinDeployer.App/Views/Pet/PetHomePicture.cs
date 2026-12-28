using System.Windows;
using System.Windows.Media;
using System.Windows.Media.Animation;
using OwOWinDeployer.App.Services.Infra;
using OwOWinDeployer.App.Services.Pets;

namespace OwOWinDeployer.App.Views.Pet;

/// <summary>Where a pet is. A pet that is out is not drawn in its home.</summary>
public enum PetPlace { Home, Desk, Elsewhere }

/// <summary>What the stage shows of a home.</summary>
public sealed record PetHomeLook(PetPlace Place, IReadOnlyList<string> Pieces)
{
    public static readonly PetHomeLook Empty = new(PetPlace.Home, []);
    public bool Equals(PetHomeLook? other) => other != null && Place == other.Place && Pieces.SequenceEqual(other.Pieces);
    public override int GetHashCode() => HashCode.Combine(Place, Pieces.Count);
}

/// <summary>The home of a pet with what stands in it. Somebody who is out leaves a wooden sign that shows where it went.</summary>
public sealed class PetHomePicture : FrameworkElement
{
    private const string OnDesk = "M-15,-9 H15 V9 H-15Z M-6,14 H6 M0,9 V14", OnOther = "M-19,-8 H-1 V5 H-19Z M1,-8 H19 V5 H1Z M-10,5 V11 M10,5 V11";
    private readonly List<PetHomeMotion> _motions = new();
    private readonly PetDesign _pet;
    private PetHomeLook _look = PetHomeLook.Empty;
    private Drawing? _drawing;
    private bool _isLively;

    public PetHomePicture(PetDesign pet)
    {
        _pet = pet;
        (Width, Height, IsHitTestVisible) = (PetHomeArt.Field.Width, PetHomeArt.Field.Height, false);
        Loaded += (_, _) => { ThemeManager.ThemeChanged += Redraw; Redraw(); };
        Unloaded += (_, _) => ThemeManager.ThemeChanged -= Redraw;
        IsVisibleChanged += (_, _) => Move();
        Rest();
    }

    public PetHomeLook Look { get => _look; set { if (_look.Equals(value)) return; _look = value; Redraw(); } }

    /// <summary>Things sway and turn, for the one in front.</summary>
    public bool IsLively { get => _isLively; set { if (_isLively == value) return; _isLively = value; Rest(); Move(); } }

    // The ones behind are only moved about, so a picture of them is enough.
    private void Rest() => CacheMode = _isLively ? null : new BitmapCache(1);

    /// <summary>Another language or theme changes the picture as well.</summary>
    public void Redraw()
    {
        _motions.Clear();
        _drawing = null;
        InvalidateVisual();
    }

    protected override void OnRender(DrawingContext dc)
    {
        if (_drawing == null)
        {
            _drawing = PetHomeArt.Of(_pet.Id).Draw(_pet, _look.Pieces, ThemeManager.IsDark, _motions);
            Move();
        }
        dc.PushTransform(new TranslateTransform(-PetHomeArt.Field.X, -PetHomeArt.Field.Y));
        dc.DrawDrawing(_drawing);
        if (_look.Place != PetPlace.Home) DrawSign(dc, _look.Place == PetPlace.Desk ? OnDesk : OnOther);
        else dc.DrawEllipse(new SolidColorBrush(Color.FromArgb(46, 0, 0, 0)), null, new Point(PetHomeArt.Middle, PetHomeArt.Of(_pet.Id).Feet - 1), 62, 7);
        dc.Pop();
    }

    private void Move()
    {
        var on = _isLively && IsVisible && SystemParameters.ClientAreaAnimation;
        foreach (var (turn, seconds, spins) in _motions)
        {
            if (!on) { turn.BeginAnimation(RotateTransform.AngleProperty, null); continue; }
            var way = spins ? new DoubleAnimation(0, 360, TimeSpan.FromSeconds(seconds)) { RepeatBehavior = RepeatBehavior.Forever }
                : new DoubleAnimation(-2.4, 2.4, TimeSpan.FromSeconds(seconds)) { RepeatBehavior = RepeatBehavior.Forever, AutoReverse = true, EasingFunction = new SineEase { EasingMode = EasingMode.EaseInOut } };
            Timeline.SetDesiredFrameRate(way, 24);
            turn.BeginAnimation(RotateTransform.AngleProperty, way);
        }
    }

    private static void DrawSign(DrawingContext dc, string icon)
    {
        static Brush Of(byte r, byte g, byte b) => new SolidColorBrush(Color.FromRgb(r, g, b));
        Brush wood = Of(0xC9, 0x91, 0x58), edge = Of(0x96, 0x68, 0x3C);
        dc.PushTransform(new TranslateTransform(PetHomeArt.Middle, 290));
        dc.DrawEllipse(new SolidColorBrush(Color.FromArgb(36, 0, 0, 0)), null, new Point(0, 58), 18, 4);
        dc.DrawRoundedRectangle(edge, null, new Rect(-4, 10, 8, 48), 3, 3);
        dc.PushTransform(new RotateTransform(-3));
        dc.DrawRoundedRectangle(wood, new Pen(edge, 2.4), new Rect(-42, -24, 84, 42), 9, 9);
        dc.PushTransform(new TranslateTransform(0, -4));
        dc.DrawGeometry(null, new Pen(Of(0xFF, 0xF6, 0xE0), 3) { StartLineCap = PenLineCap.Round, EndLineCap = PenLineCap.Round, LineJoin = PenLineJoin.Round }, Geometry.Parse(icon));
        dc.Pop();
        dc.Pop();
        dc.Pop();
    }
}
