using System.Windows;
using System.Windows.Automation;
using System.Windows.Automation.Peers;
using System.Windows.Controls;
using System.Windows.Documents;
using System.Windows.Input;
using System.Windows.Media;
using System.Windows.Media.Animation;
using System.Windows.Threading;

namespace OwOWinDeployer.App.Views.Common;

/// <summary>Draws the messages of <see cref="Bubble"/> over the content of a window, at the top right.</summary>
internal sealed class BubbleLayer : Adorner
{
    private static readonly DependencyProperty LayerProperty = DependencyProperty.RegisterAttached("Layer", typeof(BubbleLayer), typeof(BubbleLayer));
    private static readonly TimeSpan Step = TimeSpan.FromMilliseconds(250);

    private readonly BubbleList _list = new();
    private readonly Dictionary<BubbleItem, FrameworkElement> _cards = new();
    private readonly StackPanel _stack = new() { HorizontalAlignment = HorizontalAlignment.Right, VerticalAlignment = VerticalAlignment.Top };
    private readonly DispatcherTimer _timer;
    private readonly Window _window;

    /// <summary>The messages of a window, or null while it has no content yet.</summary>
    public static BubbleLayer? Of(Window window)
    {
        if (window.GetValue(LayerProperty) is BubbleLayer known) return known;
        if (window.Content is not UIElement content || AdornerLayer.GetAdornerLayer(content) is not { } host) return null;
        var layer = new BubbleLayer(content, window);
        host.Add(layer);
        window.SetValue(LayerProperty, layer);
        return layer;
    }

    private BubbleLayer(UIElement content, Window window) : base(content)
    {
        _window = window;
        AddVisualChild(_stack);
        AddLogicalChild(_stack);
        KeyboardNavigation.SetTabNavigation(_stack, KeyboardNavigationMode.Continue);
        _timer = new DispatcherTimer(Step, DispatcherPriority.Background, (_, _) => Pass(), Dispatcher) { IsEnabled = false };
        window.Closed += (_, _) => _timer.Stop();
    }

    public void Add(BubbleItem item)
    {
        _list.Add(item);
        Sync();
        if (_cards.TryGetValue(item, out var card))
            UIElementAutomationPeer.CreatePeerForElement(card)?.RaiseAutomationEvent(AutomationEvents.LiveRegionChanged);
        _timer.Start();
    }

    private void Pass()
    {
        // Nobody can read it while the window is in the tray.
        if (!_window.IsVisible || _window.WindowState == WindowState.Minimized) return;
        if (_list.Pass(Step, _stack.IsMouseOver || _stack.IsKeyboardFocusWithin)) Sync();
        if (_list.Items.All(i => i.Failed)) _timer.Stop();
    }

    private void Close(BubbleItem item) { _list.Remove(item); Sync(); }

    private void Sync()
    {
        foreach (var gone in _cards.Keys.Except(_list.Items).ToList())
        {
            _stack.Children.Remove(_cards[gone]);
            _cards.Remove(gone);
        }
        foreach (var item in _list.Items.Where(i => !_cards.ContainsKey(i)))
        {
            var card = Card(item);
            _cards.Add(item, card);
            _stack.Children.Insert(0, card);
            if (!SystemParameters.ClientAreaAnimation) continue;
            card.BeginAnimation(OpacityProperty, new DoubleAnimation(0, 1, TimeSpan.FromSeconds(0.18)));
            var move = new TranslateTransform();
            card.RenderTransform = move;
            move.BeginAnimation(TranslateTransform.YProperty, new DoubleAnimation(-8, 0, TimeSpan.FromSeconds(0.18)));
        }
    }

    private FrameworkElement Card(BubbleItem item)
    {
        var mark = new TextBlock { Text = item.Failed ? "\uE783" : "\uE73E", FontSize = 14, Margin = new Thickness(0, 0, 10, 0), VerticalAlignment = VerticalAlignment.Center };
        mark.SetResourceReference(TextBlock.FontFamilyProperty, "IconFont");
        mark.SetResourceReference(TextBlock.ForegroundProperty, item.Failed ? "FailFg" : "OkFg");
        var text = new TextBlock { Text = item.Text, FontSize = 13, TextWrapping = TextWrapping.Wrap, VerticalAlignment = VerticalAlignment.Center, MaxHeight = 160, TextTrimming = TextTrimming.CharacterEllipsis };
        text.SetResourceReference(TextBlock.ForegroundProperty, "TextPrimary");
        var close = Button("MiniButton", "S.common.close");
        close.Content = new TextBlock { Text = "\uE711", FontSize = 10 };
        ((TextBlock)close.Content).SetResourceReference(TextBlock.FontFamilyProperty, "IconFont");
        close.SetResourceReference(ToolTipProperty, "S.common.close");
        close.Width = close.Height = 28;
        close.Padding = new Thickness(0);
        close.Click += (_, _) => Close(item);

        var row = new DockPanel();
        DockPanel.SetDock(mark, Dock.Left);
        DockPanel.SetDock(close, Dock.Right);
        row.Children.Add(mark);
        row.Children.Add(close);
        if (item is { ActionText: { } words, Run: { } run })
        {
            var act = Button("MiniButton", null);
            act.Content = words;
            AutomationProperties.SetName(act, words);
            act.Click += (_, _) => { Close(item); run(); };
            DockPanel.SetDock(act, Dock.Right);
            row.Children.Add(act);
        }
        row.Children.Add(text);

        var card = new Border { Child = row, Padding = new Thickness(14, 10, 10, 10), MinWidth = 220, MaxWidth = 380, HorizontalAlignment = HorizontalAlignment.Right };
        card.SetResourceReference(StyleProperty, "PopupCard");
        card.Margin = new Thickness(0, 0, 0, 8);
        AutomationProperties.SetName(card, item.Text);
        AutomationProperties.SetLiveSetting(card, item.Failed ? AutomationLiveSetting.Assertive : AutomationLiveSetting.Polite);
        return card;
    }

    private static Button Button(string style, string? name)
    {
        var button = new Button { Margin = new Thickness(8, 0, 0, 0), VerticalAlignment = VerticalAlignment.Center };
        button.SetResourceReference(StyleProperty, style);
        if (name != null) button.SetResourceReference(AutomationProperties.NameProperty, name);
        return button;
    }

    // ── layout: clear of the bar with the caption buttons ──
    private Thickness Gap => new(16, _window == Application.Current?.MainWindow && TryFindResource("Shell.BarHeight") is double bar ? bar + 8 : 12, 16, 0);

    protected override int VisualChildrenCount => 1;
    protected override Visual GetVisualChild(int index) => _stack;

    protected override Size MeasureOverride(Size constraint)
    {
        var size = AdornedElement.RenderSize;
        _stack.Measure(new Size(Math.Max(0, size.Width - Gap.Left - Gap.Right), Math.Max(0, size.Height - Gap.Top)));
        return size;
    }

    protected override Size ArrangeOverride(Size finalSize)
    {
        var width = Math.Min(_stack.DesiredSize.Width, finalSize.Width);
        _stack.Arrange(new Rect(Math.Max(0, finalSize.Width - width - Gap.Right), Gap.Top, width, _stack.DesiredSize.Height));
        return finalSize;
    }
}
