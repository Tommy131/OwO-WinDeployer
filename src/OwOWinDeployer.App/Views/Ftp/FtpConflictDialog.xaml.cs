using System.Windows;
using System.Windows.Controls;
using OwOWinDeployer.App.Services.Ftp;
using OwOWinDeployer.Core.I18n;

namespace OwOWinDeployer.App.Views.Ftp;

/// <summary>One existing file, with what is there and what would replace it.</summary>
public sealed class FtpConflictRow : ObservableObject
{
    public FtpConflictRow(FtpConflict conflict)
    {
        Path = conflict.Request.DestinationPath;
        SourceText = Localizer.Format("ftp.conflict.source", Describe(conflict.Request.Size, conflict.Request.SourceModified));
        TargetText = Localizer.Format("ftp.conflict.target", Describe(conflict.Size, conflict.Modified));
    }

    public string Path { get; }
    public string SourceText { get; }
    public string TargetText { get; }
    public IReadOnlyList<KeyValuePair<FtpConflictChoice, string>> Choices { get; } =
    [
        new(FtpConflictChoice.KeepBoth, Localizer.T("ftp.conflict.keepBoth")),
        new(FtpConflictChoice.Skip, Localizer.T("ftp.conflict.skip")),
        new(FtpConflictChoice.Overwrite, Localizer.T("ftp.conflict.overwrite")),
        new(FtpConflictChoice.OverwriteOlder, Localizer.T("ftp.conflict.older")),
    ];

    private FtpConflictChoice _choice = FtpConflictChoice.KeepBoth;
    public FtpConflictChoice Choice { get => _choice; set => Set(ref _choice, value); }

    private static string Describe(long size, DateTime? modified)
        => $"{FtpRowVm.Human(size)} · {modified?.ToString("yyyy-MM-dd HH:mm:ss") ?? Localizer.T("ftp.conflict.unknownTime")}";
}

/// <summary>Lists the files that already exist at the destination and asks what to do with each.</summary>
public partial class FtpConflictDialog : Window
{
    private readonly List<FtpConflictRow> _rows;

    /// <summary>One answer per conflict, in their order; null when the whole transfer is canceled.</summary>
    public static IReadOnlyList<FtpConflictChoice>? Ask(IReadOnlyList<FtpConflict> conflicts)
    {
        var dialog = new FtpConflictDialog(conflicts) { Owner = Application.Current?.MainWindow };
        return dialog.ShowDialog() == true ? dialog.Answers : null;
    }

    internal FtpConflictDialog(IReadOnlyList<FtpConflict> conflicts)
    {
        InitializeComponent();
        Body.Text = Localizer.Format("ftp.conflict.body", conflicts.Count);
        Rows.ItemsSource = _rows = conflicts.Select(x => new FtpConflictRow(x)).ToList();
        // In code, so that the dialog can also be built without the app's styles.
        foreach (var button in All.Children.OfType<Button>().Concat(Actions.Children.OfType<Button>()))
            button.SetResourceReference(StyleProperty, button.IsDefault ? "PrimaryButton" : "MiniButton");
        SourceInitialized += (_, _) => ThemeManager.ApplyTitleBar(this);
    }

    internal IReadOnlyList<FtpConflictChoice> Answers => _rows.Select(x => x.Choice).ToList();

    internal void ApplyToAll(FtpConflictChoice choice)
    {
        foreach (var row in _rows) row.Choice = choice;
    }

    private void OnAll(object sender, RoutedEventArgs e)
        => ApplyToAll(Enum.Parse<FtpConflictChoice>((string)((Button)sender).Tag));

    private void OnContinue(object sender, RoutedEventArgs e) => DialogResult = true;
}
