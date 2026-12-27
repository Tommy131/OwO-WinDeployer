using System.Globalization;
using System.IO;
using System.Text.Json;

namespace OwOWinDeployer.App.Services.Pets;

public sealed partial class PetCare
{
    internal static JsonSerializerOptions BundleJson => BundleParsing.Options;

    private static class BundleParsing
    {
        internal static readonly JsonSerializerOptions Options = new(Json)
        {
            AllowDuplicateProperties = false, AllowTrailingCommas = true,
            ReadCommentHandling = JsonCommentHandling.Skip, RespectNullableAnnotations = true,
            RespectRequiredConstructorParameters = true,
        };
    }

    private bool _usesAppServices;
    private bool UsesBundleFile => Path.GetFileName(_file)?.Equals(PetBundle.Care, StringComparison.OrdinalIgnoreCase) == true;
    private bool HasPendingBundle => UsesBundleFile && PetBundleStorage.IsPending(_file!);
    internal string BundleFile => UsesBundleFile ? _file! : throw new InvalidOperationException("A bundle needs a pet-care.json file.");

    internal byte[] BundleHousehold()
    {
        if (IsWaiting || HasPendingBundle) throw new IOException("The pet save is unavailable.");
        return JsonSerializer.SerializeToUtf8Bytes(Household, Json);
    }

    /// <summary>The selected pet from the last restore, until the caller has saved it in settings.</summary>
    public string? PendingKeyWidgetPet => UsesBundleFile && !HasPendingBundle ? PetBundleStorage.ReadSelection(_file!) : null;

    public void AcknowledgeKeyWidgetPet(string id)
    {
        if (PendingKeyWidgetPet == id) PetBundleStorage.ClearSelection(BundleFile);
    }

    internal string ReplaceBundle(byte[] bytes, string localSelected, Action<int>? checkpoint = null)
    {
        var (files, selected) = PetBundle.Decode(bytes);
        var (household, active) = PetBundle.Validate(files, selected);
        if (!PetBundle.IsPetId(localSelected)) throw PetBundle.Invalid();
        PetBundleStorage.Replace(BundleFile, files, BundleHousehold(), selected, PendingKeyWidgetPet ?? localSelected, checkpoint);
        Household = household;
        (_pet, _untilIdea, _savedAt, _damaged, IsWaiting) = (active, null, default, false, false);
        _watch = new();
        _archiveCache.Clear();
        _refusals.Clear();
        if (_usesAppServices)
        {
            SongMoods.Use(Path.Combine(Path.GetDirectoryName(BundleFile)!, PetBundle.Moods));
            PetLibrary.Invalidate();
        }
        Changed?.Invoke();
        return selected;
    }

    internal static PetHousehold ParseBundleHousehold(string text)
    {
        using var document = JsonDocument.Parse(text, new JsonDocumentOptions
        {
            AllowTrailingCommas = true, CommentHandling = JsonCommentHandling.Skip,
        });
        if (document.RootElement.ValueKind == JsonValueKind.Object
            && document.RootElement.TryGetProperty(nameof(PetHousehold.Format), out var format)
            && format.ValueKind == JsonValueKind.Number && format.TryGetInt32(out var version) && version > PetHousehold.CurrentFormat)
            throw PetBundle.Newer();
        CheckBundleValues(document.RootElement);
        var raw = JsonSerializer.Deserialize<PetHousehold>(text, BundleJson) ?? throw PetBundle.Invalid();
        if (raw.Pets.Values.Any(p => p == null) || raw.Kept?.Count > 1000) throw PetBundle.Invalid();
        var household = Parse(text, out var lost);
        if (lost != 0 || household.Pets.Keys.Any(id => !PetBundle.IsPetId(id))
            || household.Current is { } current && !PetBundle.IsPetId(current)) throw PetBundle.Invalid();
        return household;
    }

    internal static void ValidateBundleMonth(string text, string month)
    {
        var entries = JsonSerializer.Deserialize<List<DiaryEntry>>(text, BundleJson);
        if (entries == null || entries.Any(d => d?.Detail == null
            || d.Day.ToString("yyyy-MM", CultureInfo.InvariantCulture) != month)) throw PetBundle.Invalid();
    }

    private static void CheckBundleValues(JsonElement value)
    {
        if (value.ValueKind == JsonValueKind.Array)
            foreach (var item in value.EnumerateArray())
            {
                if (item.ValueKind == JsonValueKind.Null) throw PetBundle.Invalid();
                CheckBundleValues(item);
            }
        else if (value.ValueKind == JsonValueKind.Object)
            foreach (var item in value.EnumerateObject()) CheckBundleValues(item.Value);
        else if (value.ValueKind == JsonValueKind.Number && (!value.TryGetDouble(out var number) || !double.IsFinite(number)))
            throw PetBundle.Invalid();
    }
}
