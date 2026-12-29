using System.Collections.Concurrent;
using System.IO;

namespace OwOWinDeployer.App.Services.Link;

public sealed partial class DeviceHub
{
    internal Files.DeviceFiles? FileTransfers { get; private set; }

    private sealed record FileCallback(string Fingerprint, TaskCompletionSource<LinkWire> Wire, TaskCompletionSource Finished);
    private readonly ConcurrentDictionary<Guid, FileCallback> _callbacks = new();
    private const int ConnectBackLimit = 4;
    private int _connectingBack;
    internal TimeSpan CallbackTimeout { get; set; } = TimeSpan.FromSeconds(10);
    /// <summary>Where a file connection is dialled; tests point it at a dead port.</summary>
    internal Func<LinkPeer, LinkPeer> FileRoute { get; set; } = peer => peer;

    internal Files.DeviceFiles EnableFileTransfers(string folder, Func<string, long>? free = null)
    {
        lock (_gate)
            return FileTransfers ??= new(this, Path.Combine(Path.GetDirectoryName(_stateFile)!, "device-files"), folder, free);
    }

    private Task AcceptFilesAsync(LinkWire wire)
    {
        lock (_gate)
        {
            var index = Array.IndexOf(LinkFeatures.Names, Files.DeviceFiles.Feature);
            var session = _sessions.GetValueOrDefault(wire.PeerFingerprint);
            if (session == null || (session.Open & (1 << index)) == 0 || FileTransfers == null)
                return Task.CompletedTask;
            return FileTransfers.AcceptAsync(wire, session.Permission(index));
        }
    }

    internal CancellationToken ClipboardFilesPermission(string fingerprint)
    {
        lock (_gate)
        {
            var session = _sessions.GetValueOrDefault(fingerprint);
            return session != null && (session.Open & ClipboardFilesBit) != 0
                ? session.Permission(Array.IndexOf(LinkFeatures.Names, LinkFeatures.ClipboardFiles))
                : new CancellationToken(canceled: true);
        }
    }

    private long _clipboardFilesEpoch;

    internal long ClipboardFilesEpoch(string fingerprint)
    {
        lock (_gate)
        {
            ClipboardFilesPermission(fingerprint).ThrowIfCancellationRequested();
            return _clipboardFilesEpoch;
        }
    }

    // A socket outage can be retried under the same authorization. A policy change cannot.
    internal bool ClipboardFilesAvailable(string fingerprint, long epoch)
    {
        lock (_gate)
        {
            if (epoch != _clipboardFilesEpoch || !_clipboardFilesEnabled || !_trust.TryGetValue(fingerprint, out var peer)
                || (peer.Allowed & ClipboardFilesPrerequisites) != ClipboardFilesPrerequisites)
                throw new Files.FileTransferException(Files.FileResult.Cancelled);
            return !ClipboardFilesPermission(fingerprint).IsCancellationRequested;
        }
    }

    internal async Task SendFilesAsync(string fingerprint, Func<Stream, CancellationToken, Task> send,
        CancellationToken stop, bool clipboard = false, TimeSpan? dialTimeout = null)
    {
        using var connection = await OpenFilesAsync(fingerprint, stop, clipboard, dialTimeout);
        using var lifetime = CancellationTokenSource.CreateLinkedTokenSource(connection.Permission, stop);
        await send(connection.Stream, lifetime.Token);
    }

    internal sealed class FileConnection(Stream stream, CancellationToken permission, Action close) : IDisposable
    {
        private Action? _close = close;
        public Stream Stream { get; } = stream;
        public CancellationToken Permission { get; } = permission;
        public void Dispose() => Interlocked.Exchange(ref _close, null)?.Invoke();
    }

