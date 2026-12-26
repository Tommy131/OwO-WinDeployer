using System.ComponentModel;
using System.Globalization;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Media;
using System.Windows.Media.Animation;
using OwOWinDeployer.Core.I18n;

namespace OwOWinDeployer.App.Views.Tools;

/// <summary>The diary of the pet on the stage: fixed-height ruled pages with calendar jump.</summary>
public partial class PetJournalView : UserControl
{
    private const double LineHeight = 30, BottomSignatureSpace = 150;
    private PetJournal? _journal;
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
        var usableHeight = Math.Max(120, (Paper.ActualHeight > 0 ? Paper.ActualHeight : Paper.Height) - BottomSignatureSpace);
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
            var lines = Math.Max(1, (int)Math.Ceiling(ft.Height / LineHeight));
            return lines * LineHeight + 30;
        }

        status.SetPagination(usableHeight, Measure);
    }

    private void Open(bool isHere)
    {
        if (_journal != null) _journal.PropertyChanged -= OnChanged;
        _journal = isHere ? (DataContext as PetStatus)?.Journal : null;
        if (_journal == null) return;
        _journal.PropertyChanged += OnChanged;
        _number = _journal.Number;
        if (DataContext is PetStatus { Design: var pet }) Tape.Fill = new SolidColorBrush(pet.Tone);
        Turn(1);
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
        var dlg = new PetCalendarDialog(marks, current);
        if (Window.GetWindow(this) is { } owner) dlg.Owner = owner;
        if (dlg.ShowDialog() == true && dlg.PickedDay is { } picked)
            _journal.JumpToDay(picked);
    }

    private void Turn(int direction)
    {
        if (!SystemParameters.ClientAreaAnimation) return;
        var shift = new TranslateTransform();
        Sheet.RenderTransform = shift;
        shift.BeginAnimation(TranslateTransform.XProperty, new DoubleAnimation(18 * direction, 0, TimeSpan.FromMilliseconds(260)) { EasingFunction = new CubicEase { EasingMode = EasingMode.EaseOut } });
        Sheet.BeginAnimation(OpacityProperty, new DoubleAnimation(0.1, 1, TimeSpan.FromMilliseconds(220)));
    }
}
