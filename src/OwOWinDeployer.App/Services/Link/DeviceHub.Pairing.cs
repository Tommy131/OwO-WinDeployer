using System.Net;
using System.Security.Cryptography;

namespace OwOWinDeployer.App.Services.Link;

public enum PairingStatus { ClosedByUser, Open, Expired, TooManyAttempts, Done }

public enum PairResult { Done, Invalid, Disabled, Busy, Capacity, Unreachable, RemoteUnavailable, CodeRejected, Interrupted, SaveFailed, Self }

public sealed partial class DeviceHub
{
    private sealed class PairWindow(string code, long opened, string? target)
    {
        public readonly string Code = code;
        public readonly long Opened = opened;
        public readonly string? Target = target;
        public readonly Dictionary<IPAddress, long> LastAttempt = [];
        public int Attempts;
    }

    private PairWindow? _window;
    private CancellationTokenSource? _attempt;
    private PairWindow? _answering;
    private PairingStatus _pairingStatus;

    public PairingStatus PairingState
    {
        get { lock (_gate) return _window is { } w && WindowExpired(w) ? PairingStatus.Expired : _pairingStatus; }
    }
    public bool PairingOpen => PairingState == PairingStatus.Open;

    public TimeSpan PairingRemaining
    {
        get
        {
            lock (_gate)
                return _window is { } w ? TimeSpan.FromTicks(Math.Max(0,
                    (LinkEdition.PairLifetime - _clock.GetElapsedTime(w.Opened)).Ticks)) : TimeSpan.Zero;
        }
    }


    private bool WindowExpired(PairWindow window) => _clock.GetElapsedTime(window.Opened) >= LinkEdition.PairLifetime;

    public string OpenPairing() => OpenPairing(null);

    /// <summary>At capacity, open a fresh exchange specifically for the existing peer.</summary>
    public string OpenPairing(string? fingerprint)
    {
        lock (_gate)
        {
            if (_run == null || !CanPair(fingerprint)) throw new InvalidOperationException("Pairing is unavailable");
            ClosePairingCore(PairingStatus.ClosedByUser);
            var code = RandomNumberGenerator.GetInt32(1_000_000).ToString("D6", System.Globalization.CultureInfo.InvariantCulture);
            _window = new(code, _clock.GetTimestamp(), fingerprint);
            _pairingStatus = PairingStatus.Open;
            NotifyChanged();
            return code;
        }
    }

    public void ClosePairing()
    {
        lock (_gate)
        {
            ClosePairingCore(PairingStatus.ClosedByUser);
        }
    }

    private void ClosePairingCore(PairingStatus status)
    {
        _window = null;
        _pairingStatus = status;
        if (_answering != null) _attempt?.Cancel();
        NotifyChanged();
    }

    private bool CanPair(string? peer) => _trust.Count + 1 < LinkEdition.MaxDevices
        || peer != null && _trust.ContainsKey(peer);

    public async Task<bool> PairAsync(LinkPeer peer, string code, CancellationToken ct = default)
        => await PairWithResultAsync(peer, code, ct) == PairResult.Done;

    public Task<PairResult> PairWithResultAsync(LinkPeer peer, string code, CancellationToken ct = default)
        => ValidPeer(peer) ? BeginPair(peer, code, ct) : Task.FromResult(PairResult.Invalid);

    public Task<PairResult> PairAddressAsync(IPAddress address, int port, string code, CancellationToken ct = default)
        => ValidPairAddress(address, port)
            ? BeginPair(new("", "", address, port), code, ct) : Task.FromResult(PairResult.Invalid);

    internal void RememberTrustedAddress(string fingerprint, IPAddress address, int port)
    {
        lock (_gate)
            if (ValidPairAddress(address, port) && _trust.TryGetValue(fingerprint, out var peer))
                _lastWorking[fingerprint] = new(fingerprint, peer.Name, address, port);
    }

    private static bool ValidPairAddress(IPAddress address, int port)
        => port is > 0 and <= 65535 && address.AddressFamily == System.Net.Sockets.AddressFamily.InterNetwork
            && !address.Equals(IPAddress.Any) && address.GetAddressBytes()[0] < 224;

    private Task<PairResult> BeginPair(LinkPeer peer, string code, CancellationToken ct)
    {
        code = code.Trim();
        if (code.Length != 6 || !code.All(char.IsAsciiDigit)) return Task.FromResult(PairResult.Invalid);
        lock (_gate)
        {
            if (_run is not { } run) return Task.FromResult(PairResult.Disabled);
            if (_attempt != null) return Task.FromResult(PairResult.Busy);
            if (!CanPair(peer.Fingerprint)) return Task.FromResult(PairResult.Capacity);
            _unpaired.Clear();   // the fingerprint of a typed address is not known yet
            var attempt = _attempt = CancellationTokenSource.CreateLinkedTokenSource(run.Token, ct);
            attempt.CancelAfter(LinkWire.HandshakeTimeout);
            LinkPeer[] candidates = peer.Fingerprint.Length == 0 ? [peer] : Candidates(peer.Fingerprint, peer);
            return Task.Run(() => StartPairAsync(run, candidates, code, attempt));
        }
    }

