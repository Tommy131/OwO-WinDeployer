using System.Buffers.Binary;
using System.IO;
using System.Text;
using System.Text.Json;
using System.Windows;

namespace OwOWinDeployer.App.Services.Pets;

internal sealed record PetPeer(string Id, string Name);
internal enum PetTravelState { Awake, Dozing, Asleep, Out, Dizzy }
internal readonly record struct PetPresence(bool MayDisturb, TimeSpan Idle, bool Locked = false,
    bool Bedtime = false, bool Visible = true, PetTravelState State = PetTravelState.Awake)
{
    internal bool CanReceive => MayDisturb && !Locked && !Bedtime;
    internal bool CanGive(TimeSpan idleFor) => Locked || Idle >= idleFor;
    internal bool Animate => Visible && !Locked && MayDisturb && State != PetTravelState.Out;
    internal bool Wake => State is PetTravelState.Dozing or PetTravelState.Asleep;
    internal bool WaitForDizziness => Animate && State == PetTravelState.Dizzy;
}
internal enum PetCrossing { Depart, Arrive }

internal interface IPetLink
{
    string Id { get; }
    string? NameOf(string id);
    bool IsPaired(string id);
    bool IsOpen(string id);
    PetPeer? PairedPeer => OpenPeer;
    PetPeerAccess Access(string id) => IsOpen(id) ? PetPeerAccess.Open : PetPeerAccess.Offline;
    /// <summary>Paired and allowed here, but not connected at all.</summary>
    bool IsOffline(string id);
    PetPeer? OpenPeer { get; }
    event Action<PetPeer>? Opened;
    event Action<PetPeer>? Closed;
    event Action<PetPeer, byte[]>? Received;
    void Send(PetPeer peer, byte[] bytes);
}

// Inputs, timers and PetCare all run on the same thread.
public sealed partial class PetFollow
{
    internal enum Kind : byte
    {
        Hello = 1, Choose, Want, Seed, Offer, Saved, Mine, Yours, Recovered, CopyPlease, Copy, Rejected, CopyPartial,
        SeedPartial, OfferPartial, Repair, RepairPartial, Probe, Ready, Habits, SurveyHello, SurveyRequest, SurveySave,
        WantQuick, WantAsked, MoveIntent, CancelMove,
        SyncHello, SyncManifest, SyncRequest, SyncParts, SyncSaved, SyncRecovery, PetCommand, PetCommandDone, SeedMerged,
        Gone,
    }
    private const int Header = 25;
    private const byte StageWithMove = 240;
    private static readonly TimeSpan ActiveFor = TimeSpan.FromSeconds(12), Recent = TimeSpan.FromSeconds(4),
        Cooldown = TimeSpan.FromSeconds(60), OfferTimeout = TimeSpan.FromSeconds(45), Retry = TimeSpan.FromSeconds(4);

    private sealed record Transfer(PetHome Home, bool Seed, long Started, bool Waiting = false, bool Partial = false,
        PetMove Move = default, byte[]? CopyBase = null);
    private sealed record Stage(string Peer, Kind Kind, long Number, Guid Ticket, byte[] Bundle, bool Partial = false,
        PetDesign? Design = null, PetMove? Move = null, Point? Drop = null, bool Merged = false);

    private readonly IPetLink _link;
    private readonly PetCare _care;
    private readonly Func<string> _selected;
    private readonly Action<string> _select;
    private readonly Func<PetPresence> _presence;
    private readonly TimeProvider _clock;
    private readonly Action<Action>? _post;
    private readonly Func<PetChoicePreview?>? _choicePreview;
    private readonly string _root;
    private PetPeer? _peer, _waitingPeer;
    private PetHome? _home;
    private Transfer? _outgoing;
    private Stage? _stage;
    private bool _faulted, _loaded, _heard, _peerUninitialized, _wants;
    private PetHome? _choice;
    private long? _activeSince, _lastMove, _lastSend, _lastWant, _lastStage, _lastCopy;
    private long? _lastPoll;
    private long? _lastFailure, _lastLoadFailure;
    private long? _lastCopyRequest, _lastInstall;
    private string? _promptedPeer, _resetAwaitingPeer;
    private int _failures;
    private bool _io, _writing;
    private bool _rechoose;
    private PetHome? _repairOwner;
    private (long Number, Guid Ticket, long Started)? _readyOffer;
    private (string Selected, string? Active)? _blockedDesign;
    internal string? ErrorKey { get; private set; }

    internal PetFollow(IPetLink link, PetCare care, Func<string> selected, Action<string> select,
        Func<PetPresence> presence, TimeProvider? clock = null, Action<Action>? post = null, Func<PetChoicePreview?>? choicePreview = null)
    {
        (_link, _care, _selected, _select, _presence, _clock) = (link, care, selected, select, presence, clock ?? TimeProvider.System);
        _typing = new(_clock);
        _root = Path.GetDirectoryName(care.BundleFile)!;
        _post = post;
        _choicePreview = choicePreview;
        _care.Following = this;
        _care.Departed += TellGone;
        Load();
        _link.Opened += Open;
        _link.Closed += Close;
        _link.Received += Receive;
        if (_link.OpenPeer is { } open) Open(open);
        if (_peer == null && (_home != null || _stage != null || _faulted || !_loaded)) Refresh();
    }

    private void Load()
    {
        if (_care.BundleRecoveryPending) return;
        Try(() =>
        {
            _home = PetHome.Load(_root);
            if (PetBundleStorage.ReadFollowChoice(_root) is { } choice)
            {
                var saved = JsonSerializer.Deserialize<PetHome>(choice, PetCare.BundleJson) ?? throw PetBundle.Invalid();
                if (saved.Number == (_home?.Number ?? 0)
                    && saved.Ticket == (_home?.Ticket ?? Guid.Empty)) _choice = saved;
            }
            if (PetBundleStorage.ReadFollowStage(_root) is { } bytes)
            {
                _stage = ReadStage(bytes);
                if (_home is { } home && home.Partner == _stage.Peer
                    && (_stage.Kind == Kind.Seed ? home.Ticket == _stage.Ticket : home.Number >= _stage.Number)) ForgetStage();
            }
            if (_home != null)
            {
                _lastMove = Now;
                ApplySelection();
            }
            _loaded = true;
            ErrorKey = null;
        }, failure: e =>
        {
            _lastLoadFailure = Now;
            _faulted = e is InvalidDataException or EndOfStreamException or PetBundleException or JsonException
                or FormatException or ArgumentException or OverflowException;
            if (_faulted) ErrorKey = "pets.follow.damaged";
            Refresh();
        });
    }

