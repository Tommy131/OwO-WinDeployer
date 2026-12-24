using System.ComponentModel;
using System.Windows;

namespace OwOWinDeployer.App.Views.Fleet;

public partial class FleetAgentWindow : Window
{
    public FleetAgentViewModel Model { get; }

    public FleetAgentWindow() : this(new FleetAgentViewModel()) { }

    internal FleetAgentWindow(FleetAgentViewModel model)
    {
        Model = model;
        InitializeComponent();
        DataContext = model;
        SourceInitialized += (_, _) => ThemeManager.ApplyTitleBar(this);
    }

    /// <summary>Closing only hides: the agent lives in the tray.</summary>
    protected override void OnClosing(CancelEventArgs e)
    {
        e.Cancel = true;
        Hide();
    }
}
