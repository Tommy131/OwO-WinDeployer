using System.Collections.ObjectModel;
using System.Diagnostics;
using System.Windows.Threading;
using OwOWinDeployer.Core.I18n;

namespace OwOWinDeployer.App.ViewModels.Sys;

public sealed record DetailFact(string Label, string Value);

public sealed record DetailAction(string Text, RelayCommand Command);

/// <summary>What opens behind one line of the system overview: its facts, for processor and memory the programs that use
/// most of it, and where to go from there. Refreshed every two seconds while the window is open.</summary>
public sealed class HardwareDetailViewModel : ObservableObject
{
    private const int TopCount = 5;
    private readonly Func<IEnumerable<DetailFact>> _facts;
    private readonly bool _byCpu, _byMemory;
    private readonly DispatcherTimer _timer = new() { Interval = TimeSpan.FromSeconds(2) };
    private Dictionary<int, TimeSpan> _before = new();
    private long _beforeAt;
    private bool _busy;

    public string Title { get; }
    public ObservableCollection<DetailFact> Facts { get; } = new();
    public ObservableCollection<DetailFact> Top { get; } = new();
    public bool HasTop => _byCpu || _byMemory;
    public string TopTitle => Localizer.T(_byCpu ? "sysov.detail.topCpu" : "sysov.detail.topMemory");
    public string Note { get; init; } = "";
    public IReadOnlyList<DetailAction> Actions { get; init; } = Array.Empty<DetailAction>();

    public HardwareDetailViewModel(string title, Func<IEnumerable<DetailFact>> facts, bool byCpu = false, bool byMemory = false)
    {
        (Title, _facts, _byCpu, _byMemory) = (title, facts, byCpu, byMemory);
        _timer.Tick += (_, _) => Refresh();
        Fill(Facts, facts());
    }

    public void Start() { Refresh(); _timer.Start(); }
    public void Stop() => _timer.Stop();

    private async void Refresh()
    {
        Fill(Facts, _facts());
        if (!HasTop || _busy) return;
        _busy = true;
        try
        {
            var top = await Task.Run(ReadTop);
            if (top.Count > 0) Fill(Top, top);
        }
        catch (Exception e) when (e is InvalidOperationException or System.ComponentModel.Win32Exception) { }   // the list comes again in two seconds
        finally { _busy = false; }
    }

    // Replaces only what changed, so that a screen reader or a selection is not thrown back every two seconds.
    private static void Fill(ObservableCollection<DetailFact> shown, IEnumerable<DetailFact> now)
    {
        var list = now.ToList();
        for (var i = 0; i < list.Count; i++)
            if (i == shown.Count) shown.Add(list[i]);
            else if (shown[i] != list[i]) shown[i] = list[i];
        while (shown.Count > list.Count) shown.RemoveAt(shown.Count - 1);
    }

    private List<DetailFact> ReadTop()
    {
        var now = Stopwatch.GetTimestamp();
        var spent = new Dictionary<int, TimeSpan>();
        var rows = new List<(string Name, double Amount)>();
        var elapsed = _beforeAt == 0 ? 0 : Stopwatch.GetElapsedTime(_beforeAt, now).TotalSeconds * Environment.ProcessorCount;
        foreach (var process in Process.GetProcesses())
            using (process)
                try
                {
                    if (process.Id == 0) continue;   // idle time
                    if (_byMemory) { rows.Add((process.ProcessName, process.WorkingSet64)); continue; }
                    var total = process.TotalProcessorTime;
                    spent[process.Id] = total;
                    if (elapsed > 0 && _before.TryGetValue(process.Id, out var old) && total >= old)
                        rows.Add((process.ProcessName, (total - old).TotalSeconds / elapsed * 100));
                }
                catch (Exception e) when (e is InvalidOperationException or System.ComponentModel.Win32Exception) { }   // ended, or protected by Windows
        (_before, _beforeAt) = (spent, now);
        return Rank(rows, _byMemory);
    }

    /// <summary>One line per program, however many processes it runs, the largest first.</summary>
    internal static List<DetailFact> Rank(IEnumerable<(string Name, double Amount)> rows, bool memory)
        => rows.GroupBy(r => r.Name, StringComparer.OrdinalIgnoreCase).Select(g => (Name: g.Key, Amount: g.Sum(r => r.Amount)))
            .Where(r => r.Amount > 0).OrderByDescending(r => r.Amount).Take(TopCount)
            .Select(r => new DetailFact(r.Name, memory ? SystemOverviewViewModel.Gb((long)r.Amount) : $"{r.Amount:0.0}%")).ToList();
}
