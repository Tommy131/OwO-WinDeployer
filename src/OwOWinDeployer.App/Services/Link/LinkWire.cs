using System.Buffers.Binary;
using System.IO;
using System.Net;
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
    Permissions, Data, Unpair, Chunk, Ping, Pong, Credit, Abort, TypingEnd, Files, UrgentInput, FileCallback,
}

internal sealed record LinkHello(LinkKind Kind, int Version = LinkEdition.Proto, string? Name = null,
    ClipRound1? Round1 = null, ClipRound2? Round2 = null, byte[]? Proof = null, bool Credits = false, int Port = 0);

internal sealed class LinkWire : IDisposable
{
    internal const int MaxHandshake = 16 * 1024;
    internal const int ChunkBytes = 64 * 1024;
    internal const int InputChunkBytes = 16 * 1024;
    internal const int HeaderBytes = 1 + 4 + 32;
    internal static readonly TimeSpan HandshakeTimeout = TimeSpan.FromSeconds(15);
    internal static readonly TimeSpan TransferTimeout = TimeSpan.FromSeconds(30);

    private readonly TcpClient _client;
    private readonly SslStream _tls;
    private bool _inputBudget;

    internal int BulkChunkSize(bool inputOpen)
    {
        var limit = BulkChunkLimit(inputOpen);
        if (_inputBudget != inputOpen)
        {
            _client.SendBufferSize = limit;
            _inputBudget = inputOpen;
        }
        return limit;
    }

    internal static int BulkChunkLimit(bool inputOpen) => inputOpen ? InputChunkBytes : ChunkBytes;

    public string PeerFingerprint { get; }
    public bool Outbound { get; }
    internal SslProtocols Protocol => _tls.SslProtocol;
    public IPAddress RemoteAddress { get; }
    internal Stream FileStream
    {
        get
        {
            _client.SendBufferSize = 1024 * 1024;
            _client.ReceiveBufferSize = 1024 * 1024;
            return _tls;
        }
    }

    private LinkWire(TcpClient client, SslStream tls, bool outbound)
    {
        _client = client;
        _tls = tls;
        Outbound = outbound;
        RemoteAddress = ((IPEndPoint)client.Client.RemoteEndPoint!).Address;
        PeerFingerprint = LinkIdentity.FingerprintOf(tls.RemoteCertificate!);
        client.Client.SetSocketOption(SocketOptionLevel.Socket, SocketOptionName.KeepAlive, true);
        client.Client.SetSocketOption(SocketOptionLevel.Tcp, SocketOptionName.TcpKeepAliveTime, 30);
        client.Client.SetSocketOption(SocketOptionLevel.Tcp, SocketOptionName.TcpKeepAliveInterval, 10);
        client.Client.SetSocketOption(SocketOptionLevel.Tcp, SocketOptionName.TcpKeepAliveRetryCount, 3);
    }

    public static async Task<LinkWire> DialAsync(LinkPeer peer, LinkIdentity identity, CancellationToken ct, IPAddress? local = null)
    {
        var client = new TcpClient(peer.Address.AddressFamily);
        try
        {
            if (local != null) client.Client.Bind(new IPEndPoint(local, 0));
            using (var connect = CancellationTokenSource.CreateLinkedTokenSource(ct))
            {
                connect.CancelAfter(TimeSpan.FromMilliseconds(750));
                await client.ConnectAsync(peer.Address, peer.Port, connect.Token);
            }
            return await SecureAsync(client, identity, peer.Fingerprint, ct, outbound: true);
        }
        catch { client.Dispose(); throw; }
    }

    public static Task<LinkWire> AcceptAsync(TcpClient client, LinkIdentity identity, CancellationToken ct)
        => SecureAsync(client, identity, null, ct);

