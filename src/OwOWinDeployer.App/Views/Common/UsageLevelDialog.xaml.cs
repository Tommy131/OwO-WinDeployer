using System.Windows;
using System.Windows.Controls;
using System.Windows.Input;
using System.Windows.Media;
using OwOWinDeployer.Core.I18n;

namespace OwOWinDeployer.App.Views.Common;

/// <summary>One choice in <see cref="UsageLevelDialog"/>: who it is for and three things to do with it.</summary>
public sealed class UsageCard(UsageLevel level)
{
    public UsageLevel Level { get; } = level;
    public IReadOnlyList<string> Examples => Text("examples").Split('\n');
    public string Name => Text("name");
    public string Who => Text("who");
    public string Limit => Text("limit");
    public string Summary => $"{Who} {Limit}";
    public bool IsRisky => Level == UsageLevel.Full;
    public bool IsSelected { get; set; }

    private string Text(string part) => Localizer.T($"usage.{UsageLevels.Key(Level)}.{part}");
}

/// <summary>「你打算用它做什么？」— shown on a first run and from 设置.</summary>
public partial class UsageLevelDialog : Window
{
    public UsageLevel Level { get; private set; }

    public UsageLevelDialog(Window owner, IReadOnlyList<UsageCard> cards, UsageLevel current, bool firstRun)
    {
        InitializeComponent();
        Level = current;
        foreach (var card in cards) card.IsSelected = card.Level == current;
        Cards.ItemsSource = cards;
        MaxHeight = DesktopWindow.WorkAreaSize(owner).Height;
        CancelButton.Content = Localizer.T(firstRun ? "usage.skip" : "common.cancel");
        ShowChoice();
        SourceInitialized += (_, _) => ThemeManager.ApplyTitleBar(this);
        // Start on the selected card, so the arrow keys move between the choices. Focusing any other card would
        // select it.
        ContentRendered += (_, _) =>
        {
            if (Cards.ItemContainerGenerator.ContainerFromIndex((int)Level) is { } card)
                ((RadioButton)VisualTreeHelper.GetChild(card, 0)).Focus();
        };
    }

    private void ShowChoice()
        => ConfirmButton.Content = Localizer.Format("usage.use", Localizer.T($"usage.{UsageLevels.Key(Level)}.name"));

    private void OnCardChecked(object sender, RoutedEventArgs e)
    {
        if (((FrameworkElement)sender).DataContext is not UsageCard card) return;
        Level = card.Level;
        ShowChoice();
    }

    private void OnCardFocused(object sender, KeyboardFocusChangedEventArgs e) => ((RadioButton)sender).IsChecked = true;

    private void OnConfirm(object sender, RoutedEventArgs e) => DialogResult = true;
}
