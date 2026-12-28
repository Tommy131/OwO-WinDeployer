using System.Windows;
using System.Windows.Input;

namespace OwOWinDeployer.App.Views.Tools;

/// <summary>What a pet has collected for its home, and what is still to come.</summary>
public partial class PetHomeDialog : Window
{
    public PetHomeDialog(PetHomeViewModel vm)
    {
        InitializeComponent();
        DataContext = vm;
        SourceInitialized += (_, _) => ThemeManager.ApplyTitleBar(this);
        PreviewKeyDown += (_, e) => { if (e.Key == Key.Escape) { Close(); e.Handled = true; } };
    }
}
