using System.Windows;
using OwOWinDeployer.App.Services.Net;
using OwOWinDeployer.Core.I18n;

namespace OwOWinDeployer.App.ViewModels.Net;

/// <summary>The TCP/UDP 性能测试 tab: drives a <see cref="PerfTester"/> and surfaces the live totals, per-second
/// rates and 30-point chart histories the view binds to.</summary>
public sealed class PerfTestViewModel : NetToolViewModel
{
    private const int HistoryLen = 30;
    private readonly System.Windows.Threading.Dispatcher _disp = Application.Current?.Dispatcher ?? System.Windows.Threading.Dispatcher.CurrentDispatcher;
    private readonly PerfTester _tester = new();

    private readonly List<double> _sendPkt = new();
    private readonly List<double> _recvPkt = new();
    private readonly List<double> _sendMb = new();
    private readonly List<double> _recvMb = new();

    // ── inputs ──────────────────────────────────────────────────────────────
    // A client needs somewhere to send to, a server listens on every address unless told otherwise.
    private const string ClientHost = "127.0.0.1", ServerHost = "0.0.0.0";
    private string _host = ClientHost;
    public string HostText { get => _host; set => Set(ref _host, value); }
    private string _port = "8088";
    public string PortText { get => _port; set => Set(ref _port, value); }
    private string _connections = "10";
    public string ConnectionsText { get => _connections; set => Set(ref _connections, value); }
    private string _interval = "50";
    public string IntervalText { get => _interval; set => Set(ref _interval, value); }
    private string _dataSize = "1024";
    public string DataSizeText { get => _dataSize; set => Set(ref _dataSize, value); }
    private string _seconds = "30";
    public string SecondsText { get => _seconds; set => Set(ref _seconds, value); }
    private string _limitMb = "1024";
    public string LimitText { get => _limitMb; set => Set(ref _limitMb, value); }

    public string[] ProtocolOptions { get; } = { "TCP", "UDP" };
    private int _protocolIndex;
    public int ProtocolIndex { get => _protocolIndex; set => Set(ref _protocolIndex, value); }
    private bool Udp => _protocolIndex == 1;

    private int _modeIndex;
    public int ModeIndex
    {
        get => _modeIndex;
        set { if (!Set(ref _modeIndex, value)) return; if (_host is ClientHost or ServerHost) HostText = Server ? ServerHost : ClientHost; OnPropertyChanged(nameof(IsClientMode)); OnPropertyChanged(nameof(HostLabel)); OnPropertyChanged(nameof(RunLabel)); }
    }
    public bool IsClientMode => _modeIndex == 0;
    private bool Server => _modeIndex == 1;

    public string HostLabel => Localizer.T(IsClientMode ? "nettools.field.host" : "nettools.field.listen");

    protected override string IdleLabelKey => "nettools.act.run";   // unused; RunLabel is overridden
    public override string RunLabel => IsRunning
        ? Localizer.T("nettools.act.stop")
        : Localizer.T(Server ? "nettools.act.startMonitor" : "nettools.act.startSend");

    // ── live metrics ────────────────────────────────────────────────────────
    private long _totalSendPkt, _totalRecvPkt, _totalSendBytes, _totalRecvBytes;

    public double[] SendPktSeries { get; private set; } = Array.Empty<double>();
    public double[] RecvPktSeries { get; private set; } = Array.Empty<double>();
    public double[] SendSpeedSeries { get; private set; } = Array.Empty<double>();
    public double[] RecvSpeedSeries { get; private set; } = Array.Empty<double>();

    public string SendPktBadge => $"{Last(_sendPkt):F0} /s";
    public string RecvPktBadge => $"{Last(_recvPkt):F0} /s";
    public string SendSpeedBadge => $"{Last(_sendMb):F1} MB/s";
    public string RecvSpeedBadge => $"{Last(_recvMb):F1} MB/s";

    private string _log = "";
    /// <summary>What the test reported, newest last.</summary>
    public string LogText { get => _log; private set => Set(ref _log, value); }
    protected override string CopyText => _log;
    protected override string Hint => Localizer.T("nettools.perf.hint");

    public PerfTestViewModel()
    {
        _tester.Message += Log;
        _tester.Tick += OnTick;
        _tester.Ended += OnEnded;
    }

