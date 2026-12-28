using System.Windows;
using System.Windows.Controls;
using System.Windows.Controls.Primitives;
using System.Windows.Input;
using System.Windows.Media;
using System.Windows.Threading;
using OwOWinDeployer.Core.I18n;

namespace OwOWinDeployer.App.Views.Pet;

/// <summary>The panel of the pet. It opens next to the pointer and closes as soon as something else is clicked.</summary>
public partial class PetPanelWindow : Window
{
    private readonly PetPanelViewModel _vm;
    private bool _closing;

    /// <param name="pointer">In screen pixels.</param>
    /// <param name="ground">The usable part of that monitor, in screen pixels.</param>
    public PetPanelWindow(PetPanelViewModel vm, Point pointer, Rect ground, double dpi)
    {
        InitializeComponent();
        DataContext = _vm = vm;
        vm.Closed += Finish;
        if (vm.Care is { } care)
        {
            var wasHere = care.CanCare;
            care.HomeChanged += HomeChanged;
            care.BundleReplaced += Finish;
            care.SyncCopyChanged += vm.UpdateHome;
            Localizer.CultureChanged += CultureChanged;
            Closed += (_, _) =>
            {
                care.HomeChanged -= HomeChanged; care.BundleReplaced -= Finish; care.SyncCopyChanged -= vm.UpdateHome;
                Localizer.CultureChanged -= CultureChanged;
            };
            void HomeChanged() { if (wasHere != care.CanCare) Finish(); else vm.UpdateHome(); }
            void CultureChanged() => Dispatcher.BeginInvoke(vm.UpdateHome);
        }
        // Not earlier: while the window is being set up, WPF moves it back.
        Loaded += (_, _) => { Place(pointer, ground, dpi); Activate(); Box.Focus(); };
        Deactivated += (_, _) => Finish();
        // Also when something else closes it, such as Alt+F4: losing the focus then must not close it again.
        Closing += (_, _) => { _closing = true; PutBack(); };
        PreviewKeyDown += OnKey;
        List.PreviewMouseLeftButtonUp += (_, e) =>
        {
            // The button in the row makes it a shortcut instead.
            if (Inside<Button>(e.OriginalSource) == null && ItemsControl.ContainerFromElement(List, (DependencyObject)e.OriginalSource) is ListBoxItem { DataContext: PanelResult result }) vm.Search.RunCommand.Execute(result.Entry);
        };
        List.SelectionChanged += (_, _) => { if (List.SelectedItem != null) List.ScrollIntoView(List.SelectedItem); };
        _hold = new DispatcherTimer { Interval = TimeSpan.FromMilliseconds(450) };
        _hold.Tick += (_, _) => PickUp();
        Shortcuts.PreviewMouseLeftButtonDown += OnPress;
        Shortcuts.PreviewMouseMove += OnDrag;
        Shortcuts.PreviewMouseLeftButtonUp += OnRelease;
        Shortcuts.LostMouseCapture += (_, e) => { if (ReferenceEquals(e.OriginalSource, Shortcuts)) _dragged = null; };
        Treats.PreviewMouseLeftButtonDown += (_, e) => (_treat, _treatAt) = (Inside<Button>(e.OriginalSource) is { IsEnabled: true, DataContext: PanelTreat t } ? t : null, e.GetPosition(this));
        Treats.PreviewMouseMove += OnTreatMove;
        Treats.PreviewMouseLeftButtonUp += OnTreatRelease;
        Treats.LostMouseCapture += (_, e) => { if (ReferenceEquals(e.OriginalSource, Treats)) PutBack(); };
        Shortcuts.ContextMenuOpening += OnMenu;
        Shortcuts.AddHandler(Behaviors.TouchInput.LongPressEvent, new RoutedEventHandler((_, e) => e.Handled = ShowMenu(e.OriginalSource, PlacementMode.Bottom)));
        // Grows upwards from the pointer: the pet usually sits at the bottom of the screen.
        SizeChanged += (_, _) => { if (IsLoaded) Place(pointer, ground, dpi); };
    }

    private void Place(Point pointer, Rect ground, double dpi)
    {
        var (width, height) = (ActualWidth * dpi, ActualHeight * dpi);
        var left = Math.Clamp(pointer.X - width / 2, ground.Left + 8, Math.Max(ground.Left + 8, ground.Right - width - 8));
        var top = pointer.Y - height - 12 >= ground.Top + 8 ? pointer.Y - height - 12 : Math.Min(pointer.Y + 12, ground.Bottom - height - 8);
        DesktopWindow.Settle(this, new Point(left, Math.Max(ground.Top + 8, top)));
    }

    private void OnKey(object sender, KeyEventArgs e)
    {
        if (e.Key == Key.ImeProcessed) return;
        switch (e.Key)
        {
            case Key.Escape when _vm.IsEditing: _vm.IsEditing = false; break;
            case Key.Escape: Finish(); break;
            case Key.Enter when _vm.IsSearching && Keyboard.Modifiers == ModifierKeys.Control: if (_vm.Search.Selected is { } entry) _vm.TogglePin(entry); break;
            case Key.Down when _vm.IsSearching: _vm.Search.Move(1); break;
            case Key.Up when _vm.IsSearching: _vm.Search.Move(-1); break;
            case Key.Enter when _vm.IsSearching: _vm.Search.RunCommand.Execute(null); break;
            default: return;
        }
        e.Handled = true;
    }

