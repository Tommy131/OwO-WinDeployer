using System.Buffers.Binary;
using System.Text.Json;
using System.Text.Json.Nodes;

namespace OwOWinDeployer.App.Services.Pets;

internal sealed record PetHabits(bool Bedtime, int From, int To, bool Wake, bool Farewell, bool Reminders, int Every, bool Trips, bool Narration = false)
{
    internal static readonly int[] Intervals = [30, 60, 120, 240];
    internal static event Action? Applied;

    internal static void RestoreRevision(JsonObject incoming, JsonObject? old, bool otherComputer)
    {
        const string key = nameof(AppSettings.PetHabitRevision);
        var previous = Revision(old?[key]);
        var restored = otherComputer ? null : Revision(incoming[key]);
        if (previous != null)
        {
            var revision = restored?.IsFor(previous.Device, previous.Partner) == true && restored.AheadOf(previous) ? restored : previous;
            // An explicit restore is an edit if it changes any of the shared habits.
            var changed = new[] { nameof(AppSettings.KeyWidgetBedtime), nameof(AppSettings.KeyWidgetBedtimeFrom),
                nameof(AppSettings.KeyWidgetBedtimeTo), nameof(AppSettings.KeyWidgetBedtimeWake), nameof(AppSettings.KeyWidgetFarewell),
                nameof(AppSettings.KeyWidgetReminders), nameof(AppSettings.KeyWidgetReminderMinutes), nameof(AppSettings.KeyWidgetTrips) }
                .Any(name => !JsonNode.DeepEquals(old?[name], incoming[name]))
                || !JsonNode.DeepEquals(old?[nameof(AppSettings.KeyWidgetTripNarration)] ?? JsonValue.Create(false),
                    incoming[nameof(AppSettings.KeyWidgetTripNarration)] ?? JsonValue.Create(false));
            incoming[key] = JsonSerializer.SerializeToNode(changed ? revision.Edit() : revision);
        }
        else if (restored == null) incoming.Remove(key);

        static PetHabitRevision? Revision(JsonNode? node)
        {
            try
            {
                var stamp = node?.Deserialize<PetHabitRevision>();
                return stamp is { Device.Length: > 0 and <= 128, Partner.Length: > 0 and <= 128 } && stamp.Device != stamp.Partner
                    && stamp.IsFor(stamp.Device, stamp.Partner) ? stamp : null;
            }
            catch (JsonException) { return null; }
        }
    }

    internal static void NotifyApplied() => Applied?.Invoke();

    internal static PetHabits Read(AppSettings s) => new(s.KeyWidgetBedtime, s.KeyWidgetBedtimeFrom, s.KeyWidgetBedtimeTo,
        s.KeyWidgetBedtimeWake, s.KeyWidgetFarewell, s.KeyWidgetReminders, s.KeyWidgetReminderMinutes, s.KeyWidgetTrips, s.KeyWidgetTripNarration);

    internal void Apply(AppSettings s) =>
        (s.KeyWidgetBedtime, s.KeyWidgetBedtimeFrom, s.KeyWidgetBedtimeTo, s.KeyWidgetBedtimeWake,
            s.KeyWidgetFarewell, s.KeyWidgetReminders, s.KeyWidgetReminderMinutes, s.KeyWidgetTrips, s.KeyWidgetTripNarration) =
        (Bedtime, From, To, Wake, Farewell, Reminders, Every, Trips, Narration);

    internal PetHabits ForWire() => this with
    {
        From = Math.Clamp(From, 0, 1439),
        To = Math.Clamp(To, 0, 1439),
        Every = Intervals.Contains(Every) ? Every : 120,
    };

