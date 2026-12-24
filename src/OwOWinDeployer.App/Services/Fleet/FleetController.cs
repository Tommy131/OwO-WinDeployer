using System.IO;
using System.Net;
using System.Net.Sockets;
using System.Security.Authentication;
using OwOWinDeployer.Core.Engine;

namespace OwOWinDeployer.App.Services.Fleet;

/// <summary>One computer as the controller sees it.</summary>
public sealed class FleetDevice
{
    public required string Fingerprint { get; init; }
    public string Name { get; set; } = "";
    public string Address { get; set; } = "";
    public string Os { get; set; } = "";
    public string AppVersion { get; set; } = "";
    public bool WingetAvailable { get; set; } = true;
    public long FreeBytes { get; set; }
    public bool TakesVersions { get; set; }
    /// <summary>We trust it and it trusts us.</summary>
    public bool Paired { get; set; }
    public bool Online { get; set; }
    public bool PairingOpen { get; set; }
    /// <summary>It is paired with a controller state we no longer have.</summary>
    public bool Stale { get; set; }
    public string? RunId { get; set; }
    public bool Running { get; set; }
    /// <summary>Length of the finished run; zero when unknown.</summary>
    public TimeSpan Took { get; set; }
    public string? Activity { get; set; }
    public string? Error { get; set; }
    public List<FleetItem> Items { get; set; } = new();
}

/// <summary>The controller's side: listens, pairs, and tells managed computers which catalog ids to install.</summary>
public sealed class FleetController : IDisposable
{
    private const int MaxConnections = 64;

    private readonly FleetIdentity _identity;
    private readonly string _stateFile;
    private readonly string _name;
    private readonly object _gate = new();
    private readonly FleetState _state;
    private readonly Dictionary<string, FleetDevice> _devices = new();
    private readonly Dictionary<string, FleetLink> _links = new();
    private readonly Dictionary<(string, FleetKind), TaskCompletionSource<FleetMessage>> _waiting = new();
    private CancellationTokenSource? _cts;
    private TcpListener? _listener;
    private int _connections;

    /// <summary>Raised on a background thread.</summary>
    public event Action? Changed;

    public FleetController(string stateDir, string name)
    {
        _name = name;
        _identity = FleetIdentity.LoadOrCreate(Path.Combine(stateDir, "identity.bin"));
        _stateFile = Path.Combine(stateDir, "fleet.json");
        _state = FleetState.Load(_stateFile);
        foreach (var p in _state.Peers)
            _devices[p.Fingerprint] = new FleetDevice { Fingerprint = p.Fingerprint, Name = p.Name, Paired = true };
    }

    public bool Running => _listener != null;
    public int Port { get; private set; }

    public IReadOnlyList<FleetDevice> Devices
    {
        get { lock (_gate) return _devices.Values.OrderBy(d => d.Name, StringComparer.OrdinalIgnoreCase).ToList(); }
    }

    public void Start(int port = FleetWire.DefaultPort, bool discoverable = true)
    {
        if (Running) return;
        var listener = new TcpListener(IPAddress.Any, port);
        listener.Start();
        _listener = listener;
        Port = ((IPEndPoint)listener.LocalEndpoint).Port;
        var cts = _cts = new CancellationTokenSource();
        _ = Task.Run(() => AcceptAsync(listener, cts.Token));
        if (discoverable)
            _ = Task.Run(async () =>
            {
                try { await FleetDiscovery.AnswerAsync(Port, cts.Token); }
                catch (SocketException) { /* discovery port taken: managed computers can still use the address */ }
            });
    }

    public void Stop()
    {
        _cts?.Cancel();
        _listener?.Stop();
        _listener = null;
        lock (_gate)
            foreach (var link in _links.Values.ToList()) link.Dispose();
    }

    private async Task AcceptAsync(TcpListener listener, CancellationToken ct)
    {
        while (!ct.IsCancellationRequested)
        {
            TcpClient client;
            try { client = await listener.AcceptTcpClientAsync(ct); }
            catch (Exception ex) when (ex is OperationCanceledException or SocketException or ObjectDisposedException) { break; }
            if (Interlocked.Increment(ref _connections) > MaxConnections)
            {
                Interlocked.Decrement(ref _connections);
                client.Dispose();
                continue;
            }
            _ = Task.Run(async () =>
            {
                try { await ServeAsync(client, ct); }
                finally { Interlocked.Decrement(ref _connections); }
            });
        }
    }

