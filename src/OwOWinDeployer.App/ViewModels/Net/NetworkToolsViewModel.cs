using System.Collections.ObjectModel;
using System.Net.NetworkInformation;
using System.Windows;
using System.Windows.Input;
using OwOWinDeployer.App.Services.Infra;
using OwOWinDeployer.App.Services.Net;
using OwOWinDeployer.Core.I18n;

namespace OwOWinDeployer.App.ViewModels.Net;

/// <summary>Host for the 网络工具 page: tabs (Ping / TCP·UDP 性能测试 / 站点安全测试 / 端口扫描) over a swapped content area.
/// Each tab is its own VM shown via a DataTemplate.</summary>
public sealed class NetworkToolsViewModel : LocalizedObject
{
    public PingToolViewModel Ping { get; } = new();
    public PerfTestViewModel Perf { get; } = new();
    public SiteTestViewModel Site { get; } = new();
    public PortScanViewModel Port { get; } = new();

    public string Title => Localizer.T("nettools.title");

    public NetworkToolsViewModel()
    {
        _current = Ping;
        ShowPingCommand = new RelayCommand(_ => Select(0));
        ShowPerfCommand = new RelayCommand(_ => Select(1));
        ShowSiteCommand = new RelayCommand(_ => Select(2));
        ShowPortCommand = new RelayCommand(_ => Select(3));
    }

    private int _tab;
    private object _current;
    public object Current { get => _current; private set => Set(ref _current, value); }

    public bool IsPingTab => _tab == 0;
    public bool IsPerfTab => _tab == 1;
    public bool IsSiteTab => _tab == 2;
    public bool IsPortTab => _tab == 3;

    public RelayCommand ShowPingCommand { get; }
    public RelayCommand ShowPerfCommand { get; }
    public RelayCommand ShowSiteCommand { get; }
    public RelayCommand ShowPortCommand { get; }

    private void Select(int t)
    {
        _tab = t;
        Current = t switch { 1 => Perf, 2 => Site, 3 => Port, _ => (object)Ping };
        OnPropertyChanged(nameof(IsPingTab));
        OnPropertyChanged(nameof(IsPerfTab));
        OnPropertyChanged(nameof(IsSiteTab));
        OnPropertyChanged(nameof(IsPortTab));
    }

    protected override void OnCultureChanged()
    {
        base.OnCultureChanged();
        OnPropertyChanged(nameof(Title));
    }

    /// <summary>Page hidden / app closing — stop any running tool so sockets/processes are released.</summary>
    public void Deactivate()
    {
        Ping.StopIfRunning();
        Perf.StopIfRunning();
        Port.StopIfRunning();
    }
}

/// <summary>A figure shown above a tool's result. <paramref name="Tone"/> is "ok", "warn", "fail" or empty.</summary>
public sealed record Metric(string Label, string Value, string Tone = "");

/// <summary>Shared tool base: run/stop state, the figures and status of the last run, and copy/clear.</summary>
public abstract class NetToolViewModel : LocalizedObject
{
    private bool _isRunning;
    public bool IsRunning
    {
        get => _isRunning;
        protected set { if (Set(ref _isRunning, value)) { OnPropertyChanged(nameof(RunLabel)); OnPropertyChanged(nameof(IsIdle)); CommandManager.InvalidateRequerySuggested(); } }
    }
    public bool IsIdle => !_isRunning;

    /// <summary>The primary button label — flips to "stop" while running. Tools without a stop override RunningLabel.</summary>
    public virtual string RunLabel => Localizer.T(_isRunning ? RunningLabelKey : IdleLabelKey);
    protected abstract string IdleLabelKey { get; }
    protected virtual string RunningLabelKey => "nettools.act.stop";
    protected abstract string CopyText { get; }

    private IReadOnlyList<Metric> _metrics = Array.Empty<Metric>();
    public IReadOnlyList<Metric> Metrics
    {
        get => _metrics;
        protected set { if (Set(ref _metrics, value)) OnPropertyChanged(nameof(HasMetrics)); }
    }
    public bool HasMetrics => _metrics.Count > 0;

    private string _status = "";
    /// <summary>What the tool is doing or found, or why it did not start.</summary>
    public string Status { get => _status.Length > 0 ? _status : Hint; protected set { if (Set(ref _status, value)) CommandManager.InvalidateRequerySuggested(); } }
    protected virtual string Hint => "";

    private bool _isError;
    public bool IsError { get => _isError; protected set => Set(ref _isError, value); }

    protected void Fail(string error) { IsError = true; Status = error; }

    public RelayCommand CopyCommand { get; }
    public RelayCommand ClearCommand { get; }
    public RelayCommand RunCommand { get; }

