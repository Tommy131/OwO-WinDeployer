using System.Windows;
using System.Windows.Controls;
using System.Windows.Media;
using OwOWinDeployer.App.Behaviors;
using OwOWinDeployer.App.ViewModels.Shell;

namespace OwOWinDeployer.App.Views.Shell;

/// <summary>The tour: a frame around what a step is about and a card beside it. It never clicks anything.</summary>
public partial class TourOverlay : UserControl
{
    private const double Gap = 12, Edge = 16, Around = 4;
    private FrameworkElement? _target;
    private (Rect Ring, Point Card) _shown;

    public TourOverlay()
    {
        InitializeComponent();
        LayoutUpdated += (_, _) => { if (IsVisible) Follow(); };
        IsVisibleChanged += (_, _) => { if (!IsVisible) _target = null; };
    }

    internal void FocusCard() => NextButton.Focus();

    /// <summary>Look for the thing again; the page has changed.</summary>
    internal void Seek()
    {
        _target = null;
        InvalidateArrange();
    }

    private void Follow()
    {
        if (DataContext is not TourViewModel { IsActive: true } tour || Parent is not FrameworkElement shell) return;
        if (_target is not { IsVisible: true } || !shell.IsAncestorOf(_target)) _target = Find(shell, tour);
        var area = new Rect(RenderSize);
        var ring = _target is { ActualWidth: > 0 } target
            ? Rect.Inflate(target.TransformToVisual(this).TransformBounds(new Rect(target.RenderSize)), Around, Around) : Rect.Empty;
        // Scrolled out of view, or on a page that is still being built.
        if (!ring.IsEmpty) ring.Intersect(area);
        var card = Place(ring, TourCard.RenderSize, area.Size);
        if (_shown == (ring, card)) return;
        _shown = (ring, card);
        Ring.Visibility = ring.IsEmpty ? Visibility.Hidden : Visibility.Visible;
        if (!ring.IsEmpty)
        {
            Canvas.SetLeft(Ring, ring.X);
            Canvas.SetTop(Ring, ring.Y);
            Ring.Width = ring.Width;
            Ring.Height = ring.Height;
        }
        Canvas.SetLeft(TourCard, card.X);
        Canvas.SetTop(TourCard, card.Y);
    }

    /// <summary>Where the card goes: below what it is about, or above, or beside it, always whole; without a target bottom right.</summary>
    internal static Point Place(Rect target, Size card, Size area)
    {
        var right = Math.Max(Edge, area.Width - card.Width - Edge);
        var bottom = Math.Max(Edge, area.Height - card.Height - Edge);
        if (target.IsEmpty) return new Point(right, bottom);
        if (target.Right + Gap <= right && target.Width < area.Width / 3)
            return new Point(target.Right + Gap, Math.Clamp(target.Top, Edge, bottom));
        var x = Math.Clamp(target.Right - card.Width, Edge, right);
        if (target.Bottom + Gap <= bottom) return new Point(x, target.Bottom + Gap);
        return target.Top - Gap - card.Height >= Edge ? new Point(x, target.Top - Gap - card.Height) : new Point(right, bottom);
    }

    private static FrameworkElement? Find(DependencyObject root, TourViewModel tour)
    {
        FrameworkElement? page = null;
        FrameworkElement? Walk(DependencyObject at)
        {
            for (var i = 0; i < VisualTreeHelper.GetChildrenCount(at); i++)
            {
                var child = VisualTreeHelper.GetChild(at, i);
                if (child is FrameworkElement { IsVisible: true } element)
                {
                    if (TourSpot.GetKey(element) == tour.BodyKey) return element;
                    if (page == null && element is Button && ReferenceEquals(element.DataContext, tour.Page)) page = element;
                }
                if (Walk(child) is { } found) return found;
            }
            return null;
        }
        return Walk(root) ?? page;
    }
}