    internal bool Owns => _loaded && !_faulted && _stage?.Kind != Kind.Seed && _resetAwaitingPeer == null
        && (_home != null || _repairOwner == null) && !IsAway;
    internal bool CanReset => _faulted && !_care.IsWaiting && !_io;
    internal bool ClaimChoicePrompt(bool active = true, bool mayDisturb = true, bool dialogOpen = false)
    {
        if (!active || !mayDisturb || dialogOpen || !ChoicePromptPending) return false;
        _promptedPeer = _peer!.Id;
        return true;
    }
    internal bool ChoicePromptPending => CanChoose && _promptedPeer != _peer?.Id;
    internal PetChoicePreview? LocalChoicePreview => _choicePreview?.Invoke();
    internal PetChoicePreview? PeerChoicePreview { get; private set; }
    private byte[]? _helloPreview;
    private bool _previewSampled;
    internal bool CanChoose => !_faulted && _repairOwner == null && _resetAwaitingPeer == null
        && _peer is { } peer && NeedsChoice(peer) && _heard && _peerUninitialized
        && IsChooser(peer) && _choice == null && _outgoing == null && _stage == null && _merge == null && SurveyReady;
    internal bool ChoiceOnPeer => _peer is { } peer && NeedsChoice(peer) && _heard && _peerUninitialized
        && !IsChooser(peer) && _outgoing == null && _stage == null;
    internal string? PeerName => _peer?.Name ?? (_home?.Partner is { } partner ? _link.NameOf(partner) ?? _home.PartnerName : null);
    internal bool IsAway => _home != null && !_home.IsOwnedBy(_link.Id);
    internal bool PartnerRemoved => _home?.Partner is { } partner && !_link.IsPaired(partner);
    internal bool AwaitingNewPartner => PartnerRemoved && !IsAway && _peer == null;
    internal bool CanRecover => SaveReady && !_io && IsAway
        && _home is { Partner: { } partner, Number: < long.MaxValue } && !_link.IsOpen(partner);
    internal bool Busy => !_loaded || _faulted || _outgoing != null || _peer is { } peer && NeedsChoice(peer)
        || _stage?.Kind == Kind.Seed;
    private bool _canRecover, _partnerRemoved;
    private long? _lostAt;
    private bool _announcedLoss;
    internal bool OfflineNotice { get; private set; }

    private void CheckOffline()
    {
        if (!IsAway || _home?.Partner is not { } partner || !_link.IsOffline(partner))
        {
            _lostAt = null;
            _announcedLoss = false;
        }
        else _lostAt ??= Now;
        var show = _lostAt != null && Since(_lostAt) >= TimeSpan.FromSeconds(10) && CanRecover && _presence().CanReceive;
        if (show == OfflineNotice) return;
        OfflineNotice = show;
        Refresh();
    }

    internal bool ClaimOfflineNotice()
    {
        if (!OfflineNotice || _announcedLoss) return false;
        return _announcedLoss = true;
    }

    private bool NeedsChoice(PetPeer peer) => _rechoose || _home?.Partner != peer.Id
        || _stage is { Kind: Kind.Seed } seed && seed.Peer == peer.Id;
    private bool BoundTo(string? partner, PetPeer peer) => partner != null && partner != peer.Id && _link.IsPaired(partner);

    private long Now => _clock.GetTimestamp();
    private TimeSpan Since(long? time) => time is { } stamp ? _clock.GetElapsedTime(stamp) : TimeSpan.MaxValue;
    private bool IsChooser(PetPeer peer) => StringComparer.Ordinal.Compare(_link.Id, peer.Id) < 0;
    private void Refresh()
    {
        _canRecover = CanRecover;
        _partnerRemoved = PartnerRemoved;
        _care.FollowChanged(Owns && _outgoing is not { Waiting: false } && !_writing);
    }
    private string Selection() => _care.PendingKeyWidgetPet ?? _selected();
    internal string SelectedPetId => Selection();
    private bool SaveReady => _loaded && !_faulted && !_writing && !_care.IsWaiting && !_care.BundleRecoveryPending;
    private bool CanMove => SaveReady && Since(_lastMove) >= _movePause && !SyncRecoveryPending;
    private bool RetryOffer => Since(_lastFailure) >= TimeSpan.FromSeconds(Math.Min(120, 4 << _failures));

    private void Open(PetPeer peer)
    {
        if (!_loaded && !_faulted) { _waitingPeer = peer; return; }
        if (_faulted || _io || peer.Id == _link.Id || _peer != null || !_link.IsOpen(peer.Id)
            || BoundTo(_home?.Partner, peer) || BoundTo(_stage?.Peer, peer)
            || IsAway && NeedsChoice(peer)) return;
        Try(() =>
        {
            if (_stage is { } stage && stage.Peer != peer.Id)
            {
                PetBundleStorage.ArchiveFollowStage(_root);
                _stage = null;
            }
            if (_choice?.Partner != peer.Id) _choice = null;
            OpenChannel(peer);
        });
    }

    private void OpenChannel(PetPeer peer)
    {
        _peer = peer;
        ResetSync();
        if (_merge?.Peer != peer.Id) _merge = null;
        ResetSurvey();
        CheckOffline();
        _acceptHabits = false;
        _rechoose = false;
        _readyOffer = null;
        PeerChoicePreview = null;
        _helloPreview = null;
        _previewSampled = false;
        _heard = _peerUninitialized = false;
        _lastSend = _lastWant = _lastPoll = _activeSince = _lastStage = _lastCopy = null;
        _lastCopyRequest = null;
        _wants = false;
        Refresh();
        Report();
    }

