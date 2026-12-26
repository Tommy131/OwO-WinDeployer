using System.Collections.ObjectModel;
using System.ComponentModel;
using System.Windows;
using System.Windows.Threading;
using OwOWinDeployer.App.Services;
using OwOWinDeployer.Core.I18n;

namespace OwOWinDeployer.App.ViewModels.Shell;

public enum StatusTone { Active, Ok, Warn }

/// <summary>One background activity in the status bar; clicking it opens the page that owns it.</summary>
public sealed record StatusItem(string Glyph, string Text, StatusTone Tone, RelayCommand Open);

/// <summary>Bottom bar of the main window: work that keeps running while another page is open, plus the
/// privilege level. It only summarizes state owned by the page view-models.</summary>
public sealed class StatusBarViewModel : LocalizedObject
{
    private readonly ProgressViewModel _progress;
    private readonly FtpViewModel _ftp;
    private readonly CloudflareDdnsViewModel _ddns;
    private readonly ClipSyncViewModel _clip;
    private readonly RelayCommand _openProgress, _openTransfers, _openServer, _openClip, _openDdns, _openTemperature;
    private readonly Dictionary<string, OverheatInfo> _hot = new();
    private bool _refreshQueued;

    public StatusBarViewModel(ProgressViewModel progress, FtpViewModel ftp, CloudflareDdnsViewModel ddns,
        ClipSyncViewModel clip, object temperaturePage, Action<object> navigate)
    {
        (_progress, _ftp, _ddns, _clip) = (progress, ftp, ddns, clip);
        _openClip = new RelayCommand(_ => { clip.ShowPeersCommand.Execute(null); navigate(clip); });
        _openProgress = new RelayCommand(_ => navigate(progress));
        _openTransfers = new RelayCommand(_ => { ftp.ShowClientCommand.Execute(null); navigate(ftp); });
        _openServer = new RelayCommand(_ => { ftp.ShowServerCommand.Execute(null); navigate(ftp); });
        _openDdns = new RelayCommand(_ => navigate(ddns));
        _openTemperature = new RelayCommand(_ => navigate(temperaturePage));

        progress.PropertyChanged += OnSourceChanged;
        ftp.Client.PropertyChanged += OnSourceChanged;
        ftp.Server.PropertyChanged += OnSourceChanged;
        ddns.PropertyChanged += OnSourceChanged;
        clip.Peers.PropertyChanged += OnSourceChanged;
        TempMonitor.Overheat += info => OnUi(() => { _hot[info.Key] = info; QueueRefresh(); });
        TempMonitor.Resolved += key => OnUi(() => { _hot.Remove(key); QueueRefresh(); });
        Refresh();
    }

    public ObservableCollection<StatusItem> Items { get; } = new();
    public bool IsIdle => Items.Count == 0;

    public bool IsAdministrator => AppInfo.IsAdministrator;
    public string RoleText => Localizer.T(IsAdministrator ? "shell.status.admin" : "shell.status.standard");
    public string RoleTip => Localizer.T(IsAdministrator ? "shell.status.adminTip" : "shell.status.standardTip");

    protected override void OnCultureChanged() { base.OnCultureChanged(); QueueRefresh(); }

    private void OnSourceChanged(object? sender, PropertyChangedEventArgs e) => OnUi(QueueRefresh);

    private static void OnUi(Action action)
    {
        var ui = Application.Current?.Dispatcher;
        if (ui == null || ui.CheckAccess()) action();
        else ui.InvokeAsync(action);
    }

    /// <summary>A transfer raises many changes per tick; they end in one rebuild.</summary>
    private void QueueRefresh()
    {
        if (_refreshQueued) return;
        _refreshQueued = true;
        Dispatcher.CurrentDispatcher.BeginInvoke(DispatcherPriority.Background, () => { _refreshQueued = false; Refresh(); });
    }

    private void Refresh()
    {
        var now = Collect().ToList();
        // Replace only what changed, so a button does not lose focus or its hover state on every tick.
        for (var i = 0; i < now.Count; i++)
        {
            if (i >= Items.Count) Items.Add(now[i]);
            else if (Items[i] != now[i]) Items[i] = now[i];
        }
        while (Items.Count > now.Count) Items.RemoveAt(Items.Count - 1);
        OnPropertyChanged(nameof(IsIdle));
    }

    private IEnumerable<StatusItem> Collect()
    {
        foreach (var hot in _hot.Values)
            yield return new("\uE7BA", Localizer.Format("shell.status.hot", hot.Device, hot.Temp), StatusTone.Warn, _openTemperature);
        if (_progress.IsRunning)
            yield return new("\uE896", Localizer.Format("shell.status.task", _progress.Current, _progress.Percent), StatusTone.Active, _openProgress);
        var client = _ftp.Client;
        if (client.HasActiveTransfers)
            yield return new("\uE8AB", $"FTP · {client.TransferSummary} · {client.AggregateSpeedText}", StatusTone.Active, _openTransfers);
        else if (client.HasFailedTransfers)
            yield return new("\uE7BA", $"FTP · {client.TransferSummary}", StatusTone.Warn, _openTransfers);
        if (_ftp.Server.Running)
            yield return new("\uE968", Localizer.T("shell.status.ftpServer"), StatusTone.Ok, _openServer);
        if (_clip.IsRunning)
            yield return new("\uE8C8", Localizer.T("shell.status.clipboard"), StatusTone.Ok, _openClip);
        if (_ddns.MonitorRunning)
            yield return new("\uE753", Localizer.T("shell.status.ddns"), StatusTone.Ok, _openDdns);
    }
}
