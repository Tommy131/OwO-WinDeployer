using System.Windows;
using System.Windows.Controls;
using System.Windows.Input;
using System.Windows.Threading;

namespace OwOWinDeployer.App.Views.Fleet;

public partial class FleetView : UserControl
{
    /// <summary>Below this the two panes don't both fit.</summary>
    private const double StackBelow = 720;

    /// <summary>Long enough to move the mouse from the short list into the popup.</summary>
    private readonly DispatcherTimer _closeList = new() { Interval = TimeSpan.FromMilliseconds(250) };
    private Window? _window;
    /// <summary>Reached with the keyboard: stays open until the focus moves on.</summary>
    private bool _byKeyboard;

    public FleetView()
    {
        InitializeComponent();
        WireList();
        Loaded += (_, _) => (DataContext as FleetViewModel)?.Refresh();
        SizeChanged += (_, e) => Arrange(e.NewSize.Width - 48);   // the page's own margins
    }

    private void WireList()
    {
        _closeList.Tick += (_, _) =>
        {
            _closeList.Stop();
            var popup = (FrameworkElement)ListPopup.Child;
            if (!ListButton.IsMouseOver && !popup.IsMouseOver && !_byKeyboard) ListPopup.IsOpen = false;
        };
        void Open() { _closeList.Stop(); if (!ListButton.IsEnabled || ListPopup.IsOpen) return; (DataContext as FleetViewModel)?.OpenList(); ListPopup.IsOpen = true; }
        ListPopup.Closed += (_, _) => (DataContext as FleetViewModel)?.CloseList();
        void CloseSoon() { _closeList.Stop(); _closeList.Start(); }
        ListButton.MouseEnter += (_, _) => Open();
        ListButton.GotKeyboardFocus += (_, _) => { _byKeyboard = InputManager.Current.MostRecentInputDevice is KeyboardDevice; if (_byKeyboard) Open(); };
        ListButton.Click += (_, _) => Open();
        ListButton.MouseLeave += (_, _) => CloseSoon();
        ListButton.LostKeyboardFocus += (_, _) => { _byKeyboard = false; CloseSoon(); };
        ((FrameworkElement)ListPopup.Child).MouseEnter += (_, _) => _closeList.Stop();
        ((FrameworkElement)ListPopup.Child).MouseLeave += (_, _) => CloseSoon();
        ListButton.PreviewKeyDown += (_, e) => { if (e.Key == Key.Escape) { ListPopup.IsOpen = false; e.Handled = true; } };
        // a popup is a window of its own: it would stay on top after switching away
        void Away(object? sender, EventArgs e) => ListPopup.IsOpen = false;
        Loaded += (_, _) => { _window = Window.GetWindow(this); if (_window != null) _window.Deactivated += Away; };
        Unloaded += (_, _) => { ListPopup.IsOpen = false; if (_window != null) _window.Deactivated -= Away; };
    }

    private void Arrange(double width)
    {
        var stacked = width < StackBelow;
        SideColumn.Width = new GridLength(stacked ? 0 : 320);
        Grid.SetColumn(SidePane, stacked ? 0 : 1);
        Grid.SetRow(SidePane, stacked ? 1 : 0);
        Grid.SetColumnSpan(SidePane, stacked ? 2 : 1);
        Grid.SetColumnSpan(ListPane, stacked ? 2 : 1);
        SidePane.Margin = stacked ? new Thickness(0, 12, 0, 0) : new Thickness(12, 0, 0, 0);
    }
}