    private void Close(PetPeer peer)
    {
        if (_waitingPeer?.Id == peer.Id) _waitingPeer = null;
        if (_peer?.Id != peer.Id) return;
        _peer = null;
        ResetSync();
        StopMoves();
        _outgoing = null;
        _readyOffer = null;
        _wants = false;
        CheckOffline();
        // A staged initial save keeps this device on hold until the first decision is settled.
        Refresh();
    }

    internal void Poll()
    {
        if (_syncNoticeAt != null && Since(_syncNoticeAt) >= NoticeStays)
        {
            SyncNoticeKey = null;
            Refresh();
        }
        if (_promptedPeer is { } prompted && !_link.IsPaired(prompted)) _promptedPeer = null;
        if (_resetAwaitingPeer is { } pending && !_link.IsPaired(pending))
        {
            _resetAwaitingPeer = null;
            Refresh();
        }
        if (_repairOwner?.Partner is { } repairPeer && !_link.IsPaired(repairPeer))
        {
            _repairOwner = null;
            Refresh();
        }
        if (!_loaded && !_faulted && !_care.BundleRecoveryPending && Since(_lastLoadFailure) >= Retry)
        {
            Load();
            if (_waitingPeer is { } waiting && _link.IsOpen(waiting.Id)) Open(waiting);
            _waitingPeer = null;
            Refresh();
        }
        if (_loaded && !_faulted && !_io && (_stage is { Kind: Kind.Seed } stage && !_link.IsPaired(stage.Peer)
            || _choice?.Partner is { } chosen && !_link.IsPaired(chosen)))
            Try(DiscardUnpairedSetup);
        if (_peer is { } current && !_link.IsOpen(current.Id)) Close(current);
        if (_peer == null && _link.OpenPeer is { } open) Open(open);
        CheckOffline();
        var p = _presence();
        PollMoves(p);
        if (_peer is not { } peer || _faulted)
        {
            if (_canRecover != CanRecover || _partnerRemoved != PartnerRemoved) Refresh();
            return;
        }
        if (KeysGoToPeer()) p = p with { Idle = TimeSpan.MaxValue };
        if (_surveyEnabled && !_peerSurvey && _heardAt != null && Since(_heardAt) >= Retry && Since(_lastSend) >= Retry) Refresh();
        if (!p.CanReceive || p.Idle > Recent || Since(_lastPoll) > Recent) _activeSince = null;
        if (p.CanReceive && p.Idle <= Recent) _activeSince ??= Now;
        _lastPoll = Now;
        _wants = CanMove && Since(_activeSince) >= ActiveFor && _activeSince != null;
        if (!_writing && _outgoing is { } outgoing && (Since(outgoing.Started) >= OfferTimeout || !outgoing.Seed && !CanGive(outgoing.Move)))
            FailOffer();
        if (Since(_lastSend) >= Retry)
        {
            Report();
            if (NeedsChoice(peer) && _heard && _peerUninitialized) ContinueChoice(peer);
        }
        RequestTypedMove();
        PollSync(peer);
        if (IsAway && _home is { } missing && OwesSave(missing) && Since(_lastCopyRequest) >= Retry)
        {
            _lastCopyRequest = Now;
            if (_syncPeer) SendRecoverySave(peer, missing);
            else if (missing.CopyMissing && Since(_openedAt) >= Retry) Send(peer, Kind.CopyPlease, missing.Number, missing.Ticket);
        }
    }

    private void DiscardUnpairedSetup()
    {
        if (_stage is { Kind: Kind.Seed } stage && !_link.IsPaired(stage.Peer))
        {
            PetBundleStorage.ArchiveFollowStage(_root);
            _stage = null;
        }
        if (_choice?.Partner is { } partner && !_link.IsPaired(partner))
        {
            PetBundleStorage.ClearFollowChoice(_root);
            _choice = null;
        }
        Refresh();
    }

    internal void ResetDamaged()
    {
        if (!CanReset) return;
        Try(() =>
        {
            PetBundleStorage.ArchiveFollowMetadata(_root);
            _resetAwaitingPeer = _link.OpenPeer?.Id;
            _home = _choice = null;
            _stage = null;
            _repairOwner = null;
            _faulted = false;
            ErrorKey = null;
            Load();
            Refresh();
        });
    }

    private void FailOffer()
    {
        var failed = _outgoing;
        _outgoing = null;
        if (failed is { Seed: false } && _peer is { } peer)
            Send(peer, Kind.CancelMove, failed.Home.Number, failed.Home.Ticket);
        _lastFailure = Now;
        _failures = Math.Min(5, _failures + 1);
        Refresh();
        if (failed?.Move.Carried == true) CarryReturned?.Invoke();
        Report();
    }

    internal void Choose(bool keepHere)
    {
        if (!CanChoose || _peer is not { } peer) { AskAgain(); return; }
        Try(() =>
        {
            var choice = new PetHome(keepHere ? _link.Id : peer.Id, _home?.Number ?? 0)
            {
                Partner = peer.Id, Ticket = _home?.Ticket ?? Guid.Empty,
            };
            PetBundleStorage.WriteFollowChoice(_root, JsonSerializer.SerializeToUtf8Bytes(choice));
            _choice = choice;
            Refresh();
            ContinueChoice(peer);
        });
    }

    private void ContinueChoice(PetPeer peer)
    {
        if (!IsChooser(peer) || _outgoing != null) return;
        if (_merge != null) { StartMerge(peer); return; }
        if (_choice == null) return;
        if (_choice.IsOwnedBy(_link.Id)) Start(peer, seed: true);
        else Send(peer, Kind.Choose);
    }

