using System.Globalization;
using System.Windows;
using System.Windows.Automation;
using System.Windows.Controls;
using System.Windows.Controls.Primitives;
using System.Windows.Input;
using System.Windows.Media;
using System.Windows.Shapes;
using OwOWinDeployer.Core.I18n;

namespace OwOWinDeployer.App.Views.Tools;

/// <summary>Mark shown on one calendar day. <see cref="NetDelta"/> is null for neutral diary marks.</summary>
public sealed record CalendarDayMark(double? NetDelta = null, string? Tip = null);

/// <summary>Compact month calendar dialog shared by bond history (#10) and diary (#11).</summary>
public sealed class PetCalendarDialog : Window
{
    private readonly IReadOnlyDictionary<DateOnly, CalendarDayMark> _marks;
    private readonly DateOnly _selected;
    private readonly TextBlock _monthTitle = new() { FontSize = 15, FontWeight = FontWeights.SemiBold, HorizontalAlignment = HorizontalAlignment.Center, VerticalAlignment = VerticalAlignment.Center };
    private readonly UniformGrid _daysGrid = new() { Columns = 7, Margin = new Thickness(0, 4, 0, 0) };
    private readonly Button _prevBtn = new(), _nextBtn = new();
    private DateOnly _month;
    private readonly DateOnly? _minMonth, _maxMonth;

    public DateOnly? PickedDay { get; private set; }

    public PetCalendarDialog(IReadOnlyDictionary<DateOnly, CalendarDayMark> marks, DateOnly selected)
    {
        _marks = marks;
        _selected = selected;
        _month = new DateOnly(selected.Year, selected.Month, 1);
        if (marks.Count > 0)
        {
            var min = marks.Keys.Min();
            var max = marks.Keys.Max();
            _minMonth = new DateOnly(min.Year, min.Month, 1);
            _maxMonth = new DateOnly(max.Year, max.Month, 1);
        }

        Title = Localizer.T("pets.calendar.title");
        Width = 336;
        SizeToContent = SizeToContent.Height;
        WindowStartupLocation = WindowStartupLocation.CenterOwner;
        ResizeMode = ResizeMode.NoResize;
        ShowInTaskbar = false;
        Background = Brush("PageBg");
        SourceInitialized += (_, _) => ThemeManager.ApplyTitleBar(this);
        PreviewKeyDown += (_, e) => { if (e.Key == Key.Escape) { DialogResult = false; e.Handled = true; } };

        var root = new StackPanel { Margin = new Thickness(16) };

        // Header: < Month YYYY >
        var header = new Grid { Margin = new Thickness(0, 0, 0, 10) };
        header.ColumnDefinitions.Add(new ColumnDefinition { Width = GridLength.Auto });
        header.ColumnDefinitions.Add(new ColumnDefinition { Width = new GridLength(1, GridUnitType.Star) });
        header.ColumnDefinitions.Add(new ColumnDefinition { Width = GridLength.Auto });

        SetupNav(_prevBtn, "\uE76B", Localizer.T("pets.calendar.prevMonth"), () => StepMonth(-1));
        SetupNav(_nextBtn, "\uE76C", Localizer.T("pets.calendar.nextMonth"), () => StepMonth(1));
        _monthTitle.Foreground = Brush("TextPrimary");

        Grid.SetColumn(_prevBtn, 0);
        Grid.SetColumn(_monthTitle, 1);
        Grid.SetColumn(_nextBtn, 2);
        header.Children.Add(_prevBtn);
        header.Children.Add(_monthTitle);
        header.Children.Add(_nextBtn);
        root.Children.Add(header);

        // Weekday row (Mon .. Sun)
        var weekGrid = new UniformGrid { Columns = 7, Margin = new Thickness(0, 0, 0, 2) };
        var culture = CultureInfo.GetCultureInfo(Localizer.Current);
        var abbrev = culture.DateTimeFormat.AbbreviatedDayNames;
        for (var i = 0; i < 7; i++)
        {
            var dow = (DayOfWeek)(((int)DayOfWeek.Monday + i) % 7);
            weekGrid.Children.Add(new TextBlock
            {
                Text = abbrev[(int)dow],
                FontSize = 12,
                Foreground = Brush("TextTertiary"),
                TextAlignment = TextAlignment.Center,
                Margin = new Thickness(0, 2, 0, 2),
            });
        }
        root.Children.Add(weekGrid);
        root.Children.Add(_daysGrid);

        root.Children.Add(new TextBlock
        {
            Text = Localizer.T("pets.calendar.jump"),
            FontSize = 12,
            Foreground = Brush("TextTertiary"),
            HorizontalAlignment = HorizontalAlignment.Center,
            Margin = new Thickness(0, 10, 0, 0),
        });

        Content = root;
        RenderMonth();
    }

