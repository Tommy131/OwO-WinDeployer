namespace OwOWinDeployer.App.Services.Pets;

public sealed partial class PetFollow
{
    private sealed record MergeOffer(string Peer, Guid Ticket, byte[] Bundle, byte[] OtherSave, bool Together);
    private MergeOffer? _merge;
    private PetChoiceSave? _choiceHere, _choiceThere;
    private byte[]? _choiceThereBytes;
    private bool _surveyEnabled, _peerSurvey;
    private Guid _surveyTicket;
    private long? _openedAt, _heardAt, _lastSurvey, _lastSurveyReply;
    internal (PetChoiceSave Here, PetChoiceSave There)? MultipleChoice =>
        _choiceHere is { } here && _choiceThere is { } there && PetChoiceSave.NeedsMultipleChoice(here, there) ? (here, there) : null;
    internal bool CanChooseTogether => _syncPeer && _choiceHere != null && _choiceThere != null;

    internal void ChooseTogether()
    {
        if (!CanChooseTogether || _choiceHere is not { } here || _choiceThere is not { } there)
        {
            AskAgain();
            return;
        }
        var choices = here.Entries.Keys.Union(there.Entries.Keys).ToDictionary(id => id, here.Entries.ContainsKey);
        ChooseMultiple(there, choices, here.Selected, here.Entries.Keys.Intersect(there.Entries.Keys).ToHashSet());
    }

    internal void EnableSurvey()
    {
        _surveyEnabled = true;
        if (_peer is { } peer) ReportSurvey(peer);
    }

    private bool SurveyReady => !_surveyEnabled || _merge != null || _choiceThere != null
        || !_peerSurvey && _heardAt != null && Since(_heardAt) >= Retry;

    private void ResetSurvey()
    {
        _openedAt = Now;
        _heardAt = null;
        _peerSurvey = false;
        _surveyTicket = Guid.Empty;
        _lastSurvey = _lastSurveyReply = null;
        _choiceHere = _choiceThere = null;
        _choiceThereBytes = null;
    }

    private void ReportSurvey(PetPeer peer)
    {
        if (!_surveyEnabled || !NeedsChoice(peer)) return;
        if (!IsChooser(peer)) Send(peer, Kind.SurveyHello);
        else if (_peerSurvey && _choiceThere == null && _merge == null && Since(_lastSurvey) >= Retry)
        {
            _lastSurvey = Now;
            if (_surveyTicket == Guid.Empty) _surveyTicket = Guid.NewGuid();
            Send(peer, Kind.SurveyRequest, ticket: _surveyTicket);
        }
    }

    private void ReceiveSurvey(PetPeer peer, Kind kind, long number, Guid ticket, byte[] bytes)
    {
        if (!_surveyEnabled || !NeedsChoice(peer) || number != 0) return;
        if (kind == Kind.SurveyHello && IsChooser(peer) && ticket == Guid.Empty && bytes.Length == Header)
        {
            _peerSurvey = true;
            ReportSurvey(peer);
            Refresh();
        }
        else if (kind == Kind.SurveyRequest && !IsChooser(peer) && ticket != Guid.Empty && bytes.Length == Header
            && SaveReady && !_io && Since(_lastSurveyReply) >= Retry)
        {
            _lastSurveyReply = Now;
            var (file, snapshot, selected) = (_care.BundleFile, _care.BundleHousehold(), Selection());
            RunIo(() => PetBundle.PackForFollow(file, snapshot, selected, out _, keepActiveDesign: true), bundle =>
            {
                if (_peer == peer && NeedsChoice(peer)) Send(peer, Kind.SurveySave, ticket: ticket, bundle: bundle);
            });
        }
        else if (kind == Kind.SurveySave && IsChooser(peer) && ticket != Guid.Empty && ticket == _surveyTicket
            && bytes.Length > Header && _choiceThere == null && !_io && SaveReady)
        {
            var (file, snapshot, selected) = (_care.BundleFile, _care.BundleHousehold(), Selection());
            RunIo(() =>
            {
                var bundle = bytes[Header..];
                var there = PetChoiceSave.Read(bundle);
                var here = PetChoiceSave.Read(PetBundle.PackForFollow(file, snapshot, selected, out _, keepActiveDesign: true));
                return (here, there, bundle);
            }, result =>
            {
                if (_peer != peer || !NeedsChoice(peer) || ticket != _surveyTicket) return;
                (_choiceHere, _choiceThere, _choiceThereBytes) = result;
                ErrorKey = null;
                Refresh();
            });
        }
    }

