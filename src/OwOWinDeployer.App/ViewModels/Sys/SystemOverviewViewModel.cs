using System.Collections.ObjectModel;
using System.Security.Principal;
using System.Windows.Threading;
using OwOWinDeployer.App.Services;
using OwOWinDeployer.Core.Engine;
using OwOWinDeployer.Core.I18n;

namespace OwOWinDeployer.App.ViewModels.Sys;

public sealed class DiskRowViewModel
{
    public string Drive { get; init; } = "";
    public string Label { get; init; } = "";
    public string Text { get; init; } = "";
    public double UsedPercent { get; init; }
    public bool Low { get; init; }   // < 10% free
    public long SizeBytes { get; init; }
    public long FreeBytes { get; init; }
    public string Tip => Localizer.Format("sysov.disk.tip", UsedPercent.ToString("0"), SystemOverviewViewModel.Gb(SizeBytes - FreeBytes), SystemOverviewViewModel.Gb(FreeBytes));
    public string Spoken => $"{Drive} {Label}, {Text}";
    public string BarLevel => UsedPercent >= 90 ? "crit" : UsedPercent >= 80 ? "warn" : "ok";
}

public sealed class PhysDiskRowViewModel
{
    public string Name { get; init; } = "";
    public string Detail { get; init; } = "";
    public string Spoken => $"{Name}, {Detail}, {Health}";
    public string Health { get; init; } = "";
    /// <summary>The word Windows reports, which decides the colour; <see cref="Health"/> is what is shown.</summary>
    public string RawHealth { get; init; } = "";
    public bool Healthy { get; init; }
    public string HealthKind
    {
        get
        {
            if (Healthy) return "ok";
            if (RawHealth.Contains("Unhealthy", StringComparison.OrdinalIgnoreCase)
                || RawHealth.Contains("Fail", StringComparison.OrdinalIgnoreCase)
                || RawHealth.Contains("Critical", StringComparison.OrdinalIgnoreCase))
                return "crit";
            return "warn";
        }
    }
    public string HealthGlyph => HealthKind switch { "crit" => "\uEA39", "warn" => "\uE7BA", _ => "" };
    public bool HasHealthGlyph => HealthGlyph.Length > 0;
    public string? DeviceId { get; init; }
    public string? Bus { get; init; }

    /// <summary>True for hot-pluggable drives (USB / FireWire / card reader) — surfaces the 弹出 button so the
    /// device can be safely removed without leaving the app.</summary>
    public bool IsRemovable => DeviceEject.IsRemovableBus(Bus);

    /// <summary>Classify a physical disk into a concise type, preferring the interface (NVMe / USB) over the
    /// raw media type, so an NVMe SSD reads "NVMe" (not "SSD") and an external drive reads "USB". Shown in the
    /// card's left detail line.</summary>
    public static string Classify(string? media, string? bus)
    {
        var b = (bus ?? "").Trim();
        var m = (media ?? "").Trim();
        if (b.Equals("USB", StringComparison.OrdinalIgnoreCase) || b == "1394") return "USB";
        if (b.Equals("NVMe", StringComparison.OrdinalIgnoreCase)) return "NVMe";
        if (m.Equals("SSD", StringComparison.OrdinalIgnoreCase)) return "SSD";
        if (m.Equals("HDD", StringComparison.OrdinalIgnoreCase)) return "HDD";
        if (m.Equals("SCM", StringComparison.OrdinalIgnoreCase)) return "SCM";
        if (b.Length > 0 && !b.Equals("Unknown", StringComparison.OrdinalIgnoreCase)) return b;   // SD / MMC / virtual …
        return m.Length > 0 ? m : Localizer.T("common.unknown");
    }
}

/// <summary>One line of the performance card. The same three or four objects stay for the life of the page, so that a new
/// reading does not take the focus or an open tooltip away.</summary>
public sealed class PerformanceRowViewModel : ObservableObject
{
    public PerformanceRowViewModel(string kind) => Kind = kind;
    public string Kind { get; }