    protected override void OnRun()
    {
        if (IsRunning) { StopIfRunning(); return; }

        var portErr = NetInputRules.ValidatePositiveInt(PortText, Localizer.T("nettools.field.port"), 1, 65535);
        var err = NetInputRules.ValidateHostTarget(HostText, HostLabel) ?? portErr;
        if (err == null && IsClientMode)
            err = NetInputRules.ValidatePositiveInt(ConnectionsText, Localizer.T("nettools.field.connections"), 1, 1000)
                  ?? NetInputRules.ValidatePositiveInt(IntervalText, Localizer.T("nettools.field.interval"), 1, 60000)
                  ?? NetInputRules.ValidatePositiveInt(DataSizeText, Localizer.T("nettools.field.dataSize"), 1, Udp ? 65507 : 1048576)
                  ?? NetInputRules.ValidatePositiveInt(SecondsText, Localizer.T("nettools.field.seconds"), 1, 3600)
                  ?? NetInputRules.ValidatePositiveInt(LimitText, Localizer.T("nettools.field.limit"), 1, 1048576);
        if (err != null) { Fail(err); return; }

        ClearOutput();
        IsRunning = true;
        Status = Localizer.T("nettools.perf.running");
        var host = NetInputRules.NormalizeHost(HostText);
        var port = int.Parse(PortText.Trim());
        var cfg = Server
            ? new PerfConfig(host, port, Udp, Server: true)
            : new PerfConfig(host, port, Udp, Server: false, int.Parse(ConnectionsText.Trim()), int.Parse(IntervalText.Trim()),
                int.Parse(DataSizeText.Trim()), int.Parse(SecondsText.Trim()), long.Parse(LimitText.Trim()) * 1048576);
        _tester.Start(cfg);
    }

    private void OnTick(PerfSnapshot s) => _disp.Invoke(() =>
    {
        _totalSendPkt += s.SendPkt; _totalRecvPkt += s.ReceivePkt;
        _totalSendBytes += s.SendBytes; _totalRecvBytes += s.ReceiveBytes;
        if (!s.IsRemainder)
        {
            Push(_sendPkt, s.SendPkt);
            Push(_recvPkt, s.ReceivePkt);
            Push(_sendMb, s.SendBytes / 1048576.0);
            Push(_recvMb, s.ReceiveBytes / 1048576.0);
        }

        SendPktSeries = _sendPkt.ToArray();
        RecvPktSeries = _recvPkt.ToArray();
        SendSpeedSeries = _sendMb.ToArray();
        RecvSpeedSeries = _recvMb.ToArray();
        ShowFigures();
    });

    private void ShowFigures()
    {
        Metrics = new Metric[]
        {
            new(Localizer.T("nettools.metric.sent"), FormatBytes(_totalSendBytes)),
            new(Localizer.T("nettools.metric.sentPackets"), _totalSendPkt.ToString()),
            new(Localizer.T("nettools.metric.received"), FormatBytes(_totalRecvBytes)),
            new(Localizer.T("nettools.metric.receivedPackets"), _totalRecvPkt.ToString()),
        };
        RaiseCharts();
    }

    private void RaiseCharts()
    {
        foreach (var p in new[] { nameof(SendPktSeries), nameof(RecvPktSeries), nameof(SendSpeedSeries), nameof(RecvSpeedSeries),
            nameof(SendPktBadge), nameof(RecvPktBadge), nameof(SendSpeedBadge), nameof(RecvSpeedBadge) })
            OnPropertyChanged(p);
    }

    private void Log(string message) => _disp.Invoke(() =>
    {
        var lines = (_log + $"[{DateTime.Now:HH:mm:ss}] {message}\n").Split('\n');
        LogText = string.Join('\n', lines.Length > 300 ? lines[^300..] : lines);
    });

    public override void ClearOutput()
    {
        base.ClearOutput();
        ResetMetrics();
        LogText = "";
        RaiseCharts();
    }

    private void OnEnded(string? error) => _disp.Invoke(() =>
    {
        IsRunning = false;
        if (error != null) Fail(Localizer.Format("nettools.failed", error));
        else Status = Summary("nettools.perf.finished");
        Log(Status);
    });

    private string Summary(string key) => Localizer.Format(key, FormatBytes(_totalSendBytes), FormatBytes(_totalRecvBytes));

    public void StopIfRunning()
    {
        if (!IsRunning) return;
        _tester.Stop();
        IsRunning = false;
        Status = Summary("nettools.perf.stopped");
        Log(Status);
    }

    private static void Push(List<double> list, double v)
    {
        list.Add(v);
        if (list.Count > HistoryLen) list.RemoveAt(0);
    }

    private static double Last(List<double> list) => list.Count > 0 ? list[^1] : 0;

    private void ResetMetrics()
    {
        _totalSendPkt = _totalRecvPkt = _totalSendBytes = _totalRecvBytes = 0;
        _sendPkt.Clear(); _recvPkt.Clear(); _sendMb.Clear(); _recvMb.Clear();
        SendPktSeries = RecvPktSeries = SendSpeedSeries = RecvSpeedSeries = Array.Empty<double>();
    }

    private static string FormatBytes(double b)
        => b < 1024 ? $"{(long)b} B" : b < 1048576 ? $"{b / 1024:F1} KB" : $"{b / 1048576:F1} MB";
}
