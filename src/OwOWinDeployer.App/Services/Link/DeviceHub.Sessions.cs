using OwOWinDeployer.App.Services.Link.Typing;
using System.Buffers.Binary;
using System.IO;
using System.Text;
using OwOWinDeployer.App.Services.Link.Input;

namespace OwOWinDeployer.App.Services.Link;

public sealed partial class DeviceHub
{
    private sealed class EventLane
    {
        public readonly Queue<(Action Call, int Bytes, Action? Done)> Pending = new();
        public bool Running;
        public int Bytes;
    }

    // The hub has one remote slot. Each feature has an ordered lane across all sessions in that slot.
    private readonly EventLane[] _featureEvents = LinkFeatures.Names.Select(_ => new EventLane()).ToArray();

    private bool NotifyFeature(int index, Action action, int bytes = 0, bool closing = false, Action? done = null)
    {
        var lane = _featureEvents[index];
        // Reserve room for Closed even when the consumer has stopped taking data.
        if (!closing && (lane.Pending.Count >= (index == InputIndex ? 256 : 8) || bytes > LinkEdition.MaxMessage - lane.Bytes)) return false;
        lane.Pending.Enqueue((action, bytes, done));
        lane.Bytes += bytes;
        if (lane.Running) return true;
        lane.Running = true;
        _ = Task.Run(() =>
        {
            while (true)
            {
                (Action Call, int Bytes, Action? Done) next;
                lock (_gate)
                {
                    if (!lane.Pending.TryDequeue(out next)) { lane.Running = false; return; }
                }
                try { next.Call(); } catch (Exception) { /* a subscriber must not stop transport */ }
                finally
                {
                    lock (_gate) lane.Bytes -= next.Bytes;
                    next.Done?.Invoke();
                }
            }
        });
        return true;
    }

    private bool _changing, _changedPending, _discoveryChanged;
    private long? _lastDiscoveryChange;

    private void NotifyChanged(bool discovery = false)
    {
        if (!discovery)
        {
            var peer = _trust.Values.FirstOrDefault();
            _connection.Observe(_run != null, peer?.Fingerprint, peer?.Name,
                peer != null && _sessions.GetValueOrDefault(peer.Fingerprint)?.Ready == true);
        }
        if (discovery)
        {
            _discoveryChanged = true;
            if (_lastDiscoveryChange is { } last && _clock.GetElapsedTime(last) < TimeSpan.FromMilliseconds(500)) return;
            _lastDiscoveryChange = _clock.GetTimestamp();
        }
        _discoveryChanged = false;
        _changedPending = true;
        if (_changing) return;
        _changing = true;
        _ = Task.Run(() =>
        {
            while (true)
            {
                lock (_gate)
                {
                    if (!_changedPending) { _changing = false; return; }
                    _changedPending = false;
                }
                try { Changed?.Invoke(); } catch (Exception) { }
            }
        });
    }

    /// <summary>Whether the connection is the one that stays. Right after pairing both sides dial, and the first one may be replaced once.</summary>
    internal bool Settled(string fingerprint)
    {
        lock (_gate) return _sessions.GetValueOrDefault(fingerprint) is { Preferred: true, Ready: true };
    }

    private bool Current(LinkSession session) => _sessions.GetValueOrDefault(session.Trust.Fingerprint) == session;