    // ── carrying a treat to the pet ──────────────────────────────────────────
    private PanelTreat? _treat;
    private Point _treatAt;
    private PetTreatWindow? _carried;

    private void OnTreatMove(object sender, MouseEventArgs e)
    {
        if (_treat is not { } treat || e.LeftButton != MouseButtonState.Pressed) return;
        if (_carried == null)
        {
            var way = e.GetPosition(this) - _treatAt;
            if (Math.Abs(way.X) < SystemParameters.MinimumHorizontalDragDistance && Math.Abs(way.Y) < SystemParameters.MinimumVerticalDragDistance) return;
            _carried = new PetTreatWindow(treat.Snack);
            _carried.Show();
            Mouse.Capture(Treats);
            // Out of the way of the pet, but still there: it holds the mouse until the button is let go.
            Opacity = 0;
            _vm.Taker?.Offer(treat.Snack);
        }
        if (Services.Sys.UserPresence.Pointer is { } pointer) _carried.Follow(pointer);
    }

    private void OnTreatRelease(object sender, MouseButtonEventArgs e)
    {
        var (treat, carried) = (_treat, _carried);
        _treat = null;
        if (carried == null || treat == null) return;   // a click; the button takes care of it
        e.Handled = true;
        _carried = null;
        carried.Close();
        if (Services.Sys.UserPresence.Pointer is { } pointer) _vm.Taker?.ServeAt(treat.Snack, pointer); else _vm.Taker?.Offer(null);
        Mouse.Capture(null);
        Finish();
    }

    /// <summary>Interrupted on the way.</summary>
    private void PutBack()
    {
        _treat = null;
        if (_carried is not { } carried) return;
        _carried = null;
        carried.Close();
        _vm.Taker?.Offer(null);
        Finish();
    }

    // ── changing the shortcuts ───────────────────────────────────────────────
    private readonly DispatcherTimer _hold;
    private PanelTile? _pressed, _dragged;
    private Point _pressedAt;

    private void OnPress(object sender, MouseButtonEventArgs e)
    {
        // The cross is a button inside the button of the tile.
        if (Inside<Button>(e.OriginalSource) is not { } button || button.Name == "Cross" || button.DataContext is not PanelTile { IsOwn: true } tile) return;
        (_pressed, _pressedAt) = (tile, e.GetPosition(Shortcuts));
        if (!_vm.IsEditing) { _hold.Start(); return; }
        PickUp();
        e.Handled = true;
    }

    /// <summary>Held long enough, or pressed while editing: the tile now follows the pointer.</summary>
    private void PickUp()
    {
        _hold.Stop();
        if (_pressed == null) return;
        _vm.IsEditing = true;
        _dragged = _pressed;
        // Taking the mouse from the button also keeps it from running.
        Mouse.Capture(Shortcuts);
    }

    private void OnDrag(object sender, MouseEventArgs e)
    {
        var at = e.GetPosition(Shortcuts);
        if (_dragged is not { Key: { } key })
        {
            if ((at - _pressedAt).Length > 8) _hold.Stop();
            return;
        }
        var column = Math.Clamp((int)(at.X / (Shortcuts.ActualWidth / Columns)), 0, Columns - 1);
        var rows = (int)Math.Ceiling(_vm.Tiles.Count / (double)Columns);
        var row = Math.Clamp((int)(at.Y / (Shortcuts.ActualHeight / rows)), 0, rows - 1);
        _vm.Move(key, row * Columns + column);
    }

    private const int Columns = 4;

    private void OnRelease(object sender, MouseButtonEventArgs e)
    {
        _hold.Stop();
        _pressed = null;
        if (_dragged == null) return;
        _dragged = null;
        Shortcuts.ReleaseMouseCapture();
        e.Handled = true;
    }

    private void OnMenu(object sender, ContextMenuEventArgs e)
        => e.Handled = ShowMenu(e.OriginalSource, e.CursorLeft < 0 ? PlacementMode.Bottom : PlacementMode.MousePoint);

    private bool ShowMenu(object source, PlacementMode placement)
    {
        if (Inside<Button>(source) is not { DataContext: PanelTile { IsOwn: true } tile } button) return false;
        MenuItem Item(string key, RelayCommand command) => new() { Header = Localizer.T(key), Command = command, CommandParameter = tile, Style = (Style)FindResource("ThemedMenuItem") };
        var menu = new ContextMenu { Style = (Style)FindResource("ThemedContextMenu"), PlacementTarget = button, Placement = placement };
        menu.Items.Add(Item("panel.back", _vm.BackCommand));
        menu.Items.Add(Item("panel.forward", _vm.ForwardCommand));
        menu.Items.Add(new Separator { Style = (Style)FindResource("ThemedSeparator") });
        menu.Items.Add(Item("panel.remove", _vm.RemoveCommand));
        menu.IsOpen = true;
        return true;
    }

    private static T? Inside<T>(object element) where T : DependencyObject
    {
        for (var at = element as DependencyObject; at != null; at = at is Visual ? VisualTreeHelper.GetParent(at) : LogicalTreeHelper.GetParent(at))
            if (at is T found) return found;
        return null;
    }

    /// <summary>Closing makes the window lose the focus, which would close it again.</summary>
    private void Finish()
    {
        if (_closing) return;
        _closing = true;
        _hold.Stop();
        Close();
    }
}
