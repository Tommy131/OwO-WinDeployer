using System.Net;
using System.Net.Sockets;
using System.Windows;
using OwOWinDeployer.Core.I18n;

namespace OwOWinDeployer.App.Services.Clip;

/// <summary>Connects the board rules to LAN pairing and the Windows clipboard.
///
/// All public mutators are safe to call from the UI thread; link callbacks arrive on background threads and
/// are guarded by <see cref="_gate"/>. Change events may fire on any thread — the VM marshals them.</summary>
public sealed class ClipSyncManager : IDisposable
{
    private readonly PeerDiscovery _discovery;
    private readonly ClipboardMonitor _monitor = new();
    private readonly List<ClipLink> _links = new();
    private readonly HashSet<ClipLink> _clockReady = new();
    private readonly string _root;
    private readonly ClipBoardSync _board;
    private readonly object _gate = new();

    private TcpListener? _listener;
    private CancellationTokenSource? _cts;
    private volatile ClipSyncConfig _config;

    public bool Running { get; private set; }
    public ClipSyncConfig Config => _config;
    public string InstanceId => _config.InstanceId;
    public string SelfName => _config.DeviceName;
    public int MaxLinks => ClipEdition.MaxLinks;
    public int MaxPeers => ClipEdition.MaxPeers;
    public bool HistoryCleanupFailed { get; private set; }
    private bool _canSaveSettings, _historyPolicyKnown;
    internal Action? BeforeAdmission { get; set; }
    internal Action<bool>? BeforeLinkAdded { get; set; }

    public IReadOnlyList<ClipPeer> Peers => _discovery.Peers;
    public IReadOnlyList<ClipLink> Links { get { lock (_gate) return _links.ToList(); } }
    public IReadOnlyList<ClipEntry> Board { get { lock (_gate) return _board.Snapshot(); } }
    public bool AtCapacity { get { lock (_gate) return _links.Count >= MaxLinks; } }

    // ── events (may fire on a background thread — the VM marshals) ────────────────────────────────────
    public event Action? BoardChanged;
    public event Action? PeersChanged;
    public event Action? LinksChanged;
    public event Action<string>? Log;

    /// <summary>Set by the VM to prompt the user for a PIN on an inbound pairing request. Receives
    /// (initiatorDeviceName, attemptIndex); returns the entered PIN, or null to decline. Null prompt ⇒ decline.</summary>
    public Func<string, int, Task<string?>>? PinPrompt { get; set; }

    public ClipSyncManager() : this(AppPaths.DataRoot) { }

    internal ClipSyncManager(string root, PeerDiscovery? discovery = null)
    {
        _root = root;
        _discovery = discovery ?? new();
        var settings = ClipConfigStore.LoadSettings(root);
        _config = settings.Config;
        _canSaveSettings = settings.Writable;
        _historyPolicyKnown = settings.CleanupAllowed || (settings.Writable && settings.Config.PersistHistory);
        _board = new ClipBoardSync(root);
        HistoryCleanupFailed = !_board.Load(_config, settings.CleanupAllowed, settings.Writable);
        _discovery.SetIdentity(_config.InstanceId);
        _discovery.PeersChanged += () => PeersChanged?.Invoke();
        _discovery.Log += m => Log?.Invoke(m);
        _discovery.RenewIdentity = RenewIdentity;
        _monitor.Captured += OnLocalCaptured;
        _monitor.Log += m => Log?.Invoke(m);
    }

    // ── lifecycle ──────────────────────────────────────────────────────────────────────────────────────
    /// <summary>Start discovery + the pairing listener + the clipboard monitor. MUST be called on the UI
    /// thread (the monitor hooks a message-only window). Throws if the TCP port can't be bound.</summary>
    public void Start()
    {
        if (Running) return;
        lock (_gate) HistoryCleanupFailed = !_board.RetryHistoryCleanup();
        ReportHistoryCleanup();
        if (string.IsNullOrWhiteSpace(_config.InstanceId))
        {
            if (_canSaveSettings) _config = ClipConfigStore.RenewIdentity(_root, _config, !_historyPolicyKnown) ?? _config;
            if (string.IsNullOrWhiteSpace(_config.InstanceId)) _config.InstanceId = Guid.NewGuid().ToString("N");
        }
        _monitor.MaxImageBytes = _config.MaxImageBytes;

        _cts = new CancellationTokenSource();
        var ct = _cts.Token;

        _listener = new TcpListener(IPAddress.Any, _config.Port);
        try { _listener.Start(); }
        catch (Exception ex)
        {
            _listener = null;
            throw new InvalidOperationException(Localizer.Format("clip.peers.portBusy", _config.Port, ex.Message), ex);
        }
        _ = AcceptLoopAsync(_listener, ct);

        _discovery.Start(_config, _config.InstanceId, OwOWinDeployer.App.AppInfo.Version);
        _monitor.Start();

        Running = true;
        BoardChanged?.Invoke();
        Log?.Invoke(Localizer.Format("clip.log.shareStarted", _config.DeviceName, _config.Port));
    }