    private async Task<PairResult> StartPairAsync(Run run, LinkPeer[] candidates, string code, CancellationTokenSource attempt)
    {
        var failure = PairResult.Unreachable;
        try
        {
            var ct = attempt.Token;
            LinkWire? connected = null;
            LinkPeer? address = null;
            foreach (var peer in candidates)
            {
                try { connected = await DialCandidateAsync(peer, ct); address = peer; break; }
                catch (Exception ex) when (LinkWire.IsLinkError(ex) && !ct.IsCancellationRequested) { }
            }
            using var wire = connected;
            if (wire == null) return PairResult.Unreachable;
            if (wire.PeerFingerprint == Fingerprint) return PairResult.Self;
            // Bind the certificate learned at a typed address to the same PAKE proof as discovery.
            address = address! with { Fingerprint = wire.PeerFingerprint };
            failure = PairResult.RemoteUnavailable;
            var pake = new ClipPake(initiator: true, Fingerprint, code);
            await wire.WriteHelloAsync(new(LinkKind.PairStart, Round1: pake.Round1()), ct);
            var reply = await wire.ExpectAsync(LinkKind.PairReply, ct);
            pake.AcceptRound1(reply.Round1, wire.PeerFingerprint);
            var round2 = pake.Round2();
            pake.AcceptRound2(reply.Round2, wire.PeerFingerprint);
            await wire.WriteHelloAsync(new(LinkKind.PairProof, Round2: round2, Proof: pake.Confirm()), ct);
            failure = PairResult.CodeRejected;
            var confirmation = await wire.ExpectAsync(LinkKind.PairConfirm, ct);
            if (!pake.Verify(confirmation.Proof, wire.PeerFingerprint)) return failure;
            failure = PairResult.Interrupted;
            await wire.WriteHelloAsync(new(LinkKind.PairCommit, Name: _name), ct);
            await wire.ExpectAsync(LinkKind.PairDone, ct);
            try
            {
                return Remember(run, wire, confirmation.Name, attempt, null, address) ? PairResult.Done : failure;
            }
            catch (Exception ex) when (ex is System.IO.IOException or UnauthorizedAccessException)
            {
                return PairResult.SaveFailed;
            }
        }
        catch (Exception ex) when (LinkWire.IsLinkError(ex))
        {
            return attempt.IsCancellationRequested ? PairResult.Interrupted : failure;
        }
        finally { EndAttempt(attempt); }
    }

    private async Task AnswerPairAsync(Run run, LinkWire wire, LinkHello start, CancellationToken ct)
    {
        PairWindow window;
        CancellationTokenSource attempt;
        TimeSpan wait;
        lock (_gate)
        {
            if (_run != run || _attempt != null || !CanPair(wire.PeerFingerprint) || wire.PeerFingerprint == Fingerprint
                || _window is not { } open || open.Attempts >= LinkEdition.PairLimit || WindowExpired(open)
                || open.Target != null && open.Target != wire.PeerFingerprint) return;
            var address = SourceAddress(wire.RemoteAddress);
            wait = open.LastAttempt.TryGetValue(address, out var previous)
                ? LinkEdition.PairAddressInterval - _clock.GetElapsedTime(previous) : TimeSpan.Zero;
            window = _answering = open;
            open.Attempts++;
            _unpaired.Remove(wire.PeerFingerprint);   // it may connect before this side has finished
            var left = LinkEdition.PairLifetime - _clock.GetElapsedTime(open.Opened);
            var limit = left < LinkEdition.PairExchangeTimeout ? left : LinkEdition.PairExchangeTimeout;
            attempt = _attempt = Deadline(ct, limit > TimeSpan.Zero ? limit : TimeSpan.Zero);
            NotifyChanged();
        }
        try
        {
            var token = attempt.Token;
            if (wait > TimeSpan.Zero) await Task.Delay(wait, token);
            lock (_gate)
            {
                if (!CanRemember(run, wire.PeerFingerprint, attempt, window)) return;
                window.LastAttempt[SourceAddress(wire.RemoteAddress)] = _clock.GetTimestamp();
            }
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
                if (!CanRemember(run, wire.PeerFingerprint, attempt, window)) return;
            await wire.WriteHelloAsync(new(LinkKind.PairConfirm, Name: _name, Proof: tag), token);
            var commit = await wire.ExpectAsync(LinkKind.PairCommit, token);
            if (Remember(run, wire, commit.Name, attempt, window))
                await wire.WriteHelloAsync(new(LinkKind.PairDone), token);
        }
        finally { EndAttempt(attempt); }
    }

    private bool Remember(Run run, LinkWire wire, string? name, CancellationTokenSource attempt, PairWindow? window, LinkPeer? address = null)
    {
        lock (_gate)
        {
            if (!CanRemember(run, wire.PeerFingerprint, attempt, window)) return false;
            var peer = new LinkTrust(wire.PeerFingerprint, LinkState.CleanName(name), 0);
            LinkState.Save(_stateFile, Fingerprint, _trust.Values.Where(p => p.Fingerprint != peer.Fingerprint).Append(peer));
            FileTransfers?.RevokePeer(peer.Fingerprint);
            _trust[peer.Fingerprint] = peer;
            if (address != null) _lastWorking[peer.Fingerprint] = address;
            run.Retries.Remove(peer.Fingerprint);
            if (_sessions.TryGetValue(peer.Fingerprint, out var old))
            {
                Detach(old, retry: false);
                old.Close();
            }
            _answering = null;
            ClosePairingCore(PairingStatus.Done);
            return true;
        }
    }

    private bool CanRemember(Run run, string peer, CancellationTokenSource attempt, PairWindow? window)
        => _run == run && _attempt == attempt && !attempt.IsCancellationRequested && CanPair(peer)
            && (window == null || _window == window && !WindowExpired(window));

    private void EndAttempt(CancellationTokenSource attempt)
    {
        lock (_gate)
        {
            _attempt = null;
            _answering = null;
            if (_window is { Attempts: >= LinkEdition.PairLimit }) ClosePairingCore(PairingStatus.TooManyAttempts);
            attempt.Dispose();
            NotifyChanged();
        }
    }
}