    private string _name = "", _detail = "", _value = "—", _tip = "";
    public string Name { get => _name; set { if (Set(ref _name, value)) OnPropertyChanged(nameof(Spoken)); } }
    public string Detail { get => _detail; set => Set(ref _detail, value); }
    public string Value { get => _value; set { if (Set(ref _value, value)) OnPropertyChanged(nameof(Spoken)); } }
    public string Tip { get => _tip; set => Set(ref _tip, value); }
    public string Spoken => $"{Name}, {Value}";

    private double _percent;
    public double Percent { get => _percent; set => Set(ref _percent, value); }
    public bool HasBar { get; init; } = true;

    private bool _isHigh, _isShown;
    public bool IsHigh { get => _isHigh; set => Set(ref _isHigh, value); }
    public bool IsShown { get => _isShown; set => Set(ref _isShown, value); }
}

/// <summary>The "系统概览" page: a one-glance health board — OS, CPU, RAM, drives (+ SMART), battery,
/// Windows activation — plus live CPU/memory/power telemetry and a one-click software-inventory export.
/// CPU/memory/power refresh on a 2-second timer while the page is visible (see <see cref="StartLive"/>).</summary>
public sealed class SystemOverviewViewModel : LocalizedObject
{
    public ObservableCollection<DiskRowViewModel> Disks { get; } = new();
    public ObservableCollection<PhysDiskRowViewModel> PhysicalDisks { get; } = new();
    public IReadOnlyList<PerformanceRowViewModel> Performance { get; }
    private readonly PerformanceRowViewModel _cpuRow = new("cpu") { IsShown = true }, _gpuRow = new("gpu"),
        _memoryRow = new("memory") { IsShown = true }, _powerRow = new("power") { HasBar = false };
    public RelayCommand RefreshCommand { get; }
    public RelayCommand ExportInventoryCommand { get; }
    public RelayCommand ShowSmartCommand { get; }
    public RelayCommand EjectCommand { get; }
    public RelayCommand ShowDetailCommand { get; }
    public RelayCommand ShowDiskCommand { get; }

    // What the page shows of other pages; the shell fills it in.
    public Deploy.InstallCenterViewModel? Install { get; init; }
    public Link.MyDevicesViewModel? Devices { get; init; }
    /// <summary>Opens the page with this key.</summary>
    public RelayCommand? OpenCommand { get; set; }
    public ObservableCollection<NavItemViewModel> Shortcuts { get; } = new();
    public bool HasShortcuts => Shortcuts.Count > 0;
    private bool _showDevices;
    public bool ShowDevices { get => _showDevices; private set => Set(ref _showDevices, value); }

    private static readonly string[] ShortcutPages = { "nav.processes", "nav.startup", "nav.diskClean", "nav.maintenance", "nav.backup" };
    private readonly HashSet<string> _pages = new();

    /// <summary>Offers only pages that the side bar shows as well.</summary>
    internal void SetPages(IReadOnlyCollection<NavItemViewModel> visible)
    {
        _pages.Clear();
        foreach (var page in visible) if (page.PageKey is { } key) _pages.Add(key);
        Shortcuts.Clear();
        foreach (var key in ShortcutPages)
            if (visible.FirstOrDefault(p => p.PageKey == key) is { } page) Shortcuts.Add(page);
        ShowDevices = _pages.Contains("nav.devices");
        OnPropertyChanged(nameof(HasShortcuts));
    }

    private DispatcherTimer? _timer;
    private bool _sampling;
    private static readonly bool Elevated = IsElevated();

