using System.Collections.ObjectModel;
using System.IO;
using System.Windows;
using OwOWinDeployer.App.Services.Infra;
using OwOWinDeployer.App.Services.Net;
using OwOWinDeployer.Core.I18n;

namespace OwOWinDeployer.App.ViewModels.Tools;

public sealed class QuotaWindowViewModel(QuotaWindow window)
{
    public string Label => window.Label;
    public double Used => Math.Clamp(window.UsedPercent, 0, 100);
    public string UsedText => Localizer.Format("quota.used", Math.Round(window.UsedPercent));
    public string ResetsText => window.Resets.Length == 0 ? "" : Localizer.Format("quota.resets", window.Resets);
    /// <summary>Little is left.</summary>
    public bool IsLow => window.UsedPercent >= 80;
}

public sealed class QuotaAccountViewModel : ObservableObject
{
    public QuotaAccountViewModel(QuotaAccount account) => Account = account;

    public QuotaAccount Account { get; }
    public string Name => HasOwnName ? Account.Name : ProviderName;
    public bool HasOwnName => Account.Name.Length > 0;
    public string ProviderName => NameOf(Account.Provider);

    private bool _isBusy;
    public bool IsBusy { get => _isBusy; private set => Set(ref _isBusy, value); }

    private QuotaReport? _report;
    public DateTime? ReadAt { get; private set; }
    public IReadOnlyList<QuotaWindowViewModel> Windows { get; private set; } = Array.Empty<QuotaWindowViewModel>();
    public string Balance => _report == null ? "" : string.Join("   ", _report.Balances);
    public bool HasBalance => Balance.Length > 0;
    public string Plan => _report?.Plan ?? "";
    public bool HasPlan => Plan.Length > 0;
    public string Problem => _report?.Problem ?? "";
    public bool HasProblem => Problem.Length > 0;
    public string ReadText => ReadAt is { } at ? Localizer.Format("quota.readAt", at.ToString("HH:mm")) : "";
    /// <summary>One line for small places, such as the panel of the owl.</summary>
    public string Short => HasProblem ? Problem : Windows.Count > 0 ? string.Join(" · ", Windows.Select(w => $"{w.Label} {w.Used:0}%")) : HasBalance ? Balance : "…";
    public bool IsLow => Windows.Any(w => w.IsLow);

    public async Task RefreshAsync()
    {
        if (IsBusy) return;
        IsBusy = true;
        try
        {
            _report = await Task.Run(() => AgentQuota.ReadAsync(Account));
            Windows = _report.Windows.Select(w => new QuotaWindowViewModel(w)).ToList();
            ReadAt = DateTime.Now;
        }
        finally { IsBusy = false; }
        RaiseAllPropertiesChanged();
    }

    public static string NameOf(QuotaProvider provider) => provider switch
    {
        QuotaProvider.Claude => "Claude Code",
        QuotaProvider.Kimi => Localizer.T("quota.kimiChina"),
        QuotaProvider.KimiGlobal => Localizer.T("quota.kimiGlobal"),
        _ => provider.ToString(),
    };
}

/// <summary>AI 额度: what is left of the AI subscriptions and balances the user added. Read only on demand, never in
/// the background.</summary>
public sealed class QuotaViewModel : LocalizedObject
{
    private static readonly TimeSpan Fresh = TimeSpan.FromMinutes(5);

    public QuotaViewModel()
    {
        foreach (var account in QuotaStore.Load()) Accounts.Add(new QuotaAccountViewModel(account));
        RefreshCommand = new RelayCommand(_ => _ = RefreshAsync(force: true), _ => Accounts.Count > 0);
        ShowFormCommand = new RelayCommand(_ => IsAdding = true);
        CancelCommand = new RelayCommand(_ => CloseForm());
        AddCommand = new RelayCommand(_ => Add());
        RemoveCommand = new RelayCommand(p => { if (p is QuotaAccountViewModel a) Remove(a); });
    }

    public ObservableCollection<QuotaAccountViewModel> Accounts { get; } = new();
    public bool IsEmpty => Accounts.Count == 0;

    public RelayCommand RefreshCommand { get; }
    public RelayCommand ShowFormCommand { get; }
    public RelayCommand CancelCommand { get; }
    public RelayCommand AddCommand { get; }
    public RelayCommand RemoveCommand { get; }

