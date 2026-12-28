using System.Runtime.CompilerServices;
using System.Text.RegularExpressions;
using Xunit;

namespace OwOWinDeployer.App.Tests;

/// <summary>A view or page can lose its nav entry or DataTemplate and still compile, leaving the feature in the
/// product but impossible to open. These checks read the sources, so they need no running application.</summary>
public class PageReachabilityTests
{
    private static readonly string AppDir = Path.GetFullPath(Path.Combine(Path.GetDirectoryName(Here())!, "..", "OwOWinDeployer.App"));

    [Fact]
    public void EveryView_IsUsedSomewhere()
    {
        var sources = Directory.EnumerateFiles(AppDir, "*.*", SearchOption.AllDirectories)
            .Where(f => !Regex.IsMatch(f, @"[\\/](bin|obj)[\\/]") && (f.EndsWith(".xaml") || f.EndsWith(".cs")))
            .ToDictionary(f => f, File.ReadAllText);
        var views = sources.Keys.Where(f => f.EndsWith("View.xaml")).ToList();
        Assert.NotEmpty(views);

        var orphans = views.Where(v =>
        {
            var name = Path.GetFileNameWithoutExtension(v);
            var used = new Regex($@"(<\w+:|new |new \w+\.){name}\b");
            return !sources.Any(s => s.Key != v && s.Key != v + ".cs" && used.IsMatch(s.Value));
        }).Select(Path.GetFileName);
        Assert.Empty(orphans);
    }

    [Fact]
    public void EveryPageOfTheShell_HasNavEntryAndTemplate()
    {
        var shell = File.ReadAllText(Path.Combine(AppDir, "ViewModels", "MainViewModel.cs"));
        var app = File.ReadAllText(Path.Combine(AppDir, "App.xaml"));
        var pages = Regex.Matches(shell, @"public (\w+ViewModel) (\w+) \{ get; \} = new\(\);");
        Assert.NotEmpty(pages);

        foreach (var p in pages.Where(p => p.Groups[2].Value != "Profile"))   // the person in the side bar, no page
        {
            Assert.Matches($@"Items\.Add\(new\([^)]*, {p.Groups[2].Value}[,)]", shell);
            Assert.Matches($@"DataType=""\{{x:Type \w+:{p.Groups[1].Value}\}}""", app);
        }
    }

    /// <summary>A menu without the themed style is white in the dark theme, with nearly white text.</summary>
    [Fact]
    public void EveryContextMenu_FollowsTheTheme()
    {
        foreach (var file in Directory.EnumerateFiles(AppDir, "*.*", SearchOption.AllDirectories).Where(f => !Regex.IsMatch(f, @"[\\/](bin|obj)[\\/]") && (f.EndsWith(".xaml") || f.EndsWith(".cs"))))
        {
            var source = File.ReadAllText(file);
            foreach (Match menu in Regex.Matches(source, @"<ContextMenu\b[^>]*>|new ContextMenu\b.{0,160}|<MenuItem\s[^>]*>|new MenuItem\b.{0,200}", RegexOptions.Singleline))
                Assert.True(menu.Value.Contains("Themed"), $"{Path.GetFileName(file)}: {menu.Value}");
        }
    }

    [Fact]
    public void EveryNavEntry_HasAUniquePageKey()
    {
        var shell = File.ReadAllText(Path.Combine(AppDir, "ViewModels", "MainViewModel.cs"));
        var entries = Regex.Matches(shell, @"Items\.Add\(new\(.*\)\);").Select(m => Regex.Match(m.Value, @"pageKey: ""([^""]+)""").Groups[1].Value).ToList();
        Assert.DoesNotContain("", entries);
        Assert.Equal(entries.Count, entries.Distinct().Count());
    }

    private static string Here([CallerFilePath] string path = "") => path;
}