    public SystemOverviewViewModel()
    {
        RefreshCommand = new RelayCommand(_ => _ = LoadAsync());
        ExportInventoryCommand = new RelayCommand(_ => _ = ExportInventoryAsync());
        ShowSmartCommand = new RelayCommand(p =>
        {
            if (p is PhysDiskRowViewModel r)
                ModalWindow.Show(new SmartDialog(r.Name, r.DeviceId));
        });
        EjectCommand = new RelayCommand(p => { if (p is PhysDiskRowViewModel r) _ = EjectAsync(r); });
        ShowDetailCommand = new RelayCommand(p => ModalWindow.Show(new HardwareDetailDialog(Detail(p as string ?? ""))));
        ShowDiskCommand = new RelayCommand(p => { if (p is DiskRowViewModel d) ModalWindow.Show(new HardwareDetailDialog(DiskDetail(d))); });
        NameRows();
        Performance = new[] { _cpuRow, _gpuRow, _memoryRow, _powerRow };
        _ = LoadAsync();
    }

    /// <summary>Safely eject a removable drive, then show a themed result popup: green when removed, amber with
    /// the reason when Windows vetoes it (device still in use). On success the device's cards are removed from the
    /// page immediately (see <see cref="RemoveDiskFromView"/>).</summary>
    private async Task EjectAsync(PhysDiskRowViewModel row)
    {
        if (!int.TryParse(row.DeviceId, out var idx))
        {
            ShowEjectResult(false, row.Name, Localizer.T("sysov.eject.noIndex"));
            return;
        }

        // Capture the disk's drive letters BEFORE ejecting — afterwards they're gone, so we couldn't look them up.
        var letters = await Task.Run(() => DeviceEject.VolumesOnDrive(idx));

        var result = await Task.Run(() => DeviceEject.Eject(idx));
        switch (result.Status)
        {
            case DeviceEject.EjectStatus.Success:
                AuditLog.Action($"已安全弹出设备：{row.Name}");
                RemoveDiskFromView(row, letters);
                ShowEjectResult(true, row.Name, Localizer.T("sysov.eject.success"));
                break;
            case DeviceEject.EjectStatus.NotFound:
                // Already gone — just drop it from the view.
                RemoveDiskFromView(row, letters);
                ShowEjectResult(false, row.Name, Localizer.T("sysov.eject.notFound"));
                break;
            default:   // Busy / Failed
                AuditLog.App($"弹出设备失败：{row.Name} — {result.Reason}");
                // Busy means something holds the device open — offer to force-dismount and retry.
                var allowForce = result.Status == DeviceEject.EjectStatus.Busy;
                var dlg = new EjectResultDialog(false, row.Name, result.Reason ?? Localizer.T("sysov.eject.busyFallback"), allowForce);
                ModalWindow.Show(dlg);
                if (dlg.ForceRequested) await ForceEjectAsync(row, idx, letters);
                break;
        }
    }

    /// <summary>Force-dismount the drive's volumes and retry the eject, after the user accepted the data-loss
    /// risk in the busy dialog.</summary>
    private async Task ForceEjectAsync(PhysDiskRowViewModel row, int idx, IReadOnlyList<char> letters)
    {
        var forced = await Task.Run(() => DeviceEject.ForceEject(idx));
        if (forced.Status == DeviceEject.EjectStatus.Success)
        {
            AuditLog.Action($"已强制弹出设备：{row.Name}");
            RemoveDiskFromView(row, letters);
            ShowEjectResult(true, row.Name, Localizer.T("sysov.eject.forced"));
        }
        else
        {
            AuditLog.App($"强制弹出设备失败：{row.Name} — {forced.Reason}");
            ShowEjectResult(false, row.Name, forced.Reason ?? Localizer.T("sysov.eject.forceFail"));
        }
    }

    /// <summary>Remove an ejected disk from the page right away — its physical-disk card and each of its drive-letter
    /// cards — instead of reloading (the PnP removal lags, so a reload could momentarily re-list the gone device).</summary>
    private void RemoveDiskFromView(PhysDiskRowViewModel row, IReadOnlyList<char> letters)
    {
        PhysicalDisks.Remove(row);
        foreach (var letter in letters)
        {
            var key = letter + ":";
            foreach (var d in Disks.Where(d => string.Equals(d.Drive, key, StringComparison.OrdinalIgnoreCase)).ToList())
                Disks.Remove(d);
        }
    }

