using System.Windows;
using System.Windows.Input;

namespace OwOWinDeployer.App.Views.Tools;

/// <summary>Every change of the friendship with a pet, and what causes them.</summary>
public partial class PetBondDialog : Window
{
    public PetBondDialog(PetBondViewModel vm)
    {
        InitializeComponent();
        DataContext = vm;
        SourceInitialized += (_, _) => ThemeManager.ApplyTitleBar(this);
        PreviewKeyDown += (_, e) => { if (e.Key == Key.Escape) Close(); };
    }
}
