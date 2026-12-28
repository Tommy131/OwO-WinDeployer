using System.Net;
using System.Net.Sockets;
using System.Text;
using System.Security.Authentication;
using OwOWinDeployer.App.Services.Link;
using OwOWinDeployer.App.Services.Link.Typing;
using Xunit;

namespace OwOWinDeployer.App.Tests;

public sealed partial class LinkTests
{
    [Fact]
    public async Task TypingRequiresConsentFromBothHubsAndCanBeRevoked()
    {
        var a = Hub("a");
        var b = Hub("b");
        // The side with the lower fingerprint keeps its connection; otherwise a second one replaces it during the test.
        if (StringComparer.Ordinal.Compare(a.Fingerprint, b.Fingerprint) > 0) (a, b) = (b, a);
        await Pair(a, b);
        const string feature = TypingMessage.Feature;
        var message = new TypingMessage(Guid.NewGuid(), 1, "\u4f60\u597d\u3001\u65e5\u672c\u8a9e");
        Assert.DoesNotContain(feature, a.Devices.Single().Allowed);
        Assert.False(a.AllowTyping(b.Fingerprint, true, confirmed: true, Guid.NewGuid()));
        Assert.False(a.Allow(b.Fingerprint, feature, true));
        Assert.True(a.AllowTyping(b.Fingerprint, true, confirmed: true));
        Assert.False(await a.SendAsync(b.Fingerprint, feature, message.Encode()));
        Assert.True(b.AllowTyping(a.Fingerprint, true, confirmed: true));
        await Until(() => a.Devices.Single().Active.Contains(feature) && b.Devices.Single().Active.Contains(feature));
        var got = new TaskCompletionSource<TypingMessage>(TaskCreationOptions.RunContinuationsAsynchronously);
        b.Received += (_, name, bytes) =>
        {
            if (name == feature && TypingMessage.TryRead(bytes, out var packet)) got.TrySetResult(packet);
        };
        Assert.True(await a.SendAsync(b.Fingerprint, feature, new byte[TypingMessage.MaxBytes + 1]));
        Assert.True(await a.SendAsync(b.Fingerprint, feature, message.Encode()));
        Assert.Equal(message, await got.Task.WaitAsync(_stop.Token));
        Assert.True(a.PauseTyping(b.Fingerprint, true));
        Assert.False(await a.SendAsync(b.Fingerprint, feature, message.Encode()));
        Assert.True(a.PauseTyping(b.Fingerprint, false));
        Assert.True(await a.SendAsync(b.Fingerprint, feature, message.Encode()));
        Assert.True(b.AllowTyping(a.Fingerprint, false, confirmed: false));
        await Until(() => !a.Devices.Single().Active.Contains(feature));
        Assert.False(await a.SendAsync(b.Fingerprint, feature, message.Encode()));
        Assert.True(a.PauseTyping(b.Fingerprint, true));
        Assert.True(a.Devices.Single().TypingPaused);
        Assert.True(a.Unpair(b.Fingerprint));
        Assert.Empty(a.Devices);
    }

    [Fact]
    public async Task TypingStopSendsOneFinalEndOnTheSamePairing()
    {
        var a = Hub("a");
        var b = Hub("b");
        // The side with the lower fingerprint keeps its connection; otherwise a second one replaces it during the test.
        if (StringComparer.Ordinal.Compare(a.Fingerprint, b.Fingerprint) > 0) (a, b) = (b, a);
        await Pair(a, b);
        Assert.True(a.AllowTyping(b.Fingerprint, true, confirmed: true));
        Assert.True(b.AllowTyping(a.Fingerprint, true, confirmed: true));
        const string feature = TypingMessage.Feature;
        await Until(() => a.Devices.Single().Active.Contains(feature) && b.Devices.Single().Active.Contains(feature));
        var shown = new TypingMessage(Guid.NewGuid(), 1, "typed");
        var ended = new TaskCompletionSource<TypingMessage>(TaskCreationOptions.RunContinuationsAsynchronously);
        var ends = 0;
        b.Received += (_, name, bytes) =>
        {
            if (name != feature || !TypingMessage.TryRead(bytes, out var message) || !message.Ended) return;
            Interlocked.Increment(ref ends);
            ended.TrySetResult(message);
        };
        Assert.True(await a.SendAsync(b.Fingerprint, feature, shown.Encode()));
        var peer = a.Devices.Single();
        a.EndTyping(peer with { PairingInstance = Guid.NewGuid() });
        Assert.False(ended.Task.IsCompleted);
        a.EndTyping(peer);
        a.EndTyping(peer);
        Assert.Equal(shown with { Sequence = uint.MaxValue, Text = "", Ended = true }, await ended.Task.WaitAsync(_stop.Token));
        Assert.Equal(1, Volatile.Read(ref ends));
    }

    [Fact]
    public async Task TypingTextDoesNotAppearInRawWireBytes()
    {
        using var a = LinkIdentity.Open(Dir("wire-a"));
        using var b = LinkIdentity.Open(Dir("wire-b"));
        using var target = new TcpListener(IPAddress.Loopback, 0);
        using var relay = new TcpListener(IPAddress.Loopback, 0);
        target.Start();
        relay.Start();
        var ct = _stop.Token;
        var dial = LinkWire.DialAsync(new(b.Fingerprint, "", IPAddress.Loopback, ((IPEndPoint)relay.LocalEndpoint).Port), a, ct);
        using var from = await relay.AcceptTcpClientAsync(ct);
        using var to = new TcpClient();
        await to.ConnectAsync((IPEndPoint)target.LocalEndpoint, ct);
        using var accepted = await target.AcceptTcpClientAsync(ct);
        using var raw = new MemoryStream();
        var forward = RelayAsync(from.GetStream(), to.GetStream(), raw, ct);
        var reverse = RelayAsync(to.GetStream(), from.GetStream(), null, ct);
        using var receiver = await LinkWire.AcceptAsync(accepted, b, ct);
        using var sender = await dial;
        Assert.True(sender.Protocol is SslProtocols.Tls12 or SslProtocols.Tls13);
        Assert.Equal(sender.Protocol, receiver.Protocol);
        Assert.Equal(a.Fingerprint, receiver.PeerFingerprint);
        Assert.Equal(b.Fingerprint, sender.PeerFingerprint);

        var text = "private-wire-marker \u4f60\u597d";
        var update = new TypingMessage(Guid.NewGuid(), 1, text);
        await sender.WriteDataAsync(TypingMessage.Feature, update.Encode(), ct);
        Assert.Equal((byte)LinkKind.Data, (await receiver.ReadPacketAsync(ct))![0]);
        Assert.True(TypingMessage.TryRead((await receiver.ReadPacketAsync(ct))!.AsSpan(5), out var decoded));
        Assert.Equal(update, decoded);
        byte[] rawBytes;
        lock (raw) rawBytes = raw.ToArray();
        Assert.True(rawBytes.Length > update.Encode().Length);
        Assert.Equal(-1, rawBytes.AsSpan().IndexOf(Encoding.UTF8.GetBytes(text)));
        _stop.Cancel();
        await Task.WhenAll(forward, reverse);
    }

    private static async Task RelayAsync(NetworkStream input, NetworkStream output, MemoryStream? raw, CancellationToken ct)
    {
        var buffer = new byte[4096];
        try
        {
            while (await input.ReadAsync(buffer, ct) is var length && length != 0)
            {
                if (raw != null) lock (raw) raw.Write(buffer, 0, length);
                await output.WriteAsync(buffer.AsMemory(0, length), ct);
            }
        }
        catch (OperationCanceledException) when (ct.IsCancellationRequested) { }
    }
}
