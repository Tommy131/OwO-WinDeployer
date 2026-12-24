using System.Runtime.CompilerServices;
using System.Text.RegularExpressions;
using System.Windows.Media;
using OwOWinDeployer.App.Services.Infra;
using Xunit;

namespace OwOWinDeployer.App.Tests;

/// <summary>The looks are switched while the app runs, and a key that one of them lacks is not an error in WPF: the
/// control just loses its template or its colour. Colours are checked as numbers, since a page shows only some of them.</summary>
public class SkinTests
{
    private static readonly string AppDir = Path.GetFullPath(Path.Combine(Path.GetDirectoryName(Here())!, "..", "OwOWinDeployer.App"));
    private static string Source(UiStyle style) => File.ReadAllText(Path.Combine(AppDir, "Skins", style + ".xaml"));
    private static HashSet<string> Keys(string xaml) => Regex.Matches(xaml, @"x:Key=""([^""{]+)""").Select(m => m.Groups[1].Value).ToHashSet();

    [Fact]
    public void BothLooks_DefineTheSameResources()
    {
        HashSet<string> own = ["OnButton"];   // used inside Clear.xaml only
        Assert.Equal(Keys(Source(UiStyle.Classic)).Order(), Keys(Source(UiStyle.Clear)).Except(own).Order());
        Assert.Equal(Colours(UiStyle.Classic), Colours(UiStyle.Clear));
        static IEnumerable<string> Colours(UiStyle style) => Skin.Brushes(style, dark: false).Select(b => b.Key).Distinct().Order();
    }

    [Fact]
    public void EveryResourceOfALook_IsDefined()
    {
        var defined = Keys(Source(UiStyle.Classic)).Concat(Skin.Classic.Select(c => c.Key)).Append("HandFont").Append("HandSize").ToHashSet();   // Hand*: the diary, set in code
        foreach (var file in Directory.EnumerateFiles(AppDir, "*.xaml", SearchOption.AllDirectories).Where(f => !Regex.IsMatch(f, @"[\\/](bin|obj)[\\/]")))
            foreach (Match use in Regex.Matches(File.ReadAllText(file), @"\{DynamicResource (?!S\.)([\w.]+)\}"))
                Assert.True(defined.Contains(use.Groups[1].Value), $"{Path.GetFileName(file)}: {use.Groups[1].Value}");
    }

    /// <summary>A fixed font stays behind when the look changes.</summary>
    [Fact]
    public void Views_TakeFontsFromTheLook()
    {
        foreach (var file in Directory.EnumerateFiles(AppDir, "*.xaml", SearchOption.AllDirectories).Where(f => !Regex.IsMatch(f, @"[\\/](bin|obj|Skins)[\\/]")))
        {
            var source = File.ReadAllText(file);
            Assert.False(source.Contains("Segoe MDL2 Assets") || source.Contains("\"Consolas\""), Path.GetFileName(file));
        }
    }

    /// <summary>WPF draws a corner radius above half the height as an ellipse, and the clear look asks for up to 22.</summary>
    [Fact]
    public void SmallShapes_AreNotRoundedIntoAnEllipse()
    {
        var clear = Regex.Matches(Source(UiStyle.Clear), @"x:Key=""(R\.\d+)"">([\d.]+)<").ToDictionary(m => m.Groups[1].Value, m => Number(m.Groups[2].Value));
        const double line = 15;   // the smallest text on a page
        foreach (var file in Directory.EnumerateFiles(Path.Combine(AppDir, "Views"), "*.xaml", SearchOption.AllDirectories))
        {
            var source = File.ReadAllText(file);
            foreach (Match label in Regex.Matches(source, @"<Border\b[^<>]*?(?<![\w.])CornerRadius=""\{DynamicResource (R\.\d+)\}""[^<>]*?>"))
                if (Regex.Match(label.Value, @"Padding=""\d+,([0-5])(,\d+,\d+)?""") is { Success: true } pad)
                    Assert.True(clear[label.Groups[1].Value] * 2 <= line + Number(pad.Groups[1].Value) * 2, $"{Path.GetFileName(file)}: use Capsule.UpTo in {label.Value}");
            foreach (Match box in Regex.Matches(source, @"<Grid[^<>]*\bHeight=""(\d+)""[^<>]*>\s*<Border[^<>]*?(?<![\w.])CornerRadius=""\{DynamicResource (R\.\d+)\}"""))
                Assert.True(clear[box.Groups[2].Value] * 2 <= Number(box.Groups[1].Value), $"{Path.GetFileName(file)}: {box.Value}");
        }
        static double Number(string s) => double.Parse(s, System.Globalization.CultureInfo.InvariantCulture);
    }

