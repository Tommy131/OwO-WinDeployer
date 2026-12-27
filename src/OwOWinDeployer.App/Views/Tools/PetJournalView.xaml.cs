using System.ComponentModel;
using System.Globalization;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Media;
using System.Windows.Media.Animation;
using System.Windows.Media.Imaging;
using OwOWinDeployer.Core.I18n;

namespace OwOWinDeployer.App.Views.Tools;

/// <summary>The diary of the pet on the stage: ruled pages of a fixed height that turn like those of a book, with a calendar to jump.</summary>
public partial class PetJournalView : UserControl
{
    private const double LineHeight = 30;
    private PetJournal? _journal;
    private PetCalendarDialog? _calendar;
    private int _number;
    private FontFamily _handFont = new("Segoe UI");
    private double _handSize = 13.0;

    public PetJournalView()
    {
        InitializeComponent();
        Write();
        DataContextChanged += (_, _) => { Open(IsLoaded); Repaginate(); };
        Paper.SizeChanged += (_, e) => { if (e.WidthChanged || e.HeightChanged) Repaginate(); };
        Loaded += (_, _) => { Localizer.CultureChanged += OnCulture; Write(); Open(true); Repaginate(); };
        Unloaded += (_, _) => { Localizer.CultureChanged -= OnCulture; Open(false); };
    }

    private void OnCulture() => Dispatcher.BeginInvoke(() => { Write(); Repaginate(); });

    /// <summary>Chinese in a brush script, the others in handwriting. Where a font is missing, the next one takes over.</summary>
    private void Write()
    {
        var chinese = Localizer.Current == "zh";
        _handFont = new FontFamily(chinese ? "KaiTi, STKaiti, Microsoft YaHei UI" : "Segoe Print, Ink Free, Segoe UI");
        _handSize = chinese ? 17.0 : 13.0;
        Resources["HandFont"] = _handFont;
        Resources["HandSize"] = _handSize;
    }

    private void Repaginate()
    {
        if (DataContext is not PetStatus status) return;
        var textWidth = Paper.ActualWidth > 80 ? Paper.ActualWidth - 60 : 280;
        var usableHeight = Math.Max(120, (Paper.ActualHeight > 0 ? Paper.ActualHeight : Paper.Height) - LineHeight);   // the last line is the signature
        var typeface = new Typeface(_handFont, FontStyles.Normal, FontWeights.Normal, FontStretches.Normal);
        var dpi = VisualTreeHelper.GetDpi(this).PixelsPerDip;

        double Measure(DiaryNote note)
        {
            var sample = note.HasTime ? $"{note.Time}  {note.Text}" : note.Text;
            var ft = new FormattedText(sample, CultureInfo.CurrentUICulture, FlowDirection.LeftToRight, typeface, _handSize, Brushes.Black, dpi)
            {
                MaxTextWidth = textWidth,
                LineHeight = LineHeight,
            };
            var lines = Math.Max(1, (int)Math.Round(ft.Height / LineHeight));   // a little more than whole lines with some fonts
            return lines * LineHeight + LineHeight;
        }

        status.SetPagination(usableHeight + LineHeight, Measure);   // no gap after the last entry
    }

    private void Open(bool isHere)
    {
        _calendar?.Close();
        if (_journal != null) { _journal.PropertyChanged -= OnChanged; _journal.Turning -= Remember; }
        Settle();
        _journal = isHere ? (DataContext as PetStatus)?.Journal : null;
        if (_journal == null) return;
        _journal.PropertyChanged += OnChanged;
        _journal.Turning += Remember;
        _number = _journal.Number;
        if (DataContext is PetStatus { Design: var pet }) Tape.Fill = new SolidColorBrush(pet.Tone);
    }

    private void OnChanged(object? sender, PropertyChangedEventArgs e)
    {
        if (e.PropertyName != nameof(PetJournal.Page) || _journal == null) return;
        Turn(_journal.Number >= _number ? 1 : -1);
        _number = _journal.Number;
    }

