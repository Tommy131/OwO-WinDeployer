using System.Collections.ObjectModel;
using System.Globalization;
using System.IO;
using System.Windows;
using OwOWinDeployer.App.Services.Infra;
using OwOWinDeployer.App.Services.Net;
using OwOWinDeployer.Core.I18n;

namespace OwOWinDeployer.App.ViewModels.Tools;

/// <summary>One bar: how much is left, of a limit that resets or of a balance.</summary>
public sealed class QuotaMeterViewModel
{
    public QuotaMeterViewModel(QuotaWindow window)
    {
        double? left = window.UsedPercent is { } used ? Math.Clamp(100 - used, 0, 100) : null;
        (Left, Level) = (left ?? 0, QuotaLevels.Of(left));
        (Label, ShortLabel) = (window.Label, window.Label);
        Detail = (left == null ? Localizer.T("quota.noUsage") : Localizer.Format("quota.usedPercent", Percent(100 - Left)))
            + (window.Resets.Length == 0 ? "" : " · " + Localizer.Format("quota.resets", window.Resets));
    }

    public QuotaMeterViewModel(QuotaBalance balance, decimal total)
    {
        total = Math.Max(total, balance.Left);
        var left = Math.Max(0, balance.Left);
        Left = total <= 0 ? 0 : (double)(left / total * 100);
        Level = QuotaLevels.Of(Left);   // no total means nothing was ever there: used up, not unknown
        (Label, ShortLabel) = (Localizer.T("quota.balance"), balance.Show(balance.Left));
        Detail = Localizer.Format("quota.balanceDetail", balance.Show(balance.Left), balance.Show(total), balance.Show(total - left), Percent(100 - Left));
    }

    public string Label { get; }
    /// <summary>For small places: a balance shows its amount.</summary>
    public string ShortLabel { get; }
    /// <summary>Percent left; 0 (an empty bar) while <see cref="Level"/> is unknown.</summary>
    public double Left { get; }
    public QuotaLevel Level { get; }
    private bool IsUnknown => Level == QuotaLevel.Unknown;
    public string LeftText => IsUnknown ? Localizer.T("quota.leftUnknown") : Localizer.Format("quota.left", Percent(Left));
    public string PercentText => IsUnknown ? "—" : Percent(Left) + "%";
    public string Detail { get; }

    // Never "0" while something is left, nor "100" once something is used.
    private static string Percent(double value) => value is > 0 and < 1 ? "<1" : value is > 99 and < 100 ? ">99" : $"{value:0}";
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

    private QuotaReport? _data;    // the last answer with numbers
    private QuotaReport? _answer;  // the last answer
    public DateTime? ReadAt { get; private set; }

    /// <summary>Raised on the UI thread after every answer.</summary>
    public event Action? Answered;

    public IReadOnlyList<QuotaMeterViewModel> Meters { get; private set; } = Array.Empty<QuotaMeterViewModel>();
    /// <summary>Whether there is something to show outside the page: configured, permitted and answered.</summary>
    public bool HasData => Meters.Count > 0;
    public string Plan => _data?.Plan ?? "";
    public bool HasPlan => Plan.Length > 0;
    public string Problem => _answer?.Problem ?? "";
    public bool HasProblem => Problem.Length > 0;
    public string ReadText => ReadAt is { } at ? Localizer.Format("quota.readAt", at.ToString("HH:mm")) : "";

    /// <summary>The service does not tell the total, so it is counted from the last top-up or set by the user.</summary>
    public bool CanSetTotal => _data is { Balances.Count: > 0 } data && data.Balances[0].Total == null;
    public string TotalNote => !CanSetTotal ? "" : Localizer.T(Account.OwnTotal != null ? "quota.totalOwn" : "quota.totalSeen");

    public async Task RefreshAsync()
    {
        if (IsBusy) return;
        IsBusy = true;
        try { Take(await Task.Run(() => AgentQuota.ReadAsync(Account))); }
        finally { IsBusy = false; }
    }

