using System.IO;
using System.Net.Sockets;
using System.Security.Authentication;
using System.Security.Cryptography;
using OwOWinDeployer.Core;
using OwOWinDeployer.Core.Engine;
using OwOWinDeployer.Core.Engine.Installers;
using OwOWinDeployer.Core.Models;
using OwOWinDeployer.Core.Util;

namespace OwOWinDeployer.App.Services.Fleet;

public sealed class FleetAgentOptions
{
    /// <summary>Holds the identity key and the trusted controller.</summary>
    public required string StateDir { get; init; }
    public required string DeviceName { get; init; }
    /// <summary>This computer's own catalog; read again for every plan and run.</summary>
    public required Func<Catalog> LoadCatalog { get; init; }
    public required string RepoRoot { get; init; }
    public IFleetInstaller Installer { get; init; } = new EngineFleetInstaller();
    /// <summary>Folders an install root must stay out of.</summary>
    public IReadOnlyList<string> OwnDirs { get; init; } = [];
    public Action<string>? Audit { get; init; }
    /// <summary>Test seams; production keeps the defaults.</summary>
    public Func<string, bool>? IsFixedDrive { get; init; }
    public bool TakeOwnershipOfRoot { get; init; } = true;
}

/// <summary>The managed computer's side. It trusts at most one controller, dials it, and carries out installs
/// of catalog ids. A run goes on when the connection drops and can be asked for again by its id.</summary>
public sealed class FleetAgent : IDisposable
{
    private const int MaxWrongCodes = 5;
    private static readonly TimeSpan CodeLifetime = TimeSpan.FromMinutes(30);

    private readonly FleetAgentOptions _o;
    private readonly FleetIdentity _identity;
    private readonly string _stateFile;
    private readonly object _gate = new();
    private readonly SemaphoreSlim _pairing = new(1, 1);
    private FleetState _state;
    private FleetLink? _controller;          // the trusted controller's live connection
    private CancellationTokenSource? _run;
    private string? _code;
    private DateTime _codeMade;
    private int _wrongCodes;

    public event Action? Changed;

    public FleetAgent(FleetAgentOptions options)
    {
        _o = options;
        _identity = FleetIdentity.LoadOrCreate(Path.Combine(options.StateDir, "identity.bin"));
        _stateFile = Path.Combine(options.StateDir, "fleet.json");
        _state = FleetState.Load(_stateFile);
        if (!IsPaired) OpenPairing();
    }

    public string Fingerprint => _identity.Fingerprint;
    public bool IsPaired => _state.Peers.Count > 0;
    public string? ControllerName => _state.Peers.FirstOrDefault()?.Name;
    public bool Connected => _controller != null;
    public string? RunId { get; private set; }
    private long _seconds;
    public bool Running => _run != null;
    /// <summary>Install root of the latest run and who may write to it; null for the default locations.</summary>
    public (string Path, bool AdminOnly)? Root { get; private set; }
    public IReadOnlyList<FleetItem> Items { get; private set; } = [];

    public string? ControllerAddress
    {
        get => _state.ControllerAddress;
        set { lock (_gate) { _state.ControllerAddress = string.IsNullOrWhiteSpace(value) ? null : value.Trim(); _state.Save(_stateFile); } }
    }

    /// <summary>The code to read out, or null when this computer takes no new controller.</summary>
    public string? PairingCode
    {
        get
        {
            lock (_gate)
            {
                if (_code != null && DateTime.UtcNow - _codeMade > CodeLifetime) NewCode();
                return _code;
            }
        }
    }

    /// <summary>Offer to pair. Only the person at this computer can call this; it forgets earlier wrong guesses.</summary>
    public void OpenPairing()
    {
        lock (_gate)
        {
            if (IsPaired) return;
            _wrongCodes = 0;
            NewCode();
        }
        Changed?.Invoke();
    }

    private void NewCode()
    {
        _code = RandomNumberGenerator.GetInt32(0, 1_000_000).ToString("D6");
        _codeMade = DateTime.UtcNow;
    }

    public void Unpair()
    {
        lock (_gate)
        {
            _state.Peers.Clear();
            _state.Save(_stateFile);
            _code = null;
        }
        CancelRun();
        _controller?.Dispose();
        _controller = null;
        _o.Audit?.Invoke("受管代理：已解除与主控的配对");
        Changed?.Invoke();
    }

    public void CancelRun()
    {
        try { _run?.Cancel(); } catch (ObjectDisposedException) { }
    }