    private async Task<LinkSession?> AttachAsync(Run run, LinkWire wire, LinkTrust trust, LinkHello hello, CancellationToken ct)
    {
        var preferred = wire.Outbound == PreferOutbound(trust.Fingerprint);
        LinkSession? stale = null;
        while (true)
        {
            LinkSession? old;
            lock (_gate)
            {
                if (ct.IsCancellationRequested || _run != run
                    || !ReferenceEquals(_trust.GetValueOrDefault(trust.Fingerprint), trust)) return null;
                old = _sessions.GetValueOrDefault(trust.Fingerprint);
                // A preferred socket wins immediately. Otherwise replace only the exact socket we probed.
                if (old == null || old == stale || preferred && !old.Preferred)
                {
                    if (old != null)
                    {
                        Detach(old, retry: false);
                        old.Close();
                    }
                    var session = new LinkSession(wire, trust, preferred, hello.Credits)
                    {
                        RemotePort = hello.Port is > 0 and <= 65535 ? hello.Port : 0,
                    };
                    if ((trust.Allowed & ClipboardBit) != 0 && trust.ClipboardOffer == Guid.Empty)
                        SavePermissions(trust, trust.Allowed, Guid.NewGuid(), default);
                    session.Permissions(SessionAllowed(trust), trust.ClipboardOffer);
                    _sessions.Add(trust.Fingerprint, session);
                    return session;
                }
            }
            if (await old.IsAliveAsync(ct)) return null;
            stale = old;
        }
    }

    private void Detach(LinkSession session, bool retry)
    {
        if (!Current(session)) return;
        _sessions.Remove(session.Trust.Fingerprint);
        Refresh(session, 0);
        if (retry && _run is { } run)
        {
            if (!run.Retries.TryGetValue(session.Trust.Fingerprint, out var dial))
                run.Retries[session.Trust.Fingerprint] = dial = new();
            BackOff(dial);
        }
        NotifyChanged();
    }

    private void Refresh(LinkSession session, int open)
    {
        if ((open & ClipboardFilesPrerequisites) != ClipboardFilesPrerequisites) open &= ~ClipboardFilesBit;
        var changed = open ^ session.Open;
        if ((changed & session.Open & LinkFeatures.Bit(TypingMessage.Feature)) != 0 && Current(session)) session.EndTyping();
        session.Open = open;
        if (changed == 0) return;
        for (var i = 0; i < LinkFeatures.Names.Length; i++)
        {
            var bit = 1 << i;
            if ((changed & bit) == 0) continue;
            session.Epochs[i]++;
            session.SetPermission(i, (open & bit) != 0);
            var peer = Snapshot(session.Trust);
            var feature = LinkFeatures.Names[i];
            if ((open & bit) == 0) NotifyFeature(i, () => Closed?.Invoke(peer, feature), closing: true);
            else if (!NotifyFeature(i, () => Opened?.Invoke(peer, feature)))
            {
                session.Open &= ~bit;
                session.Close();
            }
        }
    }

    public bool Allow(string fingerprint, string feature, bool allowed)
        => Allow(fingerprint, feature, allowed, false);

    internal bool AllowTyping(string fingerprint, bool allowed, bool confirmed, Guid? pairing = null)
        => Allow(fingerprint, Typing.TypingMessage.Feature, allowed, confirmed, pairing);

    internal bool PauseTyping(string fingerprint, bool paused)
    {
        lock (_gate)
        {
            if (!_trust.TryGetValue(fingerprint, out var peer) || !peer.TypingConsent) return false;
            if (peer.TypingPaused == paused) return true;
            LinkState.Save(_stateFile, Fingerprint, _trust.Values.Select(p => p == peer ? p with { TypingPaused = paused } : p));
            peer.TypingPaused = paused;
            NotifyChanged();
            return true;
        }
    }

    private bool Allow(string fingerprint, string feature, bool allowed, bool confirmed, Guid? pairing = null)
    {
        var bit = LinkFeatures.Bit(feature) & LinkFeatures.All;
        lock (_gate)
        {
            if (bit == 0 || !_trust.TryGetValue(fingerprint, out var peer)
                || pairing is { } expected && peer.PairingInstance != expected) return false;
            var consent = peer.TypingConsent || confirmed && allowed && feature == Typing.TypingMessage.Feature;
            if (allowed && feature == Typing.TypingMessage.Feature && !consent) return false;
            var permissions = allowed ? peer.Allowed | bit : peer.Allowed & ~bit;
            if (permissions == peer.Allowed) return true;
            var session = _sessions.GetValueOrDefault(fingerprint);
            var offer = bit == ClipboardBit ? allowed ? Guid.NewGuid() : Guid.Empty : peer.ClipboardOffer;
            if (!allowed && session != null) Refresh(session, session.Open & ~bit);
            try
            {
                SavePermissions(peer, permissions, offer, session?.RemoteOffer ?? (bit == ClipboardBit ? Guid.Empty : peer.ClipboardRemoteOffer), consent);
            }
            catch
            {
                if (!allowed && session != null) Refresh(session, SessionAllowed(peer) & session.RemoteAllowed);
                throw;
            }
            if (!allowed && (bit & ClipboardFilesPrerequisites) != 0) _clipboardFilesEpoch++;
            if (session != null)
            {
                if (session.Permissions(SessionAllowed(peer), offer)) Refresh(session, SessionAllowed(peer) & session.RemoteAllowed);
                else { Detach(session, retry: true); session.Close(); }
            }
            NotifyChanged();
            return true;
        }
    }

