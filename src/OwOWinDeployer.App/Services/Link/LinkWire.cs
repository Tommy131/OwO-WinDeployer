using System.Buffers.Binary;
using System.IO;
using System.Net.Security;
using System.Net.Sockets;
using System.Security.Authentication;
using System.Security.Cryptography.X509Certificates;
using System.Text;
using System.Text.Json;

namespace OwOWinDeployer.App.Services.Link;

internal enum LinkKind : byte
{
    Connect = 1, Ready, PairStart, PairReply, PairProof, PairConfirm, PairCommit, PairDone,
    Permissions, Data, Unpair,
}

internal sealed record LinkHello(LinkKind Kind, int Version = LinkEdition.Proto, string? Name = null,
    ClipRound1? Round1 = null, ClipRound2? Round2 = null, byte[]? Proof = null);

internal sealed class LinkWire : IDisposable
{
    internal const int MaxHandshake = 16 * 1024;
    internal const int ChunkBytes = 64 * 1024;
    internal const int HeaderBytes = 1 + 4 + 32;
    internal static readonly TimeSpan HandshakeTimeout = TimeSpan.FromSeconds(15);
    internal static readonly TimeSpan TransferTimeout = TimeSpan.FromSeconds(30);

    private readonly TcpClient _client;
    private readonly SslStream _tls;

    public string PeerFingerprint { get; }
    public bool Outbound { get; }

    private LinkWire(TcpClient client, SslStream tls, bool outbound)
    {
        _client = client;
        _tls = tls;
        Outbound = outbound;
        PeerFingerprint = LinkIdentity.FingerprintOf(tls.RemoteCertificate!);
        client.Client.SetSocketOption(SocketOptionLevel.Socket, SocketOptionName.KeepAlive, true);
        client.Client.SetSocketOption(SocketOptionLevel.Tcp, SocketOptionName.TcpKeepAliveTime, 30);
        client.Client.SetSocketOption(SocketOptionLevel.Tcp, SocketOptionName.TcpKeepAliveInterval, 10);
        client.Client.SetSocketOption(SocketOptionLevel.Tcp, SocketOptionName.TcpKeepAliveRetryCount, 3);
    }

    public static async Task<LinkWire> DialAsync(LinkPeer peer, LinkIdentity identity, CancellationToken ct)
    {
        var client = new TcpClient(peer.Address.AddressFamily);
        try
        {
            await client.ConnectAsync(peer.Address, peer.Port, ct);
            return await SecureAsync(client, identity, peer.Fingerprint, ct);
        }
        catch { client.Dispose(); throw; }
    }

    public static Task<LinkWire> AcceptAsync(TcpClient client, LinkIdentity identity, CancellationToken ct)
        => SecureAsync(client, identity, null, ct);

    private static async Task<LinkWire> SecureAsync(TcpClient client, LinkIdentity identity, string? expected, CancellationToken ct)
    {
        SslStream? tls = null;
        try
        {
            client.NoDelay = true;
            tls = new SslStream(client.GetStream(), false);
            if (expected != null)
                await tls.AuthenticateAsClientAsync(new SslClientAuthenticationOptions
                {
                    TargetHost = "owo-devices",
                    ClientCertificates = [identity.Certificate],
                    LocalCertificateSelectionCallback = (_, _, _, _, _) => identity.Certificate,
                    RemoteCertificateValidationCallback = (_, cert, _, _) =>
                        cert != null && LinkIdentity.FingerprintOf(cert) == expected,
                    CertificateRevocationCheckMode = X509RevocationMode.NoCheck,
                    EnabledSslProtocols = SslProtocols.Tls12 | SslProtocols.Tls13,
                    AllowTlsResume = false,
                }, ct);
            else
                await tls.AuthenticateAsServerAsync(new SslServerAuthenticationOptions
                {
                    ServerCertificate = identity.Certificate,
                    ClientCertificateRequired = true,
                    RemoteCertificateValidationCallback = (_, cert, _, _) => cert != null,
                    CertificateRevocationCheckMode = X509RevocationMode.NoCheck,
                    EnabledSslProtocols = SslProtocols.Tls12 | SslProtocols.Tls13,
                    AllowTlsResume = false,
                }, ct);
            if (tls.RemoteCertificate == null) throw new IOException("Missing peer certificate");
            return new(client, tls, expected != null);
        }
        catch { client.Dispose(); tls?.Dispose(); throw; }
    }