    private static void ShowEjectResult(bool success, string name, string message)
        => ModalWindow.Show(new EjectResultDialog(success, name, message));

    private bool _isLoading;
    public bool IsLoading { get => _isLoading; set { if (Set(ref _isLoading, value)) OnPropertyChanged(nameof(IsReady)); } }
    public bool IsReady => !_isLoading;

    public string ComputerName => Environment.MachineName;
    private string _headline = Environment.UserName;
    /// <summary>The Windows account, the edition of Windows and how long it has been running.</summary>
    public string Headline { get => _headline; private set => Set(ref _headline, value); }
    public bool HasDisks => _lastInfo != null || Disks.Count > 0;
    public bool HasPhysicalDisks => PhysicalDisks.Count > 0;

    private string _inventoryNote = "";
    public string InventoryNote { get => _inventoryNote; set { if (Set(ref _inventoryNote, value)) OnPropertyChanged(nameof(HasInventoryNote)); } }
    public bool HasInventoryNote => _inventoryNote.Length > 0;

    // ── live timer ──────────────────────────────────────────────────────────
    public void StartLive()
    {
        _timer ??= new DispatcherTimer { Interval = TimeSpan.FromSeconds(2) };
        _timer.Tick -= OnTick;
        _timer.Tick += OnTick;
        Tick();
        _timer.Start();
    }

    public void StopLive() => _timer?.Stop();

    private void OnTick(object? sender, EventArgs e) => Tick();

    private async void Tick()
    {
        if (_sampling) return;
        _sampling = true;
        try
        {
            var hw = await Task.Run(HardwareMonitor.Sample);
            ApplyLive(hw);
        }
        catch { /* sensor read can throw transiently */ }
        finally { _sampling = false; }
    }

    private HwSample _now = new();

    private void ApplyLive(HwSample hw)
    {
        _now = hw;
        if (hw.CpuLoad is double load) SetCpu(load);
        if (hw.GpuLoad != null || hw.GpuTemp is > 0)
        {
            _gpuRow.Name = Localizer.T("sysov.gpu.label");
            _gpuRow.Detail = hw.GpuName ?? "";
            _gpuRow.Value = hw.GpuLoad is double gpu ? $"{gpu:0}%" : Degrees(hw.GpuTemp!.Value);
            _gpuRow.Percent = hw.GpuLoad ?? 0;
            _gpuRow.Tip = Lines(hw.GpuName, hw.GpuTemp is > 0 ? Pair("sysov.smart.temperature", Degrees(hw.GpuTemp.Value)) : null, GpuMemory() is { } used ? Pair("sysov.detail.videoMemory", used) : null);
            _gpuRow.IsShown = true;
        }
        if (hw.MemUsedGb is double usedGb && hw.MemAvailGb is double free && usedGb + free > 0) SetMemory(usedGb, usedGb + free);

        var power = PowerByDevice();
        _powerRow.IsShown = power.Count > 0;
        if (power.Count == 0) return;
        _powerRow.Name = Localizer.T("sysov.power");
        _powerRow.Detail = Localizer.T(power.Any(p => p.Kind == PowerKind.Cpu) ? "sysov.power.total" : "sysov.power.measured");
        _powerRow.Value = $"{power.Sum(p => p.Watts):0.0} W";
        _powerRow.Tip = Lines(power.Select(p => $"{KindName(p.Kind)}  {p.Watts:0.0} W").ToArray());
    }

    private void SetCpu(double load)
    {
        _cpuRow.Name = Localizer.T("sysov.proc");
        _cpuRow.Detail = _lastInfo?.CpuName ?? "";
        _cpuRow.Value = $"{load:0}%";
        _cpuRow.Percent = load;
        // Without administrator rights an AMD processor reports 0 degrees; that is no reading.
        _cpuRow.Tip = Lines(_lastInfo?.CpuName, _now.CpuTemp is > 0 ? Pair("sysov.smart.temperature", Degrees(_now.CpuTemp.Value)) : null,
            _now.CpuClockMhz is > 0 ? Pair("sysov.detail.clock", Clock(_now.CpuClockMhz.Value)) : null);
    }

