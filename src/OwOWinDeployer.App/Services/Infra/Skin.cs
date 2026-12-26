using System.Windows;
using System.Windows.Media;
using System.Windows.Media.Imaging;

namespace OwOWinDeployer.App.Services.Infra;

/// <summary>The two looks of the app. Classic is the default; Clear is the newer one the user can try and leave.</summary>
public enum UiStyle { Classic, Clear }

/// <summary>
/// What a look consists of: a palette (light and dark) from here, plus the control templates and measures in
/// <c>Skins/&lt;style&gt;.xaml</c>. Both dictionaries define the same keys, and the styles in App.xaml refer to them
/// with DynamicResource, so switching needs no restart. <see cref="ThemeManager"/> applies it.
/// </summary>
public static class Skin
{
    public static UiStyle Parse(string? key) => key == "clear" ? UiStyle.Clear : UiStyle.Classic;
    public static string Key(UiStyle style) => style == UiStyle.Clear ? "clear" : "classic";
    public static Uri Source(UiStyle style) => new($"/OwOWinDeployer;component/Skins/{style}.xaml", UriKind.Relative);

    /// <summary>The symbol font of the current look, for windows built in code.</summary>
    public static FontFamily IconFont => Application.Current?.TryFindResource("IconFont") as FontFamily ?? new FontFamily("Segoe MDL2 Assets");

    /// <summary>The radius the current look uses where the classic one has <paramref name="classic"/>.</summary>
    public static CornerRadius Radius(int classic) => Application.Current?.TryFindResource("R." + classic) is CornerRadius r ? r : new CornerRadius(classic);

    // (resource key, light, dark)
    internal static readonly (string Key, string Light, string Dark)[] Classic =
    {
        ("PageBg",        "#F5F5F2", "#1E1E1E"),
        ("CardBg",        "#FFFFFF", "#2A2A2A"),
        ("BorderSoft",    "#E6E6E1", "#3A3A38"),
        ("BorderStrong",  "#D6D6D0", "#4A4A47"),
        ("TextPrimary",   "#1B1B1A", "#ECECEC"),
        ("TextSecondary", "#5A5A55", "#A8A8A2"),
        ("TextTertiary",  "#6E6E69", "#969690"),
        ("Accent",        "#185FA5", "#5BA3E8"),
        ("AccentBg",      "#E6F1FB", "#14324A"),
        ("OkFg",          "#3B6D11", "#9FD069"),
        ("OkBg",          "#EAF3DE", "#1F3010"),
        ("FailFg",        "#A32D2D", "#E88A8A"),
        ("FailBg",        "#FCEBEB", "#3A1515"),
        ("WarnFg",        "#9A5B00", "#E0A24E"),
        ("WarnBg",        "#FBEFDD", "#3A2A12"),
        ("OkFill",        "#24A148", "#42BE65"),   // traffic-light bar fills
        ("CautionFill",   "#B28600", "#F1C21B"),
        ("CautionFg",     "#8A6A00", "#F1C21B"),   // yellow text; WarnFg is amber
        ("FailFill",      "#DA1E28", "#FA4D56"),
        ("Scrim",         "#40000000", "#99000000"),   // behind in-window overlays
        ("NavBg",         "#FBFBF9", "#232323"),
        ("Rose",          "#BE3F69", "#F27FA3"),   // friendship
        ("PaperBg",       "#FFFBF0", "#2D2923"),   // the diary of a pet
        ("PaperLine",     "#E9DEC6", "#453E33"),
        ("PaperInk",      "#4B3F33", "#EFE4D0"),
        ("PaperSoft",     "#75654F", "#B8A88F"),
        // Frosted "material" tint for the desktop widget, layered over the real blur-behind (iOS-glass look):
        // translucent enough to see the blurred background through it, opaque enough to keep text legible.
        ("WidgetGlass",   "#99FFFFFF", "#99202024"),
        // Roles that Clear colours on its own; here they repeat a colour from above.
        ("PrimaryFg",     "#185FA5", "#5BA3E8"),
        ("PrimaryBg",     "#E6F1FB", "#14324A"),
        ("PrimaryEdge",   "#185FA5", "#5BA3E8"),
        ("MiniFg",        "#5A5A55", "#A8A8A2"),
        ("MiniBg",        "#FFFFFF", "#2A2A2A"),
        ("MiniEdge",      "#E6E6E1", "#3A3A38"),
        ("InfoEdge",      "#185FA5", "#5BA3E8"),
        ("OkEdge",        "#3B6D11", "#9FD069"),
        ("FailEdge",      "#A32D2D", "#E88A8A"),
        ("WarnEdge",      "#9A5B00", "#E0A24E"),
        ("CardFill",      "#FFFFFF", "#2A2A2A"),   // a card on the page; what floats above it uses CardBg
        ("CardEdge",      "#E6E6E1", "#3A3A38"),
        ("FieldBg",       "#FFFFFF", "#2A2A2A"),
        ("FieldEdge",     "#8A8A84", "#7A7A75"),   // at least 3:1, so that an empty field is seen
        ("HeadBg",        "#F5F5F2", "#1E1E1E"),
        ("ColumnLine",    "#E6E6E1", "#3A3A38"),
        ("TileBg",        "#E6F1FB", "#14324A"),
        ("TileFg",        "#185FA5", "#5BA3E8"),
        ("WindowBg",      "#F5F5F2", "#1E1E1E"),
        ("RailEdge",      "#E6E6E1", "#3A3A38"),
        ("StatusBg",      "#FBFBF9", "#232323"),
        ("CloseHover",    "#C42B1C", "#C42B1C"),
        ("TrackBg",       "#D3D3CC", "#4A4A47"),
        ("OnFail",        "#FFFFFF", "#2A0A0A"),   // words on a button filled with FailFg
    };

