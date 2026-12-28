using System.Globalization;
using System.Windows;
using System.Windows.Media;

namespace OwOWinDeployer.App.Views.Common;

/// <summary>A round picture of a person; without a picture, the first letter of the name on a colour that belongs to it.</summary>
public sealed class Avatar : FrameworkElement
{
    public static readonly DependencyProperty PictureProperty = DependencyProperty.Register(nameof(Picture), typeof(ImageSource), typeof(Avatar),
        new FrameworkPropertyMetadata(null, FrameworkPropertyMetadataOptions.AffectsRender));
    public static readonly DependencyProperty PersonProperty = DependencyProperty.Register(nameof(Person), typeof(string), typeof(Avatar),
        new FrameworkPropertyMetadata("", FrameworkPropertyMetadataOptions.AffectsRender));
    public ImageSource? Picture { get => (ImageSource?)GetValue(PictureProperty); set => SetValue(PictureProperty, value); }
    public string Person { get => (string)GetValue(PersonProperty); set => SetValue(PersonProperty, value); }

    public Avatar() => RenderOptions.SetBitmapScalingMode(this, BitmapScalingMode.HighQuality);

    protected override void OnRender(DrawingContext drawing)
    {
        var radius = Math.Min(ActualWidth, ActualHeight) / 2;
        var middle = new Point(ActualWidth / 2, ActualHeight / 2);
        if (Picture is { } picture)
        {
            drawing.DrawEllipse(new ImageBrush(picture) { Stretch = Stretch.UniformToFill }, null, middle, radius, radius);
            return;
        }
        var (from, to) = UserProfile.Tint(Person);
        drawing.DrawEllipse(new LinearGradientBrush((Color)ColorConverter.ConvertFromString(from), (Color)ColorConverter.ConvertFromString(to), 60), null, middle, radius, radius);
        var font = TryFindResource("TitleFont") as FontFamily ?? new FontFamily("Segoe UI");
        var letter = new FormattedText(UserProfile.Initial(Person), CultureInfo.CurrentUICulture, FlowDirection.LeftToRight,
            new Typeface(font, FontStyles.Normal, FontWeights.SemiBold, FontStretches.Normal), Math.Max(1, radius * 0.86), Brushes.White, VisualTreeHelper.GetDpi(this).PixelsPerDip);
        drawing.DrawText(letter, new Point(middle.X - letter.Width / 2, middle.Y - letter.Height / 2));
    }
}