    private static readonly int ClipboardBit = LinkFeatures.Bit("clipboard");
    private static readonly int ClipboardFilesBit = LinkFeatures.Bit(LinkFeatures.ClipboardFiles);
    private static readonly int ClipboardFilesPrerequisites = ClipboardBit | LinkFeatures.Bit(Files.DeviceFiles.Feature);
    private bool _clipboardFilesEnabled;

    private int SessionAllowed(LinkTrust trust)
        => _clipboardFilesEnabled && (trust.Allowed & ClipboardFilesPrerequisites) == ClipboardFilesPrerequisites
            ? trust.Allowed | ClipboardFilesBit : trust.Allowed;

    internal void EnableClipboardFiles(bool enabled)
    {
        lock (_gate)
        {
            if (_clipboardFilesEnabled == enabled) return;
            _clipboardFilesEnabled = enabled;
            if (!enabled) _clipboardFilesEpoch++;
            foreach (var session in _sessions.Values.ToArray())
            {
                var allowed = SessionAllowed(session.Trust);
                if (session.Permissions(allowed, session.Trust.ClipboardOffer)) Refresh(session, allowed & session.RemoteAllowed);
                else { Detach(session, retry: true); session.Close(); }
            }
            NotifyChanged();
        }
    }
    private static readonly int InputIndex = Array.IndexOf(LinkFeatures.Names, InputShare.Feature);
    private static readonly int ProfileIndex = Array.IndexOf(LinkFeatures.Names, ProfileSync.Feature);
    private static readonly int InputBit = LinkFeatures.Bit(InputShare.Feature);

    internal bool TrySendInput(string fingerprint, byte[] bytes, CancellationToken? expected = null)
    {
        if (bytes.Length is < 1 or > InputPacket.MaxBytes) return false;
        lock (_gate)
        {
            if (!_sessions.TryGetValue(fingerprint, out var session) || (session.Open & InputBit) == 0) return false;
            var permission = session.Permission(InputIndex);
            if (expected is { } token && token != permission) return false;
            if (session.TryInput(bytes, permission)) return true;
            session.Close();
            return false;
        }
    }

    private void ReceiveInput(LinkSession session, byte[] header)
    {
        if (header.Length is <= 1 or > InputPacket.MaxBytes + 1
            || !InputPacket.TryDecode(header.AsSpan(1), out _, out _)) return;
        lock (_gate)
        {
            if (!Current(session) || (session.Open & InputBit) == 0) return;
            if (!session.TakeInputBudget(_clock)) { session.Close(); return; }
            var epoch = session.Epochs[InputIndex];
            var peer = Snapshot(session.Trust);
            if (!NotifyFeature(InputIndex, () =>
            {
                lock (_gate)
                    if (!Current(session) || session.Epochs[InputIndex] != epoch) return;
                Received?.Invoke(peer, InputShare.Feature, header[1..]);
            }, header.Length)) session.Close();
        }
    }

