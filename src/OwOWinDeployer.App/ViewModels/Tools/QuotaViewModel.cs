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
        ResetsAt = window.ResetsAt;
        _note = left == null ? Localizer.T("quota.noUsage") : "";
        _resets = ShownReset(window);
    }

    public QuotaMeterViewModel(QuotaBalance balance, decimal total)
    {
        total = Math.Max(total, balance.Left);
        var left = Math.Max(0, balance.Left);
        Left = total <= 0 ? 0 : (double)(left / total * 100);
        Level = QuotaLevels.Of(Left);   // no total means nothing was ever there: used up, not unknown
        (Label, ShortLabel) = (Localizer.T("quota.balance"), balance.Show(balance.Left));
        IsBalance = true;
        _note = Localizer.Format("quota.balanceDetail", balance.Show(balance.Left), balance.Show(total));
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
    private readonly string _note, _resets = "";
    public bool IsBalance { get; }
    /// <summary>Local time; null for a balance, or when the service was not exact.</summary>
    public DateTime? ResetsAt { get; }
    public string Detail => string.Join(" · ", new[] { _note, (ResetText(DateTime.Now) ?? _resets) is { Length: > 0 } at ? Localizer.Format("quota.resets", at) : "" }.Where(p => p.Length > 0));
    /// <summary>Null instead of empty, which would open an empty tooltip.</summary>
    public string? Tip => Detail is { Length: > 0 } detail ? detail : null;

    /// <summary>Claude Code answers in English words, so only a day or a moment that was understood is shown.</summary>
    private static string ShownReset(QuotaWindow window)
        => window.ResetsAt is { } at ? at.ToString("MM-dd HH:mm", CultureInfo.InvariantCulture)
         : DateTime.TryParseExact(window.Resets, "MMM d", CultureInfo.InvariantCulture, DateTimeStyles.None, out var day) ? day.ToString("MM-dd", CultureInfo.InvariantCulture) : "";

    /// <summary>The moment and how long that still takes, e.g. "23:40 (in 17 minutes)".</summary>
    public string? ResetText(DateTime now)
        => ResetsAt is not { } at || at <= now ? null
         : Localizer.Format("quota.resetIn", at.Date == now.Date ? at.ToString("HH:mm", CultureInfo.InvariantCulture) : at.ToString("MM-dd HH:mm", CultureInfo.InvariantCulture), TimeLeft(at - now));

    /// <summary>In the two largest units; a part of a minute counts as a whole one.</summary>
    public static string TimeLeft(TimeSpan time)
    {
        var minutes = (int)Math.Ceiling(time.TotalMinutes);
        var (days, hours) = (minutes / 1440, minutes % 1440 / 60);
        return (days, hours, minutes % 60) switch
        {
            ( > 0, 0, _) => Localizer.Format("quota.in.day", days),
            ( > 0, _, _) => Localizer.Format("quota.in.days", days, hours),
            (_, > 0, 0) => Localizer.Format("quota.in.hour", hours),
            (_, > 0, var rest) => Localizer.Format("quota.in.hours", hours, rest),
            _ => Localizer.Format("quota.in.minutes", Math.Max(1, minutes)),
        };
    }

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
    internal bool Matches(string words) => new[] { Name, ProviderName, Plan }.Any(t => t.Contains(words, StringComparison.CurrentCultureIgnoreCase));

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
    /// <summary>As the service calls it, e.g. "Pro" or "Max".</summary>
    public string Plan => _data?.Plan is { Length: > 0 } plan ? char.ToUpperInvariant(plan[0]) + plan[1..].Replace('_', ' ') : "";
    /// <summary>For the pet: the name, and the plan where it is known.</summary>
    public string FullName => HasPlan ? $"{Name} · {Plan}" : Name;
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

/// <summary>AI 额度: what is left of the AI subscriptions and balances the user added. Read on demand, and in the
/// background only when the user lets the pet watch them, see <see cref="QuotaGuard"/>.</summary>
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
        BrowseCommand = new RelayCommand(_ => Browse());
        TellNowCommand = new RelayCommand(_ => _ = TellAsync());
        AddCommand = new RelayCommand(_ => Add());
        RemoveCommand = new RelayCommand(p => { if (p is QuotaAccountViewModel a) Remove(a); });
        ClearSearchCommand = new RelayCommand(_ => SearchText = "");
        Accounts.CollectionChanged += (_, _) => Arrange();
        Arrange();
    }

    public ObservableCollection<QuotaAccountViewModel> Accounts { get; } = new();
    public bool IsEmpty => Accounts.Count == 0;
    public bool HasAccounts => !IsEmpty;
    /// <summary>The accounts with numbers, for the pet's panel. The others are explained on the page only.</summary>
    public IReadOnlyList<QuotaAccountViewModel> Ready => Accounts.Where(a => a.HasData).ToList();
    public bool HasReady => Accounts.Any(a => a.HasData);

    // ── groups and search ────────────────────────────────────────────────────
    private readonly Dictionary<QuotaProvider, QuotaGroupViewModel> _groups = new();
    public IReadOnlyList<QuotaGroupViewModel> Groups { get; private set; } = Array.Empty<QuotaGroupViewModel>();
    public bool CanSearch => Accounts.Count > 1;
    public bool HasNoMatch => HasAccounts && Groups.Count == 0;
    private bool IsSearching => SearchText.Trim().Length > 0;

    private string _search = "";
    public string SearchText
    {
        get => _search;
        set
        {
            if (!Set(ref _search, value)) return;
            foreach (var group in _groups.Values) group.SearchChanged();
            Arrange();
        }
    }
    public RelayCommand ClearSearchCommand { get; }

    private void Arrange()
    {
        var words = SearchText.Trim();
        // With a single account the search box is hidden, so it must not go on filtering.
        var found = !IsSearching || !CanSearch ? Accounts.ToList() : Accounts.Where(a => a.Matches(words)).ToList();
        var groups = new List<QuotaGroupViewModel>();
        foreach (var accounts in found.GroupBy(a => a.Account.Provider))
        {
            if (!_groups.TryGetValue(accounts.Key, out var group)) _groups[accounts.Key] = group = new(accounts.Key, () => IsSearching && CanSearch);
            group.Show(accounts.ToList());
            groups.Add(group);
        }
        if (!Groups.SequenceEqual(groups)) { Groups = groups; OnPropertyChanged(nameof(Groups)); }
        OnPropertyChanged(nameof(CanSearch));
        OnPropertyChanged(nameof(HasNoMatch));
    }


    public RelayCommand RefreshCommand { get; }
    public RelayCommand ShowFormCommand { get; }
    public RelayCommand CancelCommand { get; }
    public RelayCommand AddCommand { get; }
    /// <summary>Picks the configuration folder.</summary>
    public RelayCommand BrowseCommand { get; }
    /// <summary>Set once by the shell: whether the pet keeps an eye on the quotas is an ordinary setting.</summary>
    private SettingsViewModel? _settings;
    public SettingsViewModel? Settings
    {
        get => _settings;
        set
        {
            if (ReferenceEquals(_settings, value)) return;
            if (_settings != null) _settings.PropertyChanged -= OnSettingsChanged;
            Set(ref _settings, value);
            if (_settings != null) _settings.PropertyChanged += OnSettingsChanged;
            OnPropertyChanged(nameof(ReminderLabel));
        }
    }

    public string ReminderLabel => Settings is { QuotaWatch: true } settings
        ? Localizer.Format("quota.reminderOn", QuotaWatch.Lines[settings.QuotaLineIndex])
        : Localizer.T("quota.reminder");

    private void OnSettingsChanged(object? sender, System.ComponentModel.PropertyChangedEventArgs e)
    {
        if (string.IsNullOrEmpty(e.PropertyName) || e.PropertyName is nameof(SettingsViewModel.QuotaWatch) or nameof(SettingsViewModel.QuotaLineIndex))
            OnPropertyChanged(nameof(ReminderLabel));
    }

    public override void Dispose()
    {
        if (_settings != null) _settings.PropertyChanged -= OnSettingsChanged;
        base.Dispose();
    }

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
        set { if (value >= 0 && Set(ref _provider, value)) { Error = ""; OnPropertyChanged(nameof(NeedsKey)); OnPropertyChanged(nameof(HasFolder)); OnPropertyChanged(nameof(FormHint)); } }
    }
    private QuotaProvider Provider => (QuotaProvider)_provider;
    private bool UsesCli => AgentQuota.UsesCli(Provider);
    public bool HasFolder => AgentQuota.HasFolder(Provider);
    public bool NeedsKey => !UsesCli;
    public string FormHint => UsesCli
        ? Localizer.Format(!AgentQuota.IsInstalled(Provider) ? "quota.notInstalled" : HasFolder ? "quota.cliHint" : "quota.cliHintOne", AgentQuota.Command(Provider))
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

    private void Browse()
    {
        // Starts where it probably is: beside the default folder, in the home folder of the user.
        var now = Environment.ExpandEnvironmentVariables(NewConfigDir.Trim().Trim('"'));
        var dialog = new Microsoft.Win32.OpenFolderDialog
        {
            Title = Localizer.T("quota.folderPick"), ShowHiddenItems = true,
            InitialDirectory = Directory.Exists(now) ? now : Environment.GetFolderPath(Environment.SpecialFolder.UserProfile),
        };
        if (ModalWindow.Show(dialog) == true) (NewConfigDir, Error) = (dialog.FolderName, "");
    }

    private void Add()
    {
        var folder = NewConfigDir.Trim().Trim('"');
        if (NeedsKey && string.IsNullOrWhiteSpace(NewKey)) { Error = Localizer.T("quota.keyMissing"); return; }
        if (HasFolder && folder.Length > 0 && !Directory.Exists(Environment.ExpandEnvironmentVariables(folder))) { Error = Localizer.T("quota.folderMissing"); return; }

        var account = Watch(new QuotaAccountViewModel(new QuotaAccount
        {
            Provider = Provider,
            Name = NewName.Trim(),
            ConfigDir = HasFolder ? folder : "",
            KeyEnc = NeedsKey ? QuotaStore.Encrypt(NewKey) : "",
        }));
        Accounts.Add(account);
        if (!Save()) { Accounts.Remove(account); return; }
        AuditLog.Action($"AI 额度：添加账号 {account.ProviderName}");
        AppEvents.Report(AppEvent.QuotaSetUp);
        CloseForm();
        _ = account.RefreshAsync();
    }

    /// <summary>Balances seen are part of the stored account.</summary>
    private QuotaAccountViewModel Watch(QuotaAccountViewModel account)
    {
        account.Answered += () => { if (Accounts.Contains(account)) { Save(); Arrange(); } };
        return account;
    }

    private void SetTotal(QuotaAccountViewModel account)
    {
        var current = account.Account.OwnTotal?.ToString("0.##", CultureInfo.InvariantCulture) ?? "";
        var dialog = new InputDialog(Localizer.T("quota.setTotal"), Localizer.Format("quota.setTotalBody", account.Name), initial: current, allowEmpty: true);
        if (ModalWindow.Show(dialog) != true) return;
        var text = dialog.Value.Trim().Replace(',', '.');
        if (text.Length == 0) account.SetTotal(null);
        else if (decimal.TryParse(text, NumberStyles.AllowDecimalPoint, CultureInfo.InvariantCulture, out var total) && total > 0) account.SetTotal(total);
        else Dialogs.Show(Localizer.T("quota.badTotal"), Localizer.T("quota.setTotal"), MessageBoxButton.OK, MessageBoxImage.Warning);
    }

    private void Remove(QuotaAccountViewModel account)
    {
        if (!Dialogs.ConfirmDanger(Localizer.Format("quota.removeConfirm", account.Name), Localizer.T("quota.remove"), Localizer.T("quota.remove"))) return;
        Accounts.Remove(account);
        Save();
        AuditLog.Action($"AI 额度：移除账号 {account.ProviderName}");
    }

    private bool Save()
    {
        OnPropertyChanged(nameof(IsEmpty));
        OnPropertyChanged(nameof(HasAccounts));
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
    public Task RefreshAsync(bool force) => RefreshAsync(force ? TimeSpan.MinValue : Fresh);

    /// <summary>All accounts whose last answer is older than that.</summary>
    public Task RefreshAsync(TimeSpan age)
        => Task.WhenAll(Accounts.Where(a => a.ReadAt is not { } at || DateTime.Now - at > age).ToList().Select(a => a.RefreshAsync()));

    // ── watching ─────────────────────────────────────────────────────────────
    /// <summary>What is known about each account, for <see cref="QuotaWatch"/>.</summary>
    public IEnumerable<(string Id, string Name, IReadOnlyList<QuotaMeterViewModel> Meters)> Known => Accounts.Select(a => (a.Account.Id, a.FullName, a.Meters));

    /// <summary>Tells it at once; set by the shell. False when nothing is known.</summary>
    public Func<Task<bool>>? TellNow { get; set; }
    public RelayCommand TellNowCommand { get; }
    private bool _isTelling;

    private async Task TellAsync()
    {
        if (_isTelling || TellNow == null) return;
        _isTelling = true;
        WatchNote = "";
        try { if (!await TellNow()) WatchNote = Localizer.T("quota.watchNothing"); }
        finally { _isTelling = false; }
    }

    private string _watchNote = "";
    public string WatchNote { get => _watchNote; private set => Set(ref _watchNote, value); }

    protected override void OnCultureChanged()
    {
        base.OnCultureChanged();
        foreach (var a in Accounts) a.RaiseAllPropertiesChanged();
        Arrange();
        // Labels and problems are part of the answers, so ask again where there is one.
        _ = Task.WhenAll(Accounts.Where(a => a.ReadAt != null).Select(a => a.RefreshAsync()));
    }
}