    public static TheoryData<string, string, double> Pairs => new()
    {
        { "TextPrimary", "CardBg", 7 }, { "TextPrimary", "PageBg", 7 }, { "TextSecondary", "CardBg", 7 }, { "TextSecondary", "PageBg", 7 },
        { "TextTertiary", "CardBg", 7 }, { "TextTertiary", "PageBg", 4.5 }, { "TextPrimary", "AccentBg", 7 }, { "TextPrimary", "HeadBg", 7 },
        { "PrimaryFg", "PrimaryBg", 4.5 }, { "TileFg", "TileBg", 4.5 }, { "Accent", "CardBg", 4.5 }, { "Accent", "PageBg", 4.5 }, { "Accent", "AccentBg", 4.5 },
        { "OkFg", "OkBg", 4.5 }, { "OkFg", "CardBg", 4.5 }, { "WarnFg", "WarnBg", 4.5 }, { "WarnFg", "CardBg", 4.5 }, { "FailFg", "FailBg", 4.5 }, { "FailFg", "CardBg", 4.5 },
        { "CautionFg", "CardBg", 4.5 }, { "PaperSoft", "PaperBg", 4.5 }, { "FieldEdge", "CardBg", 3 }, { "FieldEdge", "PageBg", 3 }, { "PrimaryBg", "CardBg", 3 },
        { "OkFill", "CardBg", 3 }, { "CautionFill", "CardBg", 3 }, { "FailFill", "CardBg", 3 },
    };

    [Theory, MemberData(nameof(Pairs))]
    public void Clear_IsReadable(string front, string back, double atLeast)
    {
        foreach (var dark in new[] { false, true })
            Assert.True(Contrast(Of(front, dark), Of(back, dark)) >= atLeast, $"{front} on {back}, dark={dark}: {Contrast(Of(front, dark), Of(back, dark)):0.00}");
    }

    /// <summary>Text on the page itself lies on the ambient light, and in the rail on glass over it.</summary>
    [Fact]
    public void Clear_IsReadable_OnTheAmbientLight()
    {
        var light = Skin.Glows.Select(g => (Dark: false, Colour: g.Light)).Concat(Skin.Glows.Select(g => (true, g.Dark))).Append((false, Skin.Ground.Light)).Append((true, Skin.Ground.Dark));
        foreach (var (dark, hex) in light)
        {
            var ground = (Color)ColorConverter.ConvertFromString(hex);
            var glass = Of("NavBg", dark);
            foreach (var text in new[] { "TextPrimary", "TextSecondary" })
                Assert.True(Contrast(Of(text, dark), ground) >= 4.5, $"{text} on {hex}: {Contrast(Of(text, dark), ground):0.00}");
            foreach (var fill in new[] { Skin.GlassTop, Skin.GlassEnd })
                foreach (var text in new[] { "TextPrimary", "TextSecondary", "TextTertiary", "Accent", "OkFg", "WarnFg", "FailFg" })
                {
                    var card = Over((Color)ColorConverter.ConvertFromString(dark ? fill.Dark : fill.Light), ground);
                    Assert.True(Contrast(Of(text, dark), card) >= 4.5, $"{text} on a card over {hex}: {Contrast(Of(text, dark), card):0.00}");
                }
            foreach (var text in new[] { "TextPrimary", "TextTertiary", "Accent" })
                Assert.True(Contrast(Of(text, dark), Over(glass, ground)) >= 4.5, $"{text} in the rail over {hex}: {Contrast(Of(text, dark), Over(glass, ground)):0.00}");
        }
    }

    [Theory, InlineData(null, UiStyle.Classic), InlineData("classic", UiStyle.Classic), InlineData("clear", UiStyle.Clear), InlineData("other", UiStyle.Classic)]
    public void UnknownLook_IsClassic(string? key, UiStyle expected) => Assert.Equal(expected, Skin.Parse(key));

    private static Color Of(string key, bool dark)
    {
        var (_, light, darkHex) = Skin.Clear.Single(c => c.Key == key);
        return (Color)ColorConverter.ConvertFromString(dark ? darkHex : light);
    }
    private static Color Over(Color top, Color under)
    {
        byte Mix(byte t, byte u) => (byte)Math.Round((t * top.A + u * (255 - top.A)) / 255.0);
        return Color.FromRgb(Mix(top.R, under.R), Mix(top.G, under.G), Mix(top.B, under.B));
    }
    private static double Contrast(Color a, Color b)
    {
        static double Part(byte v) { var c = v / 255.0; return c <= 0.04045 ? c / 12.92 : Math.Pow((c + 0.055) / 1.055, 2.4); }
        static double Luminance(Color c) => 0.2126 * Part(c.R) + 0.7152 * Part(c.G) + 0.0722 * Part(c.B);
        double x = Luminance(a), y = Luminance(b);
        return (Math.Max(x, y) + 0.05) / (Math.Min(x, y) + 0.05);
    }
    private static string Here([CallerFilePath] string path = "") => path;
}