    private void SavePermissions(LinkTrust peer, int allowed, Guid offer, Guid remoteOffer, bool? typingConsent = null)
    {
        var grant = offer != Guid.Empty && remoteOffer != Guid.Empty
            ? peer.ClipboardOffer == offer && peer.ClipboardRemoteOffer == remoteOffer && peer.ClipboardGrant != Guid.Empty
                ? peer.ClipboardGrant : Guid.NewGuid()
            : Guid.Empty;
        if (peer.Allowed == allowed && peer.ClipboardOffer == offer && peer.ClipboardRemoteOffer == remoteOffer && peer.ClipboardGrant == grant) return;
        var updated = peer with { Allowed = allowed, ClipboardOffer = offer, ClipboardRemoteOffer = remoteOffer, ClipboardGrant = grant, TypingConsent = typingConsent ?? peer.TypingConsent };
        try { LinkState.Save(_stateFile, Fingerprint, _trust.Values.Select(p => p == peer ? updated : p)); }
        catch
        {
            if (remoteOffer != peer.ClipboardRemoteOffer) peer.ClipboardGrant = Guid.Empty;
            throw;
        }
        peer.TypingConsent = updated.TypingConsent;
        peer.Allowed = allowed;
        peer.ClipboardOffer = offer;
        peer.ClipboardRemoteOffer = remoteOffer;
        peer.ClipboardGrant = grant;
    }

    public bool Unpair(string fingerprint)
    {
        lock (_gate)
        {
            if (!Forget(fingerprint)) return false;
            _unpaired.Add(fingerprint);
            if (_sessions.TryGetValue(fingerprint, out var session))
            {
                Detach(session, retry: false);
                _ = CloseRevokedAsync(session, session.RevokeAsync());
            }
            NotifyChanged();
            return true;
        }
    }

    /// <summary>Unpaired on this computer since the start. The notice can get lost when the other one is offline or has not
    /// taken the new connection yet, so it is told again when it next asks to connect.</summary>
    private readonly HashSet<string> _unpaired = new(StringComparer.Ordinal);

    private bool WasUnpaired(Run run, string fingerprint)
    {
        lock (_gate) return _run == run && !_trust.ContainsKey(fingerprint) && _unpaired.Contains(fingerprint);
    }

    private bool Forget(string fingerprint)
    {
        if (!_trust.ContainsKey(fingerprint)) return false;
        LinkState.Save(_stateFile, Fingerprint, _trust.Values.Where(p => p.Fingerprint != fingerprint));
        _trust.Remove(fingerprint);
        _clipboardFilesEpoch++;
        FileTransfers?.RevokePeer(fingerprint);
        _lastWorking.Remove(fingerprint);
        _run?.Retries.Remove(fingerprint);
        return true;
    }

    private static async Task CloseRevokedAsync(LinkSession session, Task<bool> notice)
    {
        // A busy or unreachable peer cannot delay local revocation or keep the socket open.
        try { await notice.WaitAsync(TimeSpan.FromMilliseconds(250)).ConfigureAwait(false); }
        catch (TimeoutException) { }
        finally { session.Close(); }
    }

    /// <summary>Sends in feature order, waiting for the peer's receive capacity when negotiated.
    /// Returns false if offline or not mutually allowed. Keep the bytes stable until it completes.</summary>
    internal void EndTyping(LinkDevice peer)
    {
        lock (_gate)
            if (_sessions.GetValueOrDefault(peer.Fingerprint) is { } session
                && session.Trust.PairingInstance == peer.PairingInstance
                && (session.Open & LinkFeatures.Bit(TypingMessage.Feature)) != 0)
                session.EndTyping();
    }

    public Task<bool> SendAsync(string fingerprint, string feature, ReadOnlyMemory<byte> bytes)
        => SendAsync(fingerprint, feature, bytes, null);