    private double _usedGb, _totalGb;
    private void SetMemory(double usedGb, double totalGb)
    {
        if (totalGb <= 0) return;
        (_usedGb, _totalGb) = (Math.Clamp(usedGb, 0, totalGb), totalGb);
        var percent = _usedGb / totalGb * 100;
        _memoryRow.Name = Localizer.T("sysov.mem.label");
        _memoryRow.Detail = $"{_usedGb:0.0} / {totalGb:0.0} GB";
        _memoryRow.Value = $"{percent:0}%";
        _memoryRow.Percent = percent;
        _memoryRow.IsHigh = percent >= 90;
        _memoryRow.Tip = Localizer.Format("sysov.mem.live", _usedGb.ToString("0.0"), (totalGb - _usedGb).ToString("0.0"), totalGb.ToString("0.0"));
    }

    // One reading per device: its total where it reports one, otherwise the largest.
    private List<PowerReading> PowerByDevice() => _now.Powers.GroupBy(p => p.Kind).OrderBy(g => g.Key)
        .Select(g => g.FirstOrDefault(p => p.Name.Contains("Package") || p.Name.Contains("Total")) ?? g.MaxBy(p => p.Watts)!).ToList();

    private static string KindName(PowerKind kind) => Localizer.T(kind switch
    {
        PowerKind.Cpu => "sysov.proc", PowerKind.Gpu => "sysov.gpu.label", PowerKind.Disk => "sysov.power.kind.disk",
        PowerKind.Memory => "sysov.power.kind.memory", _ => "sysov.power.kind.other",
    });
    private static string Degrees(double value) => $"{value:0} °C";
    private static string Clock(double mhz) => $"{mhz / 1000:0.00} GHz";
    private string? GpuMemory() => _now.GpuMemUsedMb is double used && _now.GpuMemTotalMb is > 0 ? $"{used / 1024:0.0} / {_now.GpuMemTotalMb / 1024:0.0} GB" : null;
    private static string Pair(string key, string value) => $"{Localizer.T(key)}  {value}";
    private static string Lines(params string?[] lines) => string.Join("\n", lines.Where(l => !string.IsNullOrWhiteSpace(l)));

    // ── what opens behind a line ────────────────────────────────────────────
    private HardwareDetailViewModel Detail(string kind) => kind switch
    {
        "cpu" => new(Localizer.T("sysov.proc"), CpuFacts, byCpu: true) { Note = AdminNote(_now.CpuTemp is not > 0, "sysov.detail.needAdminCpu"), Actions = Actions("nav.processes", "sysov.detail.openProcesses", admin: _now.CpuTemp is not > 0) },
        "gpu" => new(Localizer.T("sysov.gpu.label"), GpuFacts),
        "memory" => new(Localizer.T("sysov.mem.label"), MemoryFacts, byMemory: true) { Actions = Actions("nav.processes", "sysov.detail.openProcesses") },
        "power" => new(Localizer.T("sysov.power"), PowerFacts) { Note = Lines(Localizer.T("sysov.power.note.estimate"), AdminNote(!HasCpuPower, "sysov.detail.needAdminPower")), Actions = Actions(null, "", admin: !HasCpuPower) },
        _ => new("Windows", WindowsFacts),
    };

    private bool HasCpuPower => _now.Powers.Any(p => p.Kind == PowerKind.Cpu);
    private static string AdminNote(bool missing, string key) => missing && !Elevated ? Localizer.T(key) : "";

    private List<DetailAction> Actions(string? page, string key, bool admin = false)
    {
        var list = new List<DetailAction>();
        if (page != null && _pages.Contains(page)) list.Add(new(Localizer.T(key), new RelayCommand(_ => Leave(() => OpenCommand?.Execute(page)))));
        if (admin && !Elevated) list.Add(new(Localizer.T("common.relaunchAdmin"), new RelayCommand(_ => Leave(() => App.RelaunchElevated("nav.systemOverview")))));
        return list;
    }