    public void Stop()
    {
        if (!Running) return;
        Running = false;
        ClipLink[] links;
        lock (_gate)
        {
            try { _cts?.Cancel(); } catch { }
            links = _links.ToArray();
            _links.Clear();
            _clockReady.Clear();
            _board.Stop();
        }
        foreach (var link in links) link.Dispose();
        try { _listener?.Stop(); } catch { }
        _listener = null;
        _monitor.Stop();
        _discovery.Stop();
        LinksChanged?.Invoke();
        BoardChanged?.Invoke();
        Log?.Invoke(Localizer.T("clip.log.shareStopped"));
    }

    // ── pairing ──────────────────────────────────────────────────────────────────────────────────────
    /// <summary>Initiator side: dial <paramref name="peer"/> and pair with the shown <paramref name="pin"/>.
    /// Throws on failure (capacity / wrong PIN / unreachable); the VM surfaces the message.</summary>
    public async Task InviteAsync(ClipPeer peer, string pin, CancellationToken ct)
    {
        var lifetime = _cts?.Token ?? new CancellationToken(canceled: true);
        lock (_gate) CheckAdmission(peer.InstanceId, lifetime);
        using var invite = CancellationTokenSource.CreateLinkedTokenSource(ct, lifetime);
        var config = _config;
        var link = await ClipLink.ConnectAsync(peer, pin, config.InstanceId, config.DeviceName, invite.Token);
        AdoptLink(link, invite.Token);
    }

    private async Task AcceptLoopAsync(TcpListener listener, CancellationToken ct)
    {
        while (!ct.IsCancellationRequested)
        {
            TcpClient client;
            try { client = await listener.AcceptTcpClientAsync(ct); }
            catch (OperationCanceledException) { break; }
            catch (ObjectDisposedException) { break; }
            catch (SocketException) { break; }
            _ = HandleInboundAsync(client, ct);
        }
    }

    private async Task HandleInboundAsync(TcpClient client, CancellationToken ct)
    {
        var remote = client.Client.RemoteEndPoint?.ToString() ?? "?";
        try
        {
            var config = _config;
            var link = await ClipLink.AcceptAsync(client, PromptIfReady, config.InstanceId, config.DeviceName, ct);
            if (link == null) { Log?.Invoke(Localizer.Format("clip.log.pairingIncomplete", remote)); return; }
            AdoptLink(link, ct);
        }
        catch (Exception ex) { Log?.Invoke(Localizer.Format("clip.log.pairingFailed", remote, ex.Message)); try { client.Dispose(); } catch { } }

        Task<string?> PromptIfReady(string name, int attempt)
        {
            if (AtCapacity) throw new InvalidOperationException(CapacityMessage());
            var prompt = PinPrompt ?? throw new InvalidOperationException(Localizer.T("clip.log.notReady"));
            return prompt(name, attempt);
        }
    }

    /// <summary>Wire up a freshly paired link, start its pump, announce it, and exchange the current board.</summary>
    internal void AdoptLink(ClipLink link, CancellationToken ct)
    {
        BeforeAdmission?.Invoke();
        lock (_gate)
        {
            try { CheckAdmission(link.PeerId, ct); }
            catch { link.Dispose(); throw; }
            BeforeLinkAdded?.Invoke(Monitor.IsEntered(_gate));
            link.MessageReceived += OnLinkMessage;
            link.Closed += OnLinkClosed;
            link.Log += m => Log?.Invoke(m);
            _ = SafeSend(link, _board.ClockMessage());
            _links.Add(link);
            link.StartPump();
        }
        LinksChanged?.Invoke();
        Log?.Invoke(Localizer.Format("clip.log.linkEstablished", link.PeerName));
    }

