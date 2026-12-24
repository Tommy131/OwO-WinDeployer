using System.Collections.ObjectModel;
using System.Windows;
using System.Windows.Input;
using OwOWinDeployer.Core.Config;
using OwOWinDeployer.Core.Engine;
using OwOWinDeployer.Core.Engine.Installers;
using OwOWinDeployer.Core.I18n;
using OwOWinDeployer.Core.Models;

namespace OwOWinDeployer.App.ViewModels.Tools;

public sealed class SshResultRow
{
    public string Text { get; init; } = "";
    public bool Failed { get; init; }
}

/// <summary>A new SSH key for this computer, and deploying to another one over SSH.</summary>
public sealed class SshToolsViewModel : LocalizedObject
{
    private string _repoRoot = "";

    public ObservableCollection<SshResultRow> Results { get; } = new();
    public RelayCommand SshCommand { get; }
    public RelayCommand RemoteDeployCommand { get; }

    private bool _registerSsh;
    public bool RegisterSsh { get => _registerSsh; set => Set(ref _registerSsh, value); }

    private bool _isBusy;
    public bool IsBusy
    {
        get => _isBusy;
        private set { if (Set(ref _isBusy, value)) CommandManager.InvalidateRequerySuggested(); }
    }

    public SshToolsViewModel()
    {
        SshCommand = new RelayCommand(async _ => await GenerateAsync(), _ => !IsBusy);
        RemoteDeployCommand = new RelayCommand(_ =>
            new RemoteDeployDialog(_repoRoot) { Owner = Application.Current.MainWindow }.ShowDialog());
    }

    public void Initialize(string repoRoot) => _repoRoot = repoRoot;

    private async Task GenerateAsync()
    {
        // Writing a key and (optionally) registering it on GitHub reaches outside this computer: confirm first.
        var confirm = RegisterSsh ? Localizer.T("cfgsync.ssh.confirmRegister") : Localizer.T("cfgsync.ssh.confirm");
        if (Dialogs.Show(confirm, Localizer.T("cfgsync.ssh.title"), MessageBoxButton.YesNo, MessageBoxImage.Warning) != MessageBoxResult.Yes) return;
        IsBusy = true;
        Results.Clear();
        var (root, register) = (_repoRoot, RegisterSsh);
        var results = await Task.Run(() => SshSetup.RunAsync(root, register, CancellationToken.None));
        foreach (var r in results) Results.Add(new SshResultRow { Text = $"{r.Name}: {r.Message}", Failed = r.Status == StepStatus.Failed });
        IsBusy = false;
    }
}
