using System.Windows;

namespace OwOWinDeployer.App.Services.Pets;

public sealed partial class PetFollow
{
    private sealed record Incoming(long Number, Guid Ticket, long Started, PetMove Move);
    private sealed record CarryStage(Stage Stage, byte[] Packet);
    private readonly PetTyping _typing;
    private Incoming? _incoming;
    private CarryStage? _carryStage;
    private Guid _liveStageTicket;
    private long? _askedAt, _lastQuick, _carryEntered, _carryCancelledAt, _lockedAt;
    private Point? _carryPoint, _dropPoint;
    private const byte HiddenThere = 1;
    private TimeSpan _movePause = Cooldown;
    private IPetCarry? _carry;
    private bool _carryReturnedLocally;
    private (string? Name, string? Problem) _moveMenuState;

    internal Func<PetSide> PeerSide { get; set; } = () => PetSide.Right;
    internal Func<bool> KeysGoToPeer { get; set; } = () => false;
    internal Func<bool>? KeySensing { get; set; }
    internal Func<bool>? KeyboardConsent { get; set; }
    internal Func<Point, bool> OnScreen { get; set; } = _ => true;
    internal Func<bool> IsLifted { get; set; } = () => false;
    internal PetSide CarryExitSide => _outgoing?.Move.Side ?? PetSide.Right;
    internal Action? CarryLeft { get; set; }
    internal Action? CarryReturned { get; set; }
    internal Action<string>? CarryRefused { get; set; }
    internal Action<Point?, PetDesign?>? CarryPicture { get; set; }
    internal Action<Point>? CarryLanded { get; set; }

    private PetPeer? Paired => _peer is { } live && _link.IsPaired(live.Id) ? live
        : _link.PairedPeer ?? (_home?.Partner is { } id && _link.IsPaired(id) ? new(id, PeerName ?? id) : null);
    internal string? MovePeerName => Paired?.Name;

    internal string? MoveProblem => Paired is not { } peer ? "pets.follow.moveOffline" : CheckMove(peer);

    private string? CheckMove(PetPeer peer, bool ignoreIncoming = false)
    {
        switch (_link.Access(peer.Id))
        {
            case PetPeerAccess.Offline: return "pets.follow.moveOffline";
            case PetPeerAccess.LocalDisabled: return "pets.follow.moveLocalOff";
            case PetPeerAccess.RemoteDisabled: return "pets.follow.moveRemoteOff";
        }
        if (_peer?.Id != peer.Id || NeedsChoice(peer) || _resetAwaitingPeer != null || _home == null)
            return "pets.follow.moveChoose";
        // A copy that is being written takes a moment. The move waits for it instead of being refused.
        if (!_io && !SaveReady || _faulted || _outgoing != null || _home.Number == long.MaxValue || SyncRecoveryPending
            || !ignoreIncoming && (_incoming != null || _askedAt != null))
            return "pets.follow.moveBusy";
        return null;
    }

    // Lifting the pet or writing its diary starts a copy, so moves often meet one that is just being written.
    private sealed record WaitingMove(PetMove Move, bool FromPeer, long Number, Guid Ticket, long Since, bool Intent);
    private WaitingMove? _waitingMove;

    private bool WaitForWrite(PetMove move, bool fromPeer, long number, Guid ticket, bool intent)
    {
        _waitingMove = new(move, fromPeer, number, ticket, Now, intent);
        return true;
    }

    private void ContinueWaitingMove()
    {
        if (_waitingMove is not { } wait) return;
        var late = Since(wait.Since) >= (wait.Move.Carried && !wait.Intent ? Recent : TimeSpan.FromSeconds(10));
        if (_io && !late) return;
        _waitingMove = null;
        if (_peer is not { } peer) return;
        if (wait.Intent)
        {
            if (late) Send(peer, Kind.Rejected, wait.Number, wait.Ticket);
            else ReceiveIntent(peer, wait.Number, wait.Ticket, wait.Move);
        }
        else if (late || _home is not { } home || home.Number != wait.Number || home.Ticket != wait.Ticket
            || !RequestMove(wait.Move.Reason, wait.Move.Side, wait.Move.Quick, wait.FromPeer))
        {
            if (wait.Move.Carried) CarryRefused?.Invoke(MoveProblem ?? "pets.follow.moveBusy");
            else if (wait.FromPeer) Send(peer, Kind.CancelMove, wait.Number, wait.Ticket);
        }
    }

