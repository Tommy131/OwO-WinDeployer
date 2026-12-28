using System.Windows;
using System.Windows.Controls;
using System.Windows.Input;
using OwOWinDeployer.App.Services.Link.Input;
using OwOWinDeployer.App.ViewModels.Link;

namespace OwOWinDeployer.App.Views.Link;

public partial class InputShareView : UserControl
{
    private InputShareViewModel? Model => DataContext as InputShareViewModel;

    public InputShareView() => InitializeComponent();

    private void Record(object sender, RoutedEventArgs e)
    {
        if (Model is { } model) model.Recording = !model.Recording;
    }

    private void StopRecording(object sender, KeyboardFocusChangedEventArgs e)
    {
        if (Model is { } model) model.Recording = false;
    }

    private void RecordKey(object sender, KeyEventArgs e)
    {
        if (Model is not { Recording: true } model) return;
        e.Handled = true;
        var key = e.Key == Key.System ? e.SystemKey : e.Key;
        if (key == Key.Escape) { model.Recording = false; return; }
        var modifiers = Keyboard.Modifiers;
        if (Keyboard.IsKeyDown(Key.RightAlt) && modifiers.HasFlag(ModifierKeys.Control)) return;
        var mask = (modifiers.HasFlag(ModifierKeys.Control) ? 1 : 0) | (modifiers.HasFlag(ModifierKeys.Alt) ? 2 : 0)
            | (modifiers.HasFlag(ModifierKeys.Shift) ? 4 : 0) | (modifiers.HasFlag(ModifierKeys.Windows) ? 8 : 0);
        var vk = KeyInterop.VirtualKeyFromKey(key);
        if (vk is >= 0x10 and <= 0x12 or 0x5B or 0x5C or >= 0xA0 and <= 0xA5 || vk == 0x4C && (mask & 8) != 0) return;
        var scan = WindowsInput.ScanOf(vk);
        model.SaveShortcut(new(scan, mask));
    }
}
