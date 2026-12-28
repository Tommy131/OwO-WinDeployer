using System.Buffers.Binary;
using System.IO;
using System.Text;
using System.Text.Json;

namespace OwOWinDeployer.App.Services.Pets;

internal enum PetAction { Select = 1, Rename, Exchange, Favourite, Mood, Install, Remove }

internal sealed record PetCommand(PetAction Action, string? Pet = null, string? Other = null,
    string? Text = null, string? User = null, Snack From = default, Snack To = default, int Count = 0,
    bool Flag = false, MusicMood? Mood = null, byte[]? Design = null);

public sealed partial class PetFollow
{
    private const int CommandLimit = 2 * PetDesign.MaxFileBytes;
    private long _commandId, _lastCommandId;
    private bool _lastCommandDone;
    private Guid _commandTicket;
    private readonly Dictionary<long, long> _pendingCommands = new();
    private readonly Queue<long> _commandRate = new();
    internal bool CanAskOwner => IsAway && _syncPeer && _peer is { } peer && _link.IsOpen(peer.Id)
        && _home is { CopyMissing: false } home && _syncAgreed == home.Ticket && !NeedsChoice(peer);

    internal bool AskOwner(PetCommand command)
    {
        if (!CanAskOwner || _peer is not { } peer || _home is not { } home || _pendingCommands.Count >= 8)
        {
            CommandRefused();
            return false;
        }
        var body = JsonSerializer.SerializeToUtf8Bytes(command, PetCare.BundleJson);
        if (body.Length > CommandLimit) { CommandRefused(); return false; }
        var id = ++_commandId;
        var payload = new byte[8 + body.Length];
        BinaryPrimitives.WriteInt64LittleEndian(payload, id);
        body.CopyTo(payload, 8);
        _pendingCommands[id] = Now;
        SyncNoticeKey = null;
        Refresh();
        Send(peer, Kind.PetCommand, home.Number, home.Ticket, payload);
        return true;
    }

    private void PollPetCommands()
    {
        var expired = _pendingCommands.Where(entry => Since(entry.Value) >= OfferTimeout).Select(entry => entry.Key).ToArray();
        foreach (var id in expired) _pendingCommands.Remove(id);
        if (expired.Length > 0) CommandRefused();
    }

    private void ResetPetCommands()
    {
        _lastCommandId = 0;
        _commandRate.Clear();
        if (_pendingCommands.Count == 0) return;
        _pendingCommands.Clear();
        SyncNoticeKey = "pets.follow.commandRefused";
    }

    private void CommandRefused()
    {
        SyncNoticeKey = "pets.follow.commandRefused";
        Refresh();
    }

    private void ReceivePetCommand(PetPeer peer, PetHome home, Kind kind, byte[] packet)
    {
        if (!_syncPeer || packet.Length < Header + 9) return;
        var id = BinaryPrimitives.ReadInt64LittleEndian(packet.AsSpan(Header));
        if (id <= 0) return;
        if (kind == Kind.PetCommandDone)
        {
            if (IsAway && packet.Length == Header + 9 && packet[^1] <= 1 && _pendingCommands.Remove(id) && packet[^1] == 0)
                CommandRefused();
            return;
        }
        if (!Owns || packet.Length > Header + 8 + CommandLimit) return;
        if (home.Ticket != _commandTicket)
        {
            _commandTicket = home.Ticket;
            _lastCommandId = 0;
            _commandRate.Clear();
        }
        if (id < _lastCommandId) return;
        if (id > _lastCommandId)
        {
            while (_commandRate.TryPeek(out var time) && Since(time) >= TimeSpan.FromSeconds(2)) _commandRate.Dequeue();
            _lastCommandId = id;
            _lastCommandDone = false;
            if (_commandRate.Count < 8)
            {
                _commandRate.Enqueue(Now);
                try
                {
                    if (SyncReady(peer) && _care.CanCare
                        && JsonSerializer.Deserialize<PetCommand>(packet.AsSpan(Header + 8), PetCare.BundleJson) is { } command)
                        _lastCommandDone = ApplyCommand(command);
                }
                catch (Exception e) when (PetCare.KeptSaveError(e)) { }
            }
        }
        var reply = new byte[9];
        BinaryPrimitives.WriteInt64LittleEndian(reply, id);
        reply[8] = _lastCommandDone ? (byte)1 : (byte)0;
        Send(peer, Kind.PetCommandDone, home.Number, home.Ticket, reply);
    }