    // ── adding an account ────────────────────────────────────────────────────
    private bool _isAdding;
    public bool IsAdding { get => _isAdding; private set { if (Set(ref _isAdding, value)) OnPropertyChanged(nameof(IsNotAdding)); } }
    public bool IsNotAdding => !_isAdding;

    private int _provider;
    public int ProviderIndex
    {
        get => _provider;
        set { if (value >= 0 && Set(ref _provider, value)) { Error = ""; OnPropertyChanged(nameof(NeedsKey)); OnPropertyChanged(nameof(UsesCli)); OnPropertyChanged(nameof(FormHint)); } }
    }
    private QuotaProvider Provider => (QuotaProvider)_provider;
    public bool UsesCli => AgentQuota.UsesCli(Provider);
    public bool NeedsKey => !UsesCli;
    public string FormHint => UsesCli
        ? Localizer.Format(AgentQuota.IsInstalled(Provider) ? "quota.cliHint" : "quota.notInstalled", AgentQuota.Command(Provider))
        : Localizer.T("quota.keyHint");

    private string _name = "";
    public string NewName { get => _name; set => Set(ref _name, value); }
    private string _configDir = "";
    public string NewConfigDir { get => _configDir; set => Set(ref _configDir, value); }
    /// <summary>Set by the password box of the view and cleared as soon as it is stored.</summary>
    public string NewKey { get; set; } = "";
    /// <summary>The view empties its password box.</summary>
    public event Action? KeyCleared;

    private string _error = "";
    public string Error { get => _error; private set => Set(ref _error, value); }

    private void Add()
    {
        var folder = NewConfigDir.Trim().Trim('"');
        if (NeedsKey && string.IsNullOrWhiteSpace(NewKey)) { Error = Localizer.T("quota.keyMissing"); return; }
        if (UsesCli && folder.Length > 0 && !Directory.Exists(Environment.ExpandEnvironmentVariables(folder))) { Error = Localizer.T("quota.folderMissing"); return; }

        var account = new QuotaAccountViewModel(new QuotaAccount
        {
            Provider = Provider,
            Name = NewName.Trim(),
            ConfigDir = UsesCli ? folder : "",
            KeyEnc = NeedsKey ? QuotaStore.Encrypt(NewKey) : "",
        });
        Accounts.Add(account);
        if (!Save()) { Accounts.Remove(account); return; }
        AuditLog.Action($"AI 额度：添加账号 {account.ProviderName}");
        CloseForm();
        _ = account.RefreshAsync();
    }

    private void Remove(QuotaAccountViewModel account)
    {
        if (Dialogs.Show(Localizer.Format("quota.removeConfirm", account.Name), Localizer.T("quota.remove"), MessageBoxButton.YesNo, MessageBoxImage.Question, Localizer.T("quota.remove")) != MessageBoxResult.Yes) return;
        Accounts.Remove(account);
        Save();
        AuditLog.Action($"AI 额度：移除账号 {account.ProviderName}");
    }

    private bool Save()
    {
        OnPropertyChanged(nameof(IsEmpty));
        try { QuotaStore.Save(Accounts.Select(a => a.Account)); return true; }
        catch (Exception e) { Error = e.Message; return false; }
    }

    private void CloseForm()
    {
        (NewName, NewConfigDir, NewKey, Error) = ("", "", "", "");
        KeyCleared?.Invoke();
        IsAdding = false;
    }

    // ── reading ──────────────────────────────────────────────────────────────
    /// <summary>All accounts side by side; without <paramref name="force"/> only those not read recently.</summary>
    public Task RefreshAsync(bool force)
        => Task.WhenAll(Accounts.Where(a => force || a.ReadAt is not { } at || DateTime.Now - at > Fresh).Select(a => a.RefreshAsync()));

    protected override void OnCultureChanged()
    {
        base.OnCultureChanged();
        foreach (var a in Accounts) a.RaiseAllPropertiesChanged();
        // Labels and problems are part of the answers, so ask again where there is one.
        _ = Task.WhenAll(Accounts.Where(a => a.ReadAt != null).Select(a => a.RefreshAsync()));
    }
}