    // The window is modal: it closes before the page behind it changes.
    private static void Leave(Action then)
    {
        foreach (var window in System.Windows.Application.Current.Windows.OfType<HardwareDetailDialog>().ToList()) window.Close();
        then();
    }

    private IEnumerable<DetailFact> CpuFacts()
    {
        if (_lastInfo?.CpuName is { Length: > 0 } name) yield return Fact("sysov.smart.model", name.Trim());
        if (_lastInfo is { Cores: > 0 } info) yield return Fact("sysov.detail.cores", Localizer.Format("sysov.cpu.cores", info.Cores, info.Threads));
        yield return Fact("sysov.detail.load", _cpuRow.Value);
        if (_now.CpuTemp is > 0) yield return Fact("sysov.smart.temperature", Degrees(_now.CpuTemp.Value));
        if (_now.CpuClockMhz is > 0) yield return Fact("sysov.detail.clock", Clock(_now.CpuClockMhz.Value));
        if (PowerByDevice().FirstOrDefault(p => p.Kind == PowerKind.Cpu) is { } power) yield return Fact("sysov.power", $"{power.Watts:0.0} W");
    }

    private IEnumerable<DetailFact> GpuFacts()
    {
        if (_now.GpuName is { } name) yield return Fact("sysov.smart.model", name);
        if (_now.GpuLoad is double load) yield return Fact("sysov.detail.load", $"{load:0}%");
        if (_now.GpuTemp is > 0) yield return Fact("sysov.smart.temperature", Degrees(_now.GpuTemp.Value));
        if (_now.GpuClockMhz is > 0) yield return Fact("sysov.detail.clock", Clock(_now.GpuClockMhz.Value));
        if (GpuMemory() is { } memory) yield return Fact("sysov.detail.videoMemory", memory);
        if (PowerByDevice().FirstOrDefault(p => p.Kind == PowerKind.Gpu) is { } power)
            yield return Fact("sysov.power", _now.GpuPowerLimitW is > 1 ? Localizer.Format("sysov.detail.powerOf", power.Watts.ToString("0.0"), _now.GpuPowerLimitW.Value.ToString("0")) : $"{power.Watts:0.0} W");
    }

    private IEnumerable<DetailFact> MemoryFacts()
    {
        yield return Fact("sysov.detail.used", $"{_usedGb:0.0} GB  ({_memoryRow.Value})");
        yield return Fact("sysov.detail.free", $"{_totalGb - _usedGb:0.0} GB");
        yield return Fact("sysov.detail.total", $"{_totalGb:0.0} GB");
    }

    private IEnumerable<DetailFact> PowerFacts()
        => PowerByDevice().Select(p => new DetailFact(KindName(p.Kind), $"{p.Watts:0.0} W")).Append(Fact(HasCpuPower ? "sysov.power.total" : "sysov.power.measured", _powerRow.Value));

    private IEnumerable<DetailFact> WindowsFacts()
    {
        yield return Fact("sysov.detail.computer", ComputerName);
        yield return Fact("sysov.detail.user", Environment.UserName);
        if (_lastInfo is not { } s) yield break;
        yield return new DetailFact("Windows", $"{s.OsCaption} · {s.Arch} · {s.OsVersion}");
        if ($"{s.Manufacturer} {s.Model}".Trim() is { Length: > 0 } machine) yield return Fact("sysov.smart.model", machine);
        yield return Fact("sysov.runtime", Uptime(s));
        if (s.BatteryCharge is int charge) yield return Fact("sysov.detail.battery", $"{charge}%");
        yield return Fact("sysov.detail.activation", s.Activation switch { 1 => Localizer.T("sysov.activation.active"), null => Localizer.T("sysov.activation.unknown"), _ => Localizer.T("sysov.activation.inactive") });
        if (!string.IsNullOrWhiteSpace(s.ActName)) yield return Fact("sysov.detail.edition", s.ActName.Trim());
        if (!string.IsNullOrWhiteSpace(s.ActDescription)) yield return Fact("sysov.detail.channel", s.ActDescription.Trim());
        if (!string.IsNullOrWhiteSpace(s.PartialKey)) yield return Fact("sysov.detail.partialKey", s.PartialKey.Trim());
        if (s.GraceMinutes is > 0) yield return Fact("sysov.detail.grace", Localizer.Format("sysov.activation.grace", s.GraceMinutes / 1440));
    }