    internal async Task<bool> SendAsync(string fingerprint, string feature, ReadOnlyMemory<byte> bytes, Guid? clipboardGrant, CancellationToken cancellation = default)
    {
        if (feature == InputShare.Feature) return false;
        if (bytes.Length > LinkEdition.MaxMessage) throw new ArgumentOutOfRangeException(nameof(bytes));
        var bit = LinkFeatures.Bit(feature);
        if (feature == Files.DeviceFiles.Feature) return false;
        LinkSession? session;
        CancellationToken permission;
        var index = Array.IndexOf(LinkFeatures.Names, feature);
        lock (_gate)
        {
            session = _sessions.GetValueOrDefault(fingerprint);
            if (session == null || (session.Open & bit) == 0
                || feature == Typing.TypingMessage.Feature && session.Trust.TypingPaused
                || clipboardGrant is { } grant && session.Trust.ClipboardGrant != grant) return false;
            permission = session.Permission(index);
        }
        using var linked = cancellation.CanBeCanceled ? CancellationTokenSource.CreateLinkedTokenSource(permission, cancellation) : null;
        if (linked != null) permission = linked.Token;
        var sending = session.Sending(index);
        try { await sending.WaitAsync(permission).ConfigureAwait(false); }
        catch (OperationCanceledException) { return false; }
        try
        {
            if (!await session.WaitForCreditAsync(index, permission).ConfigureAwait(false)) return false;
            Task<bool> send;
            lock (_gate)
            {
                if (!Current(session) || permission.IsCancellationRequested || (session.Open & bit) == 0
                    || feature == Typing.TypingMessage.Feature && session.Trust.TypingPaused
                    || clipboardGrant is { } grant && session.Trust.ClipboardGrant != grant)
                {
                    session.ReleaseCredit(index);
                    return false;
                }
                send = session.SendAsync(feature, bytes, permission);
                if (feature == TypingMessage.Feature && (!send.IsCompletedSuccessfully || send.Result)
                    && TypingMessage.TryRead(bytes.Span, out var update) && !update.Ended) session.RememberTyping(update);
            }
            var sent = await send.ConfigureAwait(false);
            if (sent && feature == TypingMessage.Feature && TypingMessage.TryRead(bytes.Span, out var finished) && finished.Ended)
                lock (_gate) session.RememberTyping(finished);
            return sent;
        }
        finally { sending.Release(); }
    }

