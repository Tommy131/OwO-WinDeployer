using System.Globalization;
using System.IO;
using System.Text.Json;
using System.Text.Json.Nodes;
using System.Windows.Threading;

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
    private bool _waitingForBundle, _holdingLiveSave;
    private string? _waitingCopy;
    private byte[]? _copiedWaiting;
    private DispatcherTimer? _recoveryTimer;
    private bool UsesBundleFile => Path.GetFileName(_file)?.Equals(PetBundle.Care, StringComparison.OrdinalIgnoreCase) == true;
    private bool HasPendingBundle => UsesBundleFile && PetBundleStorage.IsPending(_file!);
    internal bool BundleRecoveryPending => HasPendingBundle || _waitingForBundle;
    internal string BundleFile => UsesBundleFile ? _file! : throw new InvalidOperationException("A bundle needs a pet-care.json file.");

    public bool CanCare { get; private set; } = true;
    internal PetFollow? Following { get; set; }
    internal event Action? HomeChanged;
    internal event Action? BundleReplaced;
    internal event Action<PetCrossing>? Crossing;
    internal event Action? CrossingStopped;
    internal event Action? PreparingDeparture;
    internal Func<bool> AnimateFollow { get; set; } = () => true;
    internal PetSide CrossingSide { get; private set; } = PetSide.Left;
    internal PetMove? CrossingMove { get; private set; }
    internal bool CarriedDizzy { get; private set; }
    private (string Topic, DateTime Until)? _crossingThought;
    internal void CrossingThought(string topic, int seconds = 12) => _crossingThought = (topic, DateTime.UtcNow.AddSeconds(seconds));

    internal string? TravelThought(PetRecord pet, DateTime utc)
    {
        if (_crossingThought is { } thought && utc < thought.Until
            && ReferenceEquals(Household.Pets.GetValueOrDefault(Household.Current ?? ""), pet)) return thought.Topic;
        var age = utc.Ticks - Math.Clamp(pet.LastCrossingUtc, 0, utc.Ticks);
        if (age < TimeSpan.TicksPerMinute * 3 && pet.LastCrossingUtc != 0) return "thoughtNewDesk";
        return pet.LastCrossingUtc > 0 && age >= TimeSpan.TicksPerMinute * 15 && utc.Minute % 13 == 0 ? "thoughtMissing" : null;
    }
    internal void Crossed(PetCrossing direction, PetSide side = PetSide.Left, PetMove? move = null)
    {
        CrossingSide = side;
        CrossingMove = move;
        Crossing?.Invoke(direction);
    }
    internal void ReceivedCrossing(bool dizzy) => (CarriedDizzy, _crossingThought) = (dizzy, null);
    internal void StopCrossing() => CrossingStopped?.Invoke();
    internal void PrepareDeparture() => PreparingDeparture?.Invoke();

    /// <summary>The pet can still be seen on its way out of this desktop.</summary>
    internal bool IsDeparting { get; private set; }
    internal event Action? Departed;
    internal void Departing(bool now)
    {
        if (IsDeparting == now) return;
        IsDeparting = now;
        if (!now) Departed?.Invoke();
    }
    /// <summary>It lives here already, but can still be seen on the other desktop.</summary>
    internal bool ArrivalAwaited { get; set; }
    private bool _followWrite;
    internal void FollowWrite(bool writing) => _followWrite = writing;
    internal byte[] Snapshot() => JsonSerializer.SerializeToUtf8Bytes(Household, Json);

    internal void FollowChanged(bool canCare)
    {
        CanCare = canCare;
        HomeChanged?.Invoke();
    }

    internal byte[] BundleHousehold()
    {
        if (IsWaiting || HasPendingBundle) throw new IOException("The pet save is unavailable.");
        var export = JsonSerializer.SerializeToNode(Household, Json)!.AsObject();
        RemoveBundleTrouble(export);
        return JsonSerializer.SerializeToUtf8Bytes(export, Json);
    }

    private static void RemoveBundleTrouble(JsonObject save)
    {
        save.Remove(nameof(PetHousehold.Trouble));
        if (save[nameof(PetHousehold.Kept)] is not JsonArray kept) return;
        for (var i = kept.Count - 1; i >= 0; i--)
            if (kept[i] is JsonObject entry && entry[nameof(KeptValue.Path)] is JsonValue value && value.TryGetValue<string>(out var path)
                && (path.StartsWith("$.Trouble", StringComparison.Ordinal) || path.StartsWith("$['Trouble']", StringComparison.Ordinal)))
                kept.RemoveAt(i);
    }

    private void WaitForBundle(bool holdingLiveSave)
    {
        IsWaiting = _waitingForBundle = true;
        _holdingLiveSave = holdingLiveSave;
        StartRecoveryTimer();
    }

    private void StartRecoveryTimer()
    {
        if (!_usesAppServices || !_waitingForBundle || _recoveryTimer != null) return;
        _recoveryTimer = new DispatcherTimer(DispatcherPriority.Background) { Interval = TimeSpan.FromSeconds(5) };
        _recoveryTimer.Tick += (_, _) => Save();
        _recoveryTimer.Start();
    }

    private bool KeepWaitingCopy()
    {
        var bytes = JsonSerializer.SerializeToUtf8Bytes(Household, Json);
        if (_copiedWaiting != null && bytes.AsSpan().SequenceEqual(_copiedWaiting)) return true;
        if (!_holdingLiveSave && bytes.AsSpan().SequenceEqual(JsonSerializer.SerializeToUtf8Bytes(new PetHousehold(), Json))) return true;
        try
        {
            _waitingCopy ??= $"pet-care.waiting-{DateTime.UtcNow:yyyyMMdd-HHmmss}-{Guid.NewGuid():N}.json";
            PetBundleStorage.KeepWaitingEdits(_file!, _waitingCopy, bytes);
            _copiedWaiting = bytes;
            return true;
        }
        catch (Exception e) when (e is IOException or UnauthorizedAccessException) { return false; }
    }

    private bool ResumeBundleSave()
    {
        if (HasPendingBundle && !KeepWaitingCopy() || !PetBundleStorage.TryRecover(_file!)) return false;
        _waitingForBundle = _holdingLiveSave = false;
        _waitingCopy = null;
        _copiedWaiting = null;
        _recoveryTimer?.Stop();
        _recoveryTimer = null;
        PetHousehold? read;
        try { read = Open(tries: 1); }
        catch (Exception e) when (e is IOException or UnauthorizedAccessException) { IsWaiting = true; return false; }
        if (IsWaiting) return false;
        if (read != null) Household = read;
        ShowJournalTrouble();

        _archiveCache.Clear();
        RefreshBundleServices();
        SaveGeneration++;
        BundleReplaced?.Invoke();
        Changed?.Invoke();
        return true;
    }

    private void ShowJournalTrouble()
    {
        if (UsesBundleFile && !IsWaiting && PetBundleStorage.JournalTrouble(_file!) is { } file)
            Household.Trouble = new(PetTroubleKind.Partly, Items: 1, File: file);
    }

    /// <summary>The selected pet from the last restore, until the caller has saved it in settings.</summary>
    public string? PendingKeyWidgetPet => UsesBundleFile && !IsWaiting && !HasPendingBundle ? PetBundleStorage.ReadSelection(_file!) : null;

    public void AcknowledgeKeyWidgetPet(string id)
    {
        if (PendingKeyWidgetPet == id) PetBundleStorage.ClearSelection(BundleFile);
    }

    internal string ReplaceBundle(byte[] bytes, string localSelected, Action<int>? checkpoint = null,
        PetHome? home = null, bool keepBackup = false)
    {
        var (files, selected) = PetBundle.Decode(bytes);
        var (household, active) = PetBundle.Validate(files, selected);
        if (!PetBundle.IsPetId(localSelected)) throw PetBundle.Invalid();
        if (IsWaiting || HasPendingBundle) throw new IOException("The pet save is unavailable.");
        files[PetBundle.Care] = JsonSerializer.SerializeToUtf8Bytes(household, Json);
        try
        {
            PetBundleStorage.Replace(BundleFile, files, JsonSerializer.SerializeToUtf8Bytes(Household, Json),
                selected, PendingKeyWidgetPet ?? localSelected, checkpoint, home, keepBackup);
        }
        catch (Exception e) when ((e is IOException or UnauthorizedAccessException) && HasPendingBundle)
        {
            WaitForBundle(holdingLiveSave: true);
            Changed?.Invoke();
            throw;
        }
        PublishBundle(household, active);
        return selected;
    }

    internal void FollowWriteFailed()
    {
        if (!HasPendingBundle) return;
        WaitForBundle(holdingLiveSave: true);
        Changed?.Invoke();
    }

    internal void PublishBundle(PetHousehold household, PetDesign? active)
    {
        Household = household;
        (_pet, _untilIdea, _savedAt, _damaged, IsWaiting) = (active, null, default, false, false);
        _watch = new();
        _archiveCache.Clear();
        _refusals.Clear();
        RefreshBundleServices();
        SaveGeneration++;
        BundleReplaced?.Invoke();
        Changed?.Invoke();
    }

    private void RefreshBundleServices()
    {
        if (!_usesAppServices) return;
        SongMoods.Use(Path.Combine(Path.GetDirectoryName(BundleFile)!, PetBundle.Moods));
        PetLibrary.Invalidate();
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
        var root = DataFile.Tree(text) as JsonObject ?? throw PetBundle.Invalid();
        RemoveBundleTrouble(root);
        text = root.ToJsonString();
        using var sanitized = JsonDocument.Parse(text);
        CheckBundleValues(sanitized.RootElement);
        var raw = JsonSerializer.Deserialize<PetHousehold>(text, BundleJson) ?? throw PetBundle.Invalid();
        if (raw.Pets.Values.Any(p => p == null || p.RecentCarries is not { Length: <= 4 }
            || p.RecentCarries.Any(t => t < 0 || t > DateTime.MaxValue.Ticks)
            || p.LastCrossingUtc < 0 || p.LastCrossingUtc > DateTime.MaxValue.Ticks
            || p.CrossingsToday is < 0 or > PetCrossingDiary.MostCounted) || raw.Kept?.Count > 1000) throw PetBundle.Invalid();
        var household = Parse(text, out var lost);
        household.Trouble = null;
        if (lost != 0 || household.Pets.Keys.Any(id => !PetBundle.IsPetId(id))
            || household.Current is { } current && !PetBundle.IsPetId(current)) throw PetBundle.Invalid();
        return household;
    }

    internal static void ValidateBundleMonth(string text, string month)
    {
        var entries = JsonSerializer.Deserialize<List<DiaryEntry>>(text, BundleJson);
        if (entries == null || entries.Count > 16000 || entries.Any(d => d?.Detail == null || d.Detail.Length > 16384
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