    // Text is at least 7:1 on a card, coloured text 4.5:1 on its own tint, control edges 3:1 (SkinTests checks it).
    // Dark is a blue-tinted grey, never black: the higher a layer, the lighter it is.
    internal static readonly (string Key, string Light, string Dark)[] Clear =
    {
        ("PageBg",        "#F0F3FA", "#20232E"),
        ("CardBg",        "#FFFFFF", "#2C303D"),
        ("BorderSoft",    "#DEE2EC", "#454A5A"),
        ("BorderStrong",  "#6B7082", "#9AA0B0"),
        ("TextPrimary",   "#1D1D1F", "#FFFFFF"),
        ("TextSecondary", "#46474F", "#D9DCE6"),
        ("TextTertiary",  "#52545E", "#C4C8D5"),
        ("Accent",        "#0A4FC0", "#8FCDFF"),
        ("AccentBg",      "#E1EDFF", "#17416E"),
        ("OkFg",          "#125C29", "#8FE6A6"),
        ("OkBg",          "#DFF5E5", "#184529"),
        ("FailFg",        "#A32A1C", "#FFB4AC"),
        ("FailBg",        "#FFE8E5", "#5C2622"),
        ("WarnFg",        "#922B00", "#FFD0A8"),
        ("WarnBg",        "#FFEBDD", "#573112"),
        ("OkFill",        "#1B7F38", "#4FCB74"),
        ("CautionFill",   "#8A6A00", "#FFD25A"),
        ("CautionFg",     "#6B4A00", "#FFD978"),
        ("FailFill",      "#E0352B", "#FF6B61"),
        ("Scrim",         "#38141E3C", "#66080C18"),
        ("NavBg",         "#A6FAFBFF", "#8C3A4054"),   // glass over the window's ambient light
        ("Rose",          "#A3204F", "#FFABC6"),
        ("PaperBg",       "#FFFBF0", "#36322D"),
        ("PaperLine",     "#E9DEC6", "#544C40"),
        ("PaperInk",      "#4B3F33", "#F4EAD8"),
        ("PaperSoft",     "#6A5A45", "#CBBCA4"),
        ("WidgetGlass",   "#A6FAFBFF", "#A6303442"),
        ("PrimaryFg",     "#FFFFFF", "#00213D"),
        ("PrimaryBg",     "#0A66E8", "#6BBEFF"),
        ("PrimaryEdge",   "#00FFFFFF", "#00FFFFFF"),
        ("MiniFg",        "#1D1D1F", "#FFFFFF"),
        ("MiniBg",        "#14203C78", "#24FFFFFF"),   // translucent, so it reads on a card and on the page
        ("MiniEdge",      "#00FFFFFF", "#00FFFFFF"),
        ("InfoEdge",      "#00FFFFFF", "#00FFFFFF"),
        ("OkEdge",        "#00FFFFFF", "#00FFFFFF"),
        ("FailEdge",      "#00FFFFFF", "#00FFFFFF"),
        ("WarnEdge",      "#00FFFFFF", "#00FFFFFF"),
        ("FieldBg",       "#FFFFFF", "#20232E"),
        ("FieldEdge",     "#6B7082", "#9AA0B0"),
        ("HeadBg",        "#F0F3FA", "#363B4A"),
        ("ColumnLine",    "#00FFFFFF", "#00FFFFFF"),
        ("TileBg",        "#0A66E8", "#6BBEFF"),
        ("TileFg",        "#FFFFFF", "#00213D"),
        ("StatusBg",      "#00FFFFFF", "#00FFFFFF"),
        ("CloseHover",    "#C42B1C", "#C42B1C"),
        ("TrackBg",       "#C9CFDD", "#50566A"),
        ("OnFail",        "#FFFFFF", "#3A0A06"),
    };

