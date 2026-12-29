using System.Text.Json;
using System.Windows;
using OwOWinDeployer.Core.I18n;

namespace OwOWinDeployer.App.Services.Clip;

public sealed partial class ClipSyncManager : IDisposable
{
    internal const string Feature = "clipboard";
    private sealed class Channel(string fingerprint, Guid grant)
    {
        public string Fingerprint { get; } = fingerprint;
        public Guid Grant { get; } = grant;
        public bool Ready { get; set; }
    }

    private DeviceHub? _hub;
    private Guid _grant;
    private readonly ClipboardMonitor _monitor = new();
    private readonly Dictionary<string, Channel> _channels = new();
    private readonly string _root;
    private readonly ClipBoardSync _board;
    private readonly object _gate = new();
    private bool _canSaveSettings, _historyPolicyKnown, _disposed;
    private volatile ClipSyncConfig _config;

    public ClipSyncConfig Config => _config;
    public string InstanceId => _config.InstanceId;
    public bool HistoryRecovered => _board.HistoryRecovered;
    public bool HistoryCleanupFailed { get; private set; }
    public bool Running => ActiveGrant != Guid.Empty;
    private Guid ActiveGrant => _hub is { Port: > 0 } hub ? hub.Devices.FirstOrDefault()?.ClipboardGrant ?? Guid.Empty : Guid.Empty;
    public bool Connected => _hub?.Devices.Any(d => d.Active.Contains(Feature)) == true;
    public IReadOnlyList<ClipEntry> Board { get { lock (_gate) return _board.Snapshot(); } }

    public event Action? BoardChanged;
    public event Action? SharingChanged;
    public event Action<string>? Log;

    internal ClipSyncManager(string root, DeviceHub? hub = null)
    {
        _root = root;
        var settings = ClipConfigStore.LoadSettings(root);
        _config = settings.Config;
        _canSaveSettings = settings.Writable;
        _historyPolicyKnown = settings.CleanupAllowed || (settings.Writable && settings.Config.PersistHistory);
        _board = new ClipBoardSync(root);
        _board.OversizeText += ReportOversize;
        _board.RecoveredHistory += () => Log?.Invoke(Localizer.T("devices.clipHistoryRecovered"));
        HistoryCleanupFailed = !_board.Load(_config, settings.CleanupAllowed, settings.Writable);
        _monitor.Captured += OnLocalCaptured;
        if (_config.ShareFiles) _monitor.FilesCaptured += OnFilesCaptured;
        _monitor.Log += message => Log?.Invoke(message);
        if (hub != null) Attach(hub);
    }

    internal void Attach(DeviceHub hub)
    {
        _hub = hub;
        lock (_gate)
            if (hub.Devices.FirstOrDefault() is { } known) _board.BindGrant(known.ClipboardGrant, known.Fingerprint);
        hub.Changed += OnHubChanged;
        hub.Opened += OnOpened;
        hub.Closed += OnClosed;
        hub.Received += OnReceived;
        if (hub.FileTransfers is { } files)
        {
            files.ClipboardReceiving += OnFilesReceiving;
            files.ClipboardReceived += OnFilesReceived;
            files.ClipboardOffered += OnClipboardOffered;
            hub.EnableClipboardFiles(_config.ShareFiles);
        }
        OnHubChanged();
    }

    internal void OnHubChanged()
    {
        lock (_gate) SyncGrant();
        SharingChanged?.Invoke();
        Application.Current?.Dispatcher.InvokeAsync(() =>
        {
            if (_disposed) return;
            if (!Running) { _monitor.Stop(); return; }
            if (_monitor.Running) return;
            lock (_gate) HistoryCleanupFailed = !_board.RetryHistoryCleanup();
            ReportHistoryCleanup();
            _monitor.MaxImageBytes = _config.MaxImageBytes;
            _monitor.Start();
        });
    }

    private Guid SyncGrant()
    {
        var next = ActiveGrant;
        if (next != _grant)
        {
            _grant = next;
            if (next != Guid.Empty && _hub?.Devices.FirstOrDefault(d => d.ClipboardGrant == next) is { } peer)
                _board.BindGrant(next, peer.Fingerprint);
            _channels.Clear();
            _board.Stop();
            BoardChanged?.Invoke();
        }
        return next;
    }

    private void OnOpened(LinkDevice peer, string feature)
    {
        if (feature != Feature) return;
        lock (_gate)
        {
            if (_disposed || peer.ClipboardGrant == Guid.Empty || SyncGrant() != peer.ClipboardGrant) return;
            var channel = _channels[peer.Fingerprint] = new(peer.Fingerprint, peer.ClipboardGrant);
            // Send a clock before any entries so both sides can order new copies after catch-up.
            _ = SendAsync(channel, _board.ClockMessage());
        }
    }

