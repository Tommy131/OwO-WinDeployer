using System.Windows.Controls;
using System.Windows.Input;

namespace OwOWinDeployer.App.Views.Tools;

public partial class QuotaView : UserControl
{
    private QuotaViewModel? _vm;

    public QuotaView()
    {
        InitializeComponent();
        KeyBox.PasswordChanged += (_, _) => { if (_vm != null) _vm.NewKey = KeyBox.Password; };
        DataContextChanged += (_, _) => Attach(DataContext as QuotaViewModel);
        Loaded += (_, _) => { Attach(DataContext as QuotaViewModel); _ = _vm?.RefreshAsync(force: false); };
        Unloaded += (_, _) => { RemindersButton.IsChecked = false; Attach(null); };
        RemindersButton.IsVisibleChanged += (_, _) =>
        {
            if (!RemindersButton.IsVisible) RemindersButton.IsChecked = false;
        };
    }

    private void RemindersPopup_Opened(object? sender, EventArgs e) => WatchSwitch.Focus();

    private void RemindersPopup_PreviewKeyDown(object sender, KeyEventArgs e)
    {
        if (e.Key != Key.Escape) return;
        RemindersButton.IsChecked = false;
        RemindersButton.Focus();
        e.Handled = true;
    }

    private void Attach(QuotaViewModel? vm)
    {
        if (ReferenceEquals(vm, _vm)) return;
        if (_vm != null) _vm.KeyCleared -= KeyBox.Clear;
        _vm = vm;
        if (_vm != null) _vm.KeyCleared += KeyBox.Clear;
    }
}