    private async Task RunSessionAsync(Run run, LinkSession session)
    {
        var writer = session.WriteAsync(run.Token);
        using var lifetime = CancellationTokenSource.CreateLinkedTokenSource(run.Token);
        var keepAlive = KeepAliveAsync(run, session, lifetime.Token);
        var streams = new Dictionary<int, IncomingStream>();
        try
        {
            while (true)
            {
                using var deadline = CancellationTokenSource.CreateLinkedTokenSource(run.Token);
                if (streams.Count != 0)
                {
                    var remaining = LinkWire.TransferTimeout - _clock.GetElapsedTime(streams.Values.Min(s => s.Progress));
                    if (remaining <= TimeSpan.Zero) throw new IOException("Device stream idle");
                    deadline.CancelAfter(remaining);
                }
                var header = await session.Wire.ReadPacketAsync(deadline.Token);
                if (header == null) break;
                switch ((LinkKind)header[0])
                {
                    case LinkKind.UrgentInput:
                        ReceiveInput(session, header);
                        break;
                    case LinkKind.Permissions:
                        lock (_gate)
                        {
                            if (!Current(session)) return;
                            var remote = 0;
                            var offer = Guid.Empty;
                            foreach (var feature in Encoding.ASCII.GetString(header.AsSpan(1)).Split(','))
                            {
                                remote |= LinkFeatures.Bit(feature);
                                if (feature.Length == 33 && feature[0] == 'g')
                                    Guid.TryParseExact(feature.AsSpan(1), "N", out offer);
                            }
                            if ((remote & ClipboardBit) == 0) offer = Guid.Empty;
                            if ((remote & (ClipboardFilesBit | ClipboardFilesPrerequisites))
                                != (ClipboardFilesBit | ClipboardFilesPrerequisites)
                                || session.Trust.ClipboardRemoteOffer != Guid.Empty && session.Trust.ClipboardRemoteOffer != offer)
                                _clipboardFilesEpoch++;
                            if (remote != session.RemoteAllowed || offer != session.RemoteOffer)
                            {
                                var trust = session.Trust;
                                if (offer != session.RemoteOffer && (session.Open & ClipboardBit) != 0)
                                    Refresh(session, session.Open & ~ClipboardBit);
                                SavePermissions(trust, trust.Allowed, trust.ClipboardOffer, offer);
                                session.RemoteOffer = offer;
                                session.RemoteAllowed = remote;
                                Refresh(session, SessionAllowed(trust) & remote);
                            }
                            else if (session.Trust.ClipboardRemoteOffer != offer)
                            {
                                var trust = session.Trust;
                                SavePermissions(trust, trust.Allowed, trust.ClipboardOffer, offer);
                            }
                            NotifyChanged();
                        }
                        break;
                    case LinkKind.Ping when header.Length == 5:
                        if (!session.Pong(BinaryPrimitives.ReadInt32BigEndian(header.AsSpan(1)))) return;
                        break;
                    case LinkKind.Pong when header.Length == 5:
                        session.OnPong(BinaryPrimitives.ReadInt32BigEndian(header.AsSpan(1)));
                        break;
                    case LinkKind.Credit when session.Credits && header.Length == 5:
                        session.OnCredit(BinaryPrimitives.ReadInt32BigEndian(header.AsSpan(1)));
                        break;
                    case LinkKind.Data when header.Length >= 9:
                        BeginReceive(session, streams, header);
                        break;
                    case LinkKind.Abort when header.Length == 5:
                        var aborted = BinaryPrimitives.ReadInt32BigEndian(header.AsSpan(1));
                        if (streams.Remove(aborted)) session.ReturnCredit(aborted);
                        break;
                    case LinkKind.Chunk when header.Length > 5:
                        ReceiveChunk(session, streams, header);
                        break;
                    case LinkKind.TypingEnd when header.Length == 17:
                        lock (_gate)
                        {
                            var index = Array.IndexOf(LinkFeatures.Names, TypingMessage.Feature);
                            var id = new Guid(header.AsSpan(1));
                            if (id == Guid.Empty || !Current(session) || (session.Open & (1 << index)) == 0) break;
                            var peer = Snapshot(session.Trust);
                            var ended = new TypingMessage(id, uint.MaxValue, "", true).Encode();
                            var epoch = session.Epochs[index];
                            if (!NotifyFeature(index, () =>
                            {
                                lock (_gate)
                                    if (!Current(session) || session.Epochs[index] != epoch) return;
                                Received?.Invoke(peer, TypingMessage.Feature, ended);
                            })) session.Close();
                        }
                        break;
                    case LinkKind.FileCallback when header.Length == 17:
                        _ = Task.Run(() => ConnectBackAsync(session, new Guid(header.AsSpan(1))));
                        break;
                    case LinkKind.Unpair when header.Length == 1:
                        lock (_gate)
                            if (Current(session) && Forget(session.Trust.Fingerprint)) Detach(session, retry: false);
                        return;
                }
            }
        }
        catch (Exception ex) when (LinkWire.IsLinkError(ex)) { }
        finally
        {
            lifetime.Cancel();
            lock (_gate)
            {
                var immediate = session.CheckingNetwork && Current(session) && _run == run;
                Detach(session, retry: !immediate);
                if (immediate) DialReady(run);
            }
            session.Close();
            await writer;
            await keepAlive;
        }
    }

    private async Task KeepAliveAsync(Run run, LinkSession session, CancellationToken ct)
    {
        try
        {
            // A lost connection is noticed within ten seconds, and a pause of a few seconds is not taken for one.
            while (true)
            {
                await Task.Delay(TimeSpan.FromSeconds(5), ct);
                if (!await CheckConnectionAsync(run, session, networkCheck: false, ct)) return;
            }
        }
        catch (OperationCanceledException) { }
    }

