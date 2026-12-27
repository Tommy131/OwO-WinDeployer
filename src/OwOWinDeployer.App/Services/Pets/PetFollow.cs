using System.Buffers.Binary;
using System.IO;
using System.Text;
using System.Text.Json;

namespace OwOWinDeployer.App.Services.Pets;

internal sealed record PetPeer(string Id, string Name);
internal readonly record struct PetPresence(bool Ready, TimeSpan Idle);
internal enum PetCrossing { Depart, Arrive }

internal interface IPetLink
{
    string Id { get; }
    string? NameOf(string id);
    bool Online(string id);
    bool IsOpen(string id);
    event Action<PetPeer>? Opened;
    event Action<PetPeer>? Closed;
    event Action<PetPeer, byte[]>? Received;
    void Send(PetPeer peer, byte[] bytes);
}

// Inputs, timers and PetCare all run on the same thread.
public sealed partial class PetFollow
{
    internal enum Kind : byte { Hello = 1, Choose, Want, Seed, Offer, Saved, Mine, Yours, Recovered, CopyPlease, Copy }
    private const int Header = 25;
    private static readonly TimeSpan ActiveFor = TimeSpan.FromSeconds(12), Recent = TimeSpan.FromSeconds(4),
        Cooldown = TimeSpan.FromSeconds(60), OfferTimeout = TimeSpan.FromSeconds(45), Retry = TimeSpan.FromSeconds(4);

    private sealed record Transfer(PetHome Home, bool Seed, long Started);
    private sealed record Stage(string Peer, Kind Kind, long Number, Guid Ticket, byte[] Bundle);

    private readonly IPetLink _link;
    private readonly PetCare _care;
    private readonly Func<string> _selected;
    private readonly Action<string> _select;
    private readonly Func<PetPresence> _presence;
    private readonly TimeProvider _clock;
    private readonly string _root;
    private PetPeer? _peer, _waitingPeer;
    private PetHome? _home;
    private Transfer? _outgoing;
    private Stage? _stage;
    private bool _faulted, _loaded, _heard, _peerUninitialized, _wants;
    private PetHome? _choice;
    private long? _activeSince, _lastMove, _lastSend, _lastWant, _lastStage, _lastCopy;
    private long? _lastPoll;
    internal string? ErrorKey { get; private set; }

    internal PetFollow(IPetLink link, PetCare care, Func<string> selected, Action<string> select,
        Func<PetPresence> presence, TimeProvider? clock = null)
    {
        (_link, _care, _selected, _select, _presence, _clock) = (link, care, selected, select, presence, clock ?? TimeProvider.System);
        _root = Path.GetDirectoryName(care.BundleFile)!;
        _care.Following = this;
        Load();
        _link.Opened += Open;
        _link.Closed += Close;
        _link.Received += Receive;
        Refresh();
    }

    private void Load()
    {
        if (_care.BundleRecoveryPending) return;
        Try(() =>
        {
            _home = PetHome.Load(_root);
            if (_home == null && PetBundleStorage.ReadFollowChoice(_root) is { } choice)
                _choice = JsonSerializer.Deserialize<PetHome>(choice, PetCare.BundleJson) ?? throw PetBundle.Invalid();
            if (PetBundleStorage.ReadFollowStage(_root) is { } bytes)
            {
                _stage = ReadStage(bytes);
                if (_home is { } home && home.Number >= _stage.Number) ForgetStage();
            }
            if (_home != null) _lastMove = Now;
            ApplySelection();
            _loaded = true;
        }, failClosed: true);
    }

    internal bool Owns => _loaded && !_faulted && (_home?.IsOwnedBy(_link.Id) ?? (_peer == null && _stage?.Kind != Kind.Seed));
    internal bool CanChoose => !_faulted && _home == null && _peer is { } peer && _heard && _peerUninitialized
        && IsChooser(peer) && _choice == null && _outgoing == null && _stage == null;
    internal bool ChoiceOnPeer => _home == null && _peer is { } peer && _heard && _peerUninitialized
        && !IsChooser(peer) && _outgoing == null && _stage == null;
    internal string? PeerName => _peer?.Name ?? (_home?.Partner is { } partner ? _link.NameOf(partner) : null);
    internal bool IsAway => _home != null && !_home.IsOwnedBy(_link.Id);
    internal bool CanRecover => !_faulted && !_care.IsWaiting && IsAway
        && _home is { Partner: { } partner, Number: < long.MaxValue, CopyMissing: false }
        && _peer == null && !_link.Online(partner);
    internal bool Busy => !_loaded || _faulted || _outgoing != null || _home == null && (_peer != null || _stage?.Kind == Kind.Seed);
    private bool _canRecover;