    private async Task ServeAsync(TcpClient client, CancellationToken ct)
    {
        FleetLink? link = null;
        FleetDevice? device = null;
        try
        {
            FleetMessage? hello;
            using (var deadline = CancellationTokenSource.CreateLinkedTokenSource(ct))
            {
                deadline.CancelAfter(TimeSpan.FromSeconds(15));
                link = await FleetLink.AcceptAsync(client, _identity, deadline.Token);
                hello = await link.ReadAsync(FleetWire.MaxUntrusted, deadline.Token);
            }
            if (hello?.Kind != FleetKind.Hello) return;

            var id = link.PeerFingerprint;
            lock (_gate)
            {
                if (!_devices.TryGetValue(id, out device)) _devices[id] = device = new FleetDevice { Fingerprint = id };
                if (_links.TryGetValue(id, out var old)) old.Dispose();
                _links[id] = link;
                var weTrust = _state.Trusts(id);
                if (weTrust && !hello.Trusted) Forget(id);   // it was reset: pair again
                device.Paired = weTrust && hello.Trusted;
                device.Stale = !weTrust && hello.Trusted;
                device.Name = Clean(hello.DeviceName);
                device.Address = link.Remote;
                device.Os = Clean(hello.Os);
                device.AppVersion = Clean(hello.AppVersion);
                device.WingetAvailable = hello.WingetAvailable;
                device.FreeBytes = hello.FreeBytes;
                device.TakesVersions = hello.TakesVersions;
                device.PairingOpen = hello.PairingOpen;
                device.Online = true;
            }
            if (device.Paired)
            {
                await link.SendAsync(new FleetMessage { Kind = FleetKind.Welcome }, ct);
                if (device.RunId != null) await link.SendAsync(new FleetMessage { Kind = FleetKind.Status, RunId = device.RunId }, ct);
            }
            Changed?.Invoke();

            while (await link.ReadAsync(device.Paired ? FleetWire.MaxMessage : FleetWire.MaxUntrusted, ct) is { } message)
                Receive(device, message);
        }
        catch (Exception ex) when (ex is IOException or SocketException or AuthenticationException or OperationCanceledException
                                       or ObjectDisposedException or InvalidOperationException) { }
        finally
        {
            if (device != null)
            {
                lock (_gate)
                    if (_links.TryGetValue(device.Fingerprint, out var current) && current == link)
                    {
                        _links.Remove(device.Fingerprint);
                        device.Online = false;
                        foreach (var key in _waiting.Keys.Where(k => k.Item1 == device.Fingerprint).ToList())
                        {
                            _waiting[key].TrySetException(new IOException("connection closed"));
                            _waiting.Remove(key);
                        }
                        if (!device.Paired) _devices.Remove(device.Fingerprint);
                    }
                Changed?.Invoke();
            }
            link?.Dispose();
            if (link == null) client.Dispose();
        }
    }

    /// <summary>Text from another computer, for display only.</summary>
    private static string Clean(string? text)
    {
        var s = new string((text ?? "").Where(c => !char.IsControl(c)).ToArray());
        return s.Length > 64 ? s[..64] : s;
    }

    private void Receive(FleetDevice device, FleetMessage message)
    {
        TaskCompletionSource<FleetMessage>? waiter;
        lock (_gate)
        {
            if (_waiting.Remove((device.Fingerprint, message.Kind), out waiter)) { }
        }
        if (waiter != null) { waiter.TrySetResult(message); return; }
        if (!device.Paired) return;

        switch (message.Kind)
        {
            case FleetKind.RunState:
                device.RunId = message.RunId;
                device.Running = message.Running;
                device.Took = TimeSpan.FromSeconds(Math.Clamp(message.Seconds, 0, 7 * 24 * 3600));
                device.Items = message.Items ?? new();
                device.Error = message.Text;
                if (!message.Running) device.Activity = null;
                break;
            case FleetKind.ItemState:
                foreach (var changed in message.Items ?? new())
                {
                    var at = device.Items.FindIndex(i => i.Id == changed.Id);
                    var copy = device.Items.ToList();
                    if (at >= 0) copy[at] = changed; else copy.Add(changed);
                    device.Items = copy;   // replaced, not mutated: the UI may be reading it
                }
                break;
            case FleetKind.Progress:
                device.Activity = Clean(message.Text);
                break;
            default:
                return;
        }
        Changed?.Invoke();
    }

    private async Task<FleetMessage> RequestAsync(FleetDevice device, FleetMessage message, FleetKind answer, TimeSpan timeout)
    {
        var tcs = new TaskCompletionSource<FleetMessage>(TaskCreationOptions.RunContinuationsAsynchronously);
        FleetLink link;
        lock (_gate)
        {
            if (!_links.TryGetValue(device.Fingerprint, out var l)) throw new IOException("offline");
            link = l;
            _waiting[(device.Fingerprint, answer)] = tcs;
        }
        try
        {
            await link.SendAsync(message);
            return await tcs.Task.WaitAsync(timeout);
        }
        finally
        {
            lock (_gate)
                if (_waiting.TryGetValue((device.Fingerprint, answer), out var current) && current == tcs)
                    _waiting.Remove((device.Fingerprint, answer));
        }
    }

