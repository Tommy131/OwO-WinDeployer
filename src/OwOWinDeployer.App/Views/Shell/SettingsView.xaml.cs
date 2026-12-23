using System.ComponentModel;
using System.Windows.Controls;

namespace OwOWinDeployer.App.Views.Shell;

public partial class SettingsView : UserControl
{
    private const double TwoColumns = 620;

    public SettingsView()
    {
        InitializeComponent();
        SizeChanged += (_, e) => Tiles.Columns = e.NewSize.Width < TwoColumns ? 1 : 2;
        INotifyPropertyChanged? settings = null;
        Loaded += (_, _) => { if (settings != null) return; settings = DataContext as INotifyPropertyChanged; if (settings != null) settings.PropertyChanged += OnChanged; };
        // The view-model outlives this view.
        Unloaded += (_, _) => { if (settings != null) settings.PropertyChanged -= OnChanged; settings = null; };
    }

    /// <summary>Another section starts at its top.</summary>
    private void OnChanged(object? sender, PropertyChangedEventArgs e) { if (e.PropertyName == nameof(SettingsViewModel.Section)) Scroll.ScrollToTop(); }
}
