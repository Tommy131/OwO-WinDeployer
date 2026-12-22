using System.Windows;
using OwOWinDeployer.Core.I18n;

namespace OwOWinDeployer.App.Views.Common;

/// <summary>Before a page above the usage level opens: what it is for and what can go wrong. The result is
/// true to open it, either once or by switching level (<see cref="SwitchLevel"/>).</summary>
public partial class UsageGateDialog : Window
{
    public bool SwitchLevel { get; private set; }

    public UsageGateDialog(string page, string pageKey, UsageLevel needed)
    {
        InitializeComponent();
        var level = Localizer.T($"usage.{UsageLevels.Key(needed)}.name");
        Title = page;
        Heading.Text = Localizer.Format("usage.gate.body", page, level);
        Use.Text = Localizer.T($"usage.gate.{pageKey}.use");
        Risk.Text = Localizer.T($"usage.gate.{pageKey}.risk");
        SwitchButton.Content = Localizer.Format("usage.gate.switch", level);
        SourceInitialized += (_, _) => ThemeManager.ApplyTitleBar(this);
    }

    private void OnPeek(object sender, RoutedEventArgs e) => DialogResult = true;

    private void OnSwitch(object sender, RoutedEventArgs e)
    {
        SwitchLevel = true;
        DialogResult = true;
    }
}