    private long Now => _clock.GetTimestamp();
    private TimeSpan Since(long? time) => time is { } stamp ? _clock.GetElapsedTime(stamp) : TimeSpan.MaxValue;
    private bool IsChooser(PetPeer peer) => StringComparer.Ordinal.Compare(_link.Id, peer.Id) < 0;
    private void Refresh()
    {
        _canRecover = CanRecover;
        _care.FollowChanged(Owns && _outgoing == null);
    }
    private string Selection() => _care.PendingKeyWidgetPet ?? _selected();
    private bool CanMove => !_faulted && !_care.IsWaiting && _presence().Ready && Since(_lastMove) >= Cooldown;

    private void Open(PetPeer peer)
    {
        if (!_loaded && !_faulted) { _waitingPeer = peer; return; }
        if (_faulted || peer.Id == _link.Id || _peer != null
            || (_home?.Partner ?? _choice?.Partner) is { } partner && partner != peer.Id
            || _stage is { } stage && stage.Peer != peer.Id) return;
        _peer = peer;
        _heard = _peerUninitialized = false;
        _lastSend = _lastWant = _lastPoll = _activeSince = _lastStage = _lastCopy = null;
        _wants = false;
        Refresh();
        Report();
    }

    private void Close(PetPeer peer)
    {
        if (_waitingPeer?.Id == peer.Id) _waitingPeer = null;
        if (_peer?.Id != peer.Id) return;
        _peer = null;
        _outgoing = null;
        _wants = false;
        // A staged initial save keeps this device on hold until the first decision is settled.
        Refresh();
    }

    internal void Poll()
    {
        if (!_loaded && !_faulted && !_care.BundleRecoveryPending)
        {
            Load();
            if (_waitingPeer is { } waiting && _link.IsOpen(waiting.Id)) Open(waiting);
            _waitingPeer = null;
            Refresh();
        }
        if (_peer is not { } peer || _faulted)
        {
            if (_canRecover != CanRecover) Refresh();
            return;
        }
        var p = _presence();
        if (!p.Ready || p.Idle > Recent || Since(_lastPoll) > Recent) _activeSince = null;
        if (p.Ready && p.Idle <= Recent) _activeSince ??= Now;
        _lastPoll = Now;
        _wants = CanMove && Since(_activeSince) >= ActiveFor && _activeSince != null;
        if (_outgoing is { } outgoing && Since(outgoing.Started) >= OfferTimeout)
        {
            _outgoing = null;
            Refresh();
        }
        if (Since(_lastSend) >= Retry)
        {
            Report();
            if (_home == null && _heard && _peerUninitialized) ContinueChoice(peer);
        }
        if (IsAway && _wants && _home is { Number: < long.MaxValue, CopyMissing: false } home && Since(_lastWant) >= Retry)
        {
            _lastWant = Now;
            Send(peer, Kind.Want, home.Number, home.Ticket);
        }
        if (_home is { CopyMissing: true } missing && Since(_lastWant) >= Retry)
        {
            _lastWant = Now;
            Send(peer, Kind.CopyPlease, missing.Number, missing.Ticket);
        }
    }

    internal void Choose(bool keepHere)
    {
        if (!CanChoose || _peer is not { } peer) return;
        Try(() =>
        {
            var choice = new PetHome(keepHere ? _link.Id : peer.Id) { Partner = peer.Id };
            PetBundleStorage.WriteFollowChoice(_root, JsonSerializer.SerializeToUtf8Bytes(choice));
            _choice = choice;
            Refresh();
            ContinueChoice(peer);
        });
    }

    private void ContinueChoice(PetPeer peer)
    {
        if (!IsChooser(peer) || _choice == null || _outgoing != null) return;
        if (_choice.IsOwnedBy(_link.Id)) Start(peer, seed: true);
        else Send(peer, Kind.Choose);
    }

    internal void Recover()
    {
        if (!CanRecover || _home is not { } home) return;
        Try(() =>
        {
            var next = home.TransferTo(_link.Id) with { Partner = home.Partner, Ticket = Guid.NewGuid(), Recovered = true };
            if (_stage is { Kind: Kind.Offer } stage && stage.Peer == home.Owner && stage.Number == next.Number)
                Replace(stage.Bundle, next, keep: false, arrive: true);
            else
            {
                _care.SaveForFollow(Selection());
                ApplySelection();
                SetHome(next);
                _care.Crossed(PetCrossing.Arrive);
            }
            if (_stage != null) ForgetStage();
        });
    }

