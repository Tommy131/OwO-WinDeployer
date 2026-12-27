using System.Buffers.Binary;
using System.Text;

namespace OwOWinDeployer.App.Services.Link;

public sealed partial class DeviceHub
{
    private readonly Queue<Action> _notifications = new();
    private bool _notifying;

    // Queue under the state lock so callbacks see transitions in order without holding it.
    private void Notify(Action action)
    {
        _notifications.Enqueue(action);
        if (_notifying) return;
        _notifying = true;
        _ = Task.Run(() =>
        {
            while (true)
            {
                Action next;
                lock (_gate)
                {
                    if (!_notifications.TryDequeue(out next!)) { _notifying = false; return; }
                }
                try { next(); } catch (Exception) { /* a subscriber must not stop transport */ }
            }
        });
    }

    private void NotifyChanged() => Notify(() => Changed?.Invoke());

    private bool Current(LinkSession session) => _sessions.GetValueOrDefault(session.Trust.Fingerprint) == session;

    private LinkSession? Attach(Run run, LinkWire wire, LinkTrust trust)
    {
        lock (_gate)
        {
            if (_run != run || !ReferenceEquals(_trust.GetValueOrDefault(trust.Fingerprint), trust)) return null;
            // Both ends prefer the socket dialed by the lower fingerprint. Keep the other direction
            // usable when only the lower fingerprint's listener is reachable.
            var preferred = wire.Outbound == PreferOutbound(trust.Fingerprint);
            if (_sessions.TryGetValue(trust.Fingerprint, out var old))
            {
                if (!preferred || old.Preferred) return null;
                Detach(old, retry: false);
                old.Close();
            }
            var session = new LinkSession(wire, trust, preferred);
            session.Permissions(trust.Allowed);
            _sessions.Add(trust.Fingerprint, session);
            if (run.Retries.TryGetValue(trust.Fingerprint, out var dial)) dial.Failures = 0;
            NotifyChanged();
            return session;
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
            if ((open & bit) != 0) Notify(() => Opened?.Invoke(peer, feature));
            else Notify(() => Closed?.Invoke(peer, feature));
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

    /// <summary>Returns false if offline or not mutually allowed. Keep the bytes stable until it completes.</summary>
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
        await session.Sending.WaitAsync().ConfigureAwait(false);
        try
        {
            Task<bool> send;
            lock (_gate)
            {
                if (!Current(session) || (session.Open & bit) == 0) return false;
                send = session.SendAsync(feature, bytes);
            }
            return await send.ConfigureAwait(false);
        }
        finally { session.Sending.Release(); }
    }

    private async Task RunSessionAsync(Run run, LinkSession session)
    {
        var writer = session.WriteAsync(run.Token);
        try
        {
            while (await session.Wire.ReadHeaderAsync(run.Token) is { Length: > 0 } header)
            {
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
                    case LinkKind.Data when header.Length >= 5:
                        await ReceiveAsync(run, session, header);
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

    private async Task ReceiveAsync(Run run, LinkSession session, byte[] header)
    {
        var feature = Encoding.ASCII.GetString(header.AsSpan(5));
        var index = Array.IndexOf(LinkFeatures.Names, feature);
        var epoch = -1;
        lock (_gate)
            if (index >= 0 && Current(session) && (session.Open & (1 << index)) != 0)
                epoch = session.Epochs[index];

        using var deadline = Deadline(run.Token, LinkWire.TransferTimeout);
        var bytes = await session.Wire.ReadDataAsync(BinaryPrimitives.ReadInt32BigEndian(header.AsSpan(1)), epoch >= 0, deadline.Token);
        if (bytes == null) return;
        var delivered = new TaskCompletionSource(TaskCreationOptions.RunContinuationsAsynchronously);
        lock (_gate)
        {
            Notify(() =>
            {
                try
                {
                    LinkDevice peer;
                    lock (_gate)
                    {
                        if (!Current(session) || session.Epochs[index] != epoch) return;
                        peer = Snapshot(session.Trust);
                    }
                    Received?.Invoke(peer, feature, bytes);
                }
                finally { delivered.TrySetResult(); }
            });
        }
        await delivered.Task.WaitAsync(run.Token);
    }
}
