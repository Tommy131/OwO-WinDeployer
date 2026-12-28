using System.IO;
using System.Windows;
using System.Windows.Threading;
using OwOWinDeployer.App.Views.Link;
using OwOWinDeployer.App.Views.Pet;
using OwOWinDeployer.Core.I18n;
using OwOWinDeployer.App.Services.Link.Input;

namespace OwOWinDeployer.App.Services.Link.Typing;

internal sealed class TypingSharing : IDisposable
{
    private readonly MyDevices _devices;
    private readonly Func<KeyWidgetWindow?> _pet;
    private readonly ITypingSource _source;
    private readonly DispatcherTimer _timer;
    private readonly KeyboardMonitor _keyboard = new();
    private readonly TypingRun _run = new();
    private readonly TypingInbox _inbox = new();
    private readonly TypingPending _pending = new();
    private readonly TypingPauseState _pause = new();
    private readonly TypingProbe _probe;
    private readonly HashSet<string> _notified = new(StringComparer.OrdinalIgnoreCase);
    private DeviceHub? _hub;
    private LinkDevice? _peer;
    private TypingStrip? _strip;
    private CancellationTokenSource? _sending;
    private Task<bool>? _sent;
    private TypingTarget _keyTarget;
    private long _lastKey, _firstKey, _lastRead, _noticeUntil;
    private int _generation, _wake;
    private TypingInput _input;
    private bool _reading, _disposed;

    private string? _unsupported;

    public TypingSharing(MyDevices devices, Func<KeyWidgetWindow?> pet, ITypingSource source)
    {
        (_devices, _pet, _source) = (devices, pet, source);
        _probe = new(source, () => CanCapture);
        _timer = new(DispatcherPriority.Background) { Interval = TypingCadence.Idle };
        _timer.Tick += (_, _) => Tick();
        _keyboard.Pressed += Press;
        InputShare.KeysGoToPeerChanged += RoutingChanged;
        InputShare.ControlledByPeerChanged += RoutingChanged;
        _devices.CopyTyping = CopyVisible;
        _devices.CanCopyTyping = () => _inbox.Text != null && SettingsStore.Load().ShowReceivedTyping;
        _devices.ToggleTypingPause = TogglePause;
        _devices.TypingPaused = () => _pause.Paused(_peer?.TypingPaused == true);
        _devices.HubCreated += Attach;
        if (_devices.Hub is { } hub) Attach(hub);
    }

    private void Attach(DeviceHub hub)
    {
        _hub = hub;
        hub.Changed += Changed;
        hub.Received += Receive;
        hub.Closed += Closed;
        Refresh();
    }

    private void Changed() => _timer.Dispatcher.BeginInvoke(Refresh);
    internal static bool CaptureAllowed(bool sending, bool receiving) => !sending && !receiving;
    private static bool CanCapture => CaptureAllowed(InputShare.KeysGoToPeer, InputShare.ControlledByPeer);
    private void RoutingChanged()
    {
        if (!CanCapture) StopCapture();
        else if (_timer.IsEnabled) _timer.Dispatcher.BeginInvoke(Tick);
    }

    private void Refresh()
    {
        if (_disposed) return;
        var peer = _hub?.Devices.SingleOrDefault();
        if (peer?.PairingInstance != _peer?.PairingInstance)
        {
            StopCapture();
            _inbox.Clear();
            _pending.Clear();
            _pause.Failed = false;
        }
        _peer = peer;
        if (peer?.Active.Contains(TypingMessage.Feature) != true)
        {
            StopCapture();
            _inbox.Clear();
            _pending.Clear();
            _timer.Stop();
            _strip?.HideAll();
        }
        else
        {
            _timer.Start();
            Tick();
        }
        _devices.NotifyTypingPause();
    }

    private void StopCapture()
    {
        if (_sending == null) return;
        if (_peer is { } peer) _hub?.EndTyping(peer);
        _keyboard.Stop();
        _sending.Cancel();
        _sending.Dispose();
        _sending = null;
        _generation++;
        _run.Reset();
        _input = default;
        _keyTarget = default;
    }

    private void Press(TypingKey key)
    {
        if (_sending == null || !CanCapture) return;
        var target = _source.Target();
        _lastKey = Environment.TickCount64;
        if (!_input.HasActivity || target != _keyTarget) _firstKey = _lastKey;
        if (target != _keyTarget) _input = default;
        _keyTarget = target;
        if (key == TypingKey.Shortcut)
        {
            _run.Shortcut(_lastKey);
            _input = default;
        }
        _input = _input.Add(key);
        _timer.Interval = TypingCadence.Busy;
        // Waiting would count the first letters as text that was there before.
        if (key == TypingKey.Text && _run.NeedsBaseline && !_reading && _lastKey - _lastRead >= 125) _ = ReadAsync(_lastKey);
    }