    public void Take(QuotaReport answer)
    {
        _answer = answer;
        ReadAt = DateTime.Now;
        // Without a network the old numbers are still the best there are; a rejected key makes them meaningless.
        if (answer.HasData || !answer.IsTemporary) _data = answer;
        if (answer.HasData) foreach (var b in answer.Balances) Account.Seen[b.Currency] = SeenBalance.Next(Account.Seen.GetValueOrDefault(b.Currency), b.Left);
        ShowNumbers();
        Answered?.Invoke();
    }

    public void SetTotal(decimal? total)
    {
        Account.OwnTotal = total;
        ShowNumbers();
        Answered?.Invoke();
    }

    private void ShowNumbers()
    {
        Meters = _data == null ? Array.Empty<QuotaMeterViewModel>() : _data.Windows.Select(w => new QuotaMeterViewModel(w))
            .Concat(_data.Balances.Select((b, i) => new QuotaMeterViewModel(b, b.Total ?? (i == 0 ? Account.OwnTotal : null) ?? Account.Seen[b.Currency].Full))).ToList();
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
        foreach (var account in QuotaStore.Load()) Accounts.Add(Watch(new QuotaAccountViewModel(account)));
        SetTotalCommand = new RelayCommand(p => { if (p is QuotaAccountViewModel a) SetTotal(a); });
        RefreshCommand = new RelayCommand(_ => _ = RefreshAsync(force: true), _ => Accounts.Count > 0);
        ShowFormCommand = new RelayCommand(_ => IsAdding = true);
        CancelCommand = new RelayCommand(_ => CloseForm());
        AddCommand = new RelayCommand(_ => Add());
        RemoveCommand = new RelayCommand(p => { if (p is QuotaAccountViewModel a) Remove(a); });
    }

    public ObservableCollection<QuotaAccountViewModel> Accounts { get; } = new();
    public bool IsEmpty => Accounts.Count == 0;
    /// <summary>The accounts with numbers, for the pet's panel. The others are explained on the page only.</summary>
    public IReadOnlyList<QuotaAccountViewModel> Ready => Accounts.Where(a => a.HasData).ToList();
    public bool HasReady => Accounts.Any(a => a.HasData);

    public RelayCommand RefreshCommand { get; }
    public RelayCommand ShowFormCommand { get; }
    public RelayCommand CancelCommand { get; }
    public RelayCommand AddCommand { get; }
    public RelayCommand RemoveCommand { get; }
    public RelayCommand SetTotalCommand { get; }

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

        var account = Watch(new QuotaAccountViewModel(new QuotaAccount
        {
            Provider = Provider,
            Name = NewName.Trim(),
            ConfigDir = UsesCli ? folder : "",
            KeyEnc = NeedsKey ? QuotaStore.Encrypt(NewKey) : "",
        }));
        Accounts.Add(account);
        if (!Save()) { Accounts.Remove(account); return; }
        AuditLog.Action($"AI 额度：添加账号 {account.ProviderName}");
        CloseForm();
        _ = account.RefreshAsync();
    }

    /// <summary>Balances seen are part of the stored account.</summary>
    private QuotaAccountViewModel Watch(QuotaAccountViewModel account)
    {
        account.Answered += () => { if (Accounts.Contains(account)) Save(); };
        return account;
    }

    private void SetTotal(QuotaAccountViewModel account)
    {
        var current = account.Account.OwnTotal?.ToString("0.##", CultureInfo.InvariantCulture) ?? "";
        var dialog = new InputDialog(Localizer.T("quota.setTotal"), Localizer.Format("quota.setTotalBody", account.Name), initial: current, allowEmpty: true) { Owner = Application.Current.MainWindow };
        if (dialog.ShowDialog() != true) return;
        var text = dialog.Value.Trim().Replace(',', '.');
        if (text.Length == 0) account.SetTotal(null);
        else if (decimal.TryParse(text, NumberStyles.AllowDecimalPoint, CultureInfo.InvariantCulture, out var total) && total > 0) account.SetTotal(total);
        else Dialogs.Show(Localizer.T("quota.badTotal"), Localizer.T("quota.setTotal"), MessageBoxButton.OK, MessageBoxImage.Warning);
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
        OnPropertyChanged(nameof(Ready));
        OnPropertyChanged(nameof(HasReady));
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