    internal byte[] Encode(bool writtenBySender)
    {
        var bytes = new byte[7];
        bytes[0] = (byte)((Bedtime ? 1 : 0) | (Wake ? 2 : 0) | (Farewell ? 4 : 0)
            | (Reminders ? 8 : 0) | (Trips ? 16 : 0) | (writtenBySender ? 32 : 0) | (Narration ? 64 : 0));
        BinaryPrimitives.WriteUInt16LittleEndian(bytes.AsSpan(1), (ushort)From);
        BinaryPrimitives.WriteUInt16LittleEndian(bytes.AsSpan(3), (ushort)To);
        BinaryPrimitives.WriteUInt16LittleEndian(bytes.AsSpan(5), (ushort)Every);
        return bytes;
    }

    internal static PetHabits? Decode(ReadOnlySpan<byte> bytes)
    {
        if (bytes.Length != 7 || bytes[0] >= 128) return null;
        var from = BinaryPrimitives.ReadUInt16LittleEndian(bytes[1..]);
        var to = BinaryPrimitives.ReadUInt16LittleEndian(bytes[3..]);
        var every = BinaryPrimitives.ReadUInt16LittleEndian(bytes[5..]);
        if (from >= 1440 || to >= 1440 || !Intervals.Contains(every)) return null;
        var flags = bytes[0];
        return new((flags & 1) != 0, from, to, (flags & 2) != 0, (flags & 4) != 0,
            (flags & 8) != 0, every, (flags & 16) != 0, (flags & 64) != 0);
    }
}

public sealed record PetHabitRevision(string Device, string Partner, long Number, string Writer)
{
    internal bool IsFor(string device, string partner) => Device == device && Partner == partner
        && Number is > 0 and < long.MaxValue && (Writer == device || Writer == partner);

    internal bool AheadOf(PetHabitRevision other) => Number > other.Number
        || Number == other.Number && StringComparer.Ordinal.Compare(Writer, other.Writer) > 0;

    internal PetHabitRevision Edit() => this with { Number = Math.Clamp(Number, 0, long.MaxValue - 2) + 1, Writer = Device };
}

public sealed partial class PetFollow
{
    private AppSettings? _habitSettings;
    private Action? _saveHabits;
    private bool _acceptHabits;
    private bool HabitsOpen => _peer is { } peer && !NeedsChoice(peer) && _link.IsOpen(peer.Id);
    internal bool HabitsShared => HabitsOpen || !_faulted && _home?.Partner is { } partner && _link.IsOffline(partner);

    internal void UseHabits(AppSettings settings, Action save)
    {
        (_habitSettings, _saveHabits) = (settings, save);
        HabitsChanged();
    }

    internal void HabitsChanged()
    {
        if (_peer is not { } peer || !HabitsOpen || _habitSettings is not { } settings) return;
        var stored = PetHabits.Read(settings);
        var habits = stored.ForWire();
        var stamp = settings.PetHabitRevision;
        if (stamp?.IsFor(_link.Id, peer.Id) != true)
        {
            if (_home?.IsOwnedBy(_link.Id) != true) return;
            settings.PetHabitRevision = stamp = new(_link.Id, peer.Id, 1, _link.Id);
            habits.Apply(settings);
            _saveHabits?.Invoke();
            if (stored != habits) PetHabits.NotifyApplied();
        }
        Send(peer, Kind.Habits, stamp.Number, bundle: habits.Encode(stamp.Writer == _link.Id));
    }

    private void ReceiveHabits(PetPeer peer, long number, ReadOnlySpan<byte> body)
    {
        if (!HabitsOpen || !_acceptHabits || number is <= 0 or >= long.MaxValue || _habitSettings is not { } settings
            || PetHabits.Decode(body) is not { } habits) return;
        var next = new PetHabitRevision(_link.Id, peer.Id, number, (body[0] & 32) != 0 ? peer.Id : _link.Id);
        if (settings.PetHabitRevision is { } current && current.IsFor(_link.Id, peer.Id))
        {
            if (!next.AheadOf(current)) return;
        }
        else if (_home?.Owner != peer.Id) return;
        settings.PetHabitRevision = next;
        habits.Apply(settings);
        _saveHabits?.Invoke();
        PetHabits.NotifyApplied();
    }
}