    /// <summary>Keep a connection to the controller: the typed address if there is one, else whoever answers
    /// on this subnet.</summary>
    public async Task RunAsync(CancellationToken ct)
    {
        while (!ct.IsCancellationRequested)
        {
            try
            {
                var targets = Target(ControllerAddress) is { } fixedTarget
                    ? [fixedTarget]
                    : await FleetDiscovery.FindAsync(ct);
                // Unpaired: offer ourselves to each controller found. Paired: only one of them gets past the key check.
                await Task.WhenAll(targets.Select(t => ServeAsync(t.Host, t.Port, ct)));
                await Task.Delay(TimeSpan.FromSeconds(3), ct);
            }
            catch (OperationCanceledException) { break; }
        }
    }

    /// <summary>"host" or "host:port".</summary>
    private static (string Host, int Port)? Target(string? address)
    {
        if (string.IsNullOrWhiteSpace(address)) return null;
        var colon = address.LastIndexOf(':');
        return colon > 0 && int.TryParse(address[(colon + 1)..], out var port)
            ? (address[..colon], port)
            : (address, FleetWire.DefaultPort);
    }

    /// <summary>One connection, until it closes. Failures to reach a controller are silent: we retry.</summary>
    public async Task ServeAsync(string host, int port, CancellationToken ct)
    {
        FleetLink? link = null;
        try
        {
            using (var connecting = CancellationTokenSource.CreateLinkedTokenSource(ct))
            {
                connecting.CancelAfter(TimeSpan.FromSeconds(10));
                link = await FleetLink.ConnectAsync(host, port, _identity, connecting.Token);
            }
            if (IsPaired && !_state.Trusts(link.PeerFingerprint)) return;   // someone else's controller

            var trusted = _state.Trusts(link.PeerFingerprint);
            await link.SendAsync(Hello(trusted), ct);
            while (await link.ReadAsync(_state.Trusts(link.PeerFingerprint) ? FleetWire.MaxMessage : FleetWire.MaxUntrusted, ct) is { } message)
            {
                if (!_state.Trusts(link.PeerFingerprint))
                {
                    // Before pairing, the only thing a stranger can do is try the code.
                    if (message.Kind != FleetKind.PairStart || !await PairAsync(link, message, ct)) break;
                    continue;
                }
                if (_controller != link) { _controller = link; Changed?.Invoke(); }
                await HandleAsync(link, message, ct);
            }
        }
        catch (Exception ex) when (ex is IOException or SocketException or AuthenticationException or OperationCanceledException
                                       or ObjectDisposedException) { }
        finally
        {
            if (link != null && _controller == link) { _controller = null; Changed?.Invoke(); }
            link?.Dispose();
        }
    }

    private FleetMessage Hello(bool trusted) => new()
    {
        Kind = FleetKind.Hello,
        DeviceName = _o.DeviceName,
        AppVersion = AppInfo.Version,
        Os = Environment.OSVersion.Version.ToString(),
        Trusted = trusted,
        PairingOpen = PairingCode != null,
        WingetAvailable = CommandFinder.Exists("winget"),
        FreeBytes = FreeBytes(),
        TakesVersions = true,
    };

    private static long FreeBytes()
    {
        try { return new DriveInfo(Path.GetPathRoot(Environment.SystemDirectory)!).AvailableFreeSpace; }
        catch { return 0; }
    }

    private async Task<bool> PairAsync(FleetLink link, FleetMessage start, CancellationToken ct)
    {
        if (!await _pairing.WaitAsync(0, ct)) return false;   // one guess at a time
        try
        {
            var code = PairingCode;
            if (code == null || IsPaired) return false;
            using var deadline = CancellationTokenSource.CreateLinkedTokenSource(ct);
            deadline.CancelAfter(TimeSpan.FromSeconds(30));

            // Both fingerprints are the PAKE's participant ids, so a relay with its own certificates fails.
            var pake = new ClipPake(initiator: false, link.SelfFingerprint, code);
            var round1 = pake.Round1();
            pake.AcceptRound1(start.Round1, link.PeerFingerprint);
            await link.SendAsync(new FleetMessage { Kind = FleetKind.PairReply, Round1 = round1, Round2 = pake.Round2() }, deadline.Token);
            var second = await Expect(link, FleetKind.PairRound2, deadline.Token);
            pake.AcceptRound2(second.Round2, link.PeerFingerprint);

            // Count the attempt before showing our proof: the proof is what tests a guess.
            lock (_gate)
                if (++_wrongCodes >= MaxWrongCodes) _code = null;
            await link.SendAsync(new FleetMessage { Kind = FleetKind.PairConfirm, Tag = pake.Confirm() }, deadline.Token);

            var done = await Expect(link, FleetKind.PairDone, deadline.Token);
            if (!done.Ok || !pake.Verify(done.Tag, link.PeerFingerprint))
            {
                Changed?.Invoke();
                return true;   // wrong code: stay connected so the controller can retype it
            }

            lock (_gate)
            {
                _state.Peers = [new FleetPeer { Fingerprint = link.PeerFingerprint, Name = done.DeviceName ?? link.Remote, PairedAt = DateTime.Now }];
                _state.Save(_stateFile);
                _code = null;
                _wrongCodes = 0;
            }
            _controller = link;
            _o.Audit?.Invoke($"受管代理：已与主控配对 {ControllerName}（{link.Remote}）");
            Changed?.Invoke();
            return true;
        }
        finally { _pairing.Release(); }
    }

