using System.IO;
using System.Net.Sockets;
using System.Text.Json;
using OwOWinDeployer.Core.I18n;

namespace OwOWinDeployer.App.Services.Clip;

/// <summary>One authenticated, AES-GCM-encrypted link to a single peer.
///
/// Pairing direction: the <b>initiator</b> (who generated and reads out the PIN) dials the peer and runs
/// <see cref="ConnectAsync"/>; the <b>joiner</b> accepts the inbound socket and runs <see cref="AcceptAsync"/>,
/// prompting the user for the PIN (with a few retries on the same connection). Each attempt is a fresh
/// J-PAKE exchange (<see cref="ClipPake"/>); after both sides prove they reached the same secret, the link
/// carries <see cref="ClipWire"/> messages under the session key derived from it.</summary>
public sealed class ClipLink : IDisposable
{
    private const int MaxAttempts = 5;

    private readonly TcpClient _client;
    private readonly NetworkStream _stream;
    private readonly SemaphoreSlim _sendGate = new(1, 1);   // serialize writes so concurrent sends don't interleave frames
    private byte[] _key = Array.Empty<byte>();
    private CancellationTokenSource? _pumpCts;

    public string PeerId { get; private set; } = "";
    public string PeerName { get; private set; } = "";
    public string Remote { get; }
    public bool IsInitiator { get; }
    public DateTime PairedAt { get; private set; } = DateTime.Now;

    /// <summary>Raised (background thread) for each decrypted message — marshal to the UI.</summary>
    public event Action<ClipLink, ClipWire>? MessageReceived;
    public event Action<ClipLink>? Closed;
    public event Action<string>? Log;

    private ClipLink(TcpClient client, bool initiator)
    {
        _client = client;
        _stream = client.GetStream();
        IsInitiator = initiator;
        Remote = client.Client.RemoteEndPoint?.ToString() ?? "?";
    }

    // ── pairing: initiator (knows the PIN, dials the peer) ───────────────────────────────────────────
    /// <param name="ct">Bounds the whole handshake, including the wait for the joiner to type the PIN:
    /// this is what expires an invite.</param>
    public static async Task<ClipLink> ConnectAsync(ClipPeer peer, string pin, string selfId, string selfName, CancellationToken ct)
    {
        // A discovered peer announces its protocol (0 = unknown, dialed by IP). An older one would only
        // drop the connection, so say why before dialing.
        if (peer.Proto != 0 && peer.Proto != ClipEdition.Proto)
            throw new InvalidOperationException(Localizer.T("clip.err.protoMismatch"));
        var client = new TcpClient();
        try
        {
            await client.ConnectAsync(System.Net.IPAddress.Parse(peer.Address), peer.Port, ct);
        }
        catch { client.Dispose(); throw; }

        var link = new ClipLink(client, initiator: true);
        try
        {
            await link.WriteMsgAsync(new ClipHello { Id = selfId, Name = selfName }, ct);
            // An older listener closes after Hello. Waiting here also covers manual dial-by-IP.
            var version = await ClipProtocol.ReadFrameAsync(link._stream, ct, ClipProtocol.MaxHandshakeFrame);
            if (version == null || ClipProtocol.FromJson<int>(version) != ClipEdition.Proto)
                throw new InvalidOperationException(Localizer.T("clip.err.protoMismatch"));

            // Verify successive joiner attempts until one proves the PIN or we exhaust the cap. An attempt
            // is the only way to test a PIN guess, so the cap bounds what an impostor joiner can try.
            for (var attempt = 0; attempt < MaxAttempts; attempt++)
            {
                var pake = new ClipPake(initiator: true, selfId, pin);
                await link.WriteMsgAsync(pake.Round1(), ct);

                var reply = await link.ReadMsgAsync<ClipReplyB>(ct);
                pake.AcceptRound1(reply.Round1, reply.Id);
                await link.WriteMsgAsync(pake.Round2(), ct);
                pake.AcceptRound2(reply.Round2, reply.Id);
                var tagA = pake.Confirm();

                var confirm = await link.ReadMsgAsync<ClipConfirmB>(ct);
                if (!pake.Verify(confirm.Tag, reply.Id))
                {
                    await link.WriteMsgAsync(new ClipAuthA { Ok = false }, ct);
                    continue;   // wrong PIN — let the joiner re-prompt and try again
                }

                await link.WriteMsgAsync(new ClipAuthA { Ok = true, Tag = tagA }, ct);
                link._key = pake.SessionKey();
                link.PeerId = reply.Id;
                link.PeerName = string.IsNullOrWhiteSpace(reply.Name) ? peer.DeviceName : reply.Name;
                link.PairedAt = DateTime.Now;
                return link;
            }
            throw new InvalidOperationException(Localizer.T("clip.err.pinFailed"));
        }
        catch { link.Dispose(); throw; }
    }

