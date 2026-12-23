using System.Windows;

namespace OwOWinDeployer.App.Views.Shell;

/// <summary>Tells a user who comes from an earlier version that there is a new look, and offers to try it.
/// DialogResult is true for a yes; <see cref="LookTrialViewModel"/> then accompanies the trial.</summary>
public partial class LookInviteDialog : Window
{
    public LookInviteDialog()
    {
        InitializeComponent();
        SourceInitialized += (_, _) => ThemeManager.ApplyTitleBar(this);
        ContentRendered += (_, _) => TryButton.Focus();
    }

    private void Try_Click(object sender, RoutedEventArgs e) => DialogResult = true;
}