    private HardwareDetailViewModel DiskDetail(DiskRowViewModel disk)
    {
        var drive = PhysicalDisks.FirstOrDefault(p => int.TryParse(p.DeviceId, out var index) && DeviceEject.VolumesOnDrive(index).Any(l => disk.Drive.StartsWith(l.ToString(), StringComparison.OrdinalIgnoreCase)));
        var facts = new List<DetailFact>
        {
            Fact("sysov.smart.capacity", Gb(disk.SizeBytes)),
            Fact("sysov.detail.used", $"{Gb(disk.SizeBytes - disk.FreeBytes)}  ({disk.UsedPercent:0}%)"),
            Fact("sysov.detail.free", Gb(disk.FreeBytes)),
        };
        if (drive != null)
        {
            facts.Add(Fact("sysov.detail.drive", $"{drive.Name} · {drive.Detail}"));
            facts.Add(Fact("sysov.smart.health", drive.Health));
        }
        var actions = Actions("nav.diskClean", "sysov.detail.cleanDisk");
        if (drive != null) actions.Add(new(Localizer.T("sysov.detail.driveHealth"), new RelayCommand(_ => Leave(() => ShowSmartCommand.Execute(drive)))));
        return new($"{disk.Drive} {disk.Label}".Trim(), () => facts) { Actions = actions };
    }

    private static DetailFact Fact(string key, string value) => new(Localizer.T(key), value);

    private static bool IsElevated()
    {
        try
        {
            using var id = WindowsIdentity.GetCurrent();
            return new WindowsPrincipal(id).IsInRole(WindowsBuiltInRole.Administrator);
        }
        catch { return false; }
    }

    private SystemSnapshot? _lastInfo;

    private async Task LoadAsync()
    {
        IsLoading = true;
        if (_lastInfo == null) ShowDisks(await Task.Run(SystemInfo.FixedDisks));
        var s = await SystemInfo.GetAsync();
        _lastInfo = s;
        ApplyInfo(s);
        IsLoading = false;
    }

    private void ShowDisks(IEnumerable<DiskInfo> disks)
    {
        Disks.Clear();
        foreach (var d in disks)
        {
            var used = Math.Max(0, d.SizeBytes - d.FreeBytes);
            var pct = d.SizeBytes > 0 ? used * 100.0 / d.SizeBytes : 0;
            var freePct = d.SizeBytes > 0 ? d.FreeBytes * 100.0 / d.SizeBytes : 100;
            Disks.Add(new DiskRowViewModel
            {
                Drive = d.Drive,
                Label = string.IsNullOrWhiteSpace(d.Label) ? "" : d.Label,
                Text = Localizer.Format("sysov.disk.free", Gb(d.FreeBytes), Gb(d.SizeBytes)),
                UsedPercent = pct,
                SizeBytes = d.SizeBytes,
                FreeBytes = d.FreeBytes,
                Low = freePct < 10,
            });
        }
        OnPropertyChanged(nameof(HasDisks));
    }