    internal void Recover()
    {
        if (!CanRecover || _home is not { } home) return;
        Try(() =>
        {
            if (_peer is { } peer && !_link.IsOpen(peer.Id)) Close(peer);
            var next = home.TransferTo(_link.Id) with
            {
                Partner = home.Partner, PartnerName = PeerName, Ticket = Guid.NewGuid(), Recovered = true,
                InstalledCopyHash = home.InstalledCopyHash,
            };
            if (_stage is { Kind: Kind.Offer } stage && stage.Peer == home.Owner && stage.Number == next.Number)
                Replace(stage.Bundle, next, keep: false, arrive: true, completed: Finish);
            else
            {
                var file = _care.BundleFile;
                var local = _care.Snapshot();
                RunIo(() => { PetBundleStorage.WriteFollowCare(file, local); return next; }, recovered =>
                {
                    ApplySelection();
                    SetHome(recovered);
                    _care.Crossed(PetCrossing.Arrive);
                    Finish();
                });
            }
            void Finish()
            {
                if (_stage != null) ForgetStage();
                if (_link.OpenPeer is { } open) Open(open);
            }
        });
    }

    private void Start(PetPeer peer, bool seed, PetMove move = default)
    {
        if (_outgoing != null || _io || !SaveReady || !move.Explicit && !RetryOffer || _blockedDesign == DesignSelection()) return;
        Try(() =>
        {
            if (!seed && !move.Explicit && _presence().WaitForDizziness) return;
            var next = seed ? new PetHome(_link.Id, 1) : _home!.TransferTo(peer.Id);
            next = next with { Partner = peer.Id, PartnerName = peer.Name, Ticket = Guid.NewGuid() };
            if (!seed) Send(peer, Kind.MoveIntent, next.Number, next.Ticket, move.Encode());
            if (!seed && (move.NeedsReady || _presence().State == PetTravelState.Out))
            {
                _outgoing = new(next, seed, Now, Waiting: true, Move: move);
                if (!move.NeedsReady) Send(peer, Kind.Probe, next.Number, next.Ticket);
                if (move.Carried) CarryLeft?.Invoke();
                return;
            }
            PackOffer(peer, new(next, seed, Now, Move: move));
        }, failure: _ => FailOffer());
    }

    internal void DesignsChanged() { _blockedDesign = null; _syncDesignDirty = true; }
    private (string Selected, string? Active) DesignSelection() => (Selection(), _care.Household.Current);

    private void PackOffer(PetPeer peer, Transfer plan)
    {
        if (!plan.Seed)
        {
            // Settle an outing only after the receiver reserved this handoff.
            _outgoing = null;
            _care.PrepareDeparture();
        }
        Try(() =>
        {
            var file = _care.BundleFile;
            var selected = Selection();
            var snapshot = _care.BundleHousehold();
            var local = _care.Snapshot();
            var design = DesignSelection();
            var offer = _outgoing = plan with { Waiting = false };
            BeginWrite();
            Refresh();
            RunIo(() =>
            {
                var bundle = PetBundle.PackForFollow(file, snapshot, selected, out var partial, keepActiveDesign: true);
                PetBundleStorage.WriteFollowCare(file, local);
                return (bundle, partial);
            }, packed =>
            {
                EndWrite();
                if (!ReferenceEquals(_outgoing, offer) || !_link.IsOpen(peer.Id)) { Refresh(); return; }
                if (!local.AsSpan().SequenceEqual(_care.Snapshot()) || selected != Selection()
                    || !plan.Seed && !CanGive(plan.Move))
                {
                    FailOffer();
                    _care.Save();
                    return;
                }
                _outgoing = offer with { Partial = packed.partial, CopyBase = _syncPeer ? packed.bundle : null };
                if (packed.partial) ReportPartial();
                var kind = plan.Seed ? packed.partial ? Kind.SeedPartial : Kind.Seed : packed.partial ? Kind.OfferPartial : Kind.Offer;
                Send(peer, kind, offer.Home.Number, offer.Home.Ticket, packed.bundle);
            }, error =>
            {
                EndWrite();
                if (error is PetBundleException { Reason: PetBundleProblem.ActiveDesignUnavailable }) _blockedDesign = design;
                FailOffer();
            });
        }, failure: _ => FailOffer());
    }

