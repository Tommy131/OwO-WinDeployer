using System.Text.Json;
using System.Text.Json.Serialization;

namespace OwOWinDeployer.App.Services.Pets;

public sealed record PetStock(string Pet, Snack Snack);

public sealed class PetMergeFacts
{
    internal const int MostFacts = 12000;
    public long Use { get; set; }
    public Dictionary<string, long> Edits { get; set; } = new();
    public HashSet<DateOnly> Days { get; set; } = new();
    public Dictionary<string, List<PetStock>> Rewards { get; set; } = new();
}

internal sealed class PetBondTimeConverter : JsonConverter<DateTime>
{
    public PetBondTimeConverter() { }

    // History is displayed on the calendar of the computer that recorded the event.
    public override DateTime Read(ref Utf8JsonReader reader, Type typeToConvert, JsonSerializerOptions options)
        => reader.TokenType == JsonTokenType.String && reader.TryGetDateTimeOffset(out var time)
            ? time.DateTime : throw new JsonException("Invalid bond event time.");

    public override void Write(Utf8JsonWriter writer, DateTime value, JsonSerializerOptions options)
        => writer.WriteStringValue(DateTime.SpecifyKind(value, DateTimeKind.Unspecified));
}

public sealed partial class PetCare
{
    private PetMergeFacts Facts => Household.MergeFacts ??= new();

    internal void RememberEdit(string key, DateTime? utc = null)
    {
        var facts = Facts;
        if (facts.Edits.Count < PetMergeFacts.MostFacts || facts.Edits.ContainsKey(key))
            facts.Edits[key] = utc?.Ticks ?? Math.Min(facts.Use, long.MaxValue - 1) + 1;
    }

    internal void RememberStock(string key, PetDesign pet, Snack? snack)
    {
        var rewards = Facts.Rewards;
        if (!rewards.TryGetValue(key, out var list))
        {
            if (rewards.Count >= PetMergeFacts.MostFacts) rewards.Remove(rewards.Keys.First());
            rewards[key] = list = new();
        }
        if (snack is { } kind && list.Count < DailySnacks) list.Add(new(pet.Id, kind));
    }

    internal Snack? EarnTask(PetDesign pet, DateTime utc, DateOnly day, string task)
    {
        var snack = Stock(pet);
        RememberStock($"task:{day.DayNumber:D7}:{task}", pet, snack);
        Done(utc);
        return snack;
    }
}