    private async Task<bool> CheckConnectionAsync(Run run, LinkSession session, bool networkCheck, CancellationToken ct = default)
    {
        using var limit = CancellationTokenSource.CreateLinkedTokenSource(run.Token, ct);
        try
        {
            if (await session.IsAliveAsync(limit.Token, networkCheck ? 2 : 4)) return true;
            lock (_gate)
            {
                if (_run != run || !Current(session) || limit.IsCancellationRequested) return false;
                var immediate = session.CheckingNetwork;
                Detach(session, retry: !immediate);
                session.Close();
                if (immediate) DialReady(run);
            }
        }
        catch (OperationCanceledException) { }
        finally
        {
            if (networkCheck) lock (_gate) session.CheckingNetwork = false;
        }
        return false;
    }

    private sealed class IncomingStream(int length, int index, int epoch, long progress)
    {
        public readonly int Length = length, Index = index, Epoch = epoch;
        public readonly byte[]? Bytes = epoch < 0 ? null : new byte[length];
        public int Offset;
        public long Progress = progress;
    }

    private void BeginReceive(LinkSession session, Dictionary<int, IncomingStream> streams, byte[] header)
    {
        var id = BinaryPrimitives.ReadInt32BigEndian(header.AsSpan(1));
        var length = BinaryPrimitives.ReadInt32BigEndian(header.AsSpan(5));
        var index = Array.IndexOf(LinkFeatures.Names, Encoding.ASCII.GetString(header.AsSpan(9)));
        if (id == 0 || streams.ContainsKey(id) || length is < 0 or > LinkEdition.MaxMessage
            || streams.Count >= LinkFeatures.Names.Length + 1
            || streams.Values.Sum(s => (long)s.Length) + length > (long)LinkFeatures.Names.Length * LinkEdition.MaxMessage
            || index >= 0 && streams.Values.Any(s => s.Index == index))
            throw new IOException("Invalid device stream");
        var epoch = -1;
        lock (_gate)
            if (index >= 0 && index != InputIndex && LinkFeatures.Names[index] != Files.DeviceFiles.Feature
                && Current(session) && (session.Open & (1 << index)) != 0
                && (LinkFeatures.Names[index] != "music" || length <= MusicTitle.MaxSize)
                && (index != ProfileIndex || length is > 0 and <= ProfileStore.MaxMessageBytes))
                epoch = session.Epochs[index];

        if (index >= 0 && LinkFeatures.Names[index] == Typing.TypingMessage.Feature
            && length is < Typing.TypingMessage.Header or > Typing.TypingMessage.MaxBytes) epoch = -1;
        var stream = new IncomingStream(length, index, epoch, _clock.GetTimestamp());
        if (length == 0) Deliver(session, id, stream);
        else streams.Add(id, stream);
    }

    private void ReceiveChunk(LinkSession session, Dictionary<int, IncomingStream> streams, byte[] packet)
    {
        var id = BinaryPrimitives.ReadInt32BigEndian(packet.AsSpan(1));
        var count = packet.Length - 5;
        if (!streams.TryGetValue(id, out var stream) || count > stream.Length - stream.Offset)
            throw new IOException("Unexpected device chunk");
        if (stream.Bytes != null) packet.AsSpan(5).CopyTo(stream.Bytes.AsSpan(stream.Offset));
        stream.Offset += count;
        stream.Progress = _clock.GetTimestamp();
        if (stream.Offset != stream.Length) return;
        streams.Remove(id);
        Deliver(session, id, stream);
    }

    private void Deliver(LinkSession session, int id, IncomingStream stream)
    {
        lock (_gate)
        {
            if (!Current(session)) return;
            if (stream.Bytes is not { } bytes || session.Epochs[stream.Index] != stream.Epoch)
            {
                session.ReturnCredit(id);
                return;
            }
            var peer = Snapshot(session.Trust);
            var feature = LinkFeatures.Names[stream.Index];
            // End an overloaded session instead of blocking the wire reader and all other features.
            if (!NotifyFeature(stream.Index, () =>
            {
                lock (_gate)
                    if (!Current(session) || session.Epochs[stream.Index] != stream.Epoch) return;
                Received?.Invoke(peer, feature, bytes);
            }, bytes.Length, done: () => session.ReturnCredit(id))) session.Close();
        }
    }
}