    protected NetToolViewModel()
    {
        CopyCommand = new RelayCommand(_ => Copy(), _ => CopyText.Length > 0);
        ClearCommand = new RelayCommand(_ => ClearOutput(), _ => IsIdle && (CopyText.Length > 0 || HasMetrics || _status.Length > 0));
        RunCommand = new RelayCommand(_ => OnRun());
    }

    protected abstract void OnRun();

    public virtual void ClearOutput()
    {
        Metrics = Array.Empty<Metric>();
        IsError = false;
        Status = "";
    }

    private void Copy()
    {
        var text = CopyText;
        if (text.Length == 0) return;
        try { Clipboard.SetText(text); }
        catch
        {
            Bubble.Failed(Localizer.T("common.copyFailed"), "nettools.copy");
            return;
        }
        Bubble.Done(Localizer.T("nettools.copyOk"), "nettools.copy");
    }

    protected override void OnCultureChanged()
    {
        base.OnCultureChanged();
        OnPropertyChanged(nameof(RunLabel));
        OnPropertyChanged(nameof(Status));
    }
}

// ── Ping ─────────────────────────────────────────────────────────────────────
public sealed record PingRow(PingSample Sample)
{
    public int Sequence => Sample.Sequence;
    public string Address => Sample.Address.ToString();
    public string Time => Sample.Milliseconds is { } ms ? $"{ms} ms" : "—";
    public string Ttl => Sample.Ttl?.ToString() ?? "—";
    public bool Ok => Sample.Status == IPStatus.Success;
    public string Result => Sample.Status switch
    {
        IPStatus.Success => Localizer.T("nettools.ping.ok"),
        IPStatus.TimedOut => Localizer.T("nettools.ping.timeout"),
        IPStatus.DestinationHostUnreachable or IPStatus.DestinationNetworkUnreachable
            or IPStatus.DestinationUnreachable or IPStatus.DestinationPortUnreachable => Localizer.T("nettools.ping.unreachable"),
        var other => other.ToString(),
    };
}

public sealed class PingToolViewModel : NetToolViewModel
{
    private CancellationTokenSource? _cts;

    private string _host = "8.8.8.8";
    public string HostText { get => _host; set => Set(ref _host, value); }

    private string _count = "4";
    public string CountText { get => _count; set => Set(ref _count, value); }

    public ObservableCollection<PingRow> Rows { get; } = new();
    public bool HasRows => Rows.Count > 0;

    private double[] _latency = Array.Empty<double>();
    /// <summary>Round-trip times of the replies, for the chart.</summary>
    public double[] Latency { get => _latency; private set { if (Set(ref _latency, value)) OnPropertyChanged(nameof(HasChart)); } }
    // A line needs two points, and round trips of 0 ms (this machine) draw nothing worth looking at.
    public bool HasChart => _latency.Length > 1 && _latency.Max() > 0;

    protected override string IdleLabelKey => "nettools.act.run";
    protected override string CopyText => Rows.Count == 0 ? "" : string.Join(Environment.NewLine,
        Rows.Select(r => $"{r.Sequence}\t{r.Address}\t{r.Time}\tTTL {r.Ttl}\t{r.Result}")
            .Concat(Metrics.Select(m => $"{m.Label}: {m.Value}")));

    protected override void OnRun()
    {
        if (IsRunning) { StopIfRunning(); return; }
        var err = NetInputRules.ValidateHostTarget(HostText, Localizer.T("nettools.field.host"))
                  ?? NetInputRules.ValidatePositiveInt(CountText, Localizer.T("nettools.field.pingCount"), 1, 9999);
        if (err != null) { Fail(err); return; }

        ClearOutput();
        _ = RunAsync(NetInputRules.NormalizeHost(HostText), int.Parse(CountText.Trim()));
    }

    private async Task RunAsync(string host, int count)
    {
        IsRunning = true;
        Status = Localizer.Format("nettools.ping.running", host);
        var cts = _cts = new CancellationTokenSource();
        try
        {
            await NetProbe.PingAsync(host, count, Add, cts.Token);
            Bubble.Done(Localizer.Format("nettools.ping.done", host), "nettools.ping");
        }
        catch (OperationCanceledException) { Bubble.Done(Localizer.Format("nettools.ping.stopped", host), "nettools.ping"); }
        catch (Exception ex) { Bubble.Failed(Localizer.Format("nettools.failed", ex.InnerException?.Message ?? ex.Message), "nettools.ping"); }
        finally { Status = ""; IsRunning = false; }
    }

    private void Add(PingSample sample)
    {
        Rows.Add(new PingRow(sample));
        Latency = Rows.Where(r => r.Sample.Milliseconds != null).Select(r => (double)r.Sample.Milliseconds!.Value).ToArray();
        OnPropertyChanged(nameof(HasRows));
        Summarize();
    }