    private void Receive(PetPeer peer, byte[] bytes)
    {
        if (_faulted || peer.Id != _peer?.Id || !_link.IsOpen(peer.Id)
            || bytes.Length < Header || bytes.Length > Header + PetBundle.MaxBytes + (bytes[0] == (byte)Kind.SyncRecovery ? 65 : 0)) return;
        var kind = (Kind)bytes[0];
        if (bytes[0] >= (byte)Kind.SyncHello && bytes[0] <= (byte)Kind.PetCommandDone)
        {
            try
            {
                ReceiveSync(peer, kind, BinaryPrimitives.ReadInt64LittleEndian(bytes.AsSpan(1)),
                    new Guid(bytes.AsSpan(9, 16)), bytes);
            }
            catch (Exception e) when (PetCare.KeptSaveError(e)) { }
            return;
        }
        if (kind == Kind.Habits)
        {
            if (bytes.Length == Header + 7 && new Guid(bytes.AsSpan(9, 16)) == Guid.Empty)
                Try(() => ReceiveHabits(peer, BinaryPrimitives.ReadInt64LittleEndian(bytes.AsSpan(1)), bytes.AsSpan(Header)));
            return;
        }
        if (kind is Kind.SurveyHello or Kind.SurveyRequest or Kind.SurveySave)
        {
            Try(() => ReceiveSurvey(peer, kind, BinaryPrimitives.ReadInt64LittleEndian(bytes.AsSpan(1)),
                new Guid(bytes.AsSpan(9, 16)), bytes));
            return;
        }
        var hasBundle = kind is Kind.Seed or Kind.SeedMerged or Kind.Offer or Kind.SeedPartial or Kind.OfferPartial
            or Kind.Copy or Kind.CopyPartial or Kind.Repair or Kind.RepairPartial;
        var hasPreview = kind == Kind.Hello && bytes.Length > Header;
        var hidden = kind is Kind.Want or Kind.WantQuick && bytes.Length == Header + 1 && bytes[Header] == HiddenThere;
        if (!hasPreview && !hidden && (hasBundle || kind == Kind.MoveIntent) != (bytes.Length > Header)) return;
        var number = BinaryPrimitives.ReadInt64LittleEndian(bytes.AsSpan(1));
        var ticket = new Guid(bytes.AsSpan(9, 16));
        if (kind is Kind.Hello or Kind.Choose ? number != 0 || ticket != Guid.Empty : number <= 0 || ticket == Guid.Empty) return;

        Try(() =>
        {
            switch (kind)
            {
                case Kind.Hello:
                    var preview = hasPreview ? PetChoicePreview.Read(bytes.AsSpan(Header)) : null;
                    if (hasPreview && preview == null) return;
                    HearHello(peer, preview);
                    break;
                case Kind.Choose:
                    if (NeedsChoice(peer) && !IsChooser(peer) && _heard && _peerUninitialized && _stage == null)
                        Start(peer, seed: true);
                    break;
                case Kind.Want:
                case Kind.WantQuick:
                case Kind.WantAsked:
                    if (Owns && _home is { } home && number == home.Number && ticket == home.Ticket)
                    {
                        // A pet that can be seen here does not leave by itself for a desktop that hides it.
                        if (hidden && _presence().Visible) break;
                        var started = RequestMove(kind == Kind.WantAsked ? PetMoveReason.Asked : PetMoveReason.Typed,
                            quick: kind == Kind.WantQuick, fromPeer: true);
                        if (!started && kind == Kind.WantAsked) Send(peer, Kind.CancelMove, number, ticket);
                    }
                    break;
                case Kind.MoveIntent:
                    if (PetMove.Read(bytes.AsSpan(Header)) is { } move) ReceiveIntent(peer, number, ticket, move);
                    break;
                case Kind.CancelMove:
                    CancelMove(peer, number, ticket);
                    break;
                case Kind.Gone:
                    _gone = ticket;
                    if (_arriving?.Ticket == ticket) Arrive();
                    break;
                case Kind.Seed:
                case Kind.SeedMerged:
                case Kind.Offer:
                case Kind.SeedPartial:
                case Kind.OfferPartial:
                    var partial = kind is Kind.SeedPartial or Kind.OfferPartial;
                    var canonical = kind is Kind.Seed or Kind.SeedPartial or Kind.SeedMerged ? Kind.Seed : Kind.Offer;
                    if (kind == Kind.SeedMerged && !_syncPeer
                        || !StageOffer(peer, canonical, number, ticket, bytes, partial, kind == Kind.SeedMerged))
                        Send(peer, Kind.Rejected, number, ticket);
                    break;
                case Kind.Probe:
                    if (CanStage(peer, Kind.Offer, number) && !_io && _stage?.Ticket != ticket)
                    {
                        _readyOffer = (number, ticket, Now);
                        Send(peer, Kind.Ready, number, ticket);
                    }
                    else Send(peer, Kind.Rejected, number, ticket);
                    break;
                case Kind.Ready:
                    if (_outgoing is { Waiting: true } reserved && reserved.Home.Number == number && reserved.Home.Ticket == ticket
                        && Since(reserved.Started) < OfferTimeout && SaveReady && CanGive(reserved.Move))
                        PackOffer(peer, reserved);
                    else if (_outgoing is { Waiting: true } pending && pending.Home.Ticket == ticket && pending.Home.Number == number)
                        FailOffer();
                    break;
                case Kind.Repair:
                case Kind.RepairPartial:
                    if (NeedsChoice(peer) && _repairOwner is { } known && known.Number == number && known.Ticket == ticket)
                        Replace(bytes[Header..], known, keep: true, arrive: false, completed: () =>
                        {
                            _repairOwner = _choice = null;
                            _resetAwaitingPeer = null;
                            _rechoose = false;
                            if (_stage != null) ForgetStage();
                            if (kind == Kind.RepairPartial) ReportPartial(); else Refresh();
                        });
                    break;
                case Kind.Rejected:
                    if (_outgoing is { } plan && plan.Home.Number == number && plan.Home.Ticket == ticket) FailOffer();
                    break;
                case Kind.Saved:
                    Commit(peer, number, ticket);
                    break;
                case Kind.Mine:
                case Kind.Yours:
                case Kind.Recovered:
                    Agree(peer, kind, number, ticket);
                    break;
                case Kind.CopyPlease:
                    if (!_syncPeer && !_io && Owns && _outgoing == null && _home is { Recovered: true } recovery
                        && number == recovery.Number && ticket == recovery.Ticket && Since(_lastCopy) >= Retry)
                    {
                        _lastCopy = Now;
                        var file = _care.BundleFile;
                        var snapshot = _care.BundleHousehold();
                        var selected = Selection();
                        RunIo(() => (PetBundle.PackForFollow(file, snapshot, selected, out var partial), partial), copy =>
                        {
                            if (_home != recovery || _peer != peer || !snapshot.AsSpan().SequenceEqual(_care.BundleHousehold())
                                || selected != Selection()) return;
                            if (copy.partial) ReportPartial();
                            Send(peer, copy.partial ? Kind.CopyPartial : Kind.Copy, number, ticket, copy.Item1);
                        });
                    }
                    break;
                case Kind.Copy:
                case Kind.CopyPartial:
                    if (!_syncPeer && !NeedsChoice(peer) && _home is { CopyMissing: true } missing && missing.IsOwnedBy(peer.Id)
                        && number == missing.Number && ticket == missing.Ticket)
                    {
                        var copy = bytes[Header..];
                        Replace(copy, missing with { CopyMissing = false }, keep: false, arrive: false,
                            completed: kind == Kind.CopyPartial ? ReportPartial : null);
                    }
                    break;
            }
        }, failure: _ => { if (kind is Kind.Seed or Kind.SeedMerged or Kind.Offer or Kind.SeedPartial or Kind.OfferPartial) Send(peer, Kind.Rejected, number, ticket); });
    }

