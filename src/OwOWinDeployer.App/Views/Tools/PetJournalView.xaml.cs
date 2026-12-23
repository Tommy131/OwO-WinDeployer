using System.ComponentModel;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Media;
using System.Windows.Media.Animation;
using OwOWinDeployer.Core.I18n;

namespace OwOWinDeployer.App.Views.Tools;

/// <summary>The diary of the pet on the stage: one ruled page at a time.</summary>
public partial class PetJournalView : UserControl
{
    private PetJournal? _journal;
    private int _number;

    public PetJournalView()
    {
        InitializeComponent();
        Write();
        DataContextChanged += (_, _) => Open(IsLoaded);
        Loaded += (_, _) => { Localizer.CultureChanged += OnCulture; Write(); Open(true); };
        Unloaded += (_, _) => { Localizer.CultureChanged -= OnCulture; Open(false); };
    }

    private void OnCulture() => Dispatcher.BeginInvoke(Write);

    /// <summary>Chinese in a brush script, the others in handwriting. Where a font is missing, the next one takes over.</summary>
    private void Write()
    {
        var chinese = Localizer.Current == "zh";
        Resources["HandFont"] = new FontFamily(chinese ? "KaiTi, STKaiti, Microsoft YaHei UI" : "Segoe Print, Ink Free, Segoe UI");
        Resources["HandSize"] = chinese ? 17.0 : 13.0;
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

    private void Turn(int direction)
    {
        if (!SystemParameters.ClientAreaAnimation) return;
        var shift = new TranslateTransform();
        Sheet.RenderTransform = shift;
        shift.BeginAnimation(TranslateTransform.XProperty, new DoubleAnimation(18 * direction, 0, TimeSpan.FromMilliseconds(260)) { EasingFunction = new CubicEase { EasingMode = EasingMode.EaseOut } });
        Sheet.BeginAnimation(OpacityProperty, new DoubleAnimation(0.1, 1, TimeSpan.FromMilliseconds(220)));
    }
}