    private void Start(PetPeer peer, bool seed)
    {
        if (_outgoing != null || _care.IsWaiting) return;
        Try(() =>
        {
            var next = seed ? new PetHome(_link.Id, 1) : _home!.TransferTo(peer.Id);
            next = next with { Partner = peer.Id, Ticket = Guid.NewGuid() };
            var bundle = _care.SaveForFollow(Selection());
            _outgoing = new(next, seed, Now);
            Refresh();
            Send(peer, seed ? Kind.Seed : Kind.Offer, next.Number, next.Ticket, bundle);
        });
    }

    private void Receive(PetPeer peer, byte[] bytes)
    {
        if (_faulted || peer.Id != _peer?.Id || !_link.IsOpen(peer.Id)
            || bytes.Length < Header || bytes.Length > Header + PetBundle.MaxBytes) return;
        var kind = (Kind)bytes[0];
        var hasBundle = kind is Kind.Seed or Kind.Offer or Kind.Copy;
        if (hasBundle != (bytes.Length > Header)) return;
        var number = BinaryPrimitives.ReadInt64LittleEndian(bytes.AsSpan(1));
        var ticket = new Guid(bytes.AsSpan(9, 16));
        if (kind is Kind.Hello or Kind.Choose ? number != 0 || ticket != Guid.Empty : number <= 0 || ticket == Guid.Empty) return;

        Try(() =>
        {
            switch (kind)
            {
                case Kind.Hello:
                    var first = !_heard;
                    _heard = _peerUninitialized = true;
                    if (first) Refresh();
                    if (_home != null && Since(_lastSend) >= Retry) Report();
                    else if (first) ContinueChoice(peer);
                    break;
                case Kind.Choose:
                    if (_home == null && !IsChooser(peer) && _heard && _peerUninitialized && _stage == null)
                        Start(peer, seed: true);
                    break;
                case Kind.Want:
                    if (Owns && CanMove && _presence().Idle >= ActiveFor && _home is { Number: < long.MaxValue } home
                        && number == home.Number && ticket == home.Ticket) Start(peer, seed: false);
                    break;
                case Kind.Seed:
                case Kind.Offer:
                    StageOffer(peer, kind, number, ticket, bytes);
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
                    if (Owns && _outgoing == null && _home is { Recovered: true } recovery
                        && number == recovery.Number && ticket == recovery.Ticket && Since(_lastCopy) >= Retry)
                    {
                        _lastCopy = Now;
                        var bundle = PetBundle.Pack(_care, Selection(), out var skipped);
                        if (skipped.Count == 0) Send(peer, Kind.Copy, number, ticket, bundle);
                    }
                    break;
                case Kind.Copy:
                    if (_home is { CopyMissing: true } missing && missing.IsOwnedBy(peer.Id)
                        && number == missing.Number && ticket == missing.Ticket)
                    {
                        var copy = bytes[Header..];
                        Validate(copy);
                        Replace(copy, missing with { CopyMissing = false }, keep: false, arrive: false);
                    }
                    break;
            }
        });
    }

    private void StageOffer(PetPeer peer, Kind kind, long number, Guid ticket, byte[] bytes)
    {
        if (_care.IsWaiting) return;
        if (kind == Kind.Seed)
        {
            if (_home != null || number != 1 || !_peerUninitialized || _outgoing != null
                || IsChooser(peer) && _choice?.Owner != peer.Id) return;
        }
        else if (!_wants || !CanMove || _presence().Idle > Recent || _home is not { Number: < long.MaxValue, CopyMissing: false } home || !home.IsOwnedBy(peer.Id)
            || number != home.Number + 1) return;
        if (Since(_lastStage) < TimeSpan.FromSeconds(2)) return;
        _lastStage = Now;
        if (_stage is { } existing && existing.Ticket == ticket && existing.Number == number && existing.Kind == kind)
        {
            Send(peer, Kind.Saved, number, ticket);
            return;
        }
        var bundle = bytes[Header..];
        Validate(bundle);

        // Only a durable, complete staging file earns an acknowledgement.
        using var stage = new MemoryStream(bytes.Length + 132);
        using var writer = new BinaryWriter(stage, Encoding.UTF8, leaveOpen: true);
        writer.Write(peer.Id);
        writer.Write(bytes);
        PetBundleStorage.WriteFollowStage(_root, stage.ToArray());
        _stage = new(peer.Id, kind, number, ticket, bundle);
        Send(peer, Kind.Saved, number, ticket);
    }

    private static void Validate(byte[] bundle)
    {
        var (files, selected) = PetBundle.Decode(bundle);
        var (household, active) = PetBundle.Validate(files, selected);
        if (household.Current != null && active == null) throw PetBundle.Invalid();
        if (!PetLibrary.IsBuiltInId(selected) && !files.Any(f => f.Key.StartsWith("pets\\", StringComparison.OrdinalIgnoreCase)
            && f.Key.Count(c => c == '\\') == 1 && PetBundle.ReadDesign(f.Value!).Id == selected)) throw PetBundle.Invalid();
    }