    /// <summary>Compose the snapshot's localized display lines. Re-invoked on language switch so the cached
    /// data (OS / CPU / uptime / activation / battery / disks) re-localizes without a reload.</summary>
    private void ApplyInfo(SystemSnapshot s)
    {
        Headline = string.Join(" · ", new[] { Environment.UserName, s.OsCaption?.Replace("Microsoft ", "").Trim(), Uptime(s), s.BatteryCharge is int charge ? Localizer.Format("sysov.battery.charge", charge) : null }.Where(t => !string.IsNullOrEmpty(t)));
        SetCpu(_now.CpuLoad ?? s.CpuLoad);
        var usedKb = Math.Max(0, s.TotalMemKb - s.FreeMemKb);
        SetMemory(usedKb / 1024.0 / 1024, s.TotalMemKb / 1024.0 / 1024);

        ShowDisks(s.Disks);

        PhysicalDisks.Clear();
        foreach (var p in s.PhysicalDisks)
            PhysicalDisks.Add(new PhysDiskRowViewModel
            {
                Name = p.Name,
                Detail = $"{PhysDiskRowViewModel.Classify(p.Media, p.Bus)} · {p.SizeGb} GB",
                Health = DiskHealth.Text(p.Health),
                Healthy = string.Equals(p.Health, "Healthy", StringComparison.OrdinalIgnoreCase),
                RawHealth = p.Health ?? "",
                DeviceId = p.DeviceId,
                Bus = p.Bus,
            });
        OnPropertyChanged(nameof(HasPhysicalDisks));
        OnPropertyChanged(nameof(HasDisks));
    }

    private static string Uptime(SystemSnapshot s) => s.UptimeHours >= 24
        ? Localizer.Format("sysov.uptime.days", (int)(s.UptimeHours / 24), (int)(s.UptimeHours % 24))
        : Localizer.Format("sysov.uptime.hours", s.UptimeHours.ToString("0.0"));

    /// <summary>On language switch, re-localize the cached snapshot (no WMI reload) plus all bound props.</summary>
    /// <summary>These two are always shown, also before the first reading.</summary>
    private void NameRows() => (_cpuRow.Name, _memoryRow.Name) = (Localizer.T("sysov.proc"), Localizer.T("sysov.mem.label"));

    protected override void OnCultureChanged()
    {
        NameRows();
        if (_lastInfo is { } snap) ApplyInfo(snap);
        ApplyLive(_now);
        base.OnCultureChanged();
    }

    private async Task ExportInventoryAsync()
    {
        InventoryNote = Localizer.T("sysov.export.reading");
        var dlg = new Microsoft.Win32.SaveFileDialog
        {
            Title = Localizer.T("sysov.export.title"),
            FileName = Localizer.Format("sysov.export.fileName", Environment.MachineName),
            Filter = Localizer.T("sysov.export.filter"),
        };
        if (dlg.ShowDialog() != true) { InventoryNote = ""; return; }

        var items = await Inventory.ListAsync();
        var ext = System.IO.Path.GetExtension(dlg.FileName).ToLowerInvariant();
        var text = ext switch { ".csv" => Inventory.ToCsv(items), ".json" => Inventory.ToJson(items), _ => Inventory.ToHtml(items) };
        try
        {
            await System.IO.File.WriteAllTextAsync(dlg.FileName, text);
            AuditLog.Action($"导出软件清单：{items.Count} 项 → {dlg.FileName}");
            InventoryNote = Localizer.Format("sysov.exported", items.Count, dlg.FileName);
            System.Diagnostics.Process.Start(new System.Diagnostics.ProcessStartInfo(dlg.FileName) { UseShellExecute = true });
        }
        catch (Exception ex) { InventoryNote = Localizer.Format("sysov.export.failed", ex.Message); }
    }

    internal static string Gb(long bytes) => bytes >= 1024L * 1024 * 1024
        ? $"{bytes / 1024.0 / 1024 / 1024:0.0} GB" : $"{bytes / 1024.0 / 1024:0.0} MB";
}

/// <summary>Windows names the state of a disk in English.</summary>
internal static class DiskHealth
{
    public static string Text(string? reported) => reported?.Trim().ToLowerInvariant() switch
    {
        null or "" or "unknown" => Localizer.T("common.unknown"),
        "healthy" => Localizer.T("sysov.disk.healthy"),
        "warning" => Localizer.T("sysov.disk.warning"),
        "unhealthy" => Localizer.T("sysov.disk.unhealthy"),
        _ => reported!,
    };
}
