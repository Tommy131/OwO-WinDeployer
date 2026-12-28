using System.ComponentModel;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Data;
using System.Windows.Input;
using System.Windows.Threading;

namespace OwOWinDeployer.App.Views.Shell;

public partial class SettingsView : UserControl
{
    private SettingsViewModel? _settings;
    private TextBox? _editor;
    private Window? _window;

    public SettingsView()
    {
        InitializeComponent();
        Loaded += OnLoaded;
        Unloaded += OnUnloaded;
        IsVisibleChanged += (_, _) => { if (!IsVisible) _settings?.FlushInput(); };
        AddHandler(TextBox.TextChangedEvent, new TextChangedEventHandler(OnTextChanged));
        PreviewKeyDown += (_, e) =>
        {
            if (e.Key != Key.Enter || e.OriginalSource is not TextBox { AcceptsReturn: false } box || EditorBinding(box) is not { } binding) return;
            binding.UpdateSource();
            e.Handled = true;
        };
    }

    private void OnLoaded(object sender, RoutedEventArgs e)
    {
        if (_settings != null || DataContext is not SettingsViewModel settings) return;
        _settings = settings;
        settings.PropertyChanged += OnChanged;
        settings.FlushEditors += FlushEditor;
        settings.CardRequested += RevealRequestedCard;
        _window = Window.GetWindow(this);
        if (_window != null) _window.Closing += OnWindowClosing;
        RevealRequestedCard();
    }

    private void OnUnloaded(object sender, RoutedEventArgs e)
    {
        if (_settings is not { } settings) return;
        settings.FlushInput();
        settings.PropertyChanged -= OnChanged;
        settings.FlushEditors -= FlushEditor;
        settings.CardRequested -= RevealRequestedCard;
        if (_window != null) _window.Closing -= OnWindowClosing;
        _window = null;
        _settings = null;
        _editor = null;
    }

    private static BindingExpression? EditorBinding(TextBox box)
    {
        var binding = box.GetBindingExpression(TextBox.TextProperty);
        return binding?.ParentBinding.UpdateSourceTrigger == UpdateSourceTrigger.LostFocus ? binding : null;
    }

    private void OnTextChanged(object sender, TextChangedEventArgs e)
    {
        if (e.OriginalSource is not TextBox { IsKeyboardFocusWithin: true } box ||
            EditorBinding(box) is not { ResolvedSourcePropertyName: { } field }) return;
        _editor = box;
        _settings?.MarkEditorChanged(field, box.Text);
    }

    private void FlushEditor() => _editor?.GetBindingExpression(TextBox.TextProperty)?.UpdateSource();
    private void OnWindowClosing(object? sender, CancelEventArgs e) => _settings?.FlushInput();

    private void OnChanged(object? sender, PropertyChangedEventArgs e)
    {
        if (e.PropertyName == nameof(SettingsViewModel.Section)) Scroll.ScrollToTop();
    }

    private void RevealRequestedCard()
    {
        var sectionView = _settings?.RequestedCard switch
        {
            "settings.termfx.title" => (UserControl)Look,
            "settings.advanced" or "settings.repo.url" or "settings.repo.mirror" => Install,
            "settings.redact.title" => Privacy,
            _ => null,
        };
        if (sectionView?.FindName("SearchExpander") is not Expander expander) return;
        expander.IsExpanded = true;
        Dispatcher.InvokeAsync(() =>
        {
            if (expander.IsVisible) expander.BringIntoView(new Rect(0, 0, expander.ActualWidth, 32));
        }, DispatcherPriority.Loaded);
    }
}
