using System.IO;
using System.Net.Security;
using System.Net.Sockets;
using System.Security.Cryptography.X509Certificates;

namespace OwOWinDeployer.App.Services.Fleet;

/// <summary>A mutually authenticated TLS connection carrying <see cref="FleetMessage"/>s. TLS accepts any
/// self-signed certificate here; the caller decides whether <see cref="PeerFingerprint"/> is trusted, and
/// until it is, only pairing messages mean anything.</summary>
public sealed class FleetLink : IDisposable
{
    private readonly TcpClient _client;
    private readonly SslStream _tls;
    private readonly SemaphoreSlim _sendGate = new(1, 1);

    public string SelfFingerprint { get; }
    public string PeerFingerprint { get; }
    public string Remote { get; }

    private FleetLink(TcpClient client, SslStream tls, FleetIdentity self)
    {
        _client = client;
        _tls = tls;
        NoticeDeadPeer(client.Client);
        SelfFingerprint = self.Fingerprint;
        PeerFingerprint = FleetIdentity.FingerprintOf(tls.RemoteCertificate!);
        Remote = (client.Client.RemoteEndPoint as System.Net.IPEndPoint)?.Address.ToString() ?? "?";
    }

    /// <summary>A peer that loses power, sleeps or drops off the network says no goodbye. Both sides mostly wait for
    /// the other to speak, so without this they would take the connection for alive and never make a new one.
    /// Noticed after about a minute; done by Windows, so it needs nothing from the other side's version.</summary>
    internal static void NoticeDeadPeer(Socket socket)
    {
        socket.SetSocketOption(SocketOptionLevel.Socket, SocketOptionName.KeepAlive, true);
        socket.SetSocketOption(SocketOptionLevel.Tcp, SocketOptionName.TcpKeepAliveTime, 30);
        socket.SetSocketOption(SocketOptionLevel.Tcp, SocketOptionName.TcpKeepAliveInterval, 10);
        socket.SetSocketOption(SocketOptionLevel.Tcp, SocketOptionName.TcpKeepAliveRetryCount, 3);
    }

    /// <summary>The managed computer dials the controller, so it never has to listen.</summary>
    public static async Task<FleetLink> ConnectAsync(string host, int port, FleetIdentity self, CancellationToken ct)
    {
        var client = new TcpClient();
        SslStream? tls = null;
        try
        {
            await client.ConnectAsync(host, port, ct);
            tls = new SslStream(client.GetStream(), false);
            await tls.AuthenticateAsClientAsync(new SslClientAuthenticationOptions
            {
                TargetHost = "owo-fleet",
                ClientCertificates = new X509CertificateCollection { self.Certificate },
                LocalCertificateSelectionCallback = (_, _, _, _, _) => self.Certificate,
                RemoteCertificateValidationCallback = (_, cert, _, _) => cert != null,
                CertificateRevocationCheckMode = X509RevocationMode.NoCheck,
            }, ct);
            return new FleetLink(client, tls, self);
        }
        catch { tls?.Dispose(); client.Dispose(); throw; }
    }

    public static async Task<FleetLink> AcceptAsync(TcpClient client, FleetIdentity self, CancellationToken ct)
    {
        SslStream? tls = null;
        try
        {
            tls = new SslStream(client.GetStream(), false);
            await tls.AuthenticateAsServerAsync(new SslServerAuthenticationOptions
            {
                ServerCertificate = self.Certificate,
                ClientCertificateRequired = true,
                RemoteCertificateValidationCallback = (_, cert, _, _) => cert != null,
                CertificateRevocationCheckMode = X509RevocationMode.NoCheck,
            }, ct);
            if (tls.RemoteCertificate == null) throw new IOException("no client certificate");
            return new FleetLink(client, tls, self);
        }
        catch { tls?.Dispose(); client.Dispose(); throw; }
    }

    public async Task SendAsync(FleetMessage message, CancellationToken ct = default)
    {
        var bytes = FleetWire.Serialize(message);
        await _sendGate.WaitAsync(ct);
        try { await ClipProtocol.WriteFrameAsync(_tls, bytes, ct); }
        finally { _sendGate.Release(); }
    }

    /// <summary>The next message, or null when the peer closed the connection.</summary>
    public async Task<FleetMessage?> ReadAsync(int maxLength, CancellationToken ct)
        => await ClipProtocol.ReadFrameAsync(_tls, ct, maxLength) is { } frame ? FleetWire.Parse(frame) : null;

    public void Dispose()
    {
        try { _tls.Dispose(); } catch { }
        try { _client.Dispose(); } catch { }
    }
}
