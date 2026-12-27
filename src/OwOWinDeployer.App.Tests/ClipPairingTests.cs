using System.Buffers.Binary;
using System.Net;
using System.Net.Sockets;
using OwOWinDeployer.App.Services.Clip;
using OwOWinDeployer.Core.I18n;
using Xunit;

namespace OwOWinDeployer.App.Tests;

/// <summary>PIN pairing over real loopback sockets. In the language collection because some tests compare
/// localized error messages.</summary>
[Collection("Language")]
public sealed class ClipPairingTests : IDisposable
{
    private readonly CancellationTokenSource _cts = new(TimeSpan.FromSeconds(60));
    private readonly TcpListener _listener = new(IPAddress.Loopback, 0);
    private CancellationToken Token => _cts.Token;
    private int Port => ((IPEndPoint)_listener.LocalEndpoint).Port;

    public ClipPairingTests() => _listener.Start();

    public void Dispose()
    {
        _listener.Stop();
        _cts.Dispose();
    }

    private ClipPeer Peer(int? port = null, int proto = 0)
        => new() { DeviceName = "Joiner", Address = "127.0.0.1", Port = port ?? Port, Proto = proto };

    private async Task<ClipLink?> Accept(Func<string, int, Task<string?>> prompt, string selfId = "joiner-id")
    {
        var client = await _listener.AcceptTcpClientAsync(Token);
        return await ClipLink.AcceptAsync(client, prompt, selfId, "Joiner", Token);
    }

    private static Func<string, int, Task<string?>> Types(params string[] pins)
        => (_, attempt) => Task.FromResult<string?>(pins[Math.Min(attempt, pins.Length - 1)]);

    private Task<ClipLink> Invite(string pin, string selfId = "initiator-id", CancellationToken? ct = null)
        => ClipLink.ConnectAsync(Peer(), pin, selfId, "Initiator", ct ?? Token);

    private async Task AssertDelivers(ClipLink from, ClipLink to, string text)
    {
        var received = new TaskCompletionSource<ClipWire>(TaskCreationOptions.RunContinuationsAsynchronously);
        to.MessageReceived += (_, w) => received.TrySetResult(w);
        to.StartPump();
        await from.SendAsync(new ClipWire { Kind = ClipWireKind.Entry, Entry = new ClipEntry { Text = text } }, Token);
        Assert.Equal(text, (await received.Task.WaitAsync(Token)).Entry!.Text);
    }

    // ── the link ──────────────────────────────────────────────────────────────────────────────────────
    [Fact]
    public async Task Same_pin_gives_an_encrypted_link_in_both_directions()
    {
        var accepting = Accept(Types("482913"));
        using var initiator = await Invite("482913");
        using var joiner = (await accepting)!;

        Assert.Equal("joiner-id", initiator.PeerId);
        Assert.Equal("initiator-id", joiner.PeerId);
        await AssertDelivers(initiator, joiner, "from initiator");
        await AssertDelivers(joiner, initiator, "from joiner");
    }

    [Fact]
    public async Task Two_installs_sharing_an_instance_id_still_pair()
    {
        var accepting = Accept(Types("482913"), selfId: "cloned");
        using var initiator = await Invite("482913", selfId: "cloned");
        using var joiner = (await accepting)!;
        await AssertDelivers(initiator, joiner, "hello");
    }

    // ── guessing ──────────────────────────────────────────────────────────────────────────────────────
    [Fact]
    public async Task Mistyped_pin_can_be_retried_on_the_same_connection()
    {
        var accepting = Accept(Types("000000", "482913"));
        using var initiator = await Invite("482913");
        using var joiner = (await accepting)!;
        await AssertDelivers(initiator, joiner, "second try");
    }

    [Fact]
    public async Task Inviter_allows_five_guesses_then_ends_the_invite()
    {
        var prompts = 0;
        var accepting = Accept((_, _) => { prompts++; return Task.FromResult<string?>("000000"); });

        var error = await Assert.ThrowsAsync<InvalidOperationException>(() => Invite("482913"));

        Assert.Equal(Localizer.T("clip.err.pinFailed"), error.Message);
        Assert.Null(await accepting);
        Assert.Equal(5, prompts);
    }

