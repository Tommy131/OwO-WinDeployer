using OwOWinDeployer.App.Services.Infra;
using OwOWinDeployer.App.Services.Net;
using OwOWinDeployer.Core.I18n;

namespace OwOWinDeployer.App.ViewModels.Tools;

/// <summary>The accounts of one service, folded into a line that still says what matters.</summary>
public sealed class QuotaGroupViewModel : ObservableObject
{
    private readonly Func<bool> _isSearching;
    private bool _isOpen, _isOpenInSearch = true;

    internal QuotaGroupViewModel(QuotaProvider provider, Func<bool> isSearching)
    {
        (Provider, _isSearching) = (provider, isSearching);
        _isOpen = !SettingsStore.Load().QuotaCollapsedGroups.Contains(provider.ToString());
    }

    public QuotaProvider Provider { get; }
    public string Name => QuotaAccountViewModel.NameOf(Provider);
    public IReadOnlyList<QuotaAccountViewModel> Accounts { get; private set; } = Array.Empty<QuotaAccountViewModel>();

    /// <summary>What a search opens or closes is forgotten with the search.</summary>
    public bool IsExpanded
    {
        get => _isSearching() ? _isOpenInSearch : _isOpen;
        set
        {
            if (value == IsExpanded) return;
            if (_isSearching()) _isOpenInSearch = value;
            else { _isOpen = value; SettingsStore.SetQuotaGroupCollapsed(Provider.ToString(), !value); }
            OnPropertyChanged();
        }
    }

    public string Summary
    {
        get
        {
            var parts = new List<string> { Localizer.Format(Accounts.Count == 1 ? "quota.group.one" : "quota.group.many", Accounts.Count) };
            var least = Accounts.SelectMany(a => a.Meters).Where(m => m.Level != QuotaLevel.Unknown).MinBy(m => m.Left);
            if (least != null) parts.Add(Localizer.Format("quota.group.least", least.IsBalance ? least.ShortLabel : least.PercentText));
            if (Accounts.Any(a => a.HasProblem)) parts.Add(Localizer.T("quota.group.problem"));
            return string.Join(" · ", parts);
        }
    }
    public QuotaLevel Level => Accounts.SelectMany(a => a.Meters).Where(m => m.Level != QuotaLevel.Unknown).MinBy(m => m.Left)?.Level ?? QuotaLevel.Unknown;

    internal void Show(IReadOnlyList<QuotaAccountViewModel> accounts)
    {
        if (!Accounts.SequenceEqual(accounts)) Accounts = accounts;
        RaiseAllPropertiesChanged();
    }

    internal void SearchChanged() => _isOpenInSearch = true;
}
