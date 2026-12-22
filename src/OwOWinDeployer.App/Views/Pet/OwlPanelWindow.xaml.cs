using System.Windows;
using System.Windows.Controls;
using System.Windows.Input;

namespace OwOWinDeployer.App.Views.Pet;

/// <summary>The panel of the owl. It opens next to the pointer and closes as soon as something else is clicked.</summary>
public partial class OwlPanelWindow : Window
{
    private readonly OwlPanelViewModel _vm;
    private bool _closing;

    /// <param name="pointer">In screen pixels.</param>
    /// <param name="ground">The usable part of that monitor, in screen pixels.</param>
    public OwlPanelWindow(OwlPanelViewModel vm, Point pointer, Rect ground, double dpi)
    {
        InitializeComponent();
        DataContext = _vm = vm;
        vm.Closed += Finish;
        Loaded += (_, _) => { Activate(); Box.Focus(); };
        Deactivated += (_, _) => Finish();
        PreviewKeyDown += OnKey;
        List.PreviewMouseLeftButtonUp += (_, e) =>
        {
            if (ItemsControl.ContainerFromElement(List, (DependencyObject)e.OriginalSource) is ListBoxItem { DataContext: SearchEntry entry }) vm.Search.RunCommand.Execute(entry);
        };
        List.SelectionChanged += (_, _) => { if (List.SelectedItem != null) List.ScrollIntoView(List.SelectedItem); };
        // Grows upwards from the pointer: the owl usually sits at the bottom of the screen.
        SizeChanged += (_, _) => Place(pointer, ground, dpi);
    }

    private void Place(Point pointer, Rect ground, double dpi)
    {
        var (width, height) = (ActualWidth * dpi, ActualHeight * dpi);
        var left = Math.Clamp(pointer.X - width / 2, ground.Left + 8, Math.Max(ground.Left + 8, ground.Right - width - 8));
        var top = pointer.Y - height - 12 >= ground.Top + 8 ? pointer.Y - height - 12 : Math.Min(pointer.Y + 12, ground.Bottom - height - 8);
        (Left, Top) = (left / dpi, Math.Max(ground.Top + 8, top) / dpi);
    }

    private void OnKey(object sender, KeyEventArgs e)
    {
        if (e.Key == Key.ImeProcessed) return;
        switch (e.Key)
        {
            case Key.Escape: Finish(); break;
            case Key.Down when _vm.IsSearching: _vm.Search.Move(1); break;
            case Key.Up when _vm.IsSearching: _vm.Search.Move(-1); break;
            case Key.Enter when _vm.IsSearching: _vm.Search.RunCommand.Execute(null); break;
            default: return;
        }
        e.Handled = true;
    }

    /// <summary>Closing makes the window lose the focus, which would close it again.</summary>
    private void Finish()
    {
        if (_closing) return;
        _closing = true;
        Close();
    }
}