    internal void ListenForTyping(bool allowedAndRunning) => _typing.Listen(allowedAndRunning);

    internal void CountKey(bool text)
    {
        _typing.Press(text, KeysGoToPeer());
        if (text && _typing.Burst(KeysGoToPeer())) RequestTypedMove(onlyQuick: true);
    }

    private void PollMoves(PetPresence presence)
    {
        if (KeySensing != null) ListenForTyping(KeySensing());
        if (_askedAt != null && Since(_askedAt) >= OfferTimeout) _askedAt = null;
        if (_incoming is { } move && Since(move.Started) >= OfferTimeout)
            ClearIncoming();
        ContinueWaitingMove();
        if (_arriving is { } pet && Since(pet.Since) >= LongestDeparture) Arrive();
        if (_readyOffer is { } ready && Since(ready.Started) >= OfferTimeout) _readyOffer = null;
        if (!_carryReturnedLocally && _carryEntered != null && _incoming == null && Since(_carryEntered) >= Recent) ClearPicture();
        if (presence.Locked)
        {
            _lockedAt ??= Now;
            _care.StopCrossing();
            if (_outgoing?.Move.Carried == true) FailOffer();
            if (_incoming?.Move.Carried == true) CancelCarry();
            if (_waitingMove is { Move.Carried: true, Intent: false }) _waitingMove = null;
        }
        else _lockedAt = null;
        var state = (MovePeerName, MoveProblem);
        if (_moveMenuState != state) { _moveMenuState = state; Refresh(); }
    }

    private void RequestTypedMove(bool onlyQuick = false)
    {
        if (!IsAway || !CanMove || !_presence().CanReceive || _peer == null) return;
        var quick = _typing.StillTyping(KeysGoToPeer()) && Since(_lastQuick) >= TimeSpan.FromSeconds(1);
        if (quick) RequestMove(PetMoveReason.Typed, quick: true);
        else if (!onlyQuick && _wants && Since(_lastWant) >= Retry) RequestMove(PetMoveReason.Typed);
    }

    private bool CanGive(PetMove move)
    {
        var p = _presence();
        if (KeySensing != null) ListenForTyping(KeySensing());
        if (p.Locked) _lockedAt ??= Now;
        else _lockedAt = null;
        return move.Explicit ? !move.Carried || !p.Locked
            : KeysGoToPeer() || (move.Quick
                ? _typing.Quiet() || p.Locked && KeyboardConsent?.Invoke() == true && Since(_lockedAt) >= PetTyping.QuietFor
                : p.CanGive(ActiveFor));
    }

    internal bool RequestMove(PetMoveReason reason, PetSide? direction = null, bool quick = false, bool fromPeer = false)
    {
        if (_peer is not { } peer || _home is not { } home || CheckMove(peer) != null) return false;
        var side = direction ?? PeerSide();
        var move = new PetMove(reason, Enum.IsDefined(side) ? side : PetSide.Right, quick, reason == PetMoveReason.Asked && fromPeer);
        if (IsAway)
        {
            if (fromPeer || move.Carried) return false;
            if (move.Explicit) _askedAt = Now;
            else if (quick) _lastQuick = Now;
            else _lastWant = Now;
            Send(peer, move.Explicit ? Kind.WantAsked : quick ? Kind.WantQuick : Kind.Want, home.Number, home.Ticket,
                move.Explicit || _presence().Visible ? null : [HiddenThere]);
            if (move.Explicit) Refresh();
            return true;
        }
        if (_io) return move.Explicit && WaitForWrite(move, fromPeer, home.Number, home.Ticket, intent: false);
        if (!move.Explicit && (!CanMove || !CanGive(move) || !RetryOffer) || move.Carried && !CanGive(move)) return false;
        Start(peer, seed: false, move);
        return _outgoing != null;
    }