    private static async Task<FleetMessage> Expect(FleetLink link, FleetKind kind, CancellationToken ct)
    {
        var message = await link.ReadAsync(FleetWire.MaxUntrusted, ct) ?? throw new IOException("closed during pairing");
        return message.Kind == kind ? message : throw new IOException("unexpected message during pairing");
    }

    private async Task HandleAsync(FleetLink link, FleetMessage message, CancellationToken ct)
    {
        switch (message.Kind)
        {
            case FleetKind.Inventory:
                await link.SendAsync(new FleetMessage { Kind = FleetKind.InventoryResult, Programs = await Inventory.ListAsync(ct) }, ct);
                break;
            case FleetKind.Plan:
                var (_, items, error) = await PlanAsync(message);
                await link.SendAsync(new FleetMessage { Kind = FleetKind.PlanResult, Items = items, Text = error }, ct);
                break;
            case FleetKind.Run:
                Start(message);
                break;
            case FleetKind.Status:
            case FleetKind.Welcome:
                if (RunId != null) await link.SendAsync(Snapshot(), ct);
                break;
            case FleetKind.Cancel:
                CancelRun();
                break;
            case FleetKind.Unpair:
                Unpair();
                break;
            default:
                throw new IOException($"unexpected {message.Kind}");
        }
    }

    private PathResolver Paths(Catalog catalog)
        => new(new Dictionary<string, string>(catalog.PathVars, StringComparer.OrdinalIgnoreCase));

    private async Task<(List<PlanItem> Plan, List<FleetItem> Items, string? Error)> PlanAsync(FleetMessage request)
    {
        var catalog = _o.LoadCatalog();
        var root = string.IsNullOrWhiteSpace(request.InstallRoot) ? null : request.InstallRoot.Trim();
        if (root != null && FleetPolicy.CheckInstallRoot(root, _o.OwnDirs, _state.UsedRoots, _o.IsFixedDrive) is { } why)
            return ([], [], why);   // never fall back to another place silently

        var versions = new Dictionary<string, string>(request.Versions ?? new(), StringComparer.OrdinalIgnoreCase);
        var (allowed, items) = FleetPolicy.Resolve(catalog, request.Ids ?? [], versions);
        // The controller shows what will be installed, so its choice counts: no version means the newest.
        foreach (var item in allowed.Where(i => i.Install.Method == "winget")) item.Version = versions.GetValueOrDefault(item.Id);
        var plan = await _o.Installer.PlanAsync(allowed, Paths(catalog));
        foreach (var p in plan)
        {
            if (root != null && p.Item.Install.Method == "winget")
                p.Item.InstallPathOverride = InstallCenterViewModel.ComposeInstallPath(root, p.Item.Name);
            var installed = p.Status == PlanStatus.Installed;
            var version = versions.GetValueOrDefault(p.Item.Id);
            items.Add(new FleetItem
            {
                Id = p.Item.Id, Name = p.Item.Name, Location = p.Item.InstallPathOverride, Version = version,
                Status = installed ? FleetItemStatus.Installed : FleetItemStatus.ToInstall,
                Message = installed && version != null ? "fleet.why.keeps" : null,
            });
        }
        return (plan, items, null);
    }

    private void Start(FleetMessage request)
    {
        CancellationTokenSource run;
        lock (_gate)
        {
            if (_run != null || string.IsNullOrEmpty(request.RunId)) return;   // one run at a time
            _run = run = new CancellationTokenSource();
            RunId = request.RunId;
            Items = [];
            _seconds = 0;
        }
        Changed?.Invoke();
        _ = Task.Run(() => ExecuteAsync(request, run));
    }

