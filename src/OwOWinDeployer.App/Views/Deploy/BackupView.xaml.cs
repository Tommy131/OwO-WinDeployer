using System.Windows;
using System.Windows.Controls;

namespace OwOWinDeployer.App.Views.Deploy;

public partial class BackupView : UserControl
{
    public BackupView()
    {
        InitializeComponent();
        DragOver += (_, e) =>
        {
            var accepts = e.Data.GetDataPresent(DataFormats.FileDrop) && DataContext is BackupViewModel { IsPick: true };
            e.Effects = accepts ? DragDropEffects.Copy : DragDropEffects.None;
            e.Handled = true;
        };
        Drop += async (_, e) =>
        {
            e.Handled = true;
            if (DataContext is BackupViewModel vm && e.Data.GetData(DataFormats.FileDrop) is string[] paths)
                await vm.AddPathsAsync(paths);
        };
    }
}
