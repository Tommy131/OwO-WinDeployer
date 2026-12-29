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
        Assert.Equal(Keys(Source(UiStyle.Classic)).Order(), Keys(Source(UiStyle.Clear)).Order());
        Assert.Equal(Colours(UiStyle.Classic), Colours(UiStyle.Clear));
        static IEnumerable<string> Colours(UiStyle style) => Skin.Brushes(style, dark: false).Select(b => b.Key).Distinct().Order();
    }

    [Theory]
    [InlineData(UiStyle.Classic)]
    [InlineData(UiStyle.Clear)]
    public void DeviceStatusUsesThemedMarksAndAccessibleText(UiStyle style)
    {
        var skin = Source(style);
        Assert.Contains("x:Name=\"DeviceDot\"", skin);
        Assert.Contains("DeviceConnection.HasPair", skin);
        Assert.Contains("DeviceConnection.IsConnected", skin);
        Assert.Contains("Property=\"Fill\" Value=\"{DynamicResource OkFg}\"", skin);

        var shell = File.ReadAllText(Path.Combine(AppDir, "MainWindow.xaml"));
        Assert.Contains("Property=\"ToolTip\" Value=\"{Binding DeviceConnection.ConnectionSummary}\"", shell);
        Assert.Contains("AutomationProperties.HelpText=\"{Binding DeviceConnection.ConnectionSummary", shell);

        var page = File.ReadAllText(Path.Combine(AppDir, "Views", "Link", "MyDevicesView.xaml"));
        Assert.Contains("Text=\"{Binding ConnectionText}\"", page);
        Assert.Contains("Command=\"{Binding TryNowCommand}\"", page);
        Assert.Contains("IsChecked=\"{Binding ConnectionNotices}\"", page);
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
        { "TextTertiary", "CardBg", 4.5 }, { "TextTertiary", "PageBg", 4.5 }, { "TextPrimary", "AccentBg", 7 }, { "TextPrimary", "HeadBg", 7 },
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

    /// <summary>Every colour the classic look writes text in, on what it lies on; then what marks a control (3:1).</summary>
    public static TheoryData<string, string, double> ClassicPairs
    {
        get
        {
            var pairs = new TheoryData<string, string, double>();
            foreach (var text in new[] { "TextPrimary", "TextSecondary", "TextTertiary" })
                foreach (var back in new[] { "CardBg", "PageBg", "NavBg", "StatusBg" })
                    pairs.Add(text, back, 4.5);
            foreach (var (text, back) in new[]
                     {
                         ("TextPrimary", "AccentBg"), ("TextPrimary", "HeadBg"), ("PrimaryFg", "PrimaryBg"), ("TileFg", "TileBg"), ("MiniFg", "MiniBg"),
                         ("Accent", "CardBg"), ("Accent", "PageBg"), ("Accent", "AccentBg"), ("Accent", "NavBg"),
                         ("OkFg", "OkBg"), ("OkFg", "CardBg"), ("OkFg", "PageBg"), ("WarnFg", "WarnBg"), ("WarnFg", "CardBg"), ("WarnFg", "PageBg"),
                         ("FailFg", "FailBg"), ("FailFg", "CardBg"), ("FailFg", "PageBg"), ("CautionFg", "CardBg"), ("CautionFg", "PageBg"),
                         ("PaperSoft", "PaperBg"), ("PaperInk", "PaperBg"), ("Rose", "CardBg"), ("Rose", "PageBg"), ("OnFail", "FailFg"),
                     })
                pairs.Add(text, back, 4.5);
            foreach (var mark in new[] { "PrimaryEdge", "OkFill", "CautionFill", "FailFill", "FieldEdge" })
                foreach (var back in new[] { "CardBg", "PageBg" })
                    pairs.Add(mark, back, 3);
            return pairs;
        }
    }

    [Theory, MemberData(nameof(ClassicPairs))]
    public void Classic_IsReadable(string front, string back, double atLeast)
    {
        foreach (var dark in new[] { false, true })
        {
            var ratio = Contrast(OfClassic(front, dark), OfClassic(back, dark));
            Assert.True(ratio >= atLeast, $"Classic {front} on {back}, dark={dark}: {ratio:0.00}");
        }
    }

    /// <summary>A field shows where it is by its outline, so it takes the outline that is checked for contrast above.</summary>
    [Fact]
    public void Fields_UseTheFieldOutline()
    {
        var field = new Regex("<(?:TextBox|PasswordBox|ComboBox)\\b[^>]*DynamicResource BorderStrong|new (?:TextBox|PasswordBox|ComboBox)\\s*(?:\\(\\))?\\s*\\{[^{}]*\"BorderStrong");
        var wrong = SourceTree.Files(SourceTree.App, "*.xaml").Concat(SourceTree.Files(SourceTree.App, "*.cs"))
            .Where(f => field.IsMatch(File.ReadAllText(f))).Select(Path.GetFileName);
        Assert.Empty(wrong);

        foreach (var skin in new[] { "Classic", "Clear" })
        {
            var text = File.ReadAllText(Path.Combine(SourceTree.App, "Skins", skin + ".xaml"));
            var box = text[text.IndexOf("x:Key=\"T.ComboBox\"", StringComparison.Ordinal)..];
            Assert.Contains("FieldEdge", box[..box.IndexOf("<Popup", StringComparison.Ordinal)]);
        }
    }

    /// <summary>The side bar is a gradient and its chosen entry a tint over it; the controls of the top bar are glass.</summary>
    [Fact]
    public void Clear_IsReadable_OnTheFrame()
    {
        foreach (var dark in new[] { false, true })
        {
            Color Pick((string Light, string Dark) c) => (Color)ColorConverter.ConvertFromString(dark ? c.Dark : c.Light);
            foreach (var stop in Skin.Rail.Append(("#E9EDF5", "#2B2F3A")))
            {
                var chosen = Over(Of("NavSel", dark), Pick(stop));
                foreach (var (text, ground, least) in new[]
                         {
                             ("TextPrimary", Pick(stop), 4.5), ("TextSecondary", Pick(stop), 4.5), ("TextTertiary", Pick(stop), 4.5), ("NavIcon", Pick(stop), 3),
                             ("TextPrimary", chosen, 4.5), ("TextSecondary", chosen, 4.5), ("Accent", chosen, 3),
                         })
                    Assert.True(Contrast(Of(text, dark), ground) >= least, $"{text} in the side bar, dark={dark}: {Contrast(Of(text, dark), ground):0.00}");
            }
            foreach (var stop in Skin.Glass)
                foreach (var text in new[] { "TextPrimary", "TextSecondary" })
                    Assert.True(Contrast(Of(text, dark), Pick(stop)) >= 4.5, $"{text} on glass, dark={dark}: {Contrast(Of(text, dark), Pick(stop)):0.00}");
        }
    }

    /// <summary>The filled danger button of a dialog, at rest, under the pointer and pressed. Both templates lay a wash
    /// over the fill: the classic one in the text colour of the page, the clear one in the button's own text colour.</summary>
    [Fact]
    public void DangerButton_IsReadable_InEveryState()
    {
        foreach (var style in new[] { UiStyle.Classic, UiStyle.Clear })
            foreach (var dark in new[] { false, true })
            {
                Color Get(string key) => style == UiStyle.Clear ? Of(key, dark) : OfClassic(key, dark);
                var washes = Regex.Matches(Regex.Match(Source(style), @"x:Key=""T\.MiniButton"".*?</ControlTemplate>", RegexOptions.Singleline).Value,
                    style == UiStyle.Clear ? @"TargetProperty=""Opacity"" To=""([\d.]+)""" : @"Property=""Opacity"" Value=""([\d.]+)""")
                    .Select(m => double.Parse(m.Groups[1].Value, System.Globalization.CultureInfo.InvariantCulture)).ToList();
                Assert.Contains(washes, w => w > 0);
                foreach (var wash in washes.Prepend(0))
                {
                    var layer = style == UiStyle.Clear ? Get("OnFail") : Get("TextPrimary");
                    var fill = Over(Color.FromArgb((byte)Math.Round(wash * 255), layer.R, layer.G, layer.B), Get("FailFg"));
                    Assert.True(Contrast(Get("OnFail"), fill) >= 4.5, $"{style}, dark={dark}, wash {wash}: {Contrast(Get("OnFail"), fill):0.00}");
                }
            }
    }

    /// <summary>"Back" and "forward" are disabled most of the time; as grey blocks they would stand out more than what works.</summary>
    [Fact]
    public void NavigationArrows_FadeWhenDisabled()
    {
        foreach (var style in new[] { UiStyle.Classic, UiStyle.Clear })
        {
            var skin = Source(style);
            foreach (var command in new[] { "BackCommand", "ForwardCommand" })
                Assert.Contains(@"Style=""{StaticResource BarButton}""", Regex.Match(skin, @"<Button[^>]*\{Binding " + command + @"\}[^>]*>").Value);
            Assert.Matches(@"(?s)x:Key=""BarButton"".*?Trigger Property=""IsEnabled"" Value=""False""><Setter TargetName=""Icon"" Property=""Opacity""", skin);
        }
    }

    /// <summary>Views use buttons instead of bare hyperlinks; release notes keep links, themed and underlined only on hover or focus.</summary>
    [Fact]
    public void Links_TakeTheirColourFromTheLook()
    {
        foreach (var file in Directory.EnumerateFiles(Path.Combine(AppDir, "Views"), "*.xaml", SearchOption.AllDirectories))
        {
            var matches = Regex.Matches(File.ReadAllText(file), @"<Hyperlink\b[^<>]*>");
            if (Path.GetFileName(file) == "MyDevicesView.xaml")
            {
                // Owned by another batch; keep verifying its colour until that batch removes it.
                foreach (Match link in matches)
                    Assert.True(link.Value.Contains(@"Foreground=""{DynamicResource Accent}"""), $"{Path.GetFileName(file)}: {link.Value}");
                continue;
            }
            Assert.True(matches.Count == 0, $"{Path.GetFileName(file)} should not contain bare Hyperlink: {string.Join(", ", matches.Select(m => m.Value))}");
        }

        Sta.Run(() =>
        {
            var doc = Views.Common.MarkdownRenderer.ToFlowDocument("[OwO](https://example.com)");
            var para = Assert.IsType<System.Windows.Documents.Paragraph>(doc.Blocks.FirstBlock);
            var link = Assert.IsType<System.Windows.Documents.Hyperlink>(para.Inlines.FirstInline);
            Assert.NotNull(link.Style);
            Assert.Contains(link.Style.Setters.OfType<System.Windows.Setter>(),
                s => s.Property == System.Windows.Documents.Inline.TextDecorationsProperty && s.Value == null);
            var triggers = link.Style.Triggers.OfType<System.Windows.Trigger>().ToList();
            Assert.Contains(triggers, t => t.Property == System.Windows.ContentElement.IsMouseOverProperty && Equals(t.Value, true)
                && t.Setters.OfType<System.Windows.Setter>().Any(s => s.Property == System.Windows.Documents.Inline.TextDecorationsProperty && Equals(s.Value, System.Windows.TextDecorations.Underline)));
            Assert.Contains(triggers, t => t.Property == System.Windows.ContentElement.IsKeyboardFocusedProperty && Equals(t.Value, true)
                && t.Setters.OfType<System.Windows.Setter>().Any(s => s.Property == System.Windows.Documents.Inline.TextDecorationsProperty && Equals(s.Value, System.Windows.TextDecorations.Underline)));
        });
    }

    /// <summary>Without the selector a ComboBox with a DisplayMemberPath shows its items as "[key, value]".</summary>
    [Fact]
    public void ClosedComboBox_HonoursDisplayMemberPath()
    {
        foreach (var style in new[] { UiStyle.Classic, UiStyle.Clear })
            Assert.Contains(@"ContentTemplateSelector=""{TemplateBinding ItemTemplateSelector}""",
                Regex.Match(Source(style), @"<ContentPresenter[^>]*Content=""\{TemplateBinding SelectionBoxItem\}""[^>]*>").Value);
    }

    /// <summary>A name that the app does not define, asked of the app, is silently not applied; a page's own styles are not there.</summary>
    [Fact]
    public void ResourcesLookedUpInCode_AreDefined()
    {
        var files = Directory.EnumerateFiles(AppDir, "*.*", SearchOption.AllDirectories).Where(f => !Regex.IsMatch(f, @"[\\/](bin|obj)[\\/]")).ToList();
        var defined = files.Where(f => f.EndsWith("App.xaml") || f.EndsWith("Classic.xaml")).SelectMany(f => Keys(File.ReadAllText(f))).Concat(Skin.Classic.Select(c => c.Key)).ToHashSet();
        foreach (var file in files.Where(f => f.EndsWith(".cs")))
            foreach (Match use in Regex.Matches(File.ReadAllText(file), @"Application\.Current\??\.TryFindResource\(""([\w.]+)""\)"))
                Assert.True(defined.Contains(use.Groups[1].Value), $"{Path.GetFileName(file)}: {use.Groups[1].Value}");
    }

    [Fact]
    public void DangerButton_ColoursItsOwnWords() => Sta.Run(() =>
    {
        var button = new System.Windows.Controls.Button();
        Views.Common.MessageDialogWindow.PaintDanger(button, "Delete", Brushes.DarkRed, Brushes.Yellow);
        var words = Assert.IsType<System.Windows.Controls.TextBlock>(button.Content);
        Assert.Equal(("Delete", (Brush)Brushes.Yellow), (words.Text, words.Foreground));
    });

    [Theory, InlineData(null, UiStyle.Classic), InlineData("classic", UiStyle.Classic), InlineData("clear", UiStyle.Clear), InlineData("other", UiStyle.Classic)]
    public void UnknownLook_IsClassic(string? key, UiStyle expected) => Assert.Equal(expected, Skin.Parse(key));

    private static Color Of(string key, bool dark)
    {
        var (_, light, darkHex) = Skin.Clear.Single(c => c.Key == key);
        return (Color)ColorConverter.ConvertFromString(dark ? darkHex : light);
    }
    private static Color OfClassic(string key, bool dark)
    {
        var (_, light, darkHex) = Skin.Classic.Single(c => c.Key == key);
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
