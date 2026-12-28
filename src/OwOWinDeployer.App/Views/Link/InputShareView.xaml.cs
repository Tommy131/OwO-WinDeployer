using System.Windows;
using System.Windows.Controls;
using System.Windows.Input;
using OwOWinDeployer.App.Services.Link.Input;
using OwOWinDeployer.App.ViewModels.Link;

namespace OwOWinDeployer.App.Views.Link;

public partial class InputShareView : UserControl
{
    private const string PeerFormat = "OwOWinDeployer.InputPeer";
    private Point? _drag;
    private InputShareViewModel? Model => DataContext as InputShareViewModel;

    public InputShareView() => InitializeComponent();

    private void StartDrag(object sender, MouseButtonEventArgs e) => _drag = e.GetPosition(Picture);

    private void DragPeer(object sender, MouseEventArgs e)
    {
        if (e.LeftButton != MouseButtonState.Pressed) { _drag = null; return; }
        if (_drag is not { } start || Model?.HasPeer != true) return;
        var delta = e.GetPosition(Picture) - start;
        if (Math.Abs(delta.X) < SystemParameters.MinimumHorizontalDragDistance
            && Math.Abs(delta.Y) < SystemParameters.MinimumVerticalDragDistance) return;
        _drag = null;
        DragDrop.DoDragDrop((DependencyObject)sender, new DataObject(PeerFormat, true), DragDropEffects.Move);
    }

    private void PreviewArrangement(object sender, DragEventArgs e)
    {
        e.Effects = e.Data.GetDataPresent(PeerFormat, false) ? DragDropEffects.Move : DragDropEffects.None;
        e.Handled = true;
    }

    private void ArrangePeer(object sender, DragEventArgs e)
    {
        if (!e.Data.GetDataPresent(PeerFormat, false)) return;
        var point = e.GetPosition(Picture);
        var x = point.X / Picture.ActualWidth - .5;
        var y = point.Y / Picture.ActualHeight - .5;
        if (Math.Max(Math.Abs(x), Math.Abs(y)) > 1d / 6)
            Model?.Move(Direction(x, y));
        e.Handled = true;
    }

    internal static InputEdge Direction(double x, double y) => Math.Abs(x) >= Math.Abs(y)
        ? x < 0 ? InputEdge.Left : InputEdge.Right
        : y < 0 ? InputEdge.Top : InputEdge.Bottom;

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
