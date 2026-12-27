using System.Security.Cryptography;

namespace OwOWinDeployer.App.Services.Link;

public sealed partial class DeviceHub
{
    private sealed class PairWindow(string code, long opened)
    {
        public readonly string Code = code;
        public readonly long Opened = opened;
        public int Attempts;
    }

    private PairWindow? _window;
    private CancellationTokenSource? _attempt;
    private PairWindow? _answering;

    public bool PairingOpen { get { lock (_gate) return _window is { } w && !WindowExpired(w) && w.Attempts < LinkEdition.PairLimit; } }

    private bool WindowExpired(PairWindow window) => _clock.GetElapsedTime(window.Opened) >= LinkEdition.PairLifetime;

    public string OpenPairing()
    {
        lock (_gate)
        {
            if (_run == null || !HasRoom) throw new InvalidOperationException("Pairing is unavailable");
            ClosePairingCore();
            var code = RandomNumberGenerator.GetInt32(1_000_000).ToString("D6", System.Globalization.CultureInfo.InvariantCulture);
            _window = new(code, _clock.GetTimestamp());
            NotifyChanged();
            return code;
        }
    }

    public void ClosePairing()
    {
        lock (_gate)
        {
            ClosePairingCore();
            NotifyChanged();
        }
    }

    private void ClosePairingCore()
    {
        _window = null;
        if (_answering != null) _attempt?.Cancel();
    }

    private bool HasRoom => _trust.Count + 1 < LinkEdition.MaxDevices;

    public Task<bool> PairAsync(LinkPeer peer, string code, CancellationToken ct = default)
    {
        code = code.Trim();
        if (!ValidPeer(peer) || code.Length != 6 || !code.All(char.IsAsciiDigit)) return Task.FromResult(false);
        lock (_gate)
        {
            if (_run is not { } run || _attempt != null || !HasRoom) return Task.FromResult(false);
            var attempt = _attempt = CancellationTokenSource.CreateLinkedTokenSource(run.Token, ct);
            attempt.CancelAfter(LinkWire.HandshakeTimeout);
            return Task.Run(() => StartPairAsync(run, peer, code, attempt));
        }
    }

    private async Task<bool> StartPairAsync(Run run, LinkPeer peer, string code, CancellationTokenSource attempt)
    {
        try
        {
            var ct = attempt.Token;
            using var wire = await LinkWire.DialAsync(peer, _identity, ct);
            var pake = new ClipPake(initiator: true, Fingerprint, code);
            await wire.WriteHelloAsync(new(LinkKind.PairStart, Round1: pake.Round1()), ct);
            var reply = await wire.ExpectAsync(LinkKind.PairReply, ct);
            pake.AcceptRound1(reply.Round1, wire.PeerFingerprint);
            var round2 = pake.Round2();
            pake.AcceptRound2(reply.Round2, wire.PeerFingerprint);
            await wire.WriteHelloAsync(new(LinkKind.PairProof, Round2: round2, Proof: pake.Confirm()), ct);
            var confirmation = await wire.ExpectAsync(LinkKind.PairConfirm, ct);
            if (!pake.Verify(confirmation.Proof, wire.PeerFingerprint)) return false;
            await wire.WriteHelloAsync(new(LinkKind.PairCommit, Name: _name), ct);
            await wire.ExpectAsync(LinkKind.PairDone, ct);
            if (!Remember(run, wire, confirmation.Name, attempt, null)) return false;
            Seen(run, peer with { Name = LinkState.CleanName(confirmation.Name) });
            return true;
        }
        catch (Exception ex) when (LinkWire.IsLinkError(ex)) { return false; }
        finally { EndAttempt(attempt); }
    }

    private async Task AnswerPairAsync(Run run, LinkWire wire, LinkHello start, CancellationToken ct)
    {
        PairWindow window;
        CancellationTokenSource attempt;
        lock (_gate)
        {
            if (_run != run || _attempt != null || !HasRoom || wire.PeerFingerprint == Fingerprint
                || _window is not { } open || open.Attempts >= LinkEdition.PairLimit || WindowExpired(open)) return;
            window = _answering = open;
            open.Attempts++;
            var left = LinkEdition.PairLifetime - _clock.GetElapsedTime(open.Opened);
            attempt = _attempt = Deadline(ct, left > TimeSpan.Zero ? left : TimeSpan.Zero);
            NotifyChanged();
        }
        try
        {
            var token = attempt.Token;
            var pake = new ClipPake(initiator: false, Fingerprint, window.Code);
            var round1 = pake.Round1();
            pake.AcceptRound1(start.Round1, wire.PeerFingerprint);
            await wire.WriteHelloAsync(new(LinkKind.PairReply, Round1: round1, Round2: pake.Round2()), token);
            var proof = await wire.ExpectAsync(LinkKind.PairProof, token);
            pake.AcceptRound2(proof.Round2, wire.PeerFingerprint);
            var tag = pake.Confirm();
            // The device showing the code never sends its proof or name after a failed guess.
            if (!pake.Verify(proof.Proof, wire.PeerFingerprint)) return;
            lock (_gate)
                if (!CanRemember(run, attempt, window)) return;
            await wire.WriteHelloAsync(new(LinkKind.PairConfirm, Name: _name, Proof: tag), token);
            var commit = await wire.ExpectAsync(LinkKind.PairCommit, token);
            if (Remember(run, wire, commit.Name, attempt, window))
                await wire.WriteHelloAsync(new(LinkKind.PairDone), token);
        }
        finally { EndAttempt(attempt); }
    }

    private bool Remember(Run run, LinkWire wire, string? name, CancellationTokenSource attempt, PairWindow? window)
    {
        lock (_gate)
        {
            if (!CanRemember(run, attempt, window)) return false;
            var peer = new LinkTrust(wire.PeerFingerprint, LinkState.CleanName(name), 0);
            LinkState.Save(_stateFile, Fingerprint, _trust.Values.Append(peer));
            _trust.Add(peer.Fingerprint, peer);
            _window = null;
            _answering = null;
            NotifyChanged();
            return true;
        }
    }

    private bool CanRemember(Run run, CancellationTokenSource attempt, PairWindow? window)
        => _run == run && _attempt == attempt && !attempt.IsCancellationRequested && HasRoom
            && (window == null || _window == window && !WindowExpired(window));

    private void EndAttempt(CancellationTokenSource attempt)
    {
        lock (_gate)
        {
            _attempt = null;
            _answering = null;
            if (_window is { Attempts: >= LinkEdition.PairLimit }) _window = null;
            attempt.Dispose();
            NotifyChanged();
        }
    }
}
