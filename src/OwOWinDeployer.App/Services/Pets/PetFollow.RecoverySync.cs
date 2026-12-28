using System.Security.Cryptography;

namespace OwOWinDeployer.App.Services.Pets;

public sealed partial class PetFollow
{
    private static readonly TimeSpan NoticeStays = TimeSpan.FromMinutes(5);
    private long? _syncNoticeAt;
    internal string? SyncNoticeKey
    {
        get;
        private set { field = value; _syncNoticeAt = value == null ? null : Now; }
    }
    private bool SyncRecoveryPending => _syncPeer && (_home is { CopyMissing: true }
        || Owns && _home is { Recovered: true, MergeApplied: false });

    // An earlier version sent the other computer a plain copy instead of merging. That computer then has nothing missing,
    // but the owner still waits for its save.
    private static bool OwesSave(PetHome home) => home.CopyMissing || home is { Recovered: true, MergeApplied: false };

    private void SendRecoverySave(PetPeer peer, PetHome home)
    {
        if (_io || !SaveReady || _stage != null || _outgoing != null || !_link.IsOpen(peer.Id)) return;
        var (file, snapshot, selected) = (_care.BundleFile, _care.BundleHousehold(), Selection());
        RunIo(() =>
        {
            var bundle = PetBundle.PackForFollow(file, snapshot, selected, out _, keepActiveDesign: true);
            var bases = PetBundleStorage.RecoveryBases(_root, peer.Id, home.InstalledCopyHash, includeOffer: true);
            var payload = new byte[1 + 32 * bases.Length + bundle.Length];
            payload[0] = (byte)bases.Length;
            for (var i = 0; i < bases.Length; i++) SHA256.HashData(bases[i], payload.AsSpan(1 + i * 32, 32));
            bundle.CopyTo(payload, 1 + 32 * bases.Length);
            return payload;
        }, payload =>
        {
            if (_peer == peer && _home == home && !_writing)
                Send(peer, Kind.SyncRecovery, home.Number, home.Ticket, payload);
        });
    }

    private void ReceiveRecoverySave(PetPeer peer, long number, Guid ticket, byte[] bytes)
    {
        if (!_syncPeer || !Owns || _home is not { Recovered: true, MergeApplied: false } home
            || home.Partner != peer.Id || home.Number != number || home.Ticket != ticket
            || !SaveReady || _io || _outgoing != null || _stage != null || _incoming != null
            || bytes.Length <= Header || bytes[Header] > 2) return;
        var count = bytes[Header];
        var start = Header + 1 + count * 32;
        if (bytes.Length <= start || bytes.Length - start > PetBundle.MaxBytes) return;
        var (file, snapshot, selected, local) = (_care.BundleFile, _care.BundleHousehold(), Selection(), _care.Snapshot());
        var next = home with { MergeApplied = true };
        BeginWrite();
        Refresh();
        RunIo(() =>
        {
            var there = bytes[start..];
            var here = PetBundle.PackForFollow(file, snapshot, selected, out _, keepActiveDesign: true);
            var bases = PetBundleStorage.RecoveryBases(_root, peer.Id, home.InstalledCopyHash, includeOffer: false);
            byte[]? common = null;
            for (var i = 0; i < count && common == null; i++)
                common = bases.FirstOrDefault(b => SHA256.HashData(b).AsSpan().SequenceEqual(bytes.AsSpan(Header + 1 + i * 32, 32)));
            var merged = PetMerge.Combine(common, here, there);
            var (files, chosen) = PetBundle.Decode(merged);
            var (household, active) = Validate(files, chosen);
            PetCare.ValidateSyncState(household);
            PetBundleStorage.KeepPeerSave(_root, ticket, here);
            PetBundleStorage.Replace(file, files, local, chosen, selected, null, next, copy: true, skipBackup: true);
            return (household, active, chosen);
        }, merged =>
        {
            EndWrite();
            _home = next;
            _care.InvalidateKeptPets();
            _select(merged.chosen);
            _care.PublishSyncCopy(merged.household, merged.active, designsChanged: true);
            SyncNoticeKey = "pets.follow.merged";
            Refresh();
            Report();
        }, _ =>
        {
            EndWrite();
            _care.FollowWriteFailed();
            Refresh();
        });
    }
}
