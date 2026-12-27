using System.Text.Json;
using System.Windows;
using OwOWinDeployer.Core.I18n;

namespace OwOWinDeployer.App.Services.Clip;

public sealed class ClipSyncManager : IDisposable
{
    internal const string Feature = "clipboard";
    private sealed class Channel(string fingerprint)
    {
        public string Fingerprint { get; } = fingerprint;
        public bool Ready { get; set; }
    }

    private readonly DeviceHub? _hub;
    private readonly ClipboardMonitor _monitor = new();
    private readonly Dictionary<string, Channel> _channels = new();
    private readonly string _root;
    private readonly ClipBoardSync _board;
    private readonly object _gate = new();
    private bool _canSaveSettings, _historyPolicyKnown, _disposed;
    private volatile ClipSyncConfig _config;

    public ClipSyncConfig Config => _config;
    public string InstanceId => _config.InstanceId;
    public bool HistoryCleanupFailed { get; private set; }
    public bool Running => _hub is { Port: > 0 } && _hub.Devices.Any(d => d.Allowed.Contains(Feature));
    public bool Connected => _hub?.Devices.Any(d => d.Active.Contains(Feature)) == true;
    public IReadOnlyList<ClipEntry> Board { get { lock (_gate) return _board.Snapshot(); } }

    public event Action? BoardChanged;
    public event Action? SharingChanged;
    public event Action<string>? Log;

    internal ClipSyncManager(string root, DeviceHub? hub = null)
    {
        _root = root;
        _hub = hub;
        var settings = ClipConfigStore.LoadSettings(root);
        _config = settings.Config;
        _canSaveSettings = settings.Writable;
        _historyPolicyKnown = settings.CleanupAllowed || (settings.Writable && settings.Config.PersistHistory);
        _board = new ClipBoardSync(root);
        HistoryCleanupFailed = !_board.Load(_config, settings.CleanupAllowed, settings.Writable);
        _monitor.Captured += OnLocalCaptured;
        _monitor.Log += message => Log?.Invoke(message);
        if (hub == null) return;
        hub.Changed += OnHubChanged;
        hub.Opened += OnOpened;
        hub.Closed += OnClosed;
        hub.Received += OnReceived;
        OnHubChanged();
    }

    private void OnHubChanged()
    {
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

    private void OnOpened(LinkDevice peer, string feature)
    {
        if (feature != Feature) return;
        lock (_gate)
        {
            if (_disposed) return;
            var channel = _channels[peer.Fingerprint] = new(peer.Fingerprint);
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
        ClipWire? wire;
        try { wire = ClipProtocol.FromJson<ClipWire>(bytes); }
        catch (JsonException) { return; }
        if (wire == null || wire.Entry is { } entry && !ValidEntry(entry)) return;

        Channel channel;
        IEnumerable<ClipWire>? history = null;
        (bool Changed, ClipEntry? Apply) result;
        lock (_gate)
        {
            if (!_channels.TryGetValue(peer.Fingerprint, out channel!)) return;
            if (!channel.Ready)
            {
                if (!ClipBoardSync.IsClockMessage(wire)) return;
                _board.Receive(wire);
                channel.Ready = true;
                history = _board.CatchUp().Skip(1);
                result = default;
            }
            else result = _board.Receive(wire);
        }
        if (history != null) _ = SendHistoryAsync(channel, history);
        if (result.Apply is { } apply) ApplyToLocalClipboard(apply, channel);
        if (result.Changed) BoardChanged?.Invoke();
    }

    private static bool ValidEntry(ClipEntry entry)
        => entry.CreatedAtUnix >= DateTimeOffset.MinValue.ToUnixTimeMilliseconds()
            && entry.CreatedAtUnix <= DateTimeOffset.MaxValue.ToUnixTimeMilliseconds()
            && entry.Kind switch
            {
                ClipKind.Text => !string.IsNullOrEmpty(entry.Text),
                ClipKind.Image => entry.Image is { Length: > 0 } && entry.ImageW > 0 && entry.ImageH > 0,
                _ => false,
            };

    private void OnLocalCaptured(ClipEntry entry)
    {
        lock (_gate)
        {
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

    public void Delete(string entryId)
    {
        bool removed;
        lock (_gate)
        {
            removed = _board.Delete(entryId);
            Broadcast(new ClipWire { Kind = ClipWireKind.Delete, EntryId = entryId }, readyOnly: true);
        }
        if (removed) BoardChanged?.Invoke();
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

    public void CopyToLocal(ClipEntry entry) => ApplyToLocalClipboard(entry);

    private bool Current(Channel channel) => _channels.GetValueOrDefault(channel.Fingerprint) == channel;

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
            return await _hub!.SendAsync(channel.Fingerprint, Feature, bytes).ConfigureAwait(false);
        Log?.Invoke(Localizer.T("devices.clipTooLarge"));
        return true;
    }

    private void ApplyToLocalClipboard(ClipEntry entry, Channel? from = null)
    {
        var ui = Application.Current?.Dispatcher;
        if (ui == null) return;
        void Apply()
        {
            if (from != null)
                lock (_gate)
                    if (!Current(from) || !_config.AutoApplyToLocal || !_board.Contains(entry)
                        || _hub?.Devices.Any(d => d.Fingerprint == from.Fingerprint && d.Active.Contains(Feature)) != true) return;
            try
            {
                _monitor.Suppress();
                if (entry.Kind == ClipKind.Text && entry.Text != null) System.Windows.Clipboard.SetText(entry.Text);
                else if (entry.Kind == ClipKind.Image && entry.Image != null) System.Windows.Clipboard.SetImage(DecodeImage(entry.Image));
            }
            catch (Exception ex) { Log?.Invoke(Localizer.Format("clip.log.applyFailed", ex.Message)); }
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
        lock (_gate)
        {
            edited.InstanceId = _config.InstanceId;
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
            _hub.Opened -= OnOpened;
            _hub.Closed -= OnClosed;
            _hub.Received -= OnReceived;
            _hub.Changed -= OnHubChanged;
        }
        lock (_gate)
        {
            _disposed = true;
            _channels.Clear();
            _board.Stop();
        }
        _monitor.Dispose();
    }
}
