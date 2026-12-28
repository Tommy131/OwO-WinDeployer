using System.Buffers.Binary;
using System.IO;
using System.Security.Cryptography;
using System.Text.Json;

namespace OwOWinDeployer.App.Services.Pets;

public sealed partial class PetFollow
{
    private sealed record Sending(long Revision, PetSync.Part[] Parts, Dictionary<string, byte[]?> Files,
        byte[] Fingerprint, long Sent, long? PartsSent = null, bool Large = false);
    private sealed record Receiving(Guid Ticket, long Revision, PetSync.Part[] Parts, Dictionary<string, byte[]?> Cached, int[] Missing);
    private Sending? _syncSend;
    private Receiving? _syncReceive;
    private bool _syncPeer, _syncBackedUp;
    private Guid _syncHome, _syncAgreed;
    private long? _syncFirst, _syncLast, _syncScanned;
    private byte[]? _syncState, _syncUrgent, _syncConfirmed;
    private (DateTime Written, long Length)? _syncMoodFile;
    private int _syncHelloAttempts;

    private bool SyncReady(PetPeer peer) => _syncPeer && _peer == peer && _link.IsOpen(peer.Id)
        && _home is { } home && (!Owns || !home.Recovered || home.MergeApplied)
        && home.Partner == peer.Id && _syncAgreed == home.Ticket
        && !NeedsChoice(peer) && SaveReady && !_io && _outgoing == null && _stage == null
        && _incoming == null && _readyOffer == null && _merge == null;

    private void ResetSync()
    {
        _syncPeer = _syncBackedUp = false;
        _syncHelloAttempts = 0;
        _syncAgreed = _syncHome = Guid.Empty;
        _syncSend = null;
        _syncReceive = null;
        ResetSyncSample();
        ResetPetCommands();
    }

    private void ProbeSync(PetPeer peer)
    {
        if (_syncPeer || _syncHelloAttempts >= 4) return;
        _syncHelloAttempts++;
        Send(peer, Kind.SyncHello);
    }

    internal string SelectedPetName
    {
        get
        {
            var id = Selection();
            if (_care.Household.Names?.TryGetValue(id, out var name) == true && !string.IsNullOrWhiteSpace(name)) return name.Trim();
            try { if (CommandPet(id) is { } pet) return pet.Name; }
            catch (Exception e) when (PetCare.KeptSaveError(e)) { }
            return PetLibrary.FindBuiltIn(PetLibrary.DefaultId)!.Name;
        }
    }

    private void ResetSyncSample()
    {
        _syncState = _syncUrgent = _syncConfirmed = null;
        _syncMoodFile = null;
        _syncFirst = _syncLast = _syncScanned = null;
    }

    private void PollSync(PetPeer peer)
    {
        PollPetCommands();
        if (!SyncReady(peer) || !Owns || _home is not { } home) return;
        if (_syncHome != home.Ticket)
        {
            _syncHome = home.Ticket;
            _syncSend = null;
            ResetSyncSample();
        }
        if (_syncSend is { } pending)
        {
            if (Since(pending.Sent) < Retry || pending.Large && Since(pending.PartsSent) < TimeSpan.FromSeconds(30)) return;
            _syncSend = pending with { Sent = Now };
            Send(peer, Kind.SyncManifest, home.Number, home.Ticket, PetSync.Manifest(pending.Revision, pending.Parts));
            return;
        }
        Try(() => SampleSync(peer, home));
    }