    // ── pairing: joiner (prompts the user for the PIN) ───────────────────────────────────────────────
    /// <param name="pinPrompt">Prompts for the PIN; receives (peerName, attemptIndex) and returns the
    /// entered PIN, or null to cancel pairing.</param>
    public static async Task<ClipLink?> AcceptAsync(TcpClient client, Func<string, int, Task<string?>> pinPrompt,
        string selfId, string selfName, CancellationToken ct)
    {
        var link = new ClipLink(client, initiator: false);
        try
        {
            var hello = await link.ReadMsgAsync<ClipHello>(ct);
            if (hello.Magic != ClipEdition.Magic) throw new InvalidOperationException(Localizer.T("clip.err.notClip"));
            if (hello.Proto != ClipEdition.Proto) throw new InvalidOperationException(Localizer.T("clip.err.protoMismatch"));
            await link.WriteMsgAsync(ClipEdition.Proto, ct);

            for (var attempt = 0; attempt < MaxAttempts; attempt++)
            {
                var roundA = await link.ReadMsgAsync<ClipRound1>(ct);
                var pin = await pinPrompt(hello.Name, attempt);
                if (pin == null) { link.Dispose(); return null; }   // user cancelled

                var pake = new ClipPake(initiator: false, selfId, pin);
                var round1 = pake.Round1();
                pake.AcceptRound1(roundA, hello.Id);
                await link.WriteMsgAsync(new ClipReplyB
                {
                    Id = selfId, Name = selfName, Round1 = round1, Round2 = pake.Round2(),
                }, ct);

                pake.AcceptRound2(await link.ReadMsgAsync<ClipRound2>(ct), hello.Id);
                await link.WriteMsgAsync(new ClipConfirmB { Tag = pake.Confirm() }, ct);

                var authA = await link.ReadMsgAsync<ClipAuthA>(ct);
                if (!authA.Ok) continue;   // initiator rejected — wrong PIN, re-prompt

                if (!pake.Verify(authA.Tag, hello.Id))
                    throw new InvalidOperationException(Localizer.T("clip.err.mitm"));

                link._key = pake.SessionKey();
                link.PeerId = hello.Id;
                link.PeerName = string.IsNullOrWhiteSpace(hello.Name) ? link.Remote : hello.Name;
                link.PairedAt = DateTime.Now;
                return link;
            }
            link.Dispose();
            return null;   // attempts exhausted
        }
        catch { link.Dispose(); throw; }
    }

    // ── session ──────────────────────────────────────────────────────────────────────────────────────
    /// <summary>Begin the receive pump (after pairing). Raises <see cref="MessageReceived"/> per message and
    /// <see cref="Closed"/> when the peer disconnects or errors.</summary>
    public void StartPump()
    {
        _pumpCts = new CancellationTokenSource();
        var ct = _pumpCts.Token;
        _ = Task.Run(() => PumpAsync(ct));
    }

    private async Task PumpAsync(CancellationToken ct)
    {
        try
        {
            while (!ct.IsCancellationRequested)
            {
                var frame = await ClipProtocol.ReadFrameAsync(_stream, ct);
                if (frame == null) break;                       // peer closed
                var plain = ClipCrypto.Decrypt(_key, frame);
                if (plain == null) { Log?.Invoke(Localizer.Format("clip.log.frameDropped", PeerName)); continue; }
                ClipWire? wire;
                try { wire = ClipProtocol.FromJson<ClipWire>(plain); }
                catch (JsonException) { continue; }  // an unknown message must not close the feature channel
                if (wire != null) MessageReceived?.Invoke(this, wire);
            }
        }
        catch (OperationCanceledException) { /* closing */ }
        catch (Exception ex) { Log?.Invoke(Localizer.Format("clip.log.linkInterrupted", PeerName, ex.Message)); }
        finally { Closed?.Invoke(this); }
    }

    public async Task SendAsync(ClipWire msg, CancellationToken ct = default)
    {
        await _sendGate.WaitAsync(ct);
        try
        {
            var blob = ClipCrypto.Encrypt(_key, ClipProtocol.ToJson(msg));
            await ClipProtocol.WriteFrameAsync(_stream, blob, ct);
        }
        finally { _sendGate.Release(); }
    }

    private async Task WriteMsgAsync<T>(T msg, CancellationToken ct)
        => await ClipProtocol.WriteFrameAsync(_stream, ClipProtocol.ToJson(msg), ct);

    private async Task<T> ReadMsgAsync<T>(CancellationToken ct)
    {
        var frame = await ClipProtocol.ReadFrameAsync(_stream, ct, ClipProtocol.MaxHandshakeFrame)
            ?? throw new IOException(Localizer.T("clip.err.peerClosed"));
        return ClipProtocol.FromJson<T>(frame) ?? throw new IOException(Localizer.T("clip.err.badHandshake"));
    }

    public void Close()
    {
        try { _pumpCts?.Cancel(); } catch { }
        try { _client.Close(); } catch { }
    }

    public void Dispose()
    {
        try { _pumpCts?.Cancel(); } catch { }
        try { _pumpCts?.Dispose(); } catch { }
        try { _stream.Dispose(); } catch { }
        try { _client.Dispose(); } catch { }
    }
}
