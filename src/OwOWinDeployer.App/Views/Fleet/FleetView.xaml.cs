using System.ComponentModel;
using System.Runtime.InteropServices;
using System.Windows;
using System.Windows.Automation.Peers;
using System.Windows.Controls;
using System.Windows.Controls.Primitives;
using System.Windows.Input;
using System.Windows.Interop;
using System.Windows.Media;
using System.Windows.Media.Animation;
using System.Windows.Threading;

namespace OwOWinDeployer.App.Views.Fleet;

public partial class FleetView : UserControl
{
    /// <summary>Runs while the list is open and looks where the mouse is; two misses in a row close it.</summary>
    private readonly DispatcherTimer _closeList = new() { Interval = TimeSpan.FromMilliseconds(130) };
    private readonly TranslateTransform _drop = new();
    private Window? _window;
    private FleetViewModel? _model;
    private FleetPanel _shown;
    private IInputElement? _opener;

    public FleetView()
    {
        InitializeComponent();
        WireList();
        Sheet.RenderTransform = _drop;
        Shade.MouseLeftButtonDown += (_, _) => _model?.ClosePanelCommand.Execute(null);
        PreviewKeyDown += (_, e) =>
        {
            if (e.Key != Key.Escape || _model?.IsPanelOpen != true) return;
            _model.ClosePanelCommand.Execute(null);
            e.Handled = true;
        };
        // a popup is a window of its own: it would stay on top after switching away
        void Away(object? sender, EventArgs e) => ListPopup.IsOpen = false;
        Loaded += (_, _) =>
        {
            _model = DataContext as FleetViewModel;
            if (_model != null)
            {
                _model.PropertyChanged += OnModelChanged;
                _model.FocusInstallRootRequested += OnFocusInstallRoot;
                _model.Refresh();
            }
            _window = Window.GetWindow(this);
            if (_window != null) _window.Deactivated += Away;
        };
        Unloaded += (_, _) =>
        {
            ListPopup.IsOpen = false;
            if (_model != null)
            {
                _model.PropertyChanged -= OnModelChanged;
                _model.FocusInstallRootRequested -= OnFocusInstallRoot;
            }
            if (_window != null) _window.Deactivated -= Away;
        };
    }

    private void OnFocusInstallRoot()
    {
        Dispatcher.BeginInvoke(DispatcherPriority.Input, () =>
        {
            InstallRootBox.Focus();
            InstallRootBox.SelectAll();
            UIElementAutomationPeer.CreatePeerForElement(LocationErrorText)?.RaiseAutomationEvent(AutomationEvents.LiveRegionChanged);
        });
    }

    /// <summary>A panel takes the focus when it opens and hands it back when it closes.</summary>
    private void OnModelChanged(object? sender, PropertyChangedEventArgs e)
    {
        if (_model == null || _model.Panel == _shown) return;
        var opened = _shown == FleetPanel.None;
        _shown = _model.Panel;
        ListPopup.IsOpen = false;
        if (_shown == FleetPanel.None)
        {
            Dispatcher.BeginInvoke(DispatcherPriority.Loaded, () => _opener?.Focus());
            return;
        }
        if (opened) _opener = Keyboard.FocusedElement;
        Dispatcher.BeginInvoke(DispatcherPriority.Loaded, () => (_shown == FleetPanel.Pair ? (UIElement)CodeInput : SheetClose).Focus());
        if (!opened || !SystemParameters.ClientAreaAnimation) return;
        _drop.BeginAnimation(TranslateTransform.YProperty, new DoubleAnimation(-28, 0, TimeSpan.FromMilliseconds(200))
        {
            EasingFunction = new CubicEase { EasingMode = EasingMode.EaseOut },
            FillBehavior = FillBehavior.Stop,   // text on a layer that is still animated stays blurred
        });
    }

    /// <summary>Above the button, or below it where there is no room. The transparent margin the Clear look keeps for the
    /// shadow is not part of the size given here, but it must not lie on the button either: it takes the mouse away from
    /// it, the list closes, the button gets the mouse back and the list opens again, without end.</summary>
    private CustomPopupPlacement[] PlaceList(Size list, Size button, Point offset)
    {
        var margin = ((FrameworkElement)ListPopup.Child).Margin;
        var dpi = VisualTreeHelper.GetDpi(this);   // sizes and points here are device pixels
        double left = -margin.Left * dpi.DpiScaleX, whole = list.Height + (margin.Top + margin.Bottom) * dpi.DpiScaleY;
        return [new(new Point(left, -whole), PopupPrimaryAxis.Horizontal), new(new Point(left, button.Height), PopupPrimaryAxis.Horizontal)];
    }

    private void WireList()
    {
        ListPopup.CustomPopupPlacementCallback = PlaceList;
        var away = 0;
        _closeList.Tick += (_, _) =>
        {
            // Looked up, not taken from enter and leave: the way from the button to the list crosses the shadow.
            away = IsMouseAtList() ? 0 : away + 1;
            if (away >= 2) ListPopup.IsOpen = false;
        };
        ListButton.MouseEnter += (_, _) =>
        {
            if (_model is not { HasSelection: true, IsPanelOpen: false } || ListPopup.IsOpen) return;
            _model.OpenList();
            away = 0;
            ListPopup.IsOpen = true;
            _closeList.Start();
        };
        ListPopup.Closed += (_, _) =>
        {
            _closeList.Stop();
            // the software panel uses the same list: don't stop its version lookups
            if (_model?.IsSoftwarePanel != true) _model?.CloseList();
        };
    }

    /// <summary>On the button, on the list, or on the shadow between them.</summary>
    private bool IsMouseAtList()
    {
        if (PresentationSource.FromVisual(ListPopup.Child) is not HwndSource list || PresentationSource.FromVisual(ListButton) == null
            || UserPresence.Pointer is not { } at || !GetWindowRect(list.Handle, out var r)) return false;
        return new Rect(ListButton.PointToScreen(new Point()), ListButton.PointToScreen(new Point(ListButton.ActualWidth, ListButton.ActualHeight))).Contains(at)
               || new Rect(new Point(r.Left, r.Top), new Point(r.Right, r.Bottom)).Contains(at);
    }

    [StructLayout(LayoutKind.Sequential)] private struct NativeRect { public int Left, Top, Right, Bottom; }
    [DllImport("user32.dll")] private static extern bool GetWindowRect(IntPtr window, out NativeRect rect);
}