    private void SampleSync(PetPeer peer, PetHome home)
    {
        var selected = Selection();
        var household = _care.Household;
        var urgent = JsonSerializer.SerializeToUtf8Bytes(new
        {
            selected, household.Current, household.UserName, household.Names,
            Diaries = household.Pets.Select(p => new { p.Key, Count = p.Value.Diary.Count, Last = p.Value.Diary.LastOrDefault() }),
        });
        var changedNow = _syncUrgent == null || !urgent.AsSpan().SequenceEqual(_syncUrgent);
        _syncUrgent = urgent;

        var snapshot = _care.BundleHousehold();
        var state = PetCare.SyncActivity(snapshot);
        var moodFile = new FileInfo(Path.Combine(_root, PetBundle.Moods));
        (DateTime, long)? mood = moodFile.Exists ? (moodFile.LastWriteTimeUtc, moodFile.Length) : null;
        if (_syncState == null || !state.AsSpan().SequenceEqual(_syncState) || mood != _syncMoodFile)
        {
            _syncState = state;
            _syncMoodFile = mood;
            _syncFirst ??= Now;
            _syncLast = Now;
        }
        var due = changedNow || _syncDesignDirty || Since(_syncScanned) >= TimeSpan.FromMinutes(1)
            || _syncFirst != null && (Since(_syncLast) >= TimeSpan.FromSeconds(2) || Since(_syncFirst) >= TimeSpan.FromSeconds(10));
        if (!due) return;
        _syncDesignDirty = false;
        _syncFirst = _syncLast = null;
        _syncScanned = Now;
        var file = _care.BundleFile;
        var known = _syncConfirmed;
        RunIo(() =>
        {
            var bundle = PetBundle.PackForFollow(file, snapshot, selected, out _, keepActiveDesign: true);
            var files = PetSync.Divide(bundle);
            var parts = PetSync.Describe(files);
            var fingerprint = SHA256.HashData(PetSync.Manifest(1, parts));
            if (known != null && fingerprint.AsSpan().SequenceEqual(known)) return (Sending?)null;
            var revision = PetBundleStorage.NextCopyRevision(_root, home.Ticket);
            PetBundleStorage.WriteSyncCandidate(_root, peer.Id, PetSync.Assemble(files), offered: true);
            return new Sending(revision, parts, files, fingerprint, Now);
        }, sending =>
        {
            if (sending == null || _home != home || !SyncReady(peer) || !Owns) return;
            _syncSend = sending with { Sent = Now };
            Send(peer, Kind.SyncManifest, home.Number, home.Ticket, PetSync.Manifest(sending.Revision, sending.Parts));
        }, _ => { _syncUrgent = null; });
    }

    private bool _syncDesignDirty;

