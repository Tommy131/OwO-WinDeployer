using System.Windows.Controls;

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
        Unloaded += (_, _) => Attach(null);
    }

    private void Attach(QuotaViewModel? vm)
    {
        if (ReferenceEquals(vm, _vm)) return;
        if (_vm != null) _vm.KeyCleared -= KeyBox.Clear;
        _vm = vm;
        if (_vm != null) _vm.KeyCleared += KeyBox.Clear;
    }
}