    internal void ChooseMultiple(PetChoiceSave there, IReadOnlyDictionary<string, bool> fromHere, string selected, IReadOnlySet<string>? together = null)
    {
        if (fromHere.Count == 0 || !fromHere.ContainsKey(selected)) return;
        if (!CanChoose || _io || !SaveReady || _peer is not { } peer || !ReferenceEquals(there, _choiceThere)
            || _choiceThereBytes is not { } other)
        {
            AskAgain();
            return;
        }
        var (file, snapshot, selectedBefore) = (_care.BundleFile, _care.BundleHousehold(), Selection());
        BeginWrite();
        Refresh();
        RunIo(() =>
        {
            var here = PetChoiceSave.Read(PetBundle.PackForFollow(file, snapshot, selectedBefore, out _, keepActiveDesign: true));
            var combined = together != null && _syncPeer
                ? PetChoiceSave.Read(PetMerge.Combine(null, PetBundle.Encode(here.Files, here.Selected), other)) : null;
            var lead = combined ?? PetChoiceSave.Ahead(here, there);
            var bundle = PetChoiceSave.Combine(lead, fromHere.Select(p =>
                (combined != null && together!.Contains(p.Key) ? combined : p.Value ? here : there, p.Key)), selected,
                lead == here ? there : here);
            return new MergeOffer(peer.Id, Guid.NewGuid(), bundle, other, combined != null);
        }, merge =>
        {
            EndWrite();
            if (_peer != peer || !CanChoose || !ReferenceEquals(there, _choiceThere))
            {
                AskAgain();
                return;
            }
            _merge = merge;
            StartMerge(peer);
            if (_outgoing == null) Refresh();
        }, _ => { EndWrite(); Refresh(); });
    }

    /// <summary>The other computer reconnected while the window was open, so its answer no longer fits. Ask with the new saves.</summary>
    private void AskAgain()
    {
        _promptedPeer = null;
        Refresh();
    }

    private void StartMerge(PetPeer peer)
    {
        if (_merge is not { } merge || merge.Peer != peer.Id || _io || !SaveReady || !RetryOffer) return;
        var home = new PetHome(_link.Id, 1) { Partner = peer.Id, PartnerName = peer.Name, Ticket = merge.Ticket };
        _outgoing = new(home, Seed: true, Now);
        Refresh();
        Send(peer, merge.Together ? Kind.SeedMerged : Kind.Seed, home.Number, home.Ticket, merge.Bundle);
    }

    private void CommitMerge(MergeOffer merge, PetHome home)
    {
        Replace(merge.Bundle, home, keep: true, arrive: false, completed: () =>
        {
            if (_syncPeer) RememberHandoffBase(merge.Peer, merge.Bundle);
            _merge = null;
            _outgoing = null;
            _choice = null;
            _rechoose = false;
            _repairOwner = null;
            _lastFailure = null;
            _failures = 0;
            if (merge.Together) SyncNoticeKey = "pets.follow.merged";
            Refresh();
            Report();
        }, beforeWrite: () => PetBundleStorage.KeepPeerSave(_root, merge.Ticket, merge.OtherSave));
    }

    internal bool CanRestoreKept => SaveReady && !_io && _outgoing == null && _merge == null;
}
