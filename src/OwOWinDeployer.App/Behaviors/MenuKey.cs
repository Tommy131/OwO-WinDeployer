using System.Windows;
using System.Windows.Automation;
using System.Windows.Automation.Peers;
using System.Windows.Automation.Provider;
using System.Windows.Controls;
using System.Windows.Input;

namespace OwOWinDeployer.App.Behaviors;

/// <summary>A letter for a context menu item: <c>b:MenuKey.Letter="R"</c> runs the item when R is pressed while its
/// menu is open. The menu template shows the letter, followed by InputGestureText when the item has a direct shortcut
/// outside the menu. Not WPF's access keys: those are marked in the text, which differs per language.</summary>
public static class MenuKey
{
    // The accelerator, not the access key: WPF's automation peers never report AutomationProperties.AccessKey.
    public static readonly DependencyProperty LetterProperty = DependencyProperty.RegisterAttached("Letter", typeof(string), typeof(MenuKey),
        new PropertyMetadata(null, (d, e) => AutomationProperties.SetAcceleratorKey(d, e.NewValue as string ?? "")));

    public static void SetLetter(DependencyObject o, string? value) => o.SetValue(LetterProperty, value);
    public static string? GetLetter(DependencyObject o) => (string?)o.GetValue(LetterProperty);

    static MenuKey() => EventManager.RegisterClassHandler(typeof(ContextMenu), UIElement.PreviewKeyDownEvent, new KeyEventHandler(OnKey));

    private static void OnKey(object sender, KeyEventArgs e)
    {
        if (Pressed(e.Key, e.ImeProcessedKey, Keyboard.Modifiers) is not { } letter) return;
        // In an open submenu the letter belongs to that level, not to the menu around it.
        var level = e.OriginalSource is MenuItem at ? ItemsControl.ItemsControlFromItemContainer(at) ?? (ItemsControl)sender : (ItemsControl)sender;
        e.Handled = Press(level, letter);
    }

    /// <summary>The letter of a key press without modifiers; an input method that is on hides it behind ImeProcessed.</summary>
    internal static char? Pressed(Key key, Key imeKey, ModifierKeys modifiers)
    {
        if (key == Key.ImeProcessed) key = imeKey;
        return modifiers == ModifierKeys.None && key is >= Key.A and <= Key.Z ? (char)('A' + (key - Key.A)) : null;
    }

    /// <summary>Runs the item with this letter. False when the menu has none; a hidden or disabled one stays untouched.</summary>
    internal static bool Press(ItemsControl menu, char letter)
    {
        var items = menu.Items.OfType<MenuItem>().Where(i => string.Equals(GetLetter(i), letter.ToString(), StringComparison.OrdinalIgnoreCase)).ToList();
        if (items.Find(i => i is { Visibility: Visibility.Visible, IsEnabled: true }) is { } item)
        {
            if (item.HasItems) { item.IsSubmenuOpen = true; item.Focus(); }
            else ((IInvokeProvider)new MenuItemAutomationPeer(item)).Invoke();   // as a click: closes the menu, runs the command
        }
        return items.Count > 0;
    }
}
