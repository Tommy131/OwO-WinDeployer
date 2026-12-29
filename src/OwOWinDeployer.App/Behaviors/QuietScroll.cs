using System.Windows;
using System.Windows.Controls;
using System.Windows.Controls.Primitives;
using System.Windows.Input;
using System.Windows.Media.Animation;
using System.Windows.Threading;

namespace OwOWinDeployer.App.Behaviors;

/// <summary>Keeps a ScrollViewer's overlay vertical scrollbar transparent at rest, fades it in while the
/// pointer is inside <see cref="ScopeProperty"/> or while scrolling (including with keyboard focus), and
/// fades it back out about a second after activity stops. Jumps directly when Windows animations are off.</summary>
public static class QuietScroll
{
    private static readonly TimeSpan Hold = TimeSpan.FromSeconds(1);

    public static readonly DependencyProperty ScopeProperty = DependencyProperty.RegisterAttached(
        "Scope", typeof(FrameworkElement), typeof(QuietScroll), new PropertyMetadata(null, OnScopeChanged));

    private static readonly DependencyProperty StateProperty = DependencyProperty.RegisterAttached(
        "State", typeof(Controller), typeof(QuietScroll));

    public static void SetScope(DependencyObject d, FrameworkElement? value) => d.SetValue(ScopeProperty, value);
    public static FrameworkElement? GetScope(DependencyObject d) => (FrameworkElement?)d.GetValue(ScopeProperty);

    private static void OnScopeChanged(DependencyObject d, DependencyPropertyChangedEventArgs e)
    {
        if (d is not ScrollViewer viewer) return;
        if (viewer.GetValue(StateProperty) is Controller old)
        {
            old.Detach();
            viewer.ClearValue(StateProperty);
        }
        if (e.NewValue is FrameworkElement scope)
            viewer.SetValue(StateProperty, new Controller(viewer, scope));
    }

    private sealed class Controller
    {
        private readonly ScrollViewer _viewer;
        private readonly FrameworkElement _scope;
        private readonly DispatcherTimer _hide;
        private ScrollBar? _bar;
        private bool _shown;

        public Controller(ScrollViewer viewer, FrameworkElement scope)
        {
            _viewer = viewer;
            _scope = scope;
            _hide = new DispatcherTimer { Interval = Hold };
            _hide.Tick += OnHideTick;
            _scope.MouseEnter += OnEnter;
            _scope.MouseLeave += OnLeave;
            _viewer.ScrollChanged += OnScroll;
            _viewer.Loaded += OnLoaded;
            _viewer.Unloaded += OnUnloaded;
        }

        public void Detach()
        {
            _hide.Stop();
            _hide.Tick -= OnHideTick;
            _scope.MouseEnter -= OnEnter;
            _scope.MouseLeave -= OnLeave;
            _viewer.ScrollChanged -= OnScroll;
            _viewer.Loaded -= OnLoaded;
            _viewer.Unloaded -= OnUnloaded;
            if (_bar != null)
            {
                _bar.RemoveHandler(Mouse.LostMouseCaptureEvent, new MouseEventHandler(OnBarLostCapture));
                _bar = null;
            }
        }

        private ScrollBar? FindBar()
        {
            if (_bar != null) return _bar;
            if (_viewer.Template?.FindName("PART_VerticalScrollBar", _viewer) is not ScrollBar bar) return null;
            _bar = bar;
            // The Thumb captures the mouse during a drag, so listen to bubbled capture loss on the bar.
            _bar.AddHandler(Mouse.LostMouseCaptureEvent, new MouseEventHandler(OnBarLostCapture), handledEventsToo: true);
            return _bar;
        }

        private bool KeepOpen => _scope.IsMouseOver || (_bar != null && (_bar.IsMouseOver || _bar.IsMouseCaptureWithin));

        private void OnLoaded(object sender, RoutedEventArgs e)
        {
            if (FindBar() != null && KeepOpen) SetShown(true);
        }

        private void OnUnloaded(object sender, RoutedEventArgs e) => _hide.Stop();

        private void OnEnter(object sender, MouseEventArgs e)
        {
            _hide.Stop();
            SetShown(true);
        }

        private void OnLeave(object sender, MouseEventArgs e)
        {
            if (!KeepOpen) RestartHide();
        }

        private void OnBarLostCapture(object sender, MouseEventArgs e)
        {
            if (!KeepOpen) RestartHide();
        }

        private void OnScroll(object sender, ScrollChangedEventArgs e)
        {
            if (!ReferenceEquals(e.OriginalSource, _viewer)) return;
            // Ignore layout-only changes (e.g. startup or group expand) when the scroll offset did not move.
            if (Math.Abs(e.VerticalChange) < 0.01) return;
            SetShown(true);
            if (KeepOpen) _hide.Stop();
            else RestartHide();
        }

        private void OnHideTick(object? sender, EventArgs e)
        {
            _hide.Stop();
            if (!KeepOpen) SetShown(false);
        }

        private void RestartHide()
        {
            _hide.Stop();
            _hide.Start();
        }

        private void SetShown(bool show)
        {
            var bar = FindBar();
            if (bar == null || _shown == show) return;
            _shown = show;
            var target = show ? 1.0 : 0.0;
            if (!SystemParameters.ClientAreaAnimation)
            {
                bar.BeginAnimation(UIElement.OpacityProperty, null);
                bar.Opacity = target;
                return;
            }
            bar.BeginAnimation(UIElement.OpacityProperty, new DoubleAnimation(target, TimeSpan.FromMilliseconds(show ? 140 : 320))
            {
                EasingFunction = new CubicEase { EasingMode = show ? EasingMode.EaseOut : EasingMode.EaseIn },
            });
        }
    }
}