    private async Task ExecuteAsync(FleetMessage request, CancellationTokenSource run)
    {
        string? error = null;
        var clock = System.Diagnostics.Stopwatch.StartNew();
        try
        {
            using var awake = new KeepAwake();
            var (plan, items, planError) = await PlanAsync(request);
            Items = items;
            error = planError;
            if (error != null) return;

            Root = null;
            if (!string.IsNullOrWhiteSpace(request.InstallRoot))
            {
                var root = Path.GetFullPath(request.InstallRoot.Trim()).TrimEnd('\\');
                FleetPolicy.PrepareRoot(root, request.AdminOnly, _o.TakeOwnershipOfRoot);
                lock (_gate)
                {
                    if (!_state.UsedRoots.Contains(root, StringComparer.OrdinalIgnoreCase)) _state.UsedRoots.Add(root);
                    _state.Save(_stateFile);
                }
                // Look again now that nobody else can swap the folder for a link.
                if (FleetPolicy.CheckInstallRoot(root, _o.OwnDirs, _state.UsedRoots, _o.IsFixedDrive) is { } why) { error = why; return; }
                Root = (root, request.AdminOnly);
                _o.Audit?.Invoke($"受管代理：安装根目录 {root}，权限 {(request.AdminOnly ? "仅管理员可写" : "普通用户可写")}");
            }
            _o.Audit?.Invoke($"受管代理：主控 {ControllerName} 下发安装 {string.Join(", ", items.Where(i => i.Status == FleetItemStatus.ToInstall).Select(i => i.Version == null ? i.Id : $"{i.Id} {i.Version}"))}");
            Send(Snapshot());

            var lastLive = DateTime.MinValue;
            void Progress(string text) => Send(new FleetMessage { Kind = FleetKind.Progress, RunId = RunId, Text = text });
            var catalog = _o.LoadCatalog();
            var context = new EngineContext
            {
                Path = Paths(catalog), RepoRoot = _o.RepoRoot, Ct = run.Token,
                Report = Progress,
                Progress = text =>
                {
                    if (DateTime.UtcNow - lastLive < TimeSpan.FromSeconds(1)) return;
                    lastLive = DateTime.UtcNow;
                    Progress(text);
                },
            };
            await _o.Installer.ApplyAsync(plan, context,
                p => Set(p.Item.Id, FleetItemStatus.Installing, null),
                r =>
                {
                    // Already there: the entry says so since planning, including a version that is left alone.
                    if (Items.Any(i => i.Id == r.Item.Id && i.Status == FleetItemStatus.Installed)) return;
                    Set(r.Item.Id, r.Status switch
                    {
                        StepStatus.Ok => FleetItemStatus.Ok,
                        StepStatus.Failed => FleetItemStatus.Failed,
                        StepStatus.Skipped when WingetErrors.MeansInstalled(r.Message) => FleetItemStatus.Installed,
                        _ => FleetItemStatus.Skipped,
                    }, r.Message);
                });
        }
        catch (Exception ex) { error = ex.Message; }
        finally
        {
            // Whatever never ran did not happen.
            foreach (var item in Items)
                if (item.Status is FleetItemStatus.ToInstall or FleetItemStatus.Installing)
                    item.Status = FleetItemStatus.Skipped;
            _seconds = Math.Max(1, (long)clock.Elapsed.TotalSeconds);
            lock (_gate) _run = null;
            run.Dispose();
            _o.Audit?.Invoke($"受管代理：安装结束，成功 {Items.Count(i => i.Status == FleetItemStatus.Ok)}，" +
                             $"失败 {Items.Count(i => i.Status == FleetItemStatus.Failed)}{(error == null ? "" : "，" + error)}");
            var last = Snapshot();
            last.Text = error;
            Send(last);
            Changed?.Invoke();
        }
    }

    private void Set(string id, FleetItemStatus status, string? message)
    {
        var item = Items.FirstOrDefault(i => i.Id == id);
        if (item == null) return;
        item.Status = status;
        item.Message = message;
        Send(new FleetMessage { Kind = FleetKind.ItemState, RunId = RunId, Items = [item] });
        Changed?.Invoke();
    }

    private FleetMessage Snapshot() => new()
    {
        Kind = FleetKind.RunState, RunId = RunId, Running = Running, Seconds = _seconds, Items = Items.ToList(),
    };

    /// <summary>To the controller if it is connected; if not, it asks again after reconnecting.</summary>
    private void Send(FleetMessage message)
    {
        var link = _controller;
        if (link == null) return;
        try { link.SendAsync(message).GetAwaiter().GetResult(); }
        catch (Exception ex) when (ex is IOException or SocketException or ObjectDisposedException) { }
    }

    public void Dispose()
    {
        CancelRun();
        _controller?.Dispose();
        _identity.Dispose();
    }
}