    internal async Task<FileConnection> OpenFilesAsync(string fingerprint, CancellationToken stop, bool clipboard,
        TimeSpan? dialTimeout)
    {
        LinkPeer peer;
        LinkSession current;
        CancellationToken permission;
        lock (_gate)
        {
            var index = Array.IndexOf(LinkFeatures.Names, clipboard ? LinkFeatures.ClipboardFiles : Files.DeviceFiles.Feature);
            var session = _sessions.GetValueOrDefault(fingerprint);
            if (session == null || (session.Open & (1 << index)) == 0 || session.RemotePort == 0)
                throw new OperationCanceledException();
            current = session;
            peer = new(fingerprint, session.Trust.Name, session.Wire.RemoteAddress, session.RemotePort);
            permission = session.Permission(index);
        }

        using var lifetime = CancellationTokenSource.CreateLinkedTokenSource(permission, stop);
        var direct = await DialFilesAsync(FileRoute(peer), null, lifetime.Token, dialTimeout);
        if (direct != null)
            return new(direct.FileStream, permission, direct.Dispose);

        // The address the peer connected from, or was reached at, does not lead back to it (a VPN or a
        // firewall in between). The session does work, so the peer opens the connection over the other way.
        var token = Guid.NewGuid();
        var callback = new FileCallback(fingerprint,
            new(TaskCreationOptions.RunContinuationsAsynchronously), new(TaskCreationOptions.RunContinuationsAsynchronously));
        _callbacks[token] = callback;
        try
        {
            LinkWire back;
            try
            {
                if (!current.FileCallback(token)) throw new IOException("Device session closed");
                back = await callback.Wire.Task.WaitAsync(CallbackTimeout, lifetime.Token);
            }
            catch (Exception ex) when (ex is TimeoutException or IOException)
            {
                throw new Files.FileTransferException(Files.FileResult.Unreachable);
            }
            return new(back.FileStream, permission, () => callback.Finished.TrySetResult());
        }
        catch
        {
            callback.Finished.TrySetResult();
            throw;
        }
        finally
        {
            _callbacks.TryRemove(token, out _);
        }
    }

    /// <summary>Null when the peer cannot be reached there.</summary>
    private async Task<LinkWire?> DialFilesAsync(LinkPeer peer, byte[]? token, CancellationToken ct, TimeSpan? timeout = null)
    {
        using var hello = Deadline(ct, timeout ?? LinkWire.HandshakeTimeout);
        LinkWire? wire = null;
        try
        {
            wire = await LinkWire.DialAsync(peer, _identity, hello.Token);
            ct.ThrowIfCancellationRequested();
            await wire.WriteHelloAsync(new(LinkKind.Files, Proof: token), hello.Token);
            return wire;
        }
        catch (Exception ex) when (LinkWire.IsLinkError(ex))
        {
            wire?.Dispose();
            ct.ThrowIfCancellationRequested();
            return null;
        }
    }

    /// <summary>The accepted connection is closed by its acceptor, so this waits until the sender is through.</summary>
    private Task TakeCallbackAsync(LinkWire wire, byte[] token)
    {
        if (token.Length != 16 || !_callbacks.TryGetValue(new Guid(token), out var callback)
            || callback.Fingerprint != wire.PeerFingerprint || !callback.Wire.TrySetResult(wire))
            return Task.CompletedTask;
        return callback.Finished.Task;
    }

    private async Task ConnectBackAsync(LinkSession session, Guid token)
    {
        LinkPeer peer;
        CancellationToken permission;
        lock (_gate)
        {
            var index = Array.IndexOf(LinkFeatures.Names, Files.DeviceFiles.Feature);
            if (FileTransfers == null || !Current(session) || (session.Open & (1 << index)) == 0 || session.RemotePort == 0)
                return;
            peer = new(session.Trust.Fingerprint, session.Trust.Name, session.Wire.RemoteAddress, session.RemotePort);
            permission = session.Permission(index);
        }
        if (Interlocked.Increment(ref _connectingBack) > ConnectBackLimit)
        {
            Interlocked.Decrement(ref _connectingBack);
            return;
        }
        LinkWire? back;
        try
        {
            back = await DialFilesAsync(FileRoute(peer), token.ToByteArray(), permission);
        }
        catch (Exception ex) when (LinkWire.IsLinkError(ex)) { return; }
        finally { Interlocked.Decrement(ref _connectingBack); }
        using var wire = back;
        try
        {
            if (wire != null) await AcceptFilesAsync(wire);
        }
        catch (Exception ex) when (LinkWire.IsLinkError(ex)) { }
    }
}