    private void OnLinkClosed(ClipLink link)
    {
        bool removed;
        lock (_gate)
        {
            removed = _links.Remove(link);
            _clockReady.Remove(link);
        }
        link.Dispose();
        if (removed) { LinksChanged?.Invoke(); Log?.Invoke(Localizer.Format("clip.log.linkClosed", link.PeerName)); }
    }

    /// <summary>Disconnect one peer link (user-initiated from the UI).</summary>
    public void Disconnect(ClipLink link)
    {
        lock (_gate)
        {
            _links.Remove(link);
            _clockReady.Remove(link);
        }
        link.Close();
        link.Dispose();
        LinksChanged?.Invoke();
    }

    private void CheckAdmission(string peerId, CancellationToken ct)
    {
        ct.ThrowIfCancellationRequested();
        if (_links.Any(l => l.PeerId == peerId)) throw new InvalidOperationException(Localizer.T("clip.err.alreadyLinked"));
        if (_links.Count >= MaxLinks) throw new InvalidOperationException(CapacityMessage());
    }

    // ── inbound messages ───────────────────────────────────────────────────────────────────────────────
    private void OnLinkMessage(ClipLink from, ClipWire wire)
    {
        (bool Changed, ClipEntry? Apply) result;
        IEnumerable<ClipWire>? history = null;
        lock (_gate)
        {
            if (!_links.Contains(from)) return;
            if (!_clockReady.Contains(from))
            {
                if (!ClipBoardSync.IsClockMessage(wire)) return;
                _clockReady.Add(from);
                // Take the snapshot after both clocks are on the wire and the peer clock has been applied.
                _board.Receive(wire);
                history = _board.CatchUp().Skip(1);
                result = default;
            }
            else result = _board.Receive(wire);
        }
        if (history != null) _ = SendHistoryAsync(from, history);
        if (result.Apply is { } entry) ApplyToLocalClipboard(entry, from);
        if (result.Changed) BoardChanged?.Invoke();
    }

    // ── local clipboard → board → peers ─────────────────────────────────────────────────────────────────
    private void OnLocalCaptured(ClipEntry entry)
    {
        ClipLink[] links;
        lock (_gate)
        {
            entry.OriginId = _config.InstanceId;
            entry.OriginName = _config.DeviceName;
            if (!_board.AddLocal(entry)) return;
            links = _clockReady.ToArray();
        }
        Broadcast(links, new ClipWire { Kind = ClipWireKind.Entry, Entry = entry });
        BoardChanged?.Invoke();
    }

    // ── central management (called from the board VM) ──────────────────────────────────────────────────
    /// <summary>Manually add a text entry from this device and sync it.</summary>
    public void AddText(string text)
    {
        if (string.IsNullOrEmpty(text)) return;
        OnLocalCaptured(new ClipEntry { Kind = ClipKind.Text, Text = text, CreatedAtUnix = ClipEntry.NowUnix() });
    }

    /// <summary>Delete an entry everywhere (removes locally and tells every peer).</summary>
    public void Delete(string entryId)
    {
        ClipLink[] links;
        bool removed;
        lock (_gate)
        {
            removed = _board.Delete(entryId);
            links = _clockReady.ToArray();
        }
        Broadcast(links, new ClipWire { Kind = ClipWireKind.Delete, EntryId = entryId });
        if (removed) BoardChanged?.Invoke();
    }

    /// <summary>Clear this device's board view only (does not delete on peers).</summary>
    public void ClearLocal()
    {
        lock (_gate)
        {
            HistoryCleanupFailed = !_board.ClearLocal();
            Broadcast(_links, _board.ClockMessage());
        }
        ReportHistoryCleanup();
        BoardChanged?.Invoke();
    }

    /// <summary>Copy an entry onto this machine's clipboard (manual "use this"), suppressing the echo.</summary>
    public void CopyToLocal(ClipEntry entry) => ApplyToLocalClipboard(entry);

    // ── helpers ────────────────────────────────────────────────────────────────────────────────────────
    private async Task SendHistoryAsync(ClipLink link, IEnumerable<ClipWire> history)
    {
        foreach (var wire in history)
        {
            lock (_gate) if (!_links.Contains(link)) return;
            await SafeSend(link, wire);
        }
    }

    private void Broadcast(IEnumerable<ClipLink> links, ClipWire wire)
    {
        foreach (var link in links) _ = SafeSend(link, wire);
    }

    private async Task SafeSend(ClipLink link, ClipWire wire)
    {
        try { await link.SendAsync(wire); }
        catch (Exception ex) { Log?.Invoke(Localizer.Format("clip.log.sendFailed", link.PeerName, ex.Message)); }
    }