    private void ReceiveSync(PetPeer peer, Kind kind, long number, Guid ticket, byte[] bytes)
    {
        if (kind == Kind.SyncHello)
        {
            if (number != 0 || ticket != Guid.Empty || bytes.Length != Header || _syncPeer) return;
            _syncPeer = true;
            Send(peer, Kind.SyncHello);
            Refresh();
            return;
        }
        if (kind == Kind.SyncRecovery) { ReceiveRecoverySave(peer, number, ticket, bytes); return; }
        if (_home is not { } home || home.Number != number || home.Ticket != ticket) return;
        if (kind is Kind.PetCommand or Kind.PetCommandDone)
        {
            ReceivePetCommand(peer, home, kind, bytes);
            return;
        }
        if (!SyncReady(peer) || bytes.Length < Header + 8) return;
        var revision = BinaryPrimitives.ReadInt64LittleEndian(bytes.AsSpan(Header));
        if (revision <= 0) return;
        if (Owns)
        {
            if (_syncSend is not { } sending || sending.Revision != revision) return;
            if (kind == Kind.SyncRequest)
            {
                if (Since(sending.PartsSent) < (sending.Large ? TimeSpan.FromSeconds(30) : Retry)) return;
                var supply = PetSync.Supply(bytes[Header..], sending.Parts, sending.Files);
                _syncSend = sending with { PartsSent = Now, Large = supply.Length > 1024 * 1024 };
                Send(peer, Kind.SyncParts, number, ticket, supply);
            }
            else if (kind == Kind.SyncSaved && bytes.Length == Header + 8)
            {
                RunIo(() =>
                {
                    PetBundleStorage.RememberSyncBase(_root, peer.Id, PetSync.Assemble(sending.Files));
                    return sending;
                }, confirmed =>
                {
                    if (_syncSend != confirmed) return;
                    _syncConfirmed = confirmed.Fingerprint;
                    _syncSend = null;
                });
            }
            return;
        }
        if (revision < home.CopyRevision || revision - home.CopyRevision > 1_000_000) return;
        if (kind == Kind.SyncManifest)
        {
            if (bytes.Length > Header + PetSync.ManifestLimit) return;
            var manifest = PetSync.ReadManifest(bytes[Header..]);
            if (revision == home.CopyRevision)
            {
                Send(peer, Kind.SyncSaved, number, ticket, PetSync.Request(revision, []));
                return;
            }
            if (_syncReceive is { } receiving && receiving.Ticket == ticket && revision <= receiving.Revision)
            {
                if (revision == receiving.Revision) RequestSyncParts(peer, home, receiving);
                return;
            }
            var snapshot = _care.BundleHousehold();
            var selected = Selection();
            var file = _care.BundleFile;
            RunIo(() =>
            {
                var local = PetBundleStorage.Capture(file, out _);
                local[PetBundle.Care] = snapshot;
                local[PetBundle.Selection] = System.Text.Encoding.UTF8.GetBytes(selected);
                var cached = new Dictionary<string, byte[]?>(StringComparer.OrdinalIgnoreCase);
                var missing = new List<int>();
                for (var i = 0; i < manifest.Parts.Length; i++)
                {
                    var part = manifest.Parts[i];
                    var body = local.GetValueOrDefault(part.Path);
                    if (PetSync.Matches(part, body)) cached.Add(part.Path, body);
                    else missing.Add(i);
                }
                return new Receiving(ticket, revision, manifest.Parts, cached, missing.ToArray());
            }, next =>
            {
                if (_home != home || !SyncReady(peer)) return;
                _syncReceive = next;
                RequestSyncParts(peer, home, next);
            });
        }
        else if (kind == Kind.SyncParts && _syncReceive is { } pending && revision == pending.Revision && pending.Ticket == ticket)
        {
            var backup = !_syncBackedUp && !home.CopyMissing;
            var prior = Selection();
            var local = _care.Snapshot();
            var file = _care.BundleFile;
            BeginWrite();
            RunIo(() =>
            {
                var parts = PetSync.Accept(bytes[Header..], pending.Parts, pending.Cached, pending.Missing);
                var bundle = PetSync.Assemble(parts);
                var (files, selected) = PetBundle.Decode(bundle);
                var (household, active) = Validate(files, selected);
                PetCare.ValidateSyncState(household);
                var designsChanged = pending.Missing.Any(i => PetBundleStorage.IsActiveDesign(pending.Parts[i].Path))
                    || PetBundleStorage.CopyRemovesDesign(file, files);
                var next = home with
                {
                    CopyRevision = revision, CopyMissing = false, MergeApplied = home.MergeApplied || home.CopyMissing,
                    InstalledCopyHash = PetBundleStorage.SyncCandidateHash(bundle),
                };
                PetBundleStorage.WriteSyncCandidate(_root, peer.Id, bundle, offered: false);
                PetBundleStorage.Replace(file, files, local, selected, prior, null, next, copy: true, skipBackup: !backup);
                try { PetBundleStorage.RememberSyncBase(_root, peer.Id, bundle); }
                catch (Exception e) when (PetCare.KeptSaveError(e)) { }
                return (next, household, active, selected, designsChanged);
            }, copy =>
            {
                EndWrite();
                _home = copy.next;
                _select(copy.selected);
                _care.PublishSyncCopy(copy.household, copy.active, copy.designsChanged);
                if (home.CopyMissing)
                {
                    SyncNoticeKey = "pets.follow.merged";
                    Refresh();
                }
                if (_home != copy.next || _peer != peer) return;
                _syncBackedUp = true;
                _syncReceive = null;
                Send(peer, Kind.SyncSaved, number, ticket, PetSync.Request(revision, []));
            }, _ =>
            {
                EndWrite();
                if (_syncReceive == pending) _syncReceive = null;
                _care.FollowWriteFailed();
            });
        }
    }

    private void RequestSyncParts(PetPeer peer, PetHome home, Receiving pending) =>
        Send(peer, Kind.SyncRequest, home.Number, home.Ticket, PetSync.Request(pending.Revision, pending.Missing));

    private void RememberHandoffBase(string peer, byte[] bytes)
    {
        try { PetBundleStorage.RememberSyncBase(_root, peer, PetSync.Assemble(PetSync.Divide(bytes))); }
        catch (Exception e) when (PetCare.KeptSaveError(e)) { }
    }
}