    /// <summary>False when the code is wrong or the computer takes no more codes.</summary>
    public async Task<bool> PairAsync(FleetDevice device, string code)
    {
        var timeout = TimeSpan.FromSeconds(30);
        try
        {
            var pake = new ClipPake(initiator: true, _identity.Fingerprint, code.Trim());
            var reply = await RequestAsync(device, new FleetMessage { Kind = FleetKind.PairStart, Round1 = pake.Round1() },
                FleetKind.PairReply, timeout);
            pake.AcceptRound1(reply.Round1, device.Fingerprint);
            var round2 = pake.Round2();
            pake.AcceptRound2(reply.Round2, device.Fingerprint);
            var proof = pake.Confirm();
            var confirm = await RequestAsync(device, new FleetMessage { Kind = FleetKind.PairRound2, Round2 = round2 },
                FleetKind.PairConfirm, timeout);
            var ok = pake.Verify(confirm.Tag, device.Fingerprint);

            FleetLink link;
            lock (_gate) link = _links[device.Fingerprint];
            if (ok)
                lock (_gate)
                {
                    _state.Peers.RemoveAll(p => p.Fingerprint == device.Fingerprint);
                    _state.Peers.Add(new FleetPeer { Fingerprint = device.Fingerprint, Name = device.Name, PairedAt = DateTime.Now });
                    _state.Save(_stateFile);
                    device.Paired = true;
                }
            await link.SendAsync(new FleetMessage
            {
                Kind = FleetKind.PairDone, Ok = ok, Tag = ok ? proof : null, DeviceName = _name,
            });
            Changed?.Invoke();
            return ok;
        }
        catch (Exception ex) when (ex is IOException or SocketException or TimeoutException or ObjectDisposedException
                                       or KeyNotFoundException or InvalidOperationException)
        {
            return false;
        }
    }

    public async Task<List<InstalledProgram>> InventoryAsync(FleetDevice device)
    {
        Require(device);
        var answer = await RequestAsync(device, new FleetMessage { Kind = FleetKind.Inventory },
            FleetKind.InventoryResult, TimeSpan.FromMinutes(2));
        return answer.Programs ?? new();
    }

    /// <summary>What would happen. The second value is why the install root was refused, or null.</summary>
    public async Task<(List<FleetItem> Items, string? RootProblem)> PlanAsync(FleetDevice device, IReadOnlyList<string> ids,
        string? installRoot, bool adminOnly, Dictionary<string, string>? versions = null)
    {
        Require(device, versions);
        var answer = await RequestAsync(device, new FleetMessage
        {
            Kind = FleetKind.Plan, Ids = ids.ToList(), Versions = versions, InstallRoot = installRoot, AdminOnly = adminOnly,
        }, FleetKind.PlanResult, TimeSpan.FromMinutes(3));
        device.Items = answer.Items ?? new();
        device.Error = answer.Text;
        Changed?.Invoke();
        return (device.Items, answer.Text);
    }

    public async Task RunAsync(FleetDevice device, IReadOnlyList<string> ids, string? installRoot, bool adminOnly,
        Dictionary<string, string>? versions = null)
    {
        Require(device, versions);
        if (device.Running) return;
        device.RunId = Guid.NewGuid().ToString("N");
        device.Running = true;
        device.Error = null;
        device.Items = new();
        device.Took = TimeSpan.Zero;
        try
        {
            await SendAsync(device, new FleetMessage
            {
                Kind = FleetKind.Run, RunId = device.RunId, Ids = ids.ToList(), Versions = versions, InstallRoot = installRoot, AdminOnly = adminOnly,
            });
        }
        catch
        {
            // It never got the order, so nothing is running there.
            device.Running = false;
            device.RunId = null;
            throw;
        }
        Changed?.Invoke();
    }

    public Task CancelAsync(FleetDevice device) => SendAsync(device, new FleetMessage { Kind = FleetKind.Cancel });

    public async Task UnpairAsync(FleetDevice device)
    {
        if (device.Online && device.Paired) await SendAsync(device, new FleetMessage { Kind = FleetKind.Unpair });
        lock (_gate)
        {
            Forget(device.Fingerprint);
            _devices.Remove(device.Fingerprint);
            if (_links.TryGetValue(device.Fingerprint, out var link)) link.Dispose();
        }
        Changed?.Invoke();
    }

    private void Forget(string fingerprint)
    {
        if (_state.Peers.RemoveAll(p => p.Fingerprint == fingerprint) > 0) _state.Save(_stateFile);
    }

    private static void Require(FleetDevice device, Dictionary<string, string>? versions = null)
    {
        if (!device.Paired) throw new InvalidOperationException("not paired");
        if (versions is { Count: > 0 } && !device.TakesVersions) throw new InvalidOperationException("agent too old for versions");
    }

    private Task SendAsync(FleetDevice device, FleetMessage message)
    {
        FleetLink? link;
        lock (_gate) _links.TryGetValue(device.Fingerprint, out link);
        return link?.SendAsync(message) ?? Task.FromException(new IOException("offline"));
    }

    public void Dispose()
    {
        Stop();
        _identity.Dispose();
    }
}