    private void StepMonth(int by)
    {
        var next = _month.AddMonths(by);
        if (_minMonth is { } min && next < min) return;
        if (_maxMonth is { } max && next > max) return;
        _month = next;
        RenderMonth();
    }

    private void RenderMonth()
    {
        var culture = CultureInfo.GetCultureInfo(Localizer.Current);
        _monthTitle.Text = _month.ToString("Y", culture);
        _prevBtn.IsEnabled = _minMonth == null || _month > _minMonth.Value;
        _nextBtn.IsEnabled = _maxMonth == null || _month < _maxMonth.Value;

        _daysGrid.Children.Clear();
        var offset = ((int)_month.DayOfWeek - (int)DayOfWeek.Monday + 7) % 7;
        for (var i = 0; i < offset; i++)
            _daysGrid.Children.Add(new Border { Height = 36 });

        var count = DateTime.DaysInMonth(_month.Year, _month.Month);
        for (var day = 1; day <= count; day++)
        {
            var date = new DateOnly(_month.Year, _month.Month, day);
            var hasMark = _marks.TryGetValue(date, out var mark);
            var isSelected = date == _selected;

            var btn = new Button
            {
                Height = 36,
                MaxHeight = 36,
                Margin = new Thickness(1),
                Padding = new Thickness(0),
                IsEnabled = hasMark,
                Cursor = hasMark ? Cursors.Hand : Cursors.Arrow,
                Background = isSelected ? Brush("AccentBg") : hasMark ? Brush("CardBg") : Brushes.Transparent,
                BorderBrush = isSelected ? Brush("Accent") : hasMark ? Brush("BorderSoft") : Brushes.Transparent,
                BorderThickness = new Thickness(isSelected ? 1.5 : 1),
            };
            if (Application.Current.TryFindResource("MiniButton") is Style st) btn.Style = st;
            if (!hasMark)
            {
                btn.Background = Brushes.Transparent;
                btn.BorderBrush = Brushes.Transparent;
            }
            else if (isSelected)
            {
                btn.Background = Brush("AccentBg");
                btn.BorderBrush = Brush("Accent");
            }

            var stack = new StackPanel { VerticalAlignment = VerticalAlignment.Center, HorizontalAlignment = HorizontalAlignment.Center };
            stack.Children.Add(new TextBlock
            {
                Text = day.ToString(),
                FontSize = 13,
                FontWeight = isSelected || hasMark ? FontWeights.SemiBold : FontWeights.Normal,
                Foreground = hasMark ? Brush(isSelected ? "Accent" : "TextPrimary") : Brush("TextTertiary"),
                HorizontalAlignment = HorizontalAlignment.Center,
            });

            if (hasMark && mark != null)
            {
                if (mark.NetDelta is { } delta)
                {
                    var positive = delta >= 0;
                    stack.Children.Add(new TextBlock
                    {
                        Text = delta == 0 ? "·" : positive ? "+" : "−",
                        FontSize = 10,
                        FontWeight = FontWeights.Bold,
                        Foreground = Brush(positive ? "Rose" : "WarnFg"),
                        HorizontalAlignment = HorizontalAlignment.Center,
                        Margin = new Thickness(0, -3, 0, 0),
                    });
                }
                else
                {
                    stack.Children.Add(new Ellipse
                    {
                        Width = 5,
                        Height = 5,
                        Fill = Brush("Accent"),
                        HorizontalAlignment = HorizontalAlignment.Center,
                        Margin = new Thickness(0, 1, 0, 0),
                    });
                }
                btn.ToolTip = mark.Tip ?? date.ToString("d", culture);
            }
            AutomationProperties.SetName(btn, mark?.Tip is { Length: > 0 } tip ? $"{date.ToString("d", culture)} · {tip}" : date.ToString("d", culture));
            btn.Content = stack;
            var captured = date;
            btn.Click += (_, _) => { PickedDay = captured; DialogResult = true; };
            _daysGrid.Children.Add(btn);
        }
    }

    private void SetupNav(Button btn, string glyph, string a11yName, Action onClick)
    {
        // The style of the other round arrows; it belongs to the Pet House pages, not to the app, and draws the glyph in the icon font.
        var house = new ResourceDictionary { Source = new Uri("/OwOWinDeployer;component/Views/Tools/PetHouse.xaml", UriKind.Relative) };
        btn.Style = (Style)house["Round"];
        btn.Width = 28;
        btn.Height = 28;
        btn.Content = glyph;
        btn.ToolTip = a11yName;
        AutomationProperties.SetName(btn, a11yName);
        btn.Click += (_, _) => onClick();
    }

    private static Brush Brush(string key) => (Brush)Application.Current.FindResource(key);
}