    private void ReceiveIntent(PetPeer peer, long number, Guid ticket, PetMove move)
    {
        if (!ExpectedOffer(peer, number) || _incoming != null || CheckMove(peer, ignoreIncoming: true) != null
            || move.Quick && (!CanMove || !_presence().CanReceive || !_typing.Burst(KeysGoToPeer()))
            || move.Carried && (_carry == null || _presence().Locked || Since(_carryCancelledAt) <= Recent))
        {
            if (move.NeedsReady) Send(peer, Kind.Rejected, number, ticket);
            return;
        }
        if (_io)
        {
            if (move.NeedsReady) WaitForWrite(move, false, number, ticket, intent: true);
            return;
        }
        _askedAt = null;
        _incoming = new(number, ticket, Now, move);
        if (move.NeedsReady)
        {
            _readyOffer = (number, ticket, Now);
            Send(peer, Kind.Ready, number, ticket);
        }
        if (move.Carried && _carryPoint is { } at) CarryPicture?.Invoke(at, null);
        Refresh();
    }

    private void AcknowledgeStage(PetPeer peer, Stage stage, Incoming? incoming)
    {
        if (incoming != null && !ReferenceEquals(_incoming, incoming)) return;
        _liveStageTicket = stage.Ticket;
        if (incoming?.Move.Carried == true)
        {
            if (_carryPoint is { } at) CarryPicture?.Invoke(at, stage.Design);
            if (stage.Drop == null) return;
        }
        Send(peer, Kind.Saved, stage.Number, stage.Ticket);
    }

    private void SaveCarryDrop(PetPeer peer, Incoming incoming)
    {
        if (_io || _dropPoint is not { } drop || _carryStage is not { } carry || carry.Stage.Ticket != incoming.Ticket) return;
        _carryStage = null;
        RunIo(() =>
        {
            WriteStage(peer, carry.Packet, incoming.Move, drop);
            return carry.Stage with { Drop = drop };
        }, saved =>
        {
            _stage = saved;
            if (_peer == peer && _link.IsOpen(peer.Id)) AcknowledgeStage(peer, saved, incoming);
        }, _ => Send(peer, Kind.Rejected, carry.Stage.Number, carry.Stage.Ticket));
    }

    private void CancelMove(PetPeer peer, long number, Guid ticket)
    {
        if (_waitingMove is { Intent: true } wait && wait.Number == number && wait.Ticket == ticket) _waitingMove = null;
        if (_askedAt != null && _home is { } home && home.Number == number && home.Ticket == ticket)
        {
            _askedAt = null;
            Refresh();
            return;
        }
        if (_outgoing is { Move.Carried: true } plan && plan.Home.Number == number && plan.Home.Ticket == ticket)
        {
            FailOffer();
            return;
        }
        if (_incoming is { } incoming && incoming.Number == number && incoming.Ticket == ticket)
        {
            ClearIncoming();
            // A staged save stays inert and may still be needed if Saved crossed a cancellation.
            Refresh();
        }
    }

    private void ClearIncoming()
    {
        if (_incoming?.Move.Carried == true) ClearPicture();
        _incoming = null;
        _carryStage = null;
        _readyOffer = null;
    }

    private void ClearPicture()
    {
        if (_carryPoint != null || _dropPoint != null) CarryPicture?.Invoke(null, null);
        _carryEntered = null;
        _carryReturnedLocally = false;
        _carryPoint = _dropPoint = null;
    }

    private void CompleteIncoming(Incoming? incoming, Point? drop)
    {
        if (ReferenceEquals(incoming, _incoming)) ClearIncoming();
        if (drop is { } at && OnScreen(at)) CarryLanded?.Invoke(at);
    }

    // The pet is only ever seen on one desktop: it comes in here once it has gone out of sight over there.
    private static readonly TimeSpan LongestDeparture = TimeSpan.FromSeconds(6);
    private (PetPeer Peer, long Number, Guid Ticket)? _leaving;
    private (Guid Ticket, long Since, PetMove? Move)? _arriving;
    private Guid _gone;

    private void TellGone()
    {
        if (_leaving is not { } left) return;
        _leaving = null;
        if (_peer?.Id == left.Peer.Id) Send(left.Peer, Kind.Gone, left.Number, left.Ticket);
    }

    private void Arrive()
    {
        if (_arriving is not { } pet) return;
        DropArrival();
        _care.Crossed(PetCrossing.Arrive, pet.Move?.Entry ?? PetSide.Left, pet.Move);
        Refresh();
    }

