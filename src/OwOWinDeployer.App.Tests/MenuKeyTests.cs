using System.Runtime.CompilerServices;
using System.Windows;
using System.Windows.Automation.Peers;
using System.Windows.Controls;
using System.Windows.Input;
using System.Windows.Media;
using System.Windows.Threading;
using System.Xml.Linq;
using OwOWinDeployer.App.Behaviors;
using Xunit;

namespace OwOWinDeployer.App.Tests;

public class MenuKeyTests
{
    private static readonly string AppDir = Path.GetFullPath(Path.Combine(Path.GetDirectoryName(Here())!, "..", "OwOWinDeployer.App"));
    private static string Here([CallerFilePath] string path = "") => path;

    [Theory]
    [InlineData(Key.R, Key.None, ModifierKeys.None, 'R')]
    [InlineData(Key.ImeProcessed, Key.E, ModifierKeys.None, 'E')]   // a Chinese input method is on
    [InlineData(Key.D, Key.None, ModifierKeys.Control, null)]
    [InlineData(Key.T, Key.None, ModifierKeys.Shift, null)]
    [InlineData(Key.Enter, Key.None, ModifierKeys.None, null)]
    [InlineData(Key.ImeProcessed, Key.Space, ModifierKeys.None, null)]
    public void APlainLetter_IsRead(Key key, Key ime, ModifierKeys modifiers, char? expected)
        => Assert.Equal(expected, MenuKey.Pressed(key, ime, modifiers));

    [Fact]
    public void ALetter_RunsItsItem_UnlessItIsDisabledOrHidden() => Sta.Run(() =>
    {
        var runs = new List<string>();
        var menu = new ContextMenu();
        MenuItem Add(string letter, bool can = true)
        {
            var item = new MenuItem { Command = new ViewModels.RelayCommand(_ => runs.Add(letter), _ => can) };
            MenuKey.SetLetter(item, letter);
            menu.Items.Add(item);
            return item;
        }
        Add("R");
        Add("D", can: false);
        Add("E").Visibility = Visibility.Collapsed;

        Assert.True(MenuKey.Press(menu, 'R'));
        Assert.True(MenuKey.Press(menu, 'D'));
        Assert.True(MenuKey.Press(menu, 'E'));
        Assert.False(MenuKey.Press(menu, 'Q'));
        Dispatcher.CurrentDispatcher.Invoke(() => { }, DispatcherPriority.Background);   // a click runs its command later
        Assert.Equal(["R"], runs);
    });

    [Fact]
    public void TheKey_PressedOnAnOpenMenu_IsTaken() => Sta.Run(() =>
    {
        var runs = 0;
        var item = new MenuItem { Command = new ViewModels.RelayCommand(_ => runs++) };
        MenuKey.SetLetter(item, "R");
        var menu = new ContextMenu();
        menu.Items.Add(item);
        var press = new KeyEventArgs(Keyboard.PrimaryDevice, new NoWindow(), 0, Key.R) { RoutedEvent = UIElement.PreviewKeyDownEvent };
        menu.RaiseEvent(press);
        Dispatcher.CurrentDispatcher.Invoke(() => { }, DispatcherPriority.Background);
        Assert.True(press.Handled);
        Assert.Equal(1, runs);
    });

    private sealed class NoWindow : PresentationSource
    {
        public override Visual RootVisual { get; set; } = null!;
        public override bool IsDisposed => false;
        protected override CompositionTarget GetCompositionTargetCore() => null!;
    }

    [Fact]
    public void TheLetter_IsToldToScreenReaders() => Sta.Run(() =>
    {
        var item = new MenuItem();
        MenuKey.SetLetter(item, "R");
        Assert.Equal("R", new MenuItemAutomationPeer(item).GetAcceleratorKey());
    });

    [Fact]
    public void EveryMenu_UsesEachLetterOnce()
    {
        var menus = 0;
        foreach (var file in SourceTree.Files(AppDir, "*.xaml"))
            foreach (var menu in XDocument.Load(file).Descendants())
            {
                var letters = menu.Elements().Where(e => e.Name.LocalName == "MenuItem")
                    .Select(e => e.Attributes().FirstOrDefault(a => a.Name.LocalName == "MenuKey.Letter")?.Value).OfType<string>().ToList();
                if (letters.Count == 0) continue;
                menus++;
                Assert.All(letters, l => Assert.Matches("^[A-Z]$", l));
                Assert.True(letters.Distinct().Count() == letters.Count, $"{Path.GetFileName(file)}: {string.Join(' ', letters)}");
            }
        Assert.True(menus >= 3);
    }

    /// <summary>The list's menu: the agreed letters, direct keys only where the list handles them, Explorer on this computer only.</summary>
    [Fact]
    public void TheFileMenu_HasTheAgreedLetters()
    {
        var xaml = XDocument.Load(Path.Combine(AppDir, "Views", "Ftp", "FtpPaneView.xaml"));
        var items = xaml.Descendants().Where(e => e.Name.LocalName == "MenuItem").ToList();
        static string? Of(XElement e, string name) => e.Attributes().FirstOrDefault(a => a.Name.LocalName == name)?.Value;
        Assert.Equal(["O", "E", "S", "T", "N", "R", "D"], items.Select(i => Of(i, "MenuKey.Letter")!));
        Assert.Equal(["{DynamicResource S.common.key.enter}", null, null, null, null, "F2", "{DynamicResource S.common.key.delete}"],
            items.Select(i => Of(i, "InputGestureText")));
        var keys = File.ReadAllText(Path.Combine(AppDir, "Views", "Ftp", "FtpPaneView.xaml.cs"));
        foreach (var key in new[] { "Enter", "F2", "Delete" }) Assert.Contains($"case Key.{key} when !control", keys);
        Assert.Contains("PlacementTarget.DataContext.IsLocal", Of(items[1], "Visibility"));
    }
}