    private static Stage ReadStage(byte[] bytes)
    {
        using var reader = new BinaryReader(new MemoryStream(bytes), new UTF8Encoding(false, true));
        var peer = reader.ReadString();
        _ = new PetHome(peer);
        var kind = (Kind)reader.ReadByte();
        var number = reader.ReadInt64();
        var ticket = new Guid(reader.ReadBytes(16));
        var size = bytes.Length - (int)reader.BaseStream.Position;
        if (kind is not (Kind.Seed or Kind.Offer) || number <= 0 || ticket == Guid.Empty || size is <= 0 or > PetBundle.MaxBytes)
            throw PetBundle.Invalid();
        return new(peer, kind, number, ticket, reader.ReadBytes(size));
    }

    private void Commit(PetPeer peer, long number, Guid ticket)
    {
        if (_outgoing is not { } plan || plan.Home.Number != number || plan.Home.Ticket != ticket
            || Since(plan.Started) >= OfferTimeout) return;
        if (!plan.Seed && (!CanMove || _presence().Idle < ActiveFor))
        {
            _outgoing = null;
            Refresh();
            Report();
            return;
        }

        // A lost commit leaves an inactive receiver. The durable owner record is replayed on reconnect.
        plan.Home.Save(_root);
        _home = plan.Home;
        _lastMove = Now;
        _outgoing = null;
        ErrorKey = null;
        if (!plan.Seed) _care.Crossed(PetCrossing.Depart);
        Refresh();
        Report();
    }

    private void Agree(PetPeer peer, Kind kind, long number, Guid ticket)
    {
        _heard = true;
        if (_peerUninitialized) { _peerUninitialized = false; Refresh(); }
        if (_stage is { } stage && stage.Number == number && stage.Ticket == ticket && stage.Peer == peer.Id
            && (stage.Kind == Kind.Seed ? _home == null && kind == Kind.Mine
                : kind == Kind.Yours && _home is { Number: < long.MaxValue } previous && previous.IsOwnedBy(peer.Id)
                    && number == previous.Number + 1))
        {
            var next = new PetHome(stage.Kind == Kind.Seed ? peer.Id : _link.Id, number) { Partner = peer.Id, Ticket = ticket };
            Replace(stage.Bundle, next, keep: stage.Kind == Kind.Seed, arrive: stage.Kind == Kind.Offer);
            ForgetStage();
        }
        else if (kind == Kind.Recovered && _home is { } home && RecoveryFollows(home, peer, number, ticket))
        {
            var next = new PetHome(peer.Id, number) { Partner = peer.Id, Ticket = ticket, Recovered = true, CopyMissing = true };
            if (number != home.Number && !next.Supersedes(home)) return;
            _care.KeepFollowConflict(Selection(), next);
            _outgoing = null;
            SetHome(next);
            if (_stage != null) ForgetStage();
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

    private void Replace(byte[] bytes, PetHome next, bool keep, bool arrive)
    {
        var selected = _care.ReplaceBundle(bytes, Selection(), home: next, keepBackup: keep);
        _home = next;
        _lastMove = Now;
        ErrorKey = null;
        _select(selected);
        if (arrive) _care.Crossed(PetCrossing.Arrive);
        Refresh();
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
        _lastMove = Now;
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
        if (_home is not { } home) Send(peer, Kind.Hello);
        else Send(peer, home.IsOwnedBy(_link.Id) ? home.Recovered ? Kind.Recovered : Kind.Mine : Kind.Yours, home.Number, home.Ticket);
    }

    private void Send(PetPeer peer, Kind kind, long number = 0, Guid ticket = default, byte[]? bundle = null)
    {
        var bytes = new byte[Header + (bundle?.Length ?? 0)];
        bytes[0] = (byte)kind;
        BinaryPrimitives.WriteInt64LittleEndian(bytes.AsSpan(1), number);
        ticket.TryWriteBytes(bytes.AsSpan(9, 16));
        bundle?.CopyTo(bytes, Header);
        _link.Send(peer, bytes);
    }

    private void Try(Action action, bool failClosed = false)
    {
        try { action(); }
        catch (Exception e) when (e is IOException or UnauthorizedAccessException or InvalidDataException or JsonException or ArgumentException or FormatException or OverflowException)
        {
            _faulted |= failClosed;
            var key = (e as PetBundleException)?.MessageKey ?? "pets.follow.failed";
            if (ErrorKey != key) { ErrorKey = key; Refresh(); }
        }
    }
}
