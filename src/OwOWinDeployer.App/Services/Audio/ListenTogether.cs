using System.IO;
using System.Windows;
using System.Windows.Threading;
using OwOWinDeployer.App.Services.Link;

namespace OwOWinDeployer.App.Services.Audio;

internal interface IMusicLink
{
    event Action<string>? Opened;
    event Action<string>? Closed;
    event Action<string, byte[]>? Received;
    Task<bool> SendAsync(string peer, byte[] bytes);
}

internal readonly record struct MusicPlayback(Groove? Groove, PlayerSignal? Player, bool Sounds,
    bool Remote = false, bool FollowBeat = false);

public sealed class ListenTogether : IDisposable
{
    private const string Feature = "music";
    private const double ProbeEvery = 0.5, ReplyEvery = 0.25, PacketsPerSecond = 16, Burst = 12;
    internal const double ListeningLifetime = 10;
    private const double RenewListeningEvery = 3;
    private static DeviceHub? _hub;
    private static ListenTogether? _shared;

    private readonly object _gate = new();
    private readonly IMusicLink _link;
    private readonly Func<double> _now;
    private readonly Func<double, Groove?> _hear;
    private readonly Action<bool> _listen;
    private readonly Func<bool> _wantsMusic;
    private Session? _session;
    private Task<bool>? _sending;
    private bool _disposed;

    private sealed class Session
    {
        public readonly string Peer;
        public readonly ClockOffset Clock = new();
        public GrooveSender Sender = new();
        public GrooveFollower Follower;
        public double Tokens = Burst, RefilledAt, ProbeAfter, ReplyAfter;
        public double HeardAt = double.NegativeInfinity;
        public double? Ping;
        public bool LocalListening, AnnouncedListening;
        public double RenewAt, ListeningUntil = double.NegativeInfinity, InterestSentAt = double.NegativeInfinity;

        public Session(string peer, double now)
        {
            (Peer, RefilledAt) = (peer, now);
            Follower = new(Clock);
        }
    }

    /// <summary>Call on the UI thread, before starting the hub.</summary>
    public static void Attach(DeviceHub hub)
    {
        var app = Application.Current;
        app.Dispatcher.VerifyAccess();
        if (ReferenceEquals(_hub, hub)) return;
        if (_hub != null) throw new InvalidOperationException("Listen together already has a device hub.");

        var link = new HubLink(hub, app.Dispatcher);
        var together = new ListenTogether(link, () => MusicSense.Clock, now => MusicEar.Shared.ForSharing(now),
            on => MusicEar.Shared.Share(on, TimeSpan.FromSeconds(ListeningLifetime)), () => MusicEar.Shared.CanDance);
        var timer = new DispatcherTimer(DispatcherPriority.Background, app.Dispatcher) { Interval = TimeSpan.FromMilliseconds(50) };
        timer.Tick += (_, _) => together.Poll();
        link.Opened += _ => timer.Start();
        link.Closed += _ => timer.Stop();
        _hub = hub;
        _shared = together;
        link.ReadOpenChannels();
        app.Exit += (_, _) =>
        {
            timer.Stop();
            link.Dispose();
            together.Dispose();
            (_shared, _hub) = (null, null);
        };
    }

    internal static bool CanHearRemote => _shared?.CanReceive == true;

    internal bool CanReceive
    {
        get { lock (_gate) return _session != null && _wantsMusic(); }
    }

    internal static MusicPlayback Hear(double now, Groove? local, PlayerSignal? player, bool sounds) =>
        _shared?.Playback(now, local, player, sounds) ?? new(local, player, sounds);

    internal ListenTogether(IMusicLink link, Func<double> now, Func<double, Groove?> hear, Action<bool> listen, Func<bool> wantsMusic)
    {
        (_link, _now, _hear, _listen, _wantsMusic) = (link, now, hear, listen, wantsMusic);
        link.Opened += Open;
        link.Closed += Close;
        link.Received += Receive;
    }

    private void Open(string peer)
    {
        lock (_gate)
        {
            if (_disposed || _session?.Peer == peer) return;
            if (_session != null) _listen(false);
            _session = new Session(peer, _now());
        }
    }

    private void Close(string peer)
    {
        lock (_gate)
        {
            if (_session?.Peer != peer) return;
            _session = null;
            _listen(false);
        }
    }

    internal MusicPlayback Playback(double now, Groove? local, PlayerSignal? player, bool sounds)
    {
        lock (_gate)
        {
            if (_wantsMusic() && local == null && _session?.Follower.At(now) is { } remote)
                return new(remote, null, true, Remote: true, FollowBeat: true);
            return new(local, player, sounds, FollowBeat: _session != null);
        }
    }

    internal void Poll()
    {
        lock (_gate)
        {
            if (_session is not { } session) return;
            var now = _now();
            if (session.ListeningUntil != double.NegativeInfinity && now >= session.ListeningUntil)
                StopSharing(session);

            var listening = _wantsMusic();
            if (!listening && session.LocalListening)
            {
                session.Follower = new(session.Clock);
                session.HeardAt = double.NegativeInfinity;
            }
            session.LocalListening = listening;
            if (Busy) return;
            if (listening != session.AnnouncedListening || listening && now >= session.RenewAt)
            {
                session.AnnouncedListening = listening;
                session.RenewAt = now + RenewListeningEvery;
                Send(session, BeatMessage.Interest(now, listening));
                return;
            }
            if (now < session.ListeningUntil && session.Sender.Update(now, _hear(now)) is { } outbound)
                Send(session, outbound);
            else if (listening) Probe(session, now);
        }
    }