    private void OnClosed(LinkDevice peer, string feature)
    {
        if (feature != Feature) return;
        lock (_gate) _channels.Remove(peer.Fingerprint);
    }

    private void OnReceived(LinkDevice peer, string feature, byte[] bytes)
    {
        if (feature != Feature) return;
        var imageLimit = Math.Clamp(_config.MaxImageBytes, 1, 16 * 1024 * 1024);
        var maxPacket = Math.Max(6 * ClipBoardSync.MaxTextLength, 4 * ((imageLimit + 2) / 3)) + 8192;
        if (bytes.Length > maxPacket) { ReportOversize(); return; }
        ClipWire? wire;
        try { wire = ClipProtocol.FromJson<ClipWire>(bytes); }
        catch (JsonException) { return; }
        if (wire == null) return;

        Channel channel;
        IEnumerable<ClipWire>? history = null;
        (bool Changed, ClipEntry? Apply) result;
        lock (_gate)
        {
            if (SyncGrant() != peer.ClipboardGrant || !_channels.TryGetValue(peer.Fingerprint, out channel!)) return;
            if (wire.Entry is { } entry) entry.ShareGrant = channel.Grant;
            if (!channel.Ready)
            {
                if (!ClipBoardSync.IsClockMessage(wire)) return;
                _board.Receive(wire, channel.Grant, channel.Fingerprint);
                channel.Ready = true;
                history = _board.CatchUp(channel.Grant, channel.Fingerprint).Skip(1);
                result = default;
            }
            else result = _board.Receive(wire, channel.Grant, channel.Fingerprint);
        }
        if (history != null) _ = SendHistoryAsync(channel, history);
        if (result.Apply is { } apply) ApplyToLocalClipboard(apply, channel);
        if (result.Changed) BoardChanged?.Invoke();
    }

    private void OnLocalCaptured(ClipEntry entry)
    {
        lock (_gate)
        {
            var grant = SyncGrant();
            if (grant == Guid.Empty) return;
            entry.ShareGrant = grant;
            entry.SharePeer = _hub?.Devices.FirstOrDefault(d => d.ClipboardGrant == grant)?.Fingerprint;
            if (entry.SharePeer == null) return;
            entry.OriginId = LocalOrigin;
            entry.OriginName = _config.DeviceName;
            if (!_board.AddLocal(entry)) return;
            Broadcast(new ClipWire { Kind = ClipWireKind.Entry, Entry = entry }, readyOnly: true);
        }
        BoardChanged?.Invoke();
    }

    internal string LocalOrigin => string.IsNullOrWhiteSpace(_config.InstanceId) ? _hub?.Fingerprint ?? "" : _config.InstanceId;

    public void AddText(string text)
    {
        if (text.Length != 0)
            OnLocalCaptured(new ClipEntry { Kind = ClipKind.Text, Text = text, CreatedAtUnix = ClipEntry.NowUnix() });
    }

    public bool Delete(string entryId)
    {
        bool removed;
        lock (_gate)
        {
            var grant = SyncGrant();
            var current = _hub?.Devices.FirstOrDefault(d => d.ClipboardGrant == grant && grant != Guid.Empty);
            var entry = _board.Snapshot().FirstOrDefault(e => e.Id == entryId);
            var shared = current != null && entry?.SharePeer == current.Fingerprint;
            removed = _board.Delete(entryId);
            if (shared) Broadcast(new ClipWire { Kind = ClipWireKind.Delete, EntryId = entryId }, readyOnly: true);
        }
        if (removed) BoardChanged?.Invoke();
        return removed;
    }

    public void ClearLocal()
    {
        lock (_gate)
        {
            HistoryCleanupFailed = !_board.ClearLocal();
            Broadcast(_board.ClockMessage(), readyOnly: false);
        }
        ReportHistoryCleanup();
        BoardChanged?.Invoke();
    }

    public void CopyToLocal(ClipEntry entry, Action<bool>? completed = null)
        => ApplyToLocalClipboard(entry, completed: completed);

    private bool Current(Channel channel) => _channels.GetValueOrDefault(channel.Fingerprint) == channel && ActiveGrant == channel.Grant;