    private void HearHello(PetPeer peer, PetChoicePreview? preview)
    {
        var first = !_heard || !_peerUninitialized;
        _heard = true;
        if (!NeedsChoice(peer) && _home is { } home)
        {
            if (home.IsOwnedBy(_link.Id))
            {
                if (!_io && _outgoing == null && Since(_lastCopy) >= Retry)
                {
                    _lastCopy = Now;
                    Report();
                    var file = _care.BundleFile;
                    var snapshot = _care.BundleHousehold();
                    var selected = Selection();
                    RunIo(() => (PetBundle.PackForFollow(file, snapshot, selected, out var partial), partial), copy =>
                    {
                        if (_home != home || _peer != peer || !snapshot.AsSpan().SequenceEqual(_care.BundleHousehold())
                            || selected != Selection()) return;
                        if (copy.partial) ReportPartial();
                        Send(peer, copy.partial ? Kind.RepairPartial : Kind.Repair, home.Number, home.Ticket, copy.Item1);
                    });
                }
                return;
            }
            // A mirror keeps its record until the fresh choice actually commits.
            _rechoose = true;
            Report();
        }
        if (preview != null) PeerChoicePreview = preview;
        _peerUninitialized = true;
        if (first)
        {
            // An older peer never offers the full choice; the wait for it starts with its first greeting, not with the connection.
            _heardAt = Now;
            _repairOwner = null;
            _resetAwaitingPeer = null;
            Refresh();
            ContinueChoice(peer);
        }
    }

    private void ReportPartial()
    {
        if (ErrorKey == "pets.follow.partial") return;
        ErrorKey = "pets.follow.partial";
        Refresh();
    }

    private bool CanStage(PetPeer peer, Kind kind, long number)
    {
        if (!SaveReady) return false;
        if (kind == Kind.Seed)
            return NeedsChoice(peer) && number == 1 && _peerUninitialized && _outgoing == null
                && (!IsChooser(peer) || _choice?.Owner == peer.Id);
        return _wants && CanMove && _presence().CanReceive && _presence().Idle <= Recent
            && ExpectedOffer(peer, number);
    }

    private bool ExpectedOffer(PetPeer peer, long number) => _home is { Number: < long.MaxValue } home
        && home.IsOwnedBy(peer.Id) && number == home.Number + 1;

    private bool StageOffer(PetPeer peer, Kind kind, long number, Guid ticket, byte[] bytes, bool partial, bool merged = false)
    {
        var incoming = kind == Kind.Offer && _incoming is { } intent && intent.Number == number && intent.Ticket == ticket ? intent : null;
        if (kind == Kind.Offer && _incoming != null && incoming == null) return false;
        var reserved = kind == Kind.Offer && _readyOffer is { } ready && ready.Number == number
            && ready.Ticket == ticket && Since(ready.Started) < OfferTimeout && SaveReady && ExpectedOffer(peer, number);
        if (incoming?.Move.NeedsReady == true && !reserved) return false;
        if (_io || !reserved && !CanStage(peer, kind, number)) return false;
        if (!reserved && Since(_lastStage) < TimeSpan.FromSeconds(2)) return false;
        _lastStage = Now;
        if (_stage is { } existing && existing.Ticket == ticket && existing.Number == number && existing.Kind == kind)
        {
            AcknowledgeStage(peer, existing, incoming);
            return true;
        }
        if (_carryStage?.Stage.Ticket == ticket) return true;
        RunIo(() =>
        {
            var bundle = bytes[Header..];
            var (files, selected) = PetBundle.Decode(bundle);
            var (_, design) = Validate(files, selected);
            if (incoming?.Move.Carried != true) WriteStage(peer, bytes, incoming?.Move);
            return new Stage(peer.Id, kind, number, ticket, bundle, partial, design, incoming?.Move, Merged: merged);
        }, saved =>
        {
            if (incoming?.Move.Carried == true)
            {
                if (_peer != peer || !ReferenceEquals(_incoming, incoming)) return;
                _carryStage = new(saved, bytes);
                if (_carryPoint is { } at) CarryPicture?.Invoke(at, saved.Design);
                SaveCarryDrop(peer, incoming);
                return;
            }
            // Only a durable, complete staging file earns an acknowledgement.
            _stage = saved;
            if (kind == Kind.Seed) Refresh();
            if (_peer != peer || !_link.IsOpen(peer.Id)) return;
            if (kind == Kind.Offer && !reserved && (!_wants || !_presence().CanReceive || _presence().Idle > Recent))
                Send(peer, Kind.Rejected, number, ticket);
            else AcknowledgeStage(peer, saved, incoming);
        }, _ => Send(peer, Kind.Rejected, number, ticket));
        return true;
    }

    private void WriteStage(PetPeer peer, byte[] bytes, PetMove? move = null, Point? drop = null)
    {
        using var stage = new MemoryStream(bytes.Length + 132);
        using var writer = new BinaryWriter(stage, Encoding.UTF8, leaveOpen: true);
        writer.Write(peer.Id);
        if (move is { } crossing)
        {
            writer.Write(StageWithMove);
            writer.Write(bytes.AsSpan(0, Header));
            writer.Write(crossing.Encode());
            if (drop is { } at) { writer.Write(at.X); writer.Write(at.Y); }
            writer.Write(bytes.AsSpan(Header));
        }
        else writer.Write(bytes);
        PetBundleStorage.WriteFollowStage(_root, stage.ToArray());
    }

    private static (PetHousehold, PetDesign?) Validate(Dictionary<string, byte[]?> files, string selected)
    {
        var (household, active) = PetBundle.Validate(files, selected);
        if (household.Current != null && active == null) throw PetBundle.Invalid();
        if (!PetLibrary.IsBuiltInId(selected) && !files.Any(f => f.Key.StartsWith("pets\\", StringComparison.OrdinalIgnoreCase)
            && f.Key.Count(c => c == '\\') == 1 && PetBundle.ReadDesign(f.Value!).Id == selected)) throw PetBundle.Invalid();
        return (household, active);
    }

