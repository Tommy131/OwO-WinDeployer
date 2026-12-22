using System.Collections.Concurrent;
using System.Collections.ObjectModel;
using System.IO;
using System.Text;
using System.Windows.Threading;
using OwOWinDeployer.App.Services.Net;
using OwOWinDeployer.Core.I18n;

namespace OwOWinDeployer.App.ViewModels.Net;

public sealed record PortRow(PortResult Result)
{
    public int Port => Result.Port;
    public string Service => PortScanner.UsualService(Result.Port);
    public bool IsOpen => Result.State == PortState.Open;
    public string StateText => Localizer.T(Result.State switch
    {
        PortState.Open => "nettools.scan.open",
        PortState.Closed => "nettools.scan.closed",
        _ => "nettools.scan.noReply",
    });
    public string TimeText => Result.State == PortState.NoReply ? "—" : $"{Result.Milliseconds} ms";
}

/// <summary>端口扫描: scans in parallel and shows open ports first; the others only on request.</summary>
public sealed class PortScanViewModel : NetToolViewModel
{
    private readonly ConcurrentQueue<PortResult> _arrived = new();
    private readonly SortedDictionary<int, PortRow> _all = new();
    private readonly DispatcherTimer _flush;
    private CancellationTokenSource? _cts;
    private int _total;

    public PortScanViewModel()
    {
        _flush = new DispatcherTimer { Interval = TimeSpan.FromMilliseconds(200) };
        _flush.Tick += (_, _) => Flush();
        ExportCommand = new RelayCommand(_ => Export(), _ => Rows.Count > 0);
        UseCommonCommand = new RelayCommand(_ => PortsText = "21-23,25,53,80,110,135,139,143,443,445,1433,3306,3389,5432,5900,5985,6379,8080,8443,27017", _ => IsIdle);
        UseWellKnownCommand = new RelayCommand(_ => PortsText = "1-1024", _ => IsIdle);
    }

    private string _host = "127.0.0.1";
    public string HostText { get => _host; set => Set(ref _host, value); }

    private string _ports = "80,443,3389,8080";
    public string PortsText { get => _ports; set => Set(ref _ports, value); }

    private string _timeout = "1000";
    public string TimeoutText { get => _timeout; set => Set(ref _timeout, value); }

    private bool _showAll;
    public bool ShowAll { get => _showAll; set { if (Set(ref _showAll, value)) Rebuild(); } }

    public ObservableCollection<PortRow> Rows { get; } = new();
    public bool HasRows => Rows.Count > 0;

    protected override string Hint => Localizer.T("nettools.scan.hint");

    private double _percent;
    public double Percent { get => _percent; private set => Set(ref _percent, value); }

    public RelayCommand ExportCommand { get; }
    public RelayCommand UseCommonCommand { get; }
    public RelayCommand UseWellKnownCommand { get; }

    protected override string IdleLabelKey => "nettools.act.scan";
    protected override string RunningLabelKey => "nettools.act.stopScan";
    protected override string CopyText => Rows.Count == 0 ? "" : Table('\t');

    protected override void OnRun()
    {
        if (IsRunning) { StopIfRunning(); return; }
        var error = NetInputRules.ValidateHostTarget(HostText, Localizer.T("nettools.field.host"))
                    ?? NetInputRules.ValidatePortList(PortsText)
                    ?? NetInputRules.ValidatePositiveInt(TimeoutText, Localizer.T("nettools.field.timeout"), 100, 10000);
        if (error != null) { Fail(error); return; }
        _ = RunAsync(NetInputRules.NormalizeHost(HostText), NetInputRules.ParsePortList(PortsText), int.Parse(TimeoutText.Trim()));
    }

    public async Task RunAsync(string host, List<int> ports, int timeoutMs)
    {
        ClearOutput();
        _total = ports.Count;
        IsRunning = true;
        var cts = _cts = new CancellationTokenSource();
        _flush.Start();
        try
        {
            var address = await PortScanner.ResolveAsync(host, cts.Token);
            await Task.Run(() => PortScanner.ScanAsync(address, ports, TimeSpan.FromMilliseconds(timeoutMs), _arrived.Enqueue, cts.Token));
            Finish("nettools.scan.done");
        }
        catch (OperationCanceledException) { Finish("nettools.scan.stopped"); }
        catch (Exception e) { Fail(e.Message); }
        finally { _flush.Stop(); IsRunning = false; }
    }

    private void Finish(string key)
    {
        Flush();
        Status = Localizer.Format(key, _all.Count, Count(PortState.Open), Count(PortState.Closed), Count(PortState.NoReply));
        Summarize();
    }

    private int Count(PortState state) => _all.Values.Count(r => r.Result.State == state);

    private void Summarize() => Metrics = _all.Count == 0 ? Array.Empty<Metric>() : new Metric[]
    {
        new(Localizer.T("nettools.scan.open"), Count(PortState.Open).ToString(), Count(PortState.Open) > 0 ? "ok" : ""),
        new(Localizer.T("nettools.scan.closed"), Count(PortState.Closed).ToString()),
        new(Localizer.T("nettools.scan.noReply"), Count(PortState.NoReply).ToString()),
    };

    private void Flush()
    {
        while (_arrived.TryDequeue(out var result))
        {
            var row = new PortRow(result);
            _all[result.Port] = row;
            if (row.IsOpen || ShowAll) Insert(row);
        }
        Percent = _total == 0 ? 0 : _all.Count * 100.0 / _total;
        Status = Localizer.Format("nettools.scan.running", _all.Count, _total, Count(PortState.Open));
        Summarize();
        OnPropertyChanged(nameof(HasRows));
    }

    private void Insert(PortRow row)
    {
        int low = 0, high = Rows.Count;
        while (low < high)
        {
            var middle = (low + high) / 2;
            if (Rows[middle].Port < row.Port) low = middle + 1; else high = middle;
        }
        Rows.Insert(low, row);
    }

    private void Rebuild()
    {
        Rows.Clear();
        foreach (var row in _all.Values.Where(r => ShowAll || r.IsOpen)) Rows.Add(row);
        OnPropertyChanged(nameof(HasRows));
    }

    public override void ClearOutput()
    {
        base.ClearOutput();
        _arrived.Clear();
        _all.Clear();
        Rows.Clear();
        Percent = 0;
        OnPropertyChanged(nameof(HasRows));
    }

    private string Table(char separator)
    {
        var text = new StringBuilder();
        text.AppendLine(string.Join(separator, Localizer.T("nettools.field.port"), Localizer.T("nettools.scan.service"), Localizer.T("nettools.scan.state"), Localizer.T("nettools.scan.time")));
        foreach (var r in Rows) text.AppendLine(string.Join(separator, r.Port, r.Service, r.StateText, r.Result.State == PortState.NoReply ? "" : r.Result.Milliseconds));
        return text.ToString();
    }

    private void Export()
    {
        var dialog = new Microsoft.Win32.SaveFileDialog { Filter = "CSV|*.csv", FileName = $"ports-{HostText.Trim().Replace(':', '_')}.csv" };
        if (dialog.ShowDialog() != true) return;
        // The BOM makes Excel read the translated headings correctly.
        try { File.WriteAllText(dialog.FileName, Table(','), new UTF8Encoding(true)); }
        catch (Exception e) { Fail(e.Message); }
    }

    public void StopIfRunning() => _cts?.Cancel();

    protected override void OnCultureChanged() { base.OnCultureChanged(); Rebuild(); Summarize(); }
}