    [Fact]
    public void Session_key_depends_on_secrets_that_are_never_sent()
    {
        var first = Exchange("482913", "482913");
        var second = Exchange("482913", "482913");

        Assert.True(first.Verified);
        Assert.Equal(first.InitiatorKey, first.JoinerKey);
        Assert.NotEqual(first.InitiatorKey, second.InitiatorKey);   // the PIN alone does not reproduce it
    }

    [Fact]
    public void Different_pins_disagree()
    {
        var x = Exchange("482913", "482914");

        Assert.False(x.Verified);
        Assert.NotEqual(x.InitiatorKey, x.JoinerKey);
    }

    [Fact]
    public async Task Replaying_a_captured_pairing_is_rejected()
    {
        // Capture what an initiator sends, then play it back to a fresh joiner that types the right PIN.
        var sent = await CaptureInitiatorFrames("482913");
        var accepting = Accept(Types("482913"));
        using var replay = new TcpClient();
        await replay.ConnectAsync(IPAddress.Loopback, Port, Token);
        var stream = replay.GetStream();

        await ClipProtocol.WriteFrameAsync(stream, sent[0], Token);        // hello
        await ClipProtocol.ReadFrameAsync(stream, Token);                 // protocol acknowledgement
        await ClipProtocol.WriteFrameAsync(stream, sent[1], Token);        // round 1
        await ClipProtocol.ReadFrameAsync(stream, Token);
        await ClipProtocol.WriteFrameAsync(stream, sent[2], Token);        // round 2: proof bound to the old joiner's values

        var error = await Assert.ThrowsAsync<IOException>(() => accepting);
        Assert.Equal(Localizer.T("clip.err.badHandshake"), error.Message);
    }

    // ── invite expiry, versions, hostile input ────────────────────────────────────────────────────────
    [Fact]
    public async Task Invite_expires_while_the_joiner_has_not_typed_the_pin()
    {
        var typed = new TaskCompletionSource<string?>(TaskCreationOptions.RunContinuationsAsynchronously);
        var accepting = Accept((_, _) => typed.Task);
        using var invite = new CancellationTokenSource(TimeSpan.FromSeconds(1));

        await Assert.ThrowsAnyAsync<OperationCanceledException>(() => Invite("482913", ct: invite.Token));

        typed.SetResult("482913");   // typed too late: the right PIN no longer opens anything
        await Assert.ThrowsAnyAsync<IOException>(() => accepting);
    }

    [Fact]
    public async Task Joiner_refuses_an_older_protocol()
    {
        var prompted = false;
        var accepting = Accept((_, _) => { prompted = true; return Task.FromResult<string?>(null); });
        using var old = new TcpClient();
        await old.ConnectAsync(IPAddress.Loopback, Port, Token);
        var hello = """{"Magic":"OWOCLIP1","Proto":4,"Id":"a","Name":"Old"}"""u8.ToArray();
        await ClipProtocol.WriteFrameAsync(old.GetStream(), hello, Token);

        var error = await Assert.ThrowsAsync<InvalidOperationException>(() => accepting);
        Assert.Equal(Localizer.T("clip.err.protoMismatch"), error.Message);
        Assert.False(prompted);
    }

    [Fact]
    public async Task Inviter_does_not_dial_a_peer_that_announces_an_older_protocol()
    {
        var error = await Assert.ThrowsAsync<InvalidOperationException>(
            () => ClipLink.ConnectAsync(Peer(proto: 4), "482913", "initiator-id", "Initiator", Token));

        Assert.Equal(Localizer.T("clip.err.protoMismatch"), error.Message);
        Assert.False(_listener.Pending());
    }

    [Fact]
    public async Task Manual_dial_explains_when_a_v4_listener_closes_after_hello()
    {
        Assert.Equal(5, ClipEdition.Proto);
        var dialing = Invite("482913");
        using (var old = await _listener.AcceptTcpClientAsync(Token))
        {
            var hello = await ClipProtocol.ReadFrameAsync(old.GetStream(), Token, ClipProtocol.MaxHandshakeFrame);
            Assert.Equal(5, ClipProtocol.FromJson<ClipHello>(hello!)!.Proto);
        }
        var error = await Assert.ThrowsAsync<InvalidOperationException>(() => dialing);
        Assert.Equal(Localizer.T("clip.err.protoMismatch"), error.Message);
    }