    private void DropArrival()
    {
        _arriving = null;
        _care.ArrivalAwaited = false;
    }

    private void MarkMove(PetMove? move)
    {
        DropArrival();
        _lastMove = Now;
        _movePause = move?.Pause ?? Cooldown;
    }

    private void StopMoves()
    {
        _care.StopCrossing();
        var returnCarry = _outgoing?.Move.Carried == true;
        ClearIncoming();
        ClearPicture();
        _waitingMove = null;
        _askedAt = _lastQuick = _carryCancelledAt = null;
        _liveStageTicket = Guid.Empty;
        _leaving = null;
        Arrive();
        if (returnCarry) CarryReturned?.Invoke();
    }

    internal void AttachCarry(IPetCarry carry, Func<bool>? returning = null)
    {
        if (ReferenceEquals(_carry, carry)) return;
        if (_carry != null) throw new InvalidOperationException("Pet follow already has an input carry source.");
        _carry = carry;
        carry.IsCarryingPet = () =>
        {
            if (!IsLifted()) return false;
            var problem = MoveProblem;
            if (problem != null) CarryRefused?.Invoke(problem);
            return problem == null;
        };
        carry.CarriedOut += (side, along) =>
        {
            if ((returning == null && !IsLifted()) || !Enum.IsDefined(side) || !double.IsFinite(along) || along is < 0 or > 1) return;
            if (_carryReturnedLocally) ClearPicture();
            if (IsAway && _carryEntered != null) { CancelCarry(); return; }
            if (!RequestMove(PetMoveReason.Carried, side)) CarryRefused?.Invoke(MoveProblem ?? "pets.follow.moveBusy");
        };
        carry.CarriedIn += at =>
        {
            if (returning?.Invoke() == true && !IsAway && ValidPoint(at))
            {
                if (_outgoing?.Move.Carried == true) FailOffer();
                if (_waitingMove is { Move.Carried: true, Intent: false }) _waitingMove = null;
                _carryReturnedLocally = true;
                _carryEntered = Now;
                MovePicture(at);
                return;
            }
            if (!ValidPoint(at) || !IsAway || _peer is not { } peer || !_link.IsOpen(peer.Id) || NeedsChoice(peer)
                || _presence().Locked || _incoming is { Move.Carried: false } || _carryEntered != null) return;
            _carryEntered = Now;
            _carryCancelledAt = null;
            MovePicture(at);
        };
        carry.CarryMoved += at => { if (_carryEntered != null && _dropPoint == null && ValidPoint(at)) MovePicture(at); };
        carry.CarryDropped += at =>
        {
            if (_carryEntered == null || _dropPoint != null || !ValidPoint(at)) return;
            if (_carryReturnedLocally) { ClearPicture(); CarryLanded?.Invoke(at); return; }
            _dropPoint = at;
            MovePicture(at);
            if (_peer is { } peer && _incoming is { Move.Carried: true } move) SaveCarryDrop(peer, move);
        };
        carry.CarryCancelled += () => { if (_dropPoint == null) CancelCarry(); };
    }

    private static bool BoundedPoint(Point at) => Math.Abs(at.X) <= 100_000 && Math.Abs(at.Y) <= 100_000;
    private bool ValidPoint(Point at) => BoundedPoint(at) && OnScreen(at);

    private void MovePicture(Point at)
    {
        _carryPoint = at;
        if (_carryReturnedLocally || _incoming?.Move.Carried == true) CarryPicture?.Invoke(at, null);
    }

    private void CancelCarry()
    {
        if (_carryEntered != null && _incoming == null) _carryCancelledAt = Now;
        if (_outgoing?.Move.Carried == true) FailOffer();
        if (_waitingMove is { Move.Carried: true } wait)
        {
            _waitingMove = null;
            if (wait.Intent && _peer is { } asking) Send(asking, Kind.Rejected, wait.Number, wait.Ticket);
        }
        if (_incoming is { Move.Carried: true } move && _peer is { } peer)
        {
            Send(peer, Kind.CancelMove, move.Number, move.Ticket);
            ClearIncoming();
            Refresh();
        }
        ClearPicture();
    }
}
