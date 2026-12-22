using System.Windows;
using System.Windows.Input;
using OwOWinDeployer.App.Services.Infra;
using OwOWinDeployer.App.Services.Net;
using OwOWinDeployer.Core.I18n;

namespace OwOWinDeployer.App.ViewModels.Net;

/// <summary>Host for the 网络工具 page: a left sub-nav (Ping / TCP·UDP 性能测试 / 站点安全测试 / 端口扫描) driving a
/// swapped content area, mirroring the Flutter network_tools module. Each tab is its own VM shown via a DataTemplate.</summary>
public sealed class NetworkToolsViewModel : LocalizedObject
{
    public PingToolViewModel Ping { get; } = new();
    public PerfTestViewModel Perf { get; } = new();
    public SiteTestViewModel Site { get; } = new();
    public PortScanViewModel Port { get; } = new();

    public string Title => Localizer.T("nettools.title");
    public string Subtitle => Localizer.T("nettools.subtitle");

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
        OnPropertyChanged(nameof(Subtitle));
    }

    /// <summary>Page hidden / app closing — stop any running tool so sockets/processes are released.</summary>
    public void Deactivate()
    {
        Ping.StopIfRunning();
        Perf.StopIfRunning();
        Port.StopIfRunning();
    }
}

/// <summary>Shared console-tool base: a green-on-black output buffer, run/stop state, and copy/clear. Marshals
/// appends to the UI thread and caps the buffer so a long-running test can't grow it without bound.</summary>
public abstract class NetToolViewModel : LocalizedObject
{
    private readonly System.Windows.Threading.Dispatcher _disp = Application.Current.Dispatcher;
    private int _appendCount;

    private string _output = "";
    public string OutputText { get => _output; private set => Set(ref _output, value); }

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
    protected virtual string CopyText => _output;

    public RelayCommand CopyCommand { get; }
    public RelayCommand ClearCommand { get; }
    public RelayCommand RunCommand { get; }

    protected NetToolViewModel()
    {
        CopyCommand = new RelayCommand(_ => Copy());
        ClearCommand = new RelayCommand(_ => ClearOutput());
        RunCommand = new RelayCommand(_ => OnRun());
    }

    protected abstract void OnRun();

    /// <summary>Append a raw, pre-formatted line (a trailing newline is ensured). UI-thread-marshaled.</summary>
    protected void AppendRaw(string s)
    {
        void Do()
        {
            var text = _output + (s.EndsWith('\n') ? s : s + "\n");
            if (++_appendCount % 100 == 0)
            {
                var lines = text.Split('\n');
                if (lines.Length > 500)
                    text = "... (logs truncated)\n" + string.Join('\n', lines[^200..]);
            }
            OutputText = text;
        }
        if (_disp.CheckAccess()) Do(); else _disp.Invoke(Do);
    }

    /// <summary>Append a message with a <c>[HH:mm:ss]</c> timestamp prefix.</summary>
    protected void Log(string msg) => AppendRaw($"[{DateTime.Now:HH:mm:ss}] {msg}");

    protected void ClearBuffer() { _output = ""; OnPropertyChanged(nameof(OutputText)); }
    public virtual void ClearOutput() { ClearBuffer(); }

    private void Copy()
    {
        var text = CopyText;
        if (text.Length == 0) return;
        try { Clipboard.SetText(text); } catch { return; }
        ToastService.TryShow(Localizer.T("nettools.title"), Localizer.T("nettools.copyOk"));
    }

    protected override void OnCultureChanged()
    {
        base.OnCultureChanged();
        OnPropertyChanged(nameof(RunLabel));
    }
}

// ── Ping ─────────────────────────────────────────────────────────────────────
public sealed class PingToolViewModel : NetToolViewModel
{
    private CancellationTokenSource? _cts;

    private string _host = "8.8.8.8";
    public string HostText { get => _host; set => Set(ref _host, value); }

    private string _count = "4";
    public string CountText { get => _count; set => Set(ref _count, value); }

    protected override string IdleLabelKey => "nettools.act.run";

    protected override void OnRun()
    {
        if (IsRunning) { StopIfRunning(); return; }
        var err = NetInputRules.ValidateHostTarget(HostText, Localizer.T("nettools.field.host"))
                  ?? NetInputRules.ValidatePositiveInt(CountText, Localizer.T("nettools.field.pingCount"), 1, 9999);
        if (err != null) { AppendRaw(Localizer.Format("nettools.err.prefix", err)); return; }

        ClearOutput();
        IsRunning = true;
        _cts = new CancellationTokenSource();
        var host = NetInputRules.NormalizeHost(HostText);
        var count = int.Parse(CountText.Trim());
        _ = RunAsync(host, count, _cts.Token);
    }

    private async Task RunAsync(string host, int count, CancellationToken ct)
    {
        try { await NetProbe.PingAsync(host, count, AppendRaw, ct); }
        catch (Exception ex) { AppendRaw(Localizer.Format("nettools.failed", ex.Message)); }
        finally { IsRunning = false; }
    }

    public void StopIfRunning()
    {
        if (!IsRunning) return;
        try { _cts?.Cancel(); } catch { }
    }
}

// ── Site security test ───────────────────────────────────────────────────────
public sealed class SiteTestViewModel : NetToolViewModel
{
    private string _url = "https://google.com";
    public string UrlText { get => _url; set => Set(ref _url, value); }

    protected override string IdleLabelKey => "nettools.act.run";
    // Single non-cancellable request → the button disables instead of turning into a stop.
    public override string RunLabel => Localizer.T("nettools.act.run");

    protected override async void OnRun()
    {
        if (IsRunning) return;
        var err = NetInputRules.ValidateSiteUrl(UrlText);
        if (err != null) { AppendRaw(Localizer.Format("nettools.err.prefix", err)); return; }

        ClearOutput();
        IsRunning = true;
        try { await NetProbe.SiteTestAsync(UrlText.Trim(), Log, AppendRaw, CancellationToken.None); }
        catch (Exception ex) { Log(Localizer.Format("nettools.failed", ex.Message)); }
        finally { IsRunning = false; }
    }
}
