using System.Windows;
using System.Windows.Media;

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

    // (resource key, light, dark). Classic takes the neutral greys of Windows 11, in their solid form: with Mica the
    // contrast of text would depend on the wallpaper.
    internal static readonly (string Key, string Light, string Dark)[] Classic =
    {
        ("PageBg",        "#F3F3F3", "#202020"),
        ("CardBg",        "#FBFBFB", "#2B2B2B"),
        ("BorderSoft",    "#E5E5E5", "#3B3B3B"),
        ("BorderStrong",  "#CFCFCF", "#505050"),
        ("TextPrimary",   "#1B1B1B", "#FFFFFF"),
        ("TextSecondary", "#5C5C5C", "#CFCFCF"),
        ("TextTertiary",  "#6B6B6B", "#A6A6A6"),
        ("Accent",        "#005FB8", "#60CDFF"),
        ("AccentBg",      "#E3EFFA", "#1B3B4D"),
        ("OkFg",          "#0F7B0F", "#6CCB5F"),
        ("OkBg",          "#DFF6DD", "#2A3A26"),
        ("FailFg",        "#B3261E", "#FF99A4"),
        ("FailBg",        "#FDE7E9", "#442726"),
        ("WarnFg",        "#8A5000", "#FFC76B"),
        ("WarnBg",        "#FFF4CE", "#433519"),
        ("OkFill",        "#1F9542", "#42BE65"),   // traffic-light bar fills
        ("CautionFill",   "#A67C00", "#F1C21B"),
        ("CautionFg",     "#7A5C00", "#F1C21B"),   // yellow text; WarnFg is amber
        ("FailFill",      "#DA1E28", "#FA4D56"),
        ("Scrim",         "#40000000", "#99000000"),   // behind in-window overlays
        ("NavBg",         "#F3F3F3", "#202020"),
        ("Rose",          "#BE3F69", "#F27FA3"),   // friendship
        ("PaperBg",       "#FFFBF0", "#2D2923"),   // the diary of a pet
        ("PaperLine",     "#E9DEC6", "#453E33"),
        ("PaperInk",      "#4B3F33", "#EFE4D0"),
        ("PaperSoft",     "#75654F", "#B8A88F"),
        // Frosted "material" tint for the desktop widget, layered over the real blur-behind (iOS-glass look):
        // translucent enough to see the blurred background through it, opaque enough to keep text legible.
        ("WidgetGlass",   "#99FFFFFF", "#99202024"),
        // Roles that Clear colours on its own; here they repeat a colour from above.
        ("PrimaryFg",     "#FFFFFF", "#00263A"),
        ("PrimaryBg",     "#005FB8", "#60CDFF"),
        ("PrimaryEdge",   "#005FB8", "#60CDFF"),
        ("MiniFg",        "#1B1B1B", "#FFFFFF"),
        ("MiniBg",        "#FFFFFF", "#373737"),
        ("MiniEdge",      "#D9D9D9", "#3F3F3F"),
        ("InfoEdge",      "#005FB8", "#60CDFF"),
        ("OkEdge",        "#0F7B0F", "#6CCB5F"),
        ("FailEdge",      "#B3261E", "#FF99A4"),
        ("WarnEdge",      "#8A5000", "#FFC76B"),
        ("CardFill",      "#FBFBFB", "#2B2B2B"),   // a card on the page; what floats above it uses CardBg
        ("CardEdge",      "#E5E5E5", "#1D1D1D"),
        ("FieldBg",       "#FFFFFF", "#333333"),
        ("FieldEdge",     "#8A8A8A", "#9A9A9A"),   // at least 3:1, so that an empty field is seen
        ("HeadBg",        "#F3F3F3", "#262626"),
        ("ColumnLine",    "#E5E5E5", "#3B3B3B"),
        ("TileBg",        "#E3EFFA", "#1B3B4D"),
        ("TileFg",        "#005FB8", "#60CDFF"),
        ("WindowBg",      "#F3F3F3", "#202020"),
        ("RailEdge",      "#E5E5E5", "#1D1D1D"),
        ("StatusBg",      "#F3F3F3", "#202020"),
        ("CloseHover",    "#C42B1C", "#C42B1C"),
        ("TrackBg",       "#D6D6D6", "#454545"),
        ("OnFail",        "#FFFFFF", "#2A0A0A"),   // words on a button filled with FailFg
        ("RowLine",       "#E9E9E9", "#1D1D1D"),   // between the rows of one card
        ("NavSel",        "#E7E7E7", "#2E2E2E"),   // the chosen entry of the side bar; what lies under the pointer is fainter
        ("NavHover",      "#EDEDED", "#292929"),
        ("NavIcon",       "#1B1B1B", "#FFFFFF"),
        ("BarFill",       "#FFFFFF", "#2D2D2D"),   // controls in the top bar
        ("BarEdge",       "#D9D9D9", "#3F3F3F"),
    };

    // Body and secondary text are at least 7:1 on a card, tertiary and coloured text 4.5:1, control edges 3:1 (SkinTests checks it).
    // Dark is a blue-tinted grey, never black: the higher a layer, the lighter it is.
    internal static readonly (string Key, string Light, string Dark)[] Clear =
    {
        ("PageBg",        "#F5F5F7", "#1E1F24"),
        ("CardBg",        "#FFFFFF", "#2A2B31"),
        ("BorderSoft",    "#E8E8EC", "#393B43"),
        ("BorderStrong",  "#6E6E76", "#9EA0AA"),
        ("TextPrimary",   "#1D1D1F", "#F5F5F7"),
        ("TextSecondary", "#505056", "#C3C5CC"),
        ("TextTertiary",  "#66666C", "#A9ABB4"),
        ("Accent",        "#0A5BD0", "#7DB8FF"),
        ("AccentBg",      "#E6EFFD", "#213B60"),
        ("OkFg",          "#0B6B2E", "#86DC9B"),
        ("OkBg",          "#E9F5EC", "#24402F"),
        ("FailFg",        "#B81226", "#FF9A9C"),
        ("FailBg",        "#FDEEEE", "#4A2D31"),
        ("WarnFg",        "#9A4200", "#FFB77D"),
        ("WarnBg",        "#FDF1E7", "#453526"),
        ("OkFill",        "#1B7F38", "#4FCB74"),
        ("CautionFill",   "#8A6A00", "#FFD25A"),
        ("CautionFg",     "#6B4A00", "#FFD978"),
        ("FailFill",      "#E0352B", "#FF6B61"),
        ("Scrim",         "#38141E3C", "#66080C18"),
        ("NavBg",         "#E9EDF5", "#2B2F3A"),   // the middle of the gradient below
        ("Rose",          "#A3204F", "#FFABC6"),
        ("PaperBg",       "#FFFBF0", "#36322D"),
        ("PaperLine",     "#E9DEC6", "#544C40"),
        ("PaperInk",      "#4B3F33", "#F4EAD8"),
        ("PaperSoft",     "#6A5A45", "#CBBCA4"),
        ("WidgetGlass",   "#A6FAFBFF", "#A6303442"),
        ("PrimaryFg",     "#FFFFFF", "#FFFFFF"),
        ("PrimaryBg",     "#1E6EF4", "#1E6EF4"),
        ("PrimaryEdge",   "#00FFFFFF", "#00FFFFFF"),
        ("MiniFg",        "#1D1D1F", "#F5F5F7"),
        ("MiniBg",        "#EDEDF1", "#3A3C44"),
        ("MiniEdge",      "#00FFFFFF", "#00FFFFFF"),
        ("InfoEdge",      "#00FFFFFF", "#00FFFFFF"),
        ("OkEdge",        "#00FFFFFF", "#00FFFFFF"),
        ("FailEdge",      "#00FFFFFF", "#00FFFFFF"),
        ("WarnEdge",      "#00FFFFFF", "#00FFFFFF"),
        ("FieldBg",       "#FFFFFF", "#232429"),
        ("FieldEdge",     "#86868B", "#8E9099"),
        ("HeadBg",        "#F5F5F7", "#32333A"),
        ("ColumnLine",    "#00FFFFFF", "#00FFFFFF"),
        ("TileBg",        "#EDEDF1", "#3A3C44"),
        ("TileFg",        "#3A3A40", "#E4E5EA"),
        ("StatusBg",      "#00FFFFFF", "#00FFFFFF"),
        ("CloseHover",    "#C42B1C", "#C42B1C"),
        ("TrackBg",       "#DADAE0", "#44464F"),
        ("OnFail",        "#FFFFFF", "#3A0A06"),
        ("CardFill",      "#FFFFFF", "#2A2B31"),
        ("CardEdge",      "#E8E8EC", "#33353C"),
        ("WindowBg",      "#F5F5F7", "#1E1F24"),
        ("RailEdge",      "#0D000000", "#14FFFFFF"),
        ("RowLine",       "#E8E8EC", "#393B43"),
        ("NavSel",        "#0F000000", "#1CFFFFFF"),
        ("NavHover",      "#0A000000", "#0EFFFFFF"),
        ("NavIcon",       "#0A5BD0", "#7DB8FF"),
        ("BarFill",       "#FFFFFF", "#40424D"),
        ("BarEdge",       "#14000000", "#2EFFFFFF"),
    };

    /// <summary>The side bar of Clear: a hint of cool light at the top that runs out downwards. Stops at 0, 0.45 and 1.</summary>
    internal static readonly (string Light, string Dark)[] Rail = { ("#DFE8F7", "#30394F"), ("#ECEEF3", "#2A2C36"), ("#ECEDF1", "#292A33") };
    /// <summary>The glass of the controls in the top bar of Clear, from top to bottom.</summary>
    internal static readonly (string Light, string Dark)[] Glass = { ("#FFFFFF", "#4A4D58"), ("#F6F7FA", "#3A3C46") };

    internal static IEnumerable<(string Key, Brush Brush)> Brushes(UiStyle style, bool dark)
    {
        foreach (var (key, light, darkHex) in style == UiStyle.Clear ? Clear : Classic)
            yield return (key, new SolidColorBrush(Parse(dark, light, darkHex)));
        if (style != UiStyle.Clear) yield break;
        // Only what navigates is glass. Content lies on plain, opaque cards.
        Color Of((string Light, string Dark) c) => Parse(dark, c.Light, c.Dark);
        yield return ("NavBg", new LinearGradientBrush(new GradientStopCollection { new(Of(Rail[0]), 0), new(Of(Rail[1]), 0.45), new(Of(Rail[2]), 1) }, 75));
        yield return ("BarFill", new LinearGradientBrush(Of(Glass[0]), Of(Glass[1]), 90));
        yield return ("BarEdge", new LinearGradientBrush(Parse(dark, "#0F000000", "#59FFFFFF"), Parse(dark, "#24000000", "#14FFFFFF"), 90));
    }

    private static Color Parse(bool dark, string light, string darkHex) => (Color)ColorConverter.ConvertFromString(dark ? darkHex : light);
}