    private static Stage ReadStage(byte[] bytes)
    {
        using var reader = new BinaryReader(new MemoryStream(bytes), new UTF8Encoding(false, true));
        var peer = reader.ReadString();
        _ = new PetHome(peer);
        var first = reader.ReadByte();
        var kind = (Kind)(first == StageWithMove ? reader.ReadByte() : first);
        var merged = kind == Kind.SeedMerged;
        if (merged) kind = Kind.Seed;
        var partial = kind is Kind.SeedPartial or Kind.OfferPartial;
        if (partial) kind = kind == Kind.SeedPartial ? Kind.Seed : Kind.Offer;
        var number = reader.ReadInt64();
        var ticket = new Guid(reader.ReadBytes(16));
        var move = first == StageWithMove ? PetMove.Read(reader.ReadBytes(3)) ?? throw PetBundle.Invalid() : (PetMove?)null;
        var drop = move?.Carried == true ? new Point(reader.ReadDouble(), reader.ReadDouble()) : (Point?)null;
        var size = bytes.Length - (int)reader.BaseStream.Position;
        if (kind is not (Kind.Seed or Kind.Offer) || number <= 0 || ticket == Guid.Empty || size is <= 0 or > PetBundle.MaxBytes)
            throw PetBundle.Invalid();
        if (drop is { } at && !BoundedPoint(at)) throw PetBundle.Invalid();
        return new(peer, kind, number, ticket, reader.ReadBytes(size), partial, Move: move, Drop: drop, Merged: merged);
    }

    private void Commit(PetPeer peer, long number, Guid ticket)
    {
        if (_outgoing is not { Waiting: false } plan || plan.Home.Number != number || plan.Home.Ticket != ticket
            || Since(plan.Started) >= OfferTimeout) return;
        if (!plan.Seed && (!SaveReady || !CanGive(plan.Move)))
        {
            FailOffer();
            return;
        }

        if (_merge is { } merge && ticket == merge.Ticket)
        {
            CommitMerge(merge, plan.Home);
            return;
        }

        // A lost commit leaves an inactive receiver. The durable owner record is replayed on reconnect.
        plan.Home.Save(_root);
        _home = plan.Home;
        if (plan.CopyBase is { } baseBundle) RememberHandoffBase(peer.Id, baseBundle);
        if (plan.Seed) { _choice = null; _rechoose = false; _repairOwner = null; }
        MarkMove(plan.Seed ? null : plan.Move);
        _outgoing = null;
        _failures = 0;
        _lastFailure = null;
        ErrorKey = plan.Partial ? "pets.follow.partial" : null;
        if (!plan.Seed && !plan.Move.Carried)
        {
            _care.Crossed(PetCrossing.Depart, plan.Move.Side, plan.Move);
            _leaving = (peer, number, ticket);
        }
        Refresh();
        Report();
        if (!_care.IsDeparting) TellGone();
    }

    private void Agree(PetPeer peer, Kind kind, long number, Guid ticket)
    {
        if (_io) return;
        var setup = NeedsChoice(peer);
        if (setup && (kind != Kind.Mine || _stage is not { Kind: Kind.Seed } seed
            || seed.Peer != peer.Id || seed.Number != number || seed.Ticket != ticket))
        {
            if (kind is Kind.Mine or Kind.Recovered && _repairOwner?.Ticket != ticket
                && (_home == null || _choice?.Owner == peer.Id || !_peerUninitialized))
            {
                _repairOwner = new(peer.Id, number) { Partner = peer.Id, PartnerName = peer.Name, Ticket = ticket, Recovered = kind == Kind.Recovered };
                Refresh();
            }
            return;
        }
        _heard = true;
        _acceptHabits = true;
        if (_home is { } agreed && agreed.Number == number && agreed.Ticket == ticket
            && (agreed.IsOwnedBy(_link.Id) ? kind == Kind.Yours : kind is Kind.Mine or Kind.Recovered)
            && _syncAgreed != ticket)
        {
            _syncAgreed = ticket;
            Refresh();
        }
        if (_peerUninitialized) { _peerUninitialized = false; Refresh(); }
        if (_stage is { } stage && stage.Number == number && stage.Ticket == ticket && stage.Peer == peer.Id
            && (stage.Kind == Kind.Seed ? setup && kind == Kind.Mine
                : kind == Kind.Yours && _home is { Number: < long.MaxValue } previous && previous.IsOwnedBy(peer.Id)
                    && number == previous.Number + 1))
        {
            var next = new PetHome(stage.Kind == Kind.Seed ? peer.Id : _link.Id, number)
            {
                Partner = peer.Id, PartnerName = peer.Name, Ticket = ticket,
            };
            var incoming = _incoming?.Ticket == ticket ? _incoming : null;
            Replace(stage.Bundle, next, keep: stage.Kind == Kind.Seed,
                arrive: stage.Kind == Kind.Offer && stage.Move?.Carried != true && _liveStageTicket == ticket,
                crossing: stage.Move, completed: () =>
            {
                if (stage.Kind == Kind.Seed) { _choice = null; _rechoose = false; _repairOwner = null; _resetAwaitingPeer = null; }
                ForgetStage();
                if (_syncPeer) RememberHandoffBase(stage.Peer, stage.Bundle);
                if (stage.Merged) SyncNoticeKey = "pets.follow.merged";
                CompleteIncoming(incoming, stage.Drop);
                if (stage.Kind == Kind.Seed) Report();
                if (stage.Partial) ReportPartial(); else Refresh();
            });
        }
        else if (kind == Kind.Recovered && _home is { } home && RecoveryFollows(home, peer, number, ticket))
        {
            var next = new PetHome(peer.Id, number)
            {
                Partner = peer.Id, PartnerName = peer.Name, Ticket = ticket, Recovered = true, CopyMissing = true,
                InstalledCopyHash = home.InstalledCopyHash,
            };
            if (number != home.Number && !next.Supersedes(home)) return;
            if (!SaveReady || Since(_lastInstall) < Retry) return;
            _lastInstall = Now;
            var local = _care.Snapshot();
            var selected = Selection();
            var file = _care.BundleFile;
            BeginWrite();
            Refresh();
            RunIo(() =>
            {
                PetBundleStorage.KeepFollowConflict(file, local, selected, next);
                return next;
            }, recovered =>
            {
                EndWrite();
                if (_home != home || !local.AsSpan().SequenceEqual(_care.Snapshot()) || selected != Selection())
                {
                    Refresh();
                    return;
                }
                _care.InvalidateKeptPets();
                _outgoing = null;
                _lastInstall = null;
                SetHome(recovered);
                if (_stage != null) ForgetStage();
            }, _ => { EndWrite(); Refresh(); });
        }
        else if (kind is Kind.Mine or Kind.Recovered && _stage is { Kind: Kind.Offer } && _home is { } current
            && current.IsOwnedBy(peer.Id) && number == current.Number && ticket == current.Ticket) ForgetStage();
    }