    internal static IEnumerable<(string Key, Brush Brush)> Brushes(UiStyle style, bool dark)
    {
        foreach (var (key, light, darkHex) in style == UiStyle.Clear ? Clear : Classic)
            yield return (key, new SolidColorBrush(Parse(dark, light, darkHex)));
        if (style != UiStyle.Clear) yield break;
        yield return ("WindowBg", Ambient(dark));
        // Glass: the ambient light shines through, more at the lower end. Light comes from above, so the upper edge is
        // bright and the lower one in shade. The light behind is smooth already, so there is nothing to blur.
        yield return ("CardFill", new LinearGradientBrush(Parse(dark, GlassTop.Light, GlassTop.Dark), Parse(dark, GlassEnd.Light, GlassEnd.Dark), 78));
        yield return ("CardEdge", new LinearGradientBrush(Parse(dark, "#FFFFFFFF", "#66FFFFFF"), Parse(dark, "#4D7C97CC", "#17FFFFFF"), 78));
        yield return ("RailEdge", new LinearGradientBrush(Parse(dark, "#FFFFFFFF", "#66FFFFFF"), Parse(dark, "#4D7C97CC", "#17FFFFFF"), 90));
    }

    internal static readonly (string Light, string Dark) GlassTop = ("#D9FFFFFF", "#8F3C4664"), GlassEnd = ("#8CFFFFFF", "#662C3348");

    /// <summary>The ambient light: a ground and four glows (place and size as a share of the window).</summary>
    internal static readonly (string Light, string Dark) Ground = ("#E9EFFB", "#1A1E2C");
    internal static readonly (double X, double Y, double Rx, double Ry, string Light, string Dark)[] Glows =
    {
        (0.00, 0.00, 0.62, 0.80, "#B4D0FF", "#264F98"),
        (1.00, 1.00, 0.58, 0.72, "#FFD6C0", "#69402B"),
        (1.00, 0.00, 0.50, 0.62, "#BFE4FF", "#1B5080"),
        (0.42, 1.05, 0.46, 0.60, "#D9CBFF", "#463A80"),
    };

    /// <summary>The light behind everything: a few soft tints. It is computed as one picture, with a
    /// little noise: gradients laid over each other are rounded one by one, and that shows as fine streaks.</summary>
    internal static Brush Ambient(bool dark)
    {
        const int Width = 640, Height = 400;
        var ground = Parse(dark, Ground.Light, Ground.Dark);
        var glows = Glows.Select(g => (g.X, g.Y, g.Rx, g.Ry, Tint: Parse(dark, g.Light, g.Dark))).ToArray();
        var noise = new Random(1);
        var pixels = new byte[Width * Height * 4];
        for (int y = 0, at = 0; y < Height; y++)
            for (var x = 0; x < Width; x++, at += 4)
            {
                double r = ground.R, g = ground.G, b = ground.B;
                foreach (var glow in glows)
                {
                    double dx = ((x + 0.5) / Width - glow.X) / glow.Rx, dy = ((y + 0.5) / Height - glow.Y) / glow.Ry;
                    var share = Math.Max(0, 1 - Math.Sqrt(dx * dx + dy * dy));
                    share *= share * (3 - 2 * share);   // no visible rim, and no peak
                    r += (glow.Tint.R - r) * share;
                    g += (glow.Tint.G - g) * share;
                    b += (glow.Tint.B - b) * share;
                }
                var grain = noise.NextDouble();
                (pixels[at], pixels[at + 1], pixels[at + 2]) = ((byte)Math.Min(255, b + grain), (byte)Math.Min(255, g + grain), (byte)Math.Min(255, r + grain));
            }
        var picture = BitmapSource.Create(Width, Height, 96, 96, PixelFormats.Bgr32, null, pixels, Width * 4);
        picture.Freeze();
        return new ImageBrush(picture) { Stretch = Stretch.Fill };
    }

    private static Color Parse(bool dark, string light, string darkHex) => (Color)ColorConverter.ConvertFromString(dark ? darkHex : light);
}
