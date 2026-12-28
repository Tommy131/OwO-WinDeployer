using System.Globalization;
using System.Text;
using OwOWinDeployer.Core.I18n;

namespace OwOWinDeployer.App.Services.Pets;

internal enum PetSouvenir { None, Button, Leaf, Crumb }

internal static class PetCrossingWords
{
    internal static readonly string[] Thoughts = ["thoughtCarried", "thoughtLeaving", "thoughtNewDesk", "thoughtMissing"];

    internal static PetSouvenir Souvenir(PetDesign? design, bool own, int index) => own
        ? design?.CallHomeItems?.ElementAtOrDefault(index) ?? PetSouvenir.None
        : index switch { 0 => PetSouvenir.Leaf, 1 => PetSouvenir.Button, 2 => PetSouvenir.Crumb, _ => PetSouvenir.None };

    internal static int Pick(int count, int last, Random random)
    {
        if (count < 2) return 0;
        if (last < 0 || last >= count) return random.Next(count);
        var pick = random.Next(count - 1);
        return pick >= last ? pick + 1 : pick;
    }

    internal static string Way(PetMove move) => move.Carried ? "carried" : move.Called ? "called" : "sent";

    internal static string? NarrationGroup(PetMove? move, PetCrosses how, bool enabled, bool useWay) =>
        enabled && move is { Explicit: true } trip ? useWay ? Way(trip) : how.ToString().ToLowerInvariant() : null;
}

internal static class PetCrossingDiary
{
    internal const int MostCounted = 6;

    internal static string Topic(DiaryKind kind) => char.ToLowerInvariant(kind.ToString()[0]) + kind.ToString()[1..];

    internal static bool Arrive(PetRecord pet, PetDesign? design, PetMove move, string? peer, DateTime utc)
    {
        var local = utc.ToLocalTime();
        var day = DateOnly.FromDateTime(local);
        if (pet.CrossingDay != day) (pet.CrossingDay, pet.CrossingsToday) = (day, 0);
        pet.CrossingsToday = Math.Clamp(pet.CrossingsToday, 0, MostCounted - 1) + 1;
        pet.LastCrossingUtc = utc.Ticks;
        var today = pet.Diary.Where(e => e.Day == day && e.Kind is
            (DiaryKind.CrossCarried or DiaryKind.CrossSent or DiaryKind.CrossCalled or DiaryKind.CrossFirst or DiaryKind.CrossMany)).ToArray();
        DiaryKind? kind = !pet.Firsts.Contains(DiaryKind.CrossFirst) ? DiaryKind.CrossFirst
            : pet.CrossingsToday >= 5 && today.All(e => e.Kind != DiaryKind.CrossMany) ? DiaryKind.CrossMany
            : today.Length == 0 && move.Explicit ? move.Carried ? DiaryKind.CrossCarried : move.Called ? DiaryKind.CrossCalled : DiaryKind.CrossSent
            : null;
        if (kind is { } entry && today.Length < 2)
        {
            if (entry == DiaryKind.CrossFirst) pet.Firsts.Add(entry);
            var last = pet.Diary.LastOrDefault(e => e.Kind == entry)?.Variant ?? -1;
            var count = design?.DiaryVariantCount(Topic(entry)) ?? 2;
            pet.Diary.Add(new(day, entry, Clean(peer), TimeOnly.FromDateTime(local), PetCrossingWords.Pick(count, last, Random.Shared)));
        }
        if (!move.Carried) return false;
        pet.RecentCarries = (pet.RecentCarries ?? []).Where(t => t <= utc.Ticks && t >= utc.Ticks - TimeSpan.TicksPerSecond * 20)
            .TakeLast(3).Append(utc.Ticks).ToArray();
        return pet.RecentCarries.Length == 4;
    }

    internal static string Clean(string? name)
    {
        var text = new StringBuilder(24);
        foreach (var rune in (name ?? "").EnumerateRunes())
        {
            if (Rune.GetUnicodeCategory(rune) is UnicodeCategory.Control or UnicodeCategory.Format or UnicodeCategory.LineSeparator or UnicodeCategory.ParagraphSeparator) continue;
            if (text.Length == 0 && Rune.IsWhiteSpace(rune)) continue;
            if (text.Length + rune.Utf16SequenceLength > 24) break;
            text.Append(rune.ToString());
        }
        return text.ToString().Trim();
    }
}