    private bool RecoveryFollows(PetHome home, PetPeer peer, long number, Guid ticket)
    {
        if (home.Number == long.MaxValue) return false;
        if (home.IsOwnedBy(_link.Id)) return number == home.Number + 1;
        if (!home.IsOwnedBy(peer.Id)) return false;
        if (number == home.Number) return ticket != home.Ticket && !home.Recovered;
        // The sender may have committed the staged transfer and taken the pet back while we were offline.
        return number - home.Number == 2 && _stage is { Kind: Kind.Offer } stage
            && stage.Peer == peer.Id && stage.Number == home.Number + 1;
    }

    private void Replace(byte[] bytes, PetHome next, bool keep, bool arrive, Action? completed = null, PetMove? crossing = null, Action? beforeWrite = null)
    {
        if (!SaveReady || _io || Since(_lastInstall) < Retry) return;
        _lastInstall = Now;
        var local = _care.Snapshot();
        var prior = Selection();
        var file = _care.BundleFile;
        BeginWrite();
        Refresh();
        RunIo(() =>
        {
            var (files, selected) = PetBundle.Decode(bytes);
            var (household, active) = Validate(files, selected);
            var dizzy = crossing is { } move && household.Pets.TryGetValue(household.Current ?? selected, out var record)
                && PetCrossingDiary.Arrive(record, active ?? PetLibrary.FindBuiltIn(selected), move, next.PartnerName, _clock.GetUtcNow().UtcDateTime);
            files[PetBundle.Care] = JsonSerializer.SerializeToUtf8Bytes(household, PetCare.BundleJson);
            beforeWrite?.Invoke();
            PetBundleStorage.Replace(file, files, local, selected, prior, null, next, keep);
            return (household, active, selected, dizzy);
        }, saved =>
        {
            EndWrite();
            _lastInstall = null;
            _home = next;
            MarkMove(crossing);
            ErrorKey = null;
            if (keep) _care.InvalidateKeptPets();
            _care.PublishBundle(saved.household, saved.active);
            _select(saved.selected);
            _care.ReceivedCrossing(saved.dizzy);
            if (arrive && (crossing == null || _peer != null))
            {
                _arriving = (next.Ticket, Now, crossing);
                _care.ArrivalAwaited = true;
                if (_gone == next.Ticket || _peer == null) Arrive();
            }
            Refresh();
            completed?.Invoke();
        }, _ =>
        {
            EndWrite();
            _care.FollowWriteFailed();
            Refresh();
        });
    }

    private void BeginWrite() { _writing = true; _care.FollowWrite(true); }
    private void EndWrite() { _writing = false; _care.FollowWrite(false); }

    private void RunIo<T>(Func<T> work, Action<T> success, Action<Exception>? failure = null)
    {
        _io = true;
        void Complete(T value) { _io = false; Try(() => success(value), failure); ContinueWaitingMove(); }
        void Failed(Exception error) { _io = false; Try(() => throw error, failure); ContinueWaitingMove(); }
        if (_post == null)
        {
            T value;
            try { value = work(); }
            catch (Exception e) { Failed(e); return; }
            Complete(value);
            return;
        }
        _ = Task.Run(() =>
        {
            T value;
            try { value = work(); }
            catch (Exception e) { _post(() => Failed(e)); return; }
            _post(() => Complete(value));
        });
    }

    private void ForgetStage()
    {
        PetBundleStorage.ClearFollowStage(_root);
        _stage = null;
    }

    private void SetHome(PetHome home)
    {
        home.Save(_root);
        _home = home;
        MarkMove(null);
        CheckOffline();
        ErrorKey = null;
        Refresh();
        Report();
    }

    private void ApplySelection()
    {
        if (_care.PendingKeyWidgetPet is { } selected) _select(selected);
    }

    private void Report()
    {
        if (_peer is not { } peer || _outgoing != null) return;
        _lastSend = Now;
        ProbeSync(peer);
        if (NeedsChoice(peer) || _home is not { } home)
        {
            if (!_previewSampled)
            {
                _helloPreview = LocalChoicePreview?.Encode();
                _previewSampled = true;
            }
            if (_helloPreview != null) Send(peer, Kind.Hello, bundle: _helloPreview);
            // Older peers only understand an empty hello.
            Send(peer, Kind.Hello);
            // After the greeting, because a peer with a shared pet learns only from it that a choice is due.
            ReportSurvey(peer);
        }
        else
        {
            Send(peer, home.IsOwnedBy(_link.Id) ? home.Recovered ? Kind.Recovered : Kind.Mine : Kind.Yours, home.Number, home.Ticket);
            HabitsChanged();
        }
    }

    private void Send(PetPeer peer, Kind kind, long number = 0, Guid ticket = default, byte[]? bundle = null)
    {
        if (!_link.IsOpen(peer.Id)) return;
        var bytes = new byte[Header + (bundle?.Length ?? 0)];
        bytes[0] = (byte)kind;
        BinaryPrimitives.WriteInt64LittleEndian(bytes.AsSpan(1), number);
        ticket.TryWriteBytes(bytes.AsSpan(9, 16));
        bundle?.CopyTo(bytes, Header);
        _link.Send(peer, bytes);
    }

    private void Try(Action action, Action<Exception>? failure = null)
    {
        try { action(); }
        catch (Exception e) when (e is IOException or UnauthorizedAccessException or InvalidDataException or JsonException or ArgumentException or FormatException or OverflowException)
        {
            var key = (e as PetBundleException)?.MessageKey ?? "pets.follow.failed";
            if (ErrorKey != key) { ErrorKey = key; Refresh(); }
            failure?.Invoke(e);
        }
    }
}