    private void ApplyToLocalClipboard(ClipEntry entry, ClipLink? from = null)
    {
        var app = Application.Current;
        if (app == null) return;
        app.Dispatcher.Invoke(() =>
        {
            if (from != null)
                lock (_gate)
                    if (!_links.Contains(from) || !_config.AutoApplyToLocal || !_board.Contains(entry)) return;
            try
            {
                _monitor.Suppress();   // don't re-capture & re-broadcast our own write (images re-encode, so suppress by time)
                if (entry.Kind == ClipKind.Text && entry.Text != null) System.Windows.Clipboard.SetText(entry.Text);
                else if (entry.Kind == ClipKind.Image && entry.Image != null) System.Windows.Clipboard.SetImage(DecodeImage(entry.Image));
            }
            catch (Exception ex) { Log?.Invoke(Localizer.Format("clip.log.applyFailed", ex.Message)); }
        });
    }

    private static System.Windows.Media.Imaging.BitmapImage DecodeImage(byte[] png)
    {
        var bmp = new System.Windows.Media.Imaging.BitmapImage();
        bmp.BeginInit();
        bmp.CacheOption = System.Windows.Media.Imaging.BitmapCacheOption.OnLoad;
        bmp.StreamSource = new System.IO.MemoryStream(png);
        bmp.EndInit();
        bmp.Freeze();
        return bmp;
    }

    private string CapacityMessage()
        => Localizer.Format("clip.log.capacity", MaxPeers, Links.Count, MaxLinks);

    // ── settings ──────────────────────────────────────────────────────────────────────────────────────
    /// <summary>Pin discovery to a single interface IP (or "" = all) and restart ONLY discovery so it applies
    /// immediately, keeping existing links + the clipboard monitor running. Persisted for next launch.</summary>
    public void SetDiscoveryInterface(string? ip)
    {
        lock (_gate)
        {
            _config.DiscoveryInterface = ip ?? "";
            if (_canSaveSettings) ClipConfigStore.Save(_root, _config, !_historyPolicyKnown);
        }
        if (!Running) return;
        _discovery.Stop();
        _discovery.Start(_config, _config.InstanceId, OwOWinDeployer.App.AppInfo.Version);
    }

    /// <summary>Apply edited settings live where possible (name, auto-apply, persistence, image cap) and
    /// persist them. Port / discovery-port changes take effect on the next start (returns true if a restart
    /// is needed to fully apply).</summary>
    public bool UpdateConfig(ClipSyncConfig edited) => UpdateConfig(edited, out _);

    /// <summary>Reports whether old clipboard history could be removed when persistence is off.</summary>
    public bool UpdateConfig(ClipSyncConfig edited, out bool historyRemoved)
    {
        var restartNeeded = Running && (edited.Port != _config.Port || edited.DiscoveryPort != _config.DiscoveryPort);
        lock (_gate)
        {
            edited.InstanceId = string.IsNullOrWhiteSpace(_config.InstanceId) ? Guid.NewGuid().ToString("N") : _config.InstanceId;
            edited.DiscoveryInterface = _config.DiscoveryInterface;
            var policyChanged = edited.PersistHistory != _config.PersistHistory;
            _config = edited;
            _historyPolicyKnown |= policyChanged;
            if (_canSaveSettings || policyChanged)
                _canSaveSettings = ClipConfigStore.Save(_root, _config, !_historyPolicyKnown);
            historyRemoved = _board.UpdateConfig(_config, policyChanged, _canSaveSettings);
            HistoryCleanupFailed = !historyRemoved;
        }

        ReportHistoryCleanup();
        _monitor.MaxImageBytes = _config.MaxImageBytes;
        _discovery.UpdateName(_config.DeviceName);
        BoardChanged?.Invoke();
        return restartNeeded;
    }

    private string? RenewIdentity(string previousId)
    {
        lock (_gate)
        {
            if (!_canSaveSettings || _cts is { IsCancellationRequested: true } || _config.InstanceId != previousId) return null;
            if (ClipConfigStore.RenewIdentity(_root, _config, !_historyPolicyKnown) is not { } renewed) return null;
            _config = renewed;
            return renewed.InstanceId;
        }
    }

    private void ReportHistoryCleanup()
    {
        if (HistoryCleanupFailed) Log?.Invoke(Localizer.T("clip.log.historyCleanupFailed"));
    }

    public void Dispose() => Stop();
}