    private bool ApplyCommand(PetCommand command)
    {
        var utc = _clock.GetUtcNow().UtcDateTime;
        if (command.Pet != null && !PetBundle.IsPetId(command.Pet)
            || command.Other != null && !PetBundle.IsPetId(command.Other)) return false;
        var pet = CommandPet(command.Pet);
        switch (command.Action)
        {
            case PetAction.Select when pet != null:
                SelectSyncedPet(pet.Id, utc);
                return true;
            case PetAction.Rename when pet != null && Short(command.Text, 24) && Short(command.User, PetWords.MostLetters):
                if (command.Text != null) _care.Rename(pet.Id, command.Text, utc);
                if (command.User != null) _care.CallUser(command.User, utc);
                return true;
            case PetAction.Exchange when pet != null && CommandPet(command.Other) is { } target
                && command.Count is >= 1 and <= PetCare.MostSnacks && pet.Menu.Contains(command.From) && target.Menu.Contains(command.To):
                return _care.Exchange(pet.Id, command.From, command.Count, target.Id, command.To, utc).Ok;
            case PetAction.Favourite when pet != null && command.Text is { Length: > 0 } song && Short(song, PetCare.MostSongLetters):
                return _care.LoveSong(pet.Id, song, command.Flag, utc);
            case PetAction.Mood when command.Text is { Length: 24 } fingerprint && fingerprint.All(Uri.IsHexDigit)
                && (command.Mood == null || command.Mood != MusicMood.Unknown && Enum.IsDefined(command.Mood.Value)):
                PetBundleStorage.SetCopySongMood(_root, fingerprint.ToUpperInvariant(), command.Mood);
                _care.RefreshSyncedSongMoods();
                return true;
            case PetAction.Install when command.Design is { Length: > 0 and <= PetDesign.MaxFileBytes } bytes:
                var design = PetBundle.ReadDesign(bytes);
                if (!PetBundle.IsPetId(design.Id) || PetLibrary.IsBuiltInId(design.Id)) return false;
                if (!PetBundleStorage.CanAddCopyDesign(_care.BundleFile, bytes, _care.BundleHousehold().Length)) return false;
                var installed = _care.InstallSyncDesign(design, command.Flag);
                _care.RememberEdit("design:" + installed);
                DesignsChanged();
                SelectSyncedPet(installed, utc);
                return true;
            case PetAction.Remove when pet != null && !PetLibrary.IsBuiltInId(pet.Id):
                if (!_care.RemoveSyncDesign(pet.Id)) return false;
                _care.RememberEdit("design:" + pet.Id);
                DesignsChanged();
                _care.SyncDesignRemoved(pet.Id);
                if (Selection() == pet.Id) SelectSyncedPet(PetLibrary.DefaultId, utc);
                else _care.Keep(utc);
                return true;
            default:
                return false;
        }

        static bool Short(string? value, int limit) => value == null || value.Length <= limit && !value.Any(char.IsControl);
    }

    private PetDesign? CommandPet(string? id) => id == null ? null : PetLibrary.FindBuiltIn(id)
        ?? PetBundleStorage.FindCopyDesign(_care.BundleFile, id);

    private void SelectSyncedPet(string id, DateTime utc)
    {
        if (id == Selection()) return;
        _care.RememberEdit("selection");
        _select(id);
        _care.Keep(utc);
        _care.SyncSelectionChanged();
    }
}
