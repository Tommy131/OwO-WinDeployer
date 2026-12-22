using System.Windows;
using System.Windows.Controls;
using System.Windows.Input;
using System.Windows.Threading;

namespace OwOWinDeployer.App.Views.Shell;

/// <summary>The search overlay. Focus stays in the text box while the arrow keys move the selection, and goes
/// back to where it was when the overlay closes.</summary>
public partial class GlobalSearchView : UserControl
{
    private IInputElement? _returnTo;

    public GlobalSearchView()
    {
        InitializeComponent();
        IsVisibleChanged += OnVisibleChanged;
        PreviewKeyDown += OnKey;
        Scrim.MouseLeftButtonDown += (_, _) => Vm?.CloseCommand.Execute(null);
        List.PreviewMouseLeftButtonUp += OnListClick;
        List.SelectionChanged += (_, _) => { if (List.SelectedItem != null) List.ScrollIntoView(List.SelectedItem); };
    }

    private GlobalSearchViewModel? Vm => DataContext as GlobalSearchViewModel;

    private void OnVisibleChanged(object sender, DependencyPropertyChangedEventArgs e)
    {
        if (e.NewValue is true)
        {
            _returnTo = Keyboard.FocusedElement;
            Dispatcher.BeginInvoke(DispatcherPriority.Input, () => Box.Focus());
        }
        else
        {
            // The page the element belonged to may have been left by running a result.
            if (_returnTo is UIElement { IsVisible: true } element) element.Focus();
            _returnTo = null;
        }
    }

    private void OnKey(object sender, KeyEventArgs e)
    {
        if (Vm is not { } vm || e.Key == Key.ImeProcessed) return;
        switch (e.Key)
        {
            case Key.Down: vm.Move(1); break;
            case Key.Up: vm.Move(-1); break;
            case Key.Enter: vm.RunCommand.Execute(null); break;
            case Key.Escape: vm.CloseCommand.Execute(null); break;
            default: return;
        }
        e.Handled = true;
    }

    private void OnListClick(object sender, MouseButtonEventArgs e)
    {
        if (ItemsControl.ContainerFromElement(List, (DependencyObject)e.OriginalSource) is ListBoxItem { DataContext: SearchEntry entry })
            Vm?.RunCommand.Execute(entry);
    }
}