    public Task WriteHelloAsync(LinkHello hello, CancellationToken ct)
        => ClipProtocol.WriteFrameAsync(_tls, JsonSerializer.SerializeToUtf8Bytes(hello), ct);

    public async Task<LinkHello> ReadHelloAsync(CancellationToken ct)
    {
        var frame = await ClipProtocol.ReadFrameAsync(_tls, ct, MaxHandshake);
        var hello = frame == null ? null : JsonSerializer.Deserialize<LinkHello>(frame);
        if (hello == null || hello.Version != LinkEdition.Proto) throw new IOException("Invalid device handshake");
        return hello;
    }

    public async Task<LinkHello> ExpectAsync(LinkKind kind, CancellationToken ct)
    {
        var hello = await ReadHelloAsync(ct);
        return hello.Kind == kind ? hello : throw new IOException("Unexpected device handshake message");
    }

    public Task<byte[]?> ReadHeaderAsync(CancellationToken ct) => ClipProtocol.ReadFrameAsync(_tls, ct, HeaderBytes);

    public Task WritePermissionsAsync(int mask, CancellationToken ct)
    {
        var features = string.Join(',', LinkFeatures.List(mask));
        var header = new byte[1 + features.Length];
        header[0] = (byte)LinkKind.Permissions;
        Encoding.ASCII.GetBytes(features, header.AsSpan(1));
        return ClipProtocol.WriteFrameAsync(_tls, header, ct);
    }

    public Task WriteUnpairAsync(CancellationToken ct)
        => ClipProtocol.WriteFrameAsync(_tls, [(byte)LinkKind.Unpair], ct);

    public Task BeginDataAsync(string feature, int length, CancellationToken ct)
    {
        var header = new byte[5 + feature.Length];
        header[0] = (byte)LinkKind.Data;
        BinaryPrimitives.WriteInt32BigEndian(header.AsSpan(1), length);
        Encoding.ASCII.GetBytes(feature, header.AsSpan(5));
        return ClipProtocol.WriteFrameAsync(_tls, header, ct);
    }

    public async Task WriteDataAsync(string feature, ReadOnlyMemory<byte> bytes, CancellationToken ct)
    {
        await BeginDataAsync(feature, bytes.Length, ct);
        for (var offset = 0; offset < bytes.Length;)
        {
            var size = Math.Min(ChunkBytes, bytes.Length - offset);
            await ClipProtocol.WriteFrameAsync(_tls, bytes.Slice(offset, size).ToArray(), ct);
            offset += size;
        }
    }

    public async Task<byte[]?> ReadDataAsync(int length, bool keep, CancellationToken ct)
    {
        if (length is < 0 or > LinkEdition.MaxMessage) throw new IOException("Device message too large");
        var data = keep ? new byte[length] : null;
        for (var offset = 0; offset < length;)
        {
            var size = Math.Min(ChunkBytes, length - offset);
            var chunk = await ClipProtocol.ReadFrameAsync(_tls, ct, size);
            if (chunk?.Length != size) throw new IOException("Incomplete device message");
            if (data != null) chunk.CopyTo(data, offset);
            offset += size;
        }
        return data;
    }

    // Close the socket first so closing TLS never waits for a silent peer.
    public void Dispose()
    {
        _client.Dispose();
        _tls.Dispose();
    }

    public static bool IsLinkError(Exception ex) => ex is IOException or SocketException or AuthenticationException
        or OperationCanceledException or ObjectDisposedException or JsonException or UnauthorizedAccessException;
}
