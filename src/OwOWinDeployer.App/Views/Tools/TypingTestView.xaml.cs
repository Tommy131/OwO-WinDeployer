using System.ComponentModel;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Documents;
using System.Windows.Input;
using System.Windows.Threading;

namespace OwOWinDeployer.App.Views.Tools;

/// <summary>The view hands the typed text to the view-model itself: while an input method is composing, the box
/// contains unfinished spelling (pinyin) that must not be scored.</summary>
public partial class TypingTestView : UserControl
{
    private TypingTestViewModel? _vm;
    private bool _composing;

    public TypingTestView()
    {
        InitializeComponent();
        DataContextChanged += (_, _) => Attach(DataContext as TypingTestViewModel);
        Loaded += (_, _) => { Attach(DataContext as TypingTestViewModel); Box.Focus(); };
        Unloaded += (_, _) => Attach(null);

        TextCompositionManager.AddPreviewTextInputStartHandler(Box, (_, _) => _composing = true);
        TextCompositionManager.AddPreviewTextInputUpdateHandler(Box, (_, e) => _composing = e.TextComposition.CompositionText.Length > 0);
        Box.PreviewTextInput += (_, _) => { _composing = false; Submit(); };
        Box.TextChanged += (_, _) => Submit();
        DataObject.AddPastingHandler(Box, (_, e) => e.CancelCommand());
    }

    private void Attach(TypingTestViewModel? vm)
    {
        if (ReferenceEquals(vm, _vm)) return;
        if (_vm != null) _vm.PropertyChanged -= OnChanged;
        _vm = vm;
        if (_vm == null) return;
        _vm.PropertyChanged += OnChanged;
        Box.Text = _vm.Input;
        ShowText();
    }

    /// <summary>After the current input event, when the box holds the committed text.</summary>
    private void Submit() => Dispatcher.BeginInvoke(DispatcherPriority.Input, () => { if (!_composing && _vm != null) _vm.Input = Box.Text; });

    private void OnChanged(object? sender, PropertyChangedEventArgs e)
    {
        if (e.PropertyName is nameof(TypingTestViewModel.Pieces)) ShowText();
        if (!string.IsNullOrEmpty(e.PropertyName) || _vm == null) return;
        // Everything changed: a new run.
        _composing = false;
        Box.Text = _vm.Input;
        ShowText();
        Dispatcher.BeginInvoke(DispatcherPriority.Input, () => { if (IsVisible) Box.Focus(); });
    }

    private void ShowText()
    {
        Sample.Inlines.Clear();
        foreach (var piece in _vm!.Pieces)
        {
            var run = new Run(piece.Text);
            run.SetResourceReference(TextElement.ForegroundProperty, piece.Kind switch { TextPieceKind.Right => "OkFg", TextPieceKind.Wrong => "FailFg", TextPieceKind.Next => "Accent", _ => "TextSecondary" });
            if (piece.Kind == TextPieceKind.Wrong) run.SetResourceReference(TextElement.BackgroundProperty, "FailBg");
            if (piece.Kind == TextPieceKind.Next) { run.SetResourceReference(TextElement.BackgroundProperty, "AccentBg"); run.TextDecorations = TextDecorations.Underline; }
            Sample.Inlines.Add(run);
        }
    }
}