    private static async Task<LinkWire> SecureAsync(TcpClient client, LinkIdentity identity, string? expected, CancellationToken ct, bool outbound = false)
    {
        SslStream? tls = null;
        try
        {
            client.NoDelay = true;
            // Keep the socket backlog small enough for a beat to follow a bulk chunk promptly.
            client.SendBufferSize = ChunkBytes;
            tls = new SslStream(client.GetStream(), false);
            if (outbound)
                await tls.AuthenticateAsClientAsync(new SslClientAuthenticationOptions
                {
                    TargetHost = "owo-devices",
                    ClientCertificates = [identity.Certificate],
                    LocalCertificateSelectionCallback = (_, _, _, _, _) => identity.Certificate,
                    RemoteCertificateValidationCallback = (_, cert, _, _) =>
                        cert != null && (expected == "" || LinkIdentity.FingerprintOf(cert) == expected),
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
            return new(client, tls, outbound);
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

    public async Task<byte[]?> ReadPacketAsync(CancellationToken ct)
    {
        var header = new byte[4];
        if (await _tls.ReadAsync(header.AsMemory(0, 1), ct) == 0) return null;
        using var limit = CancellationTokenSource.CreateLinkedTokenSource(ct);
        limit.CancelAfter(TransferTimeout);
        await _tls.ReadExactlyAsync(header.AsMemory(1), limit.Token);
        var length = BinaryPrimitives.ReadInt32BigEndian(header);
        if (length is < 1 or > ChunkBytes + 5) throw new IOException("Invalid device frame size");
        var packet = new byte[length];
        await _tls.ReadExactlyAsync(packet, limit.Token);
        if (packet[0] != (byte)LinkKind.Chunk && packet[0] != (byte)LinkKind.UrgentInput
            && length > (packet[0] == (byte)LinkKind.Permissions ? 128 : HeaderBytes + 4))
            throw new IOException("Invalid device header size");
        return packet;
    }

    public Task WriteTypingEndAsync(Guid run, CancellationToken ct)
    {
        var packet = new byte[17];
        packet[0] = (byte)LinkKind.TypingEnd;
        run.TryWriteBytes(packet.AsSpan(1));
        return ClipProtocol.WriteFrameAsync(_tls, packet, ct);
    }

    /// <summary>Asks the peer to open the file connection, when this side cannot reach it.</summary>
    public Task WriteFileCallbackAsync(Guid token, CancellationToken ct)
    {
        var packet = new byte[17];
        packet[0] = (byte)LinkKind.FileCallback;
        token.TryWriteBytes(packet.AsSpan(1));
        return ClipProtocol.WriteFrameAsync(_tls, packet, ct);
    }

    public Task WriteControlAsync(LinkKind kind, int value, CancellationToken ct)
    {
        if (kind == LinkKind.Permissions) return WritePermissionsAsync(value, ct);
        if (kind == LinkKind.Unpair) return ClipProtocol.WriteFrameAsync(_tls, [(byte)kind], ct);
        var header = new byte[5];
        header[0] = (byte)kind;
        BinaryPrimitives.WriteInt32BigEndian(header.AsSpan(1), value);
        return ClipProtocol.WriteFrameAsync(_tls, header, ct);
    }

    public Task WritePermissionsAsync(int mask, CancellationToken ct, Guid offer = default)
    {
        var features = string.Join(',', LinkFeatures.List(mask));
        if (offer != Guid.Empty) features += $",g{offer:N}";
        var header = new byte[1 + features.Length];
        header[0] = (byte)LinkKind.Permissions;
        Encoding.ASCII.GetBytes(features, header.AsSpan(1));
        return ClipProtocol.WriteFrameAsync(_tls, header, ct);
    }

    public Task BeginDataAsync(string feature, int length, CancellationToken ct, int stream = 1)
    {
        var header = new byte[9 + feature.Length];
        header[0] = (byte)LinkKind.Data;
        BinaryPrimitives.WriteInt32BigEndian(header.AsSpan(1), stream);
        BinaryPrimitives.WriteInt32BigEndian(header.AsSpan(5), length);
        Encoding.ASCII.GetBytes(feature, header.AsSpan(9));
        return ClipProtocol.WriteFrameAsync(_tls, header, ct);
    }

    public Task WriteInputAsync(ReadOnlyMemory<byte> bytes, CancellationToken ct)
    {
        var packet = new byte[1 + bytes.Length];
        packet[0] = (byte)LinkKind.UrgentInput;
        bytes.CopyTo(packet.AsMemory(1));
        return ClipProtocol.WriteFrameAsync(_tls, packet, ct);
    }

    public Task WriteChunkAsync(int stream, ReadOnlyMemory<byte> bytes, CancellationToken ct)
    {
        var packet = new byte[5 + bytes.Length];
        packet[0] = (byte)LinkKind.Chunk;
        BinaryPrimitives.WriteInt32BigEndian(packet.AsSpan(1), stream);
        bytes.CopyTo(packet.AsMemory(5));
        return ClipProtocol.WriteFrameAsync(_tls, packet, ct);
    }

    public async Task WriteDataAsync(string feature, ReadOnlyMemory<byte> bytes, CancellationToken ct, int stream = 1)
    {
        await BeginDataAsync(feature, bytes.Length, ct, stream);
        for (var offset = 0; offset < bytes.Length;)
        {
            var size = Math.Min(ChunkBytes, bytes.Length - offset);
            await WriteChunkAsync(stream, bytes.Slice(offset, size), ct);
            offset += size;
        }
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
