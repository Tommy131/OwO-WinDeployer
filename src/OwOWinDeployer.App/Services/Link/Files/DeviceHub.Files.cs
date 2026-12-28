using System.IO;

namespace OwOWinDeployer.App.Services.Link;

public sealed partial class DeviceHub
{
    internal Files.DeviceFiles? FileTransfers { get; private set; }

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

    internal async Task SendFilesAsync(string fingerprint, Func<Stream, CancellationToken, Task> send,
        CancellationToken stop)
    {
        LinkPeer peer;
        CancellationToken permission;
        lock (_gate)
        {
            var index = Array.IndexOf(LinkFeatures.Names, Files.DeviceFiles.Feature);
            var session = _sessions.GetValueOrDefault(fingerprint);
            if (session == null || (session.Open & (1 << index)) == 0 || session.RemotePort == 0)
                throw new OperationCanceledException();
            peer = new(fingerprint, session.Trust.Name, session.Wire.RemoteAddress, session.RemotePort);
            permission = session.Permission(index);
        }

        using var lifetime = CancellationTokenSource.CreateLinkedTokenSource(permission, stop);
        using var hello = Deadline(lifetime.Token, LinkWire.HandshakeTimeout);
        LinkWire? wire = null;
        try
        {
            try
            {
                wire = await LinkWire.DialAsync(peer, _identity, hello.Token);
                lifetime.Token.ThrowIfCancellationRequested();
                await wire.WriteHelloAsync(new(LinkKind.Files), hello.Token);
            }
            catch (Exception ex) when (LinkWire.IsLinkError(ex)) { throw new Files.FileNetworkException(ex); }
            await send(wire.FileStream, lifetime.Token);
        }
        finally { wire?.Dispose(); }
    }
}
