using System.Buffers.Binary;
using System.IO;
using System.Text;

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
        if (!closing && (lane.Pending.Count >= 8 || bytes > LinkEdition.MaxMessage - lane.Bytes)) return false;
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

    private bool Current(LinkSession session) => _sessions.GetValueOrDefault(session.Trust.Fingerprint) == session;

    private async Task<LinkSession?> AttachAsync(Run run, LinkWire wire, LinkTrust trust, bool credits, CancellationToken ct)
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
                    var session = new LinkSession(wire, trust, preferred, credits);
                    session.Permissions(trust.Allowed);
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
        var changed = open ^ session.Open;
        session.Open = open;
        if (changed == 0) return;
        var peer = Snapshot(session.Trust);
        for (var i = 0; i < LinkFeatures.Names.Length; i++)
        {
            var bit = 1 << i;
            if ((changed & bit) == 0) continue;
            session.Epochs[i]++;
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
    {
        var bit = LinkFeatures.Bit(feature);
        lock (_gate)
        {
            if (bit == 0 || !_trust.TryGetValue(fingerprint, out var peer)) return false;
            var permissions = allowed ? peer.Allowed | bit : peer.Allowed & ~bit;
            if (permissions == peer.Allowed) return true;
            LinkState.Save(_stateFile, Fingerprint,
                _trust.Values.Select(p => p == peer ? p with { Allowed = permissions } : p));
            peer.Allowed = permissions;
            if (_sessions.TryGetValue(fingerprint, out var session))
            {
                if (session.Permissions(permissions)) Refresh(session, permissions & session.RemoteAllowed);
                else { Detach(session, retry: true); session.Close(); }
            }
            NotifyChanged();
            return true;
        }
    }

    public bool Unpair(string fingerprint)
    {
        lock (_gate)
        {
            if (!Forget(fingerprint)) return false;
            if (_sessions.TryGetValue(fingerprint, out var session))
            {
                Detach(session, retry: false);
                _ = CloseRevokedAsync(session, session.RevokeAsync());
            }
            NotifyChanged();
            return true;
        }
    }

    private bool Forget(string fingerprint)
    {
        if (!_trust.ContainsKey(fingerprint)) return false;
        LinkState.Save(_stateFile, Fingerprint, _trust.Values.Where(p => p.Fingerprint != fingerprint));
        _trust.Remove(fingerprint);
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
    public async Task<bool> SendAsync(string fingerprint, string feature, ReadOnlyMemory<byte> bytes)
    {
        if (bytes.Length > LinkEdition.MaxMessage) throw new ArgumentOutOfRangeException(nameof(bytes));
        var bit = LinkFeatures.Bit(feature);
        LinkSession? session;
        lock (_gate)
        {
            session = _sessions.GetValueOrDefault(fingerprint);
            if (session == null || (session.Open & bit) == 0) return false;
        }
        var index = Array.IndexOf(LinkFeatures.Names, feature);
        var sending = session.Sending(index);
        await sending.WaitAsync().ConfigureAwait(false);
        try
        {
            if (!await session.WaitForCreditAsync(index).ConfigureAwait(false)) return false;
            Task<bool> send;
            lock (_gate)
            {
                if (!Current(session) || (session.Open & bit) == 0)
                {
                    session.ReleaseCredit(index);
                    return false;
                }
                send = session.SendAsync(feature, bytes);
            }
            return await send.ConfigureAwait(false);
        }
        finally { sending.Release(); }
    }

    private async Task RunSessionAsync(Run run, LinkSession session)
    {
        var writer = session.WriteAsync(run.Token);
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
                    case LinkKind.Permissions:
                        lock (_gate)
                        {
                            if (!Current(session)) return;
                            var remote = 0;
                            foreach (var feature in Encoding.ASCII.GetString(header.AsSpan(1)).Split(','))
                                remote |= LinkFeatures.Bit(feature);
                            if (remote == session.RemoteAllowed) break;
                            session.RemoteAllowed = remote;
                            Refresh(session, session.Trust.Allowed & remote);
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
                    case LinkKind.Chunk when header.Length > 5:
                        ReceiveChunk(session, streams, header);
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
            lock (_gate) Detach(session, retry: true);
            session.Close();
            await writer;
        }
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
            if (index >= 0 && Current(session) && (session.Open & (1 << index)) != 0)
                epoch = session.Epochs[index];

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
