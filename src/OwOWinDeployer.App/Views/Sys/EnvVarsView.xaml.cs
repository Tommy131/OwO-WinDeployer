using System.Windows;
using System.Windows.Controls;

namespace OwOWinDeployer.App.Views.Sys;

public partial class EnvVarsView : UserControl
{
    public EnvVarsView() => InitializeComponent();

    // A text column does this by itself, a template column does not.
    private void FocusEditor(object sender, RoutedEventArgs e)
    {
        if (sender is not TextBox box) return;
        box.Focus();
        box.SelectAll();
    }
}