    private async Task SendHistoryAsync(Channel channel, IEnumerable<ClipWire> history)
    {
        foreach (var wire in history)
        {
            Task<bool> send;
            lock (_gate)
            {
                if (!Current(channel)) return;
                if (wire.Entry is { } entry && !_board.Contains(entry)) continue;
                send = SendAsync(channel, wire);
            }
            if (!await send.ConfigureAwait(false)) return;
        }
    }

    private void Broadcast(ClipWire wire, bool readyOnly)
    {
        foreach (var channel in _channels.Values)
            if (!readyOnly || channel.Ready) _ = SendAsync(channel, wire);
    }

    private async Task<bool> SendAsync(Channel channel, ClipWire wire)
    {
        var bytes = ClipProtocol.ToJson(wire);
        if (bytes.Length <= LinkEdition.MaxMessage)
            return await _hub!.SendAsync(channel.Fingerprint, Feature, bytes, channel.Grant).ConfigureAwait(false);
        ReportOversize();
        return true;
    }

    private void ReportOversize() => Log?.Invoke(Localizer.T("devices.clipTooLarge"));

    private void ApplyToLocalClipboard(ClipEntry entry, Channel? from = null, Action<bool>? completed = null)
    {
        var ui = Application.Current?.Dispatcher;
        if (ui == null) { completed?.Invoke(false); return; }
        void Apply()
        {
            if (from != null)
                lock (_gate)
                    if (!Current(from) || !_config.AutoApplyToLocal || !_board.Contains(entry)
                        || _hub?.Devices.Any(d => d.Fingerprint == from.Fingerprint && d.Active.Contains(Feature)) != true) return;
            var copied = false;
            try
            {
                _monitor.Suppress();
                if (entry.Kind == ClipKind.Text && entry.Text != null)
                {
                    System.Windows.Clipboard.SetText(entry.Text);
                    copied = true;
                }
                else if (entry.Kind == ClipKind.Image && entry.Image != null)
                {
                    System.Windows.Clipboard.SetImage(DecodeImage(entry.Image));
                    copied = true;
                }
            }
            catch (Exception ex) { Log?.Invoke(Localizer.Format("clip.log.applyFailed", ex.Message)); }
            completed?.Invoke(copied);
        }
        if (ui.CheckAccess()) Apply();
        else ui.InvokeAsync(Apply);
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

    public void UpdateConfig(ClipSyncConfig edited) => UpdateConfig(edited, out _);

    public void UpdateConfig(ClipSyncConfig edited, out bool historyRemoved)
    {
        bool shareFilesChanged;
        lock (_gate)
        {
            edited.InstanceId = _config.InstanceId;
            var policyChanged = edited.PersistHistory != _config.PersistHistory;
            shareFilesChanged = edited.ShareFiles != _config.ShareFiles;
            _config = edited;
            _historyPolicyKnown |= policyChanged;
            if (_canSaveSettings || policyChanged)
                _canSaveSettings = ClipConfigStore.Save(_root, _config, !_historyPolicyKnown);
            historyRemoved = _board.UpdateConfig(_config, policyChanged, _canSaveSettings);
            HistoryCleanupFailed = !historyRemoved;
        }
        if (shareFilesChanged)
        {
            if (edited.ShareFiles) _monitor.FilesCaptured += OnFilesCaptured;
            else
            {
                _monitor.FilesCaptured -= OnFilesCaptured;
                lock (_gate) _clipboardSequences.Clear();
            }
            if (_hub?.FileTransfers != null) _hub.EnableClipboardFiles(edited.ShareFiles);
        }
        ReportHistoryCleanup();
        _monitor.MaxImageBytes = _config.MaxImageBytes;
        BoardChanged?.Invoke();
    }

    private void ReportHistoryCleanup()
    {
        if (HistoryCleanupFailed) Log?.Invoke(Localizer.T("clip.log.historyCleanupFailed"));
    }

    public void Dispose()
    {
        if (_hub != null)
        {
            if (_hub.FileTransfers is { } files)
            {
                _hub.EnableClipboardFiles(false);
                files.ClipboardReceiving -= OnFilesReceiving;
                files.ClipboardReceived -= OnFilesReceived;
                files.ClipboardOffered -= OnClipboardOffered;
            }
            _hub.Opened -= OnOpened;
            _hub.Closed -= OnClosed;
            _hub.Received -= OnReceived;
            _hub.Changed -= OnHubChanged;
        }
        VirtualClipboard? clipboard;
        lock (_gate)
        {
            _disposed = true;
            clipboard = _virtualClipboard;
            _virtualClipboard = null;
            _channels.Clear();
            _board.Stop();
        }
        clipboard?.Dispose();
        _monitor.Dispose();
    }
}
