namespace OwOWinDeployer.App.ViewModels.Shell;

/// <summary>The user in the side bar: picture, name, and the account and computer below it.</summary>
public sealed class ProfileViewModel : ObservableObject
{
    public string Name => UserProfile.DisplayName;
    public string Detail => UserProfile.Detail;
    public System.Windows.Media.ImageSource? Picture => UserProfile.Picture;
    public string Summary => $"{Name}\n{Detail}";
    public RelayCommand EditCommand { get; } = new(_ => ModalWindow.Show(new Views.Shell.ProfileDialog()));

    public ProfileViewModel() => UserProfile.Changed += () => OnPropertyChanged("");
}