    [Fact]
    public async Task Oversized_handshake_frame_is_rejected_before_it_is_read()
    {
        var accepting = Accept(Types("482913"));
        using var hostile = new TcpClient();
        await hostile.ConnectAsync(IPAddress.Loopback, Port, Token);
        var header = new byte[4];
        BinaryPrimitives.WriteInt32BigEndian(header, ClipProtocol.MaxHandshakeFrame + 1);
        await hostile.GetStream().WriteAsync(header, Token);

        await Assert.ThrowsAsync<IOException>(() => accepting);
    }

    public static TheoryData<string> Tamperings => new() { "value", "proof", "missing", "one", "huge" };

    [Theory]
    [MemberData(nameof(Tamperings))]
    public void Tampered_values_are_rejected(string how)
    {
        var message = new ClipPake(initiator: true, "a", "482913").Round1();
        switch (how)
        {
            case "value": message.Gx1![^1] ^= 1; break;
            case "proof": message.ProofX1![1][^1] ^= 1; break;
            case "missing": message.ProofX2 = null; break;
            case "one": message.Gx2 = [1]; break;
            case "huge": message.Gx1 = new byte[10_000]; message.Gx1[^1] = 2; break;
        }
        var joiner = new ClipPake(initiator: false, "b", "482913");
        joiner.Round1();

        Assert.Throws<IOException>(() => joiner.AcceptRound1(message, "a"));
    }

    // ── helpers ───────────────────────────────────────────────────────────────────────────────────────
    private static (bool Verified, byte[] InitiatorKey, byte[] JoinerKey) Exchange(string pinA, string pinB)
    {
        var a = new ClipPake(initiator: true, "a", pinA);
        var b = new ClipPake(initiator: false, "b", pinB);
        var a1 = a.Round1();
        var b1 = b.Round1();
        a.AcceptRound1(b1, "b");
        b.AcceptRound1(a1, "a");
        var a2 = a.Round2();
        var b2 = b.Round2();
        a.AcceptRound2(b2, "b");
        b.AcceptRound2(a2, "a");
        var tagA = a.Confirm();
        var tagB = b.Confirm();
        var verified = a.Verify(tagB, "b") & b.Verify(tagA, "a");
        return (verified, a.SessionKey(), b.SessionKey());
    }

    /// <summary>Pair once through a relay and keep what the initiator sent, as a sniffer would.</summary>
    private async Task<List<byte[]>> CaptureInitiatorFrames(string pin)
    {
        var relay = new TcpListener(IPAddress.Loopback, 0);
        relay.Start();
        try
        {
            var accepting = Accept(Types(pin));
            var seen = new List<byte[]>();
            using var toJoiner = new TcpClient();
            var relaying = Task.Run(async () =>
            {
                using var fromInitiator = await relay.AcceptTcpClientAsync(Token);
                await toJoiner.ConnectAsync(IPAddress.Loopback, Port, Token);
                var a = fromInitiator.GetStream();
                var b = toJoiner.GetStream();
                // The joiner responds to hello and both rounds before the final verdict.
                for (var step = 0; step < 4; step++)
                {
                    var frame = (await ClipProtocol.ReadFrameAsync(a, Token))!;
                    seen.Add(frame);
                    await ClipProtocol.WriteFrameAsync(b, frame, Token);
                    if (step < 3)
                        await ClipProtocol.WriteFrameAsync(a, (await ClipProtocol.ReadFrameAsync(b, Token))!, Token);
                }
            });
            var port = ((IPEndPoint)relay.LocalEndpoint).Port;
            using var initiator = await ClipLink.ConnectAsync(Peer(port), pin, "initiator-id", "Initiator", Token);
            await relaying;
            using var joiner = await accepting;
            Assert.NotNull(joiner);
            return seen;
        }
        finally { relay.Stop(); }
    }
}