    private void Receive(string peer, byte[] bytes)
    {
        if (bytes.Length is < BeatMessage.HeaderSize or > BeatMessage.MaxSize) return;
        var arrived = _now();
        lock (_gate)
        {
            if (_session is not { } session || peer != session.Peer) return;
            session.Tokens = Math.Min(Burst, session.Tokens + Math.Max(0, arrived - session.RefilledAt) * PacketsPerSecond);
            session.RefilledAt = Math.Max(arrived, session.RefilledAt);
            if (session.Tokens < 1) return;
            session.Tokens--;
            if (BeatMessage.Parse(bytes) is not { } message) return;

            switch (message.Kind)
            {
                case BeatMessageKind.Listening or BeatMessageKind.NotListening when message.SentAt > session.InterestSentAt:
                    session.InterestSentAt = message.SentAt;
                    if (message.Kind == BeatMessageKind.Listening)
                    {
                        session.ListeningUntil = arrived + ListeningLifetime;
                        _listen(true);
                    }
                    else StopSharing(session);
                    break;
                case BeatMessageKind.Ping when arrived < session.ListeningUntil && !Busy && arrived >= session.ReplyAfter:
                    session.ReplyAfter = arrived + ReplyEvery;
                    Send(session, BeatMessage.Pong(message.SentAt, arrived, _now()));
                    break;
                case BeatMessageKind.Pong when session.Ping == message.PingSentAt:
                    if (session.Clock.AddSample(message.PingSentAt, message.PingReceivedAt, message.SentAt, arrived))
                        session.Ping = null;
                    break;
                case BeatMessageKind.Beat or BeatMessageKind.Stop when _wantsMusic():
                    session.Clock.Expire(arrived);
                    if (session.Follower.Receive(message, arrived))
                    {
                        session.HeardAt = message.Kind == BeatMessageKind.Beat ? arrived : double.NegativeInfinity;
                        Probe(session, arrived);
                    }
                    break;
            }
        }
    }

    private void StopSharing(Session session)
    {
        session.ListeningUntil = double.NegativeInfinity;
        session.Sender = new();
        _listen(false);
    }

    private void Probe(Session session, double now)
    {
        if (Busy || now - session.HeardAt >= GrooveFollower.Timeout || now < session.ProbeAfter) return;
        session.Ping = now;
        session.ProbeAfter = now + ProbeEvery;
        Send(session, BeatMessage.Ping(now));
    }

    private bool Busy => _sending is { IsCompleted: false };

    private void Send(Session session, BeatMessage message)
    {
        // A slow socket can have one write outstanding. Future polls use fresh beat state.
        _sending = _link.SendAsync(session.Peer, message.Encode());
        if (!_sending.IsCompletedSuccessfully) _ = ObserveSendAsync(_sending);
    }

    private static async Task ObserveSendAsync(Task<bool> send)
    {
        try { await send.ConfigureAwait(false); }
        catch (Exception ex) when (ex is IOException or OperationCanceledException or ObjectDisposedException) { }
    }

    public void Dispose()
    {
        lock (_gate)
        {
            if (_disposed) return;
            _disposed = true;
            _link.Opened -= Open;
            _link.Closed -= Close;
            _link.Received -= Receive;
            if (_session is { } session) Close(session.Peer);
        }
    }

    private sealed class HubLink : IMusicLink, IDisposable
    {
        private readonly DeviceHub _hub;
        private readonly Dispatcher _ui;
        public event Action<string>? Opened;
        public event Action<string>? Closed;
        public event Action<string, byte[]>? Received;

        public HubLink(DeviceHub hub, Dispatcher ui)
        {
            (_hub, _ui) = (hub, ui);
            hub.Opened += OnOpen;
            hub.Closed += OnClose;
            hub.Received += OnReceive;
        }

        public void ReadOpenChannels()
        {
            foreach (var peer in _hub.Devices)
                if (peer.Active.Contains(Feature)) Opened?.Invoke(peer.Fingerprint);
        }

        private void OnOpen(LinkDevice peer, string feature)
        {
            if (feature == Feature) OnUi(() =>
            {
                if (_hub.Devices.Any(d => d.Fingerprint == peer.Fingerprint && d.Active.Contains(Feature)))
                    Opened?.Invoke(peer.Fingerprint);
            });
        }

        private void OnClose(LinkDevice peer, string feature)
        {
            if (feature == Feature) OnUi(() => Closed?.Invoke(peer.Fingerprint));
        }

        // Keep lifecycle events ordered with the bounded hub receive lane.
        private void OnUi(Action action) { if (!_ui.HasShutdownStarted) _ui.Invoke(action, DispatcherPriority.Background); }

        private void OnReceive(LinkDevice peer, string feature, byte[] bytes)
        {
            if (feature == Feature) Received?.Invoke(peer.Fingerprint, bytes);
        }

        public Task<bool> SendAsync(string peer, byte[] bytes) => _hub.SendAsync(peer, Feature, bytes);

        public void Dispose()
        {
            _hub.Opened -= OnOpen;
            _hub.Closed -= OnClose;
            _hub.Received -= OnReceive;
        }
    }
}