    private void Tick()
    {
        if (_disposed || _peer is not { } peer) return;
        if (_hub?.Devices.SingleOrDefault() is not { } current || current.PairingInstance != peer.PairingInstance
            || !current.Active.Contains(TypingMessage.Feature))
        {
            HideAndStop();
            _timer.Stop();
            return;
        }
        var now = Environment.TickCount64;
        var paused = _pause.Paused(current.TypingPaused);
        var incoming = _pending.Take(now);
        var settings = SettingsStore.Load();
        var showIncoming = settings.ShowReceivedTyping && (incoming != null || _inbox.Text != null);
        if (!_source.IsInteractive())
        {
            HideAndStop();
            return;
        }
        var monitors = DesktopWindow.Monitors();
        if (monitors.Count == 0 || AutomationTypingSource.FullScreen(monitors))
        {
            HideAndStop();
            return;
        }

        if (showIncoming && incoming is { } update && update.Peer == peer.PairingInstance
            && _inbox.Receive(update.Message, now))
        {
            if (_inbox.Text != null) _pet()?.TapFromOtherDevice();
            System.Windows.Input.CommandManager.InvalidateRequerySuggested();
        }
        if (!settings.ShowReceivedTyping) _inbox.Clear();
        if (_inbox.Expire(now)) System.Windows.Input.CommandManager.InvalidateRequerySuggested();

        _strip ??= new(TogglePause);
        var title = Localizer.Format("typingShare.from", peer.Name.Length > 0 ? peer.Name : Localizer.T("devices.unnamed"));
        var notice = now < _noticeUntil && _unsupported is { } program ? Localizer.Format("typingShare.unsupported", program) : null;
        _strip.Render(paused ? "typingShare.resume" : "typingShare.pause", notice, title, _inbox.Text,
            settings.ReceivedTypingSize, _inbox.Opacity(now), _pet(), monitors);

        if (paused || !_strip.SignVisible || !CanCapture) StopCapture();
        else if (_sending == null && _keyboard.Start())
        {
            _lastKey = now;
            _sending = new();
        }

        var hot = _sending != null && now - _lastKey < 8000;
        if (_sending != null)
        {
            if (hot && !_reading && now - _lastRead >= 125
                && (!_input.HasActivity || now - _lastKey >= 120 || now - _firstKey >= 250))
                _ = ReadAsync(now);
            if (CanCapture && (_sent == null || _sent.IsCompleted) && _run.Next(now) is { } outgoing)
                _sent = _hub!.SendAsync(peer.Fingerprint, TypingMessage.Feature, outgoing.Encode(), null, _sending.Token);
        }
        _timer.Interval = TypingCadence.Interval(_sending != null, now - _lastKey, _inbox.Text != null, _pending.HasUpdate);
    }

    private void HideAndStop()
    {
        StopCapture();
        _inbox.Clear();
        _pending.Clear();
        _strip?.HideAll();
        _timer.Interval = TypingCadence.Idle;
    }

    private async Task ReadAsync(long now)
    {
        if (!CanCapture) return;
        var target = _source.Target();
        var input = _input;
        var generation = _generation;
        var revision = _run.Revision;
        var quiet = now - _lastKey >= 120;
        _input = default;
        _lastRead = now;
        if (input.HasActivity && target != _keyTarget)
        {
            _run.Observe(null, default, default, now);
            return;
        }
        _reading = true;
        TypingRead result;
        try { result = await _probe.ReadAsync(target); }
        finally { _reading = false; }

        if (_disposed || generation != _generation || _sending == null || !CanCapture) return;
        if (target != _source.Target())
        {
            _run.Observe(null, default, default, now);
            return;
        }
        _run.Observe(result.Snapshot, input, _input, Environment.TickCount64, result.Deferred, revision, quiet);
        if (result.Unsupported is { } program && _notified.Count < 256 && _notified.Add(program))
            (_unsupported, _noticeUntil) = (program, now + 6000);
    }

    private void Receive(LinkDevice peer, string feature, byte[] bytes)
    {
        if (feature != TypingMessage.Feature || !TypingMessage.TryRead(bytes, out var message)
            || _timer.Dispatcher.HasShutdownStarted || !_pending.Offer(peer.PairingInstance, message)
            || Interlocked.Exchange(ref _wake, 1) != 0) return;
        _timer.Dispatcher.BeginInvoke(() =>
        {
            Interlocked.Exchange(ref _wake, 0);
            if (_timer.IsEnabled && _timer.Interval != TypingCadence.Busy) _timer.Interval = TypingCadence.Busy;
        });
    }

    private void Closed(LinkDevice peer, string feature)
    {
        if (feature != TypingMessage.Feature || _timer.Dispatcher.HasShutdownStarted) return;
        _timer.Dispatcher.Invoke(() =>
        {
            if (_peer?.PairingInstance != peer.PairingInstance) return;
            _inbox.Clear();
            _pending.Clear();
            _strip?.ClearText();
            StopCapture();
            Refresh();
        });
    }

    private void CopyVisible()
    {
        if (_inbox.Text is { } text && SettingsStore.Load().ShowReceivedTyping && _source.IsInteractive()
            && !AutomationTypingSource.FullScreen(DesktopWindow.Monitors())) TypingStrip.Copy(text);
    }

    private void TogglePause()
    {
        if (_peer is not { } peer) return;
        var pause = _pause.Next(peer.TypingPaused);
        if (pause) StopCapture();
        try
        {
            _hub?.PauseTyping(peer.Fingerprint, pause);
            _pause.Failed = false;
        }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException)
        {
            _pause.Failed = true;
            _devices.NotifyTypingPause();
            Tick();
            Dialogs.Show(Localizer.T("devices.saveFailed"), Localizer.T("typingShare.title"));
            return;
        }
        Refresh();
    }

    public void Dispose()
    {
        _disposed = true;
        InputShare.KeysGoToPeerChanged -= RoutingChanged;
        InputShare.ControlledByPeerChanged -= RoutingChanged;
        _timer.Stop();
        _devices.HubCreated -= Attach;
        _devices.CopyTyping = null;
        _devices.CanCopyTyping = null;
        _devices.ToggleTypingPause = null;
        _devices.TypingPaused = null;
        if (_hub is { } hub) { hub.Changed -= Changed; hub.Received -= Receive; hub.Closed -= Closed; }
        StopCapture();
        _inbox.Clear();
        _strip?.Dispose();
    }
}
