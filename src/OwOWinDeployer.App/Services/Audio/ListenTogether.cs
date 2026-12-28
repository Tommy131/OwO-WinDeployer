using System.IO;
using System.Windows;
using System.Windows.Threading;
using OwOWinDeployer.App.Services.Link;
using OwOWinDeployer.Core.I18n;

namespace OwOWinDeployer.App.Services.Audio;

internal interface IMusicLink
{
    event Action<string>? Opened;
    event Action<string>? Closed;
    event Action<string, byte[]>? Received;
    Task<bool> SendAsync(string peer, byte[] bytes);
}

internal readonly record struct MusicPlayback(Groove? Groove, PlayerSignal? Player, bool Sounds,
    bool Remote = false, bool FollowBeat = false, MusicTitle? Title = null, string? PeerName = null)
{
    internal Groove? LocalGroove => Remote ? null : Groove;
    internal string? RemoteText => Remote ? Title is not { } song
        ? Localizer.Format("devices.remoteMusic", PeerName)
        : Localizer.Format(song.Artist.Length == 0 ? "devices.remoteSong" : "devices.remoteArtist", PeerName, song.Title, song.Artist)
        : null;
    /// <summary>What the pet says about it: no artist, and a long name is cut to fit the bubble.</summary>
    internal string? Spoken => !Remote ? null : Title is not { } song ? RemoteText
        : Localizer.Format("devices.remoteSong", PeerName, Short(song.Title));

    private const int BubbleLength = 40;
    private static string Short(string title)
    {
        var text = new System.Globalization.StringInfo(title);
        return text.LengthInTextElements <= BubbleLength ? title : text.SubstringByTextElements(0, BubbleLength - 1).TrimEnd() + "…";
    }
}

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
    private readonly Func<MusicTitle?> _title;
    private readonly Func<string, string?> _peerName;
    private Session? _session;
    private Task<bool>? _sending;
    private bool _disposed;

    private sealed class Session
    {
        public readonly string Peer;
        public readonly string? Name;
        public readonly ClockOffset Clock = new();
        public GrooveSender Sender = new();
        public GrooveFollower Follower;
        public double Tokens = Burst, RefilledAt, ProbeAfter, ReplyAfter;
        public double HeardAt = double.NegativeInfinity;
        public double? Ping;
        public MusicTitle? RemoteTitle, SentTitle, PendingTitle;
        public Task<bool>? TitleWrite;
        public bool LocalListening, AnnouncedListening, RestartListening;
        public double RenewAt, ListeningUntil = double.NegativeInfinity, InterestSentAt = double.NegativeInfinity;

        public Session(string peer, string? name, double now)
        {
            (Peer, Name, RefilledAt) = (peer, name, now);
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
            on => MusicEar.Shared.Share(on, TimeSpan.FromSeconds(ListeningLifetime)), () => MusicEar.Shared.CanDance,
            MusicEar.Shared.TitleForSharing, peer => hub.Devices.FirstOrDefault(d => d.Fingerprint == peer)?.Name);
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

    internal ListenTogether(IMusicLink link, Func<double> now, Func<double, Groove?> hear, Action<bool> listen, Func<bool> wantsMusic,
        Func<MusicTitle?>? title = null, Func<string, string?>? peerName = null)
    {
        (_link, _now, _hear, _listen, _wantsMusic) = (link, now, hear, listen, wantsMusic);
        _title = title ?? (() => null);
        _peerName = peerName ?? (_ => null);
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
            _session = new Session(peer, _peerName(peer), _now());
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
            if (_session is { } session)
            {
                ExpireTitle(session, now);
                if (_wantsMusic() && local == null && session.Follower.At(now) is { } remote)
                    return new(remote, null, true, Remote: true, FollowBeat: true, Title: session.RemoteTitle,
                        PeerName: string.IsNullOrWhiteSpace(session.Name) ? Localizer.T("devices.unnamed") : session.Name);
            }
            return new(local, player, sounds, FollowBeat: _session != null);
        }
    }

    internal void Poll()
    {
        lock (_gate)
        {
            if (_session is not { } session) return;
            var now = _now();
            ExpireTitle(session, now);
            if (session.ListeningUntil != double.NegativeInfinity && now >= session.ListeningUntil)
                StopSharing(session);

            var listening = _wantsMusic();
            if (!listening && session.LocalListening)
            {
                session.Follower = new(session.Clock);
                session.HeardAt = double.NegativeInfinity;
                session.RemoteTitle = null;
                session.RestartListening = false;
            }
            session.LocalListening = listening;
            if (Busy) return;
            if (listening && session.AnnouncedListening && session.RestartListening)
            {
                // The route works again. Renew the subscription to get a fresh copy of the title.
                session.RestartListening = session.AnnouncedListening = false;
                Send(session, BeatMessage.Interest(now, false));
                return;
            }
            if (listening != session.AnnouncedListening || listening && now >= session.RenewAt)
            {
                session.AnnouncedListening = listening;
                session.RenewAt = now + RenewListeningEvery;
                Send(session, BeatMessage.Interest(now, listening));
                return;
            }
            if (now < session.ListeningUntil)
            {
                var groove = _hear(now);
                if (session.TitleWrite is { } write)
                {
                    if (write.IsCompletedSuccessfully && write.Result) session.SentTitle = session.PendingTitle;
                    session.TitleWrite = null;
                }
                if (session.Sender.Update(now, groove) is { } outbound)
                {
                    if (outbound.Kind == BeatMessageKind.Stop) session.SentTitle = null;
                    Send(session, outbound);
                    return;
                }
                if (groove is { } heard && BeatMessage.ValidGroove(heard))
                {
                    var title = _title();
                    if (title != session.SentTitle)
                    {
                        session.PendingTitle = title;
                        session.TitleWrite = Send(session, MusicTitle.Encode(title));
                        return;
                    }
                }
            }
            if (listening) Probe(session, now);
        }
    }

    private void Receive(string peer, byte[] bytes)
    {
        if (bytes.Length is < BeatMessage.HeaderSize or > MusicTitle.MaxSize) return;
        var arrived = _now();
        lock (_gate)
        {
            if (_session is not { } session || peer != session.Peer) return;
            session.Tokens = Math.Min(Burst, session.Tokens + Math.Max(0, arrived - session.RefilledAt) * PacketsPerSecond);
            session.RefilledAt = Math.Max(arrived, session.RefilledAt);
            if (session.Tokens < 1) return;
            session.Tokens--;
            ExpireTitle(session, arrived);
            if (bytes[1] == MusicTitle.Kind)
            {
                if (session.AnnouncedListening && _wantsMusic() && arrived - session.HeardAt < GrooveFollower.Timeout
                    && MusicTitle.TryParse(bytes, out var title)) session.RemoteTitle = title;
                return;
            }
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
                        if (message.Kind == BeatMessageKind.Beat)
                        {
                            if (double.IsFinite(session.HeardAt) && arrived - session.HeardAt >= GrooveFollower.Timeout)
                                session.RestartListening = true;
                            session.HeardAt = arrived;
                        }
                        else
                        {
                            session.HeardAt = double.NegativeInfinity;
                            session.RemoteTitle = null;
                            session.RestartListening = false;
                        }
                        Probe(session, arrived);
                    }
                    break;
            }
        }
    }

    private static void ExpireTitle(Session session, double now)
    {
        if (now - session.HeardAt >= GrooveFollower.Timeout) session.RemoteTitle = null;
    }

    private void StopSharing(Session session)
    {
        session.ListeningUntil = double.NegativeInfinity;
        session.Sender = new();
        session.SentTitle = session.PendingTitle = null;
        session.TitleWrite = null;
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

    private void Send(Session session, BeatMessage message) => Send(session, message.Encode());

    private Task<bool> Send(Session session, byte[] bytes)
    {
        // A slow socket can have one write outstanding. Future polls use fresh beat state.
        _sending = _link.SendAsync(session.Peer, bytes);
        if (!_sending.IsCompletedSuccessfully) _ = ObserveSendAsync(_sending);
        return _sending;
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