    private void Summarize()
    {
        if (Rows.Count == 0) return;
        var s = PingSummary.Of(Rows.Select(r => r.Sample).ToList());
        string Ms(long value) => s.Received == 0 ? "—" : $"{value} ms";
        Metrics = new Metric[]
        {
            new(Localizer.T("nettools.metric.replies"), $"{s.Received} / {s.Sent}"),
            new(Localizer.T("nettools.metric.loss"), $"{s.LossPercent}%", s.LossPercent == 0 ? "ok" : s.Received == 0 ? "fail" : "warn"),
            new(Localizer.T("nettools.metric.min"), Ms(s.Min)),
            new(Localizer.T("nettools.metric.avg"), Ms(s.Average)),
            new(Localizer.T("nettools.metric.max"), Ms(s.Max)),
        };
    }

    public override void ClearOutput()
    {
        base.ClearOutput();
        Rows.Clear();
        Latency = Array.Empty<double>();
        OnPropertyChanged(nameof(HasRows));
    }

    public void StopIfRunning() => _cts?.Cancel();

    protected override void OnCultureChanged()
    {
        base.OnCultureChanged();
        var samples = Rows.Select(r => r.Sample).ToList();
        Rows.Clear();
        foreach (var sample in samples) Rows.Add(new PingRow(sample));
        Summarize();
    }
}

// ── Site security test ───────────────────────────────────────────────────────
public sealed record HeaderRow(string Name, string Value, bool Present = true);

public sealed class SiteTestViewModel : NetToolViewModel
{
    private SiteResult? _result;

    private string _url = "https://google.com";
    public string UrlText { get => _url; set => Set(ref _url, value); }

    public IReadOnlyList<HeaderRow> Security => _result == null ? Array.Empty<HeaderRow>()
        : SiteResult.SecurityHeaders.Select(name => _result.Protection(name) is { } value
            ? new HeaderRow(name, value) : new HeaderRow(name, Localizer.T("nettools.site.missing"), false)).ToList();
    public IReadOnlyList<HeaderRow> Headers => _result == null ? Array.Empty<HeaderRow>()
        : _result.Headers.Select(h => new HeaderRow(h.Key, h.Value)).ToList();
    public bool HasResult => _result != null;

    protected override string IdleLabelKey => "nettools.act.run";
    // Single non-cancellable request → the button disables instead of turning into a stop.
    public override string RunLabel => Localizer.T("nettools.act.run");

    protected override string CopyText => _result == null ? "" : string.Join(Environment.NewLine,
        Metrics.Select(m => $"{m.Label}: {m.Value}").Prepend(_result.FinalUrl.ToString()).Append("")
            .Concat(Headers.Select(h => $"{h.Name}: {h.Value}")));

    protected override async void OnRun()
    {
        if (IsRunning) return;
        var err = NetInputRules.ValidateSiteUrl(UrlText);
        if (err != null) { Fail(err); return; }

        ClearOutput();
        IsRunning = true;
        var url = UrlText.Trim();
        Status = Localizer.Format("nettools.site.start", url);
        try
        {
            _result = await NetProbe.SiteTestAsync(url, CancellationToken.None);
            Show();
            Bubble.Done(Localizer.T("nettools.site.checked"), "nettools.site");
        }
        catch (Exception ex)
        {
            Status = "";
            Bubble.Failed(Localizer.Format("nettools.failed", ex.InnerException?.Message ?? ex.Message), "nettools.site");
        }
        finally { IsRunning = false; }
    }

    private void Show()
    {
        if (_result == null) return;
        var encrypted = _result.FinalUrl.Scheme == Uri.UriSchemeHttps;
        var present = Security.Count(r => r.Present);
        var all = SiteResult.SecurityHeaders.Length;
        Metrics = new Metric[]
        {
            new(Localizer.T("nettools.metric.code"), $"{_result.Code} {_result.Reason}", _result.Code < 400 ? "ok" : "fail"),
            new(Localizer.T("nettools.metric.responseTime"), $"{_result.Milliseconds} ms"),
            new(Localizer.T("nettools.metric.transport"), encrypted ? "HTTPS" : "HTTP", encrypted ? "ok" : "warn"),
            new(Localizer.T("nettools.site.security"), $"{present} / {all}", present == all ? "ok" : "warn"),
        };
        Status = Localizer.Format("nettools.site.done", _result.FinalUrl);
        Raise();
    }

    private void Raise()
    {
        OnPropertyChanged(nameof(Security));
        OnPropertyChanged(nameof(Headers));
        OnPropertyChanged(nameof(HasResult));
    }

    public override void ClearOutput()
    {
        base.ClearOutput();
        _result = null;
        Raise();
    }

    protected override void OnCultureChanged()
    {
        base.OnCultureChanged();
        Show();
    }
}
