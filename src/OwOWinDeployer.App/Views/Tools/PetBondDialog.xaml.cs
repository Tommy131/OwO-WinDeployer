using System.Windows;
using System.Windows.Input;

namespace OwOWinDeployer.App.Views.Tools;

/// <summary>Every change of the friendship with a pet: day by day, with a month calendar.</summary>
public partial class PetBondDialog : Window
{
    public PetBondDialog(PetBondViewModel vm)
    {
        InitializeComponent();
        DataContext = vm;
        vm.Care.BundleReplaced += Close;
        vm.Care.HomeChanged += CheckHome;
        Closed += (_, _) => { vm.Care.BundleReplaced -= Close; vm.Care.HomeChanged -= CheckHome; };
        void CheckHome() { if (!vm.Care.CanCare) Close(); }
        SourceInitialized += (_, _) => ThemeManager.ApplyTitleBar(this);
        PreviewKeyDown += (_, e) =>
        {
            if (e.Key == Key.Escape) { Close(); e.Handled = true; return; }
            if (e.Key == Key.Left && vm.PrevDayCommand.CanExecute(null)) { vm.PrevDayCommand.Execute(null); e.Handled = true; }
            else if (e.Key == Key.Right && vm.NextDayCommand.CanExecute(null)) { vm.NextDayCommand.Execute(null); e.Handled = true; }
        };
    }

    private void OnPickDate(object sender, RoutedEventArgs e)
    {
        if (DataContext is not PetBondViewModel vm || vm.CalendarMarks.Count == 0) return;
        var dlg = new PetCalendarDialog(vm.CalendarMarks, vm.SelectedDay) { Owner = this };
        if (dlg.ShowDialog() == true && dlg.PickedDay is { } day)
            vm.SelectDayCommand.Execute(day);
    }
}