    private void OnPickDate(object sender, RoutedEventArgs e)
    {
        if (_journal == null || _journal.AvailableDays.Count == 0) return;
        var current = _journal.Page?.Day ?? _journal.AvailableDays[^1];
        var culture = CultureInfo.GetCultureInfo(Localizer.Current);
        var marks = _journal.AvailableDays.ToDictionary(d => d, d => new CalendarDayMark(null, d.ToString("M", culture)));
        var journal = _journal;
        var dlg = _calendar = new PetCalendarDialog(marks, current);
        if (Window.GetWindow(this) is { } owner) dlg.Owner = owner;
        if (dlg.ShowDialog() == true && dlg.PickedDay is { } picked && ReferenceEquals(journal, _journal))
            journal.JumpToDay(picked);
        _calendar = null;
    }

    // ── turning a page ──────────────────────────────────────────────────────
    private static readonly TimeSpan TurnTime = TimeSpan.FromMilliseconds(520);
    /// <summary>Where the page is held, in units of this view.</summary>
    private const double Binding = 17;
    private RenderTargetBitmap? _old;

    /// <summary>The page as it looks before its words change.</summary>
    private void Remember()
    {
        Settle();
        _old = null;
        if (!SystemParameters.ClientAreaAnimation || !IsVisible || Leaf.ActualWidth < 1 || Leaf.ActualHeight < 1) return;
        var dpi = VisualTreeHelper.GetDpi(this);
        var picture = new RenderTargetBitmap((int)Math.Ceiling(Leaf.ActualWidth * dpi.DpiScaleX), (int)Math.Ceiling(Leaf.ActualHeight * dpi.DpiScaleY), dpi.PixelsPerInchX, dpi.PixelsPerInchY, PixelFormats.Pbgra32);
        // Through a brush, so that the place of the page in the window does not matter.
        var visual = new DrawingVisual();
        using (var draw = visual.RenderOpen())
            draw.DrawRectangle(new VisualBrush(Leaf) { ViewboxUnits = BrushMappingMode.Absolute, Viewbox = new Rect(0, 0, Leaf.ActualWidth, Leaf.ActualHeight), Stretch = Stretch.Fill }, null, new Rect(0, 0, Leaf.ActualWidth, Leaf.ActualHeight));
        picture.Render(visual);
        picture.Freeze();
        _old = picture;
    }

    /// <summary>On to a newer page: the old one swings up and over to the left, and the new one is already there underneath.
    /// Back to an older page: that one swings in from the left and covers the other. Seen from above, a page that turns
    /// around its binding only gets narrower; the free edge rises a little and shadows do the rest.</summary>
    private void Turn(int direction)
    {
        if (_old is not { } old) return;
        _old = null;
        var isNewer = direction > 0;
        FrameworkElement page = isNewer ? Over : Leaf;
        var shade = isNewer ? OverShade : LeafShade;
        if (isNewer) (OverPicture.Source, Over.Visibility) = (old, Visibility.Visible);
        else (Under.Source, Under.Visibility) = (old, Visibility.Visible);

        var width = new ScaleTransform(isNewer ? 1 : 0, 1, Binding, 0);
        var rise = new SkewTransform(0, 0, Binding, 0);
        page.RenderTransform = new TransformGroup { Children = { width, rise } };
        // Seen from above the width is the cosine of the angle, so an even turn starts slowly and gets faster.
        var swing = new DoubleAnimation(isNewer ? 1 : 0, isNewer ? 0 : 1, TurnTime) { EasingFunction = new SineEase { EasingMode = isNewer ? EasingMode.EaseIn : EasingMode.EaseOut } };
        swing.Completed += (_, _) => { if (ReferenceEquals((page.RenderTransform as TransformGroup)?.Children[0], width)) Settle(); };
        rise.BeginAnimation(SkewTransform.AngleYProperty, new DoubleAnimation(isNewer ? 0 : -11, isNewer ? -11 : 0, TurnTime) { EasingFunction = swing.EasingFunction });
        shade.BeginAnimation(OpacityProperty, new DoubleAnimation(isNewer ? 0 : 1, isNewer ? 1 : 0, TurnTime));
        width.BeginAnimation(ScaleTransform.ScaleXProperty, swing);
    }

    /// <summary>All pages lie flat, and the pictures are let go.</summary>
    private void Settle()
    {
        Leaf.RenderTransform = Over.RenderTransform = Transform.Identity;
        foreach (var shade in new[] { LeafShade, OverShade }) { shade.BeginAnimation(OpacityProperty, null); shade.Opacity = 0; }
        Over.Visibility = Under.Visibility = Visibility.Collapsed;
        OverPicture.Source = Under.Source = null;
    }
}
