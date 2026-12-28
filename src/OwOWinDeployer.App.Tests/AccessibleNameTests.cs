using System.Text.RegularExpressions;
using System.Xml;
using System.Xml.Linq;
using Xunit;

namespace OwOWinDeployer.App.Tests;

/// <summary>A screen reader says a control's name. WPF takes it from plain text content only: a symbol, a panel or an
/// empty field has none, and a tooltip does not count.</summary>
public class AccessibleNameTests
{
    private static readonly HashSet<string> Controls = ["Button", "RepeatButton", "ToggleButton", "TextBox", "PasswordBox", "ComboBox",
        "CheckBox", "RadioButton", "ListBox", "ListView", "DataGrid", "Slider", "DatePicker", "TreeView", "MenuButton"];

    [Fact]
    public void EveryControl_InTheViews_HasAName()
    {
        var views = SourceTree.Files(SourceTree.App, "*.xaml").Where(f => !f.Contains(Path.DirectorySeparatorChar + "Skins" + Path.DirectorySeparatorChar)).ToList();
        var namedStyles = views.SelectMany(f => XDocument.Load(f).Descendants().Where(e => e.Name.LocalName == "Style"))
            .Where(s => s.Elements().Any(e => (string?)e.Attribute("Property") == "AutomationProperties.Name"))
            .Select(s => (string?)s.Attributes().FirstOrDefault(a => a.Name.LocalName == "Key")).Where(k => k != null).ToHashSet();

        var problems = new List<string>();
        foreach (var file in views)
        {
            var path = Path.GetRelativePath(SourceTree.App, file).Replace('\\', '/');
            var code = File.Exists(file + ".cs") ? File.ReadAllText(file + ".cs") : "";
            var unnamed = XDocument.Load(file, LoadOptions.SetLineInfo).Descendants()
                .Where(e => Controls.Contains(e.Name.LocalName) && !e.Ancestors().Any(a => a.Name.LocalName == "ControlTemplate"))
                .Where(e => !HasName(e, namedStyles, code))
                .Select(e => $"{path}:{((IXmlLineInfo)e).LineNumber}: <{e.Name.LocalName}>").ToList();
            problems.AddRange(unnamed);
        }
        Assert.True(problems.Count == 0, "Controls without a name (set AutomationProperties.Name):\n" + string.Join("\n", problems));
    }

    /// <summary>WPF asks a fallback value for its type: without a value the page cannot be laid out, and on the main window the app does not start.</summary>
    [Fact]
    public void NoBinding_FallsBackToNothing()
        => Assert.DoesNotContain(SourceTree.Files(SourceTree.App, "*.xaml"), f => Regex.IsMatch(File.ReadAllText(f), @"FallbackValue\s*=\s*\{x:Null\}"));

    private static bool HasName(XElement control, HashSet<string?> namedStyles, string code)
    {
        if (control.Attributes().Any(a => a.Name.LocalName is "AutomationProperties.Name" or "AutomationProperties.LabeledBy")) return true;
        if (Readable((string?)control.Attribute("Content"))) return true;
        if (Regex.Match((string?)control.Attribute("Style") ?? "", @"Resource (\w+)\}") is { Success: true } style && namedStyles.Contains(style.Groups[1].Value)) return true;
        var name = (string?)control.Attributes().FirstOrDefault(a => a.Name.LocalName == "Name");
        if (name != null && Regex.IsMatch(code, $@"\b{name}\.Content\s*=")) return true;
        var children = control.Elements().Where(e => !e.Name.LocalName.Contains('.')).ToList();
        if (children is [{ Name.LocalName: "TextBlock" } text])
            return ((string?)text.Attribute("FontFamily"))?.Contains("Icon") != true && (Readable((string?)text.Attribute("Text")) || Readable(text.Value));
        return children.Count == 0 && control.Attribute("Content") == null && Readable(string.Concat(control.Nodes().OfType<XText>().Select(t => t.Value)));
    }

    // Words, or a binding that brings them; a lone symbol is not a name.
    private static bool Readable(string? value) => value != null && (value.StartsWith('{') && !value.StartsWith("{}") || value.Any(char.IsLetter));

    /// <summary>Windows built in code: a text field or a list says nothing by itself, so it needs a name or a label.</summary>
    [Fact]
    public void EveryField_BuiltInCode_HasAName()
    {
        var problems = new List<string>();
        foreach (var file in SourceTree.Files(SourceTree.App, "*.cs"))
        {
            var path = Path.GetRelativePath(SourceTree.App, file).Replace('\\', '/');
            var source = File.ReadAllText(file);
            foreach (Match field in Regex.Matches(source, @"\b(\w+)\s*(?:=|=>)\s*(?:new\s+(?:TextBox|PasswordBox|ComboBox|ListBox|ListView|Slider)\b|(?:Tb|Input|Box|Field)\()|\b(?:TextBox|PasswordBox|ComboBox|ListBox|ListView|Slider)\s+(\w+)\s*=\s*new\b"))
            {
                var name = field.Groups[1].Success ? field.Groups[1].Value : field.Groups[2].Value;
                if (!Regex.IsMatch(source, $@"AutomationProperties\.Set(Name|LabeledBy)\(\s*{name}\b")
                    // several at once, in a loop over (field, key) pairs
                    && !(source.Contains("AutomationProperties.SetName(field,") && source.Contains($"({name}, \"")))
                    if (!NamedElsewhere.Contains($"{path}: {name}"))
                        problems.Add($"{path}: {name}");
            }
        }
        Assert.True(problems.Count == 0, "Fields without a name (AutomationProperties.SetName):\n" + string.Join("\n", problems.Distinct()));
    }

    private static readonly string[] NamedElsewhere =
    {
        "Views/Launch/LaunchEditDialog.cs: box",       // returned by a helper, named by its caller
        "Views/Ftp/FtpUserDialog.cs: box",             // returned by Tb(), named by its callers
        "Views/Tools/PetExchangeDialog.cs: _fromPet",  // StyleCombo names it
    };
}
