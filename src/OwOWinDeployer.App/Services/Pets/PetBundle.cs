using System.Globalization;
using System.IO;
using System.Text;
using System.Text.Json;
using OwOWinDeployer.Core.I18n;

namespace OwOWinDeployer.App.Services.Pets;

public enum PetBundleProblem { Invalid, TooLarge, NewerVersion, ReadFailed, ActiveDesignUnavailable }

public sealed record PetBundleBackup(string File, DateTimeOffset Time, IReadOnlyList<string> PetNames);

public sealed class PetBundleException(PetBundleProblem reason) : IOException(reason.ToString())
{
    public PetBundleProblem Reason { get; } = reason;
    public string? MessageKey => Reason switch
    {
        PetBundleProblem.NewerVersion => "pets.err.format",
        PetBundleProblem.ActiveDesignUnavailable => "pets.follow.activeDesignUnavailable",
        _ => null,
    };
    public override string Message => MessageKey is { } key ? Localizer.T(key) : base.Message;
}

/// <summary>The transferable save. Pack and restore on the same thread that uses PetCare.</summary>
public static class PetBundle
{
    public const int MaxBytes = 32 * 1024 * 1024, MaxFiles = 2048;
    internal const int MaxSaveBytes = 4 * 1024 * 1024;
    internal const string Care = "pet-care.json", Moods = "song-moods.json", Selection = "pet-bundle-selection";
    private const int Magic = 0x4250574f, Format = 1, MaxPathBytes = 1024;
    internal const int MaxJournalBytes = MaxBytes + 4 * 1024 * 1024;
    private static readonly UTF8Encoding Utf8 = new(false, true);

    public static byte[] Pack(PetCare care, string keyWidgetPet, out IReadOnlyList<string> skippedDesigns)
    {
        var household = care.BundleHousehold();
        var files = PetBundleStorage.Capture(care.BundleFile, out skippedDesigns);
        files[Care] = household;
        Validate(files, keyWidgetPet);
        return Encode(files, keyWidgetPet);
    }

    internal static byte[] PackForFollow(string file, byte[] snapshot, string selected, out bool partial, bool keepActiveDesign = false)
    {
        var files = PetBundleStorage.Capture(file, out var skipped, skipUnreadableDesigns: true);
        var ids = files.Where(f => f.Key.StartsWith("pets\\", StringComparison.OrdinalIgnoreCase) && f.Key.Count(c => c == '\\') == 1)
            .Select(f => ReadDesign(f.Value!).Id).Concat(PetLibrary.BuiltInIds).ToHashSet(StringComparer.Ordinal);
        var household = PetCare.ParseBundleHousehold(DecodeText(snapshot));
        if (keepActiveDesign && (!ids.Contains(selected) || household.Current is { } active && !ids.Contains(active)))
            throw new PetBundleException(PetBundleProblem.ActiveDesignUnavailable);
        partial = skipped.Count != 0;
        if (!ids.Contains(selected)) { selected = "owl"; partial = true; }
        if (household.Current is { } current && !ids.Contains(current))
        {
            household.Current = selected;
            snapshot = JsonSerializer.SerializeToUtf8Bytes(household, PetCare.BundleJson);
            partial = true;
        }
        files[Care] = snapshot;
        Validate(files, selected);
        return Encode(files, selected);
    }

    public static string Restore(PetCare care, byte[] bytes, string localKeyWidgetPet)
        => care.ReplaceBundle(bytes, localKeyWidgetPet);

    public static IReadOnlyList<PetBundleBackup> Backups(string root) => PetBundleStorage.ListBackups(root);

    public static string RestoreBackup(PetCare care, string file, string localKeyWidgetPet)
    {
        var (files, selected) = PetBundleStorage.ReadBackup(Path.GetDirectoryName(care.BundleFile)!, file, detailsOnly: false);
        return Restore(care, Encode(files, selected), localKeyWidgetPet);
    }

    /// <summary>Call before any startup operation that reads or replaces pet files.</summary>
    public static bool RecoverAtStart(string dataRoot) => PetBundleStorage.TryRecover(Path.Combine(dataRoot, Care));

    internal static PetDesign ReadDesign(byte[] content) => PetDesign.Parse(DecodeText(content));

    internal static (PetHousehold Household, PetDesign? Active) Validate(Dictionary<string, byte[]?> files, string selected)
    {
        if (!IsPetId(selected) || !files.TryGetValue(Care, out var saved) || saved == null) throw Invalid();
        var ids = new HashSet<string>(PetLibrary.BuiltInIds, StringComparer.Ordinal);
        try
        {
            if (saved.Length > MaxSaveBytes) throw TooLarge();
            var household = PetCare.ParseBundleHousehold(DecodeText(saved));
            var active = PetLibrary.FindBuiltIn(household.Current);
            foreach (var (path, content) in files)
            {
                if (content == null) throw Invalid();
                if (content.Length > FileLimit(path)) throw TooLarge();
                if (path.Equals(Care, StringComparison.OrdinalIgnoreCase)) continue;
                var json = DecodeText(content);
                if (path.Equals(Moods, StringComparison.OrdinalIgnoreCase)) ValidateMoods(json);
                else if (path.StartsWith("pet-diary\\", StringComparison.OrdinalIgnoreCase))
                    PetCare.ValidateBundleMonth(json, Path.GetFileNameWithoutExtension(path));
                else
                {
                    var design = PetDesign.Parse(json);
                    if (path.Count(c => c == '\\') != 1) continue;
                    if (!ids.Add(design.Id) || !IsPetId(design.Id)) throw Invalid();
                    if (design.Id == household.Current) active = design;
                }
            }
            return (household, active);
        }
        catch (PetDesignException e) when (e.Reason == "format") { throw Newer(); }
        catch (Exception e) when (e is JsonException or PetDesignException or ArgumentException or FormatException or OverflowException)
        {
            throw Invalid();
        }
    }

    private static void ValidateMoods(string json)
    {
        var moods = JsonSerializer.Deserialize<Dictionary<string, string>>(json, PetCare.BundleJson);
        if (moods == null || moods.Count > 2000 || moods.Any(m => m.Key.Length != 24
            || m.Key.Any(c => !Uri.IsHexDigit(c)) || !Enum.GetNames<MusicMood>().Contains(m.Value))) throw Invalid();
    }

    internal static string DecodeText(byte[] bytes)
        => Utf8.GetString(bytes.AsSpan(bytes.AsSpan().StartsWith("\uFEFF"u8) ? 3 : 0));

    internal static bool IsPetId(string id) => id.Length is >= 3 and <= 32 && !id.EndsWith('\n')
        && PetDesign.IdPattern.IsMatch(id) && AppData.GroupOf($"pet-diary\\{id}\\2000-01.json") == AppData.Pets;

    internal static bool IsPath(string path)
    {
        if (path.Length > MaxPathBytes || AppData.GroupOf(path) != AppData.Pets) return false;
        if (!path.StartsWith("pet-diary\\", StringComparison.OrdinalIgnoreCase)) return true;
        var parts = path.Split('\\');
        return IsPetId(parts[1].ToLowerInvariant()) && DateOnly.TryParseExact(parts[2][..7] + "-01", "yyyy-MM-dd", CultureInfo.InvariantCulture,
            DateTimeStyles.None, out _);
    }

    internal static int FileLimit(string path) => path.EndsWith(PetLibrary.Extension, StringComparison.OrdinalIgnoreCase)
        ? PetDesign.MaxFileBytes : MaxSaveBytes;

    internal static byte[] Encode(Dictionary<string, byte[]?> files, string selected, bool journal = false)
    {
        if (files.Count > (journal ? 2 * MaxFiles + 1 : MaxFiles)) throw TooLarge();
        using var buffer = new MemoryStream();
        using var writer = new BinaryWriter(buffer);
        writer.Write(Magic);
        writer.Write(Format);
        Write(Utf8.GetBytes(selected));
        writer.Write(files.Count);
        foreach (var (path, content) in files)
        {
            Write(Utf8.GetBytes(path));
            if (content == null) writer.Write(-1);
            else Write(content);
        }
        return buffer.ToArray();

        void Write(byte[] data)
        {
            if (buffer.Length + sizeof(int) + data.Length > (journal ? MaxJournalBytes : MaxBytes)) throw TooLarge();
            writer.Write(data.Length);
            writer.Write(data);
        }
    }

    internal static (Dictionary<string, byte[]?> Files, string Selected) Decode(byte[] bytes, bool journal = false)
    {
        if (bytes.Length > (journal ? MaxJournalBytes : MaxBytes)) throw TooLarge();
        using var buffer = new MemoryStream(bytes, writable: false);
        using var reader = new BinaryReader(buffer);
        try
        {
            if (reader.ReadInt32() != Magic) throw Invalid();
            var format = reader.ReadInt32();
            if (format > Format) throw Newer();
            if (format != Format) throw Invalid();
            var selected = Utf8.GetString(Read(32));
            var count = reader.ReadInt32();
            if (count < 0) throw Invalid();
            if (count > (journal ? 2 * MaxFiles + 1 : MaxFiles)) throw TooLarge();
            var files = new Dictionary<string, byte[]?>(StringComparer.OrdinalIgnoreCase);
            for (var i = 0; i < count; i++)
            {
                var path = Utf8.GetString(Read(MaxPathBytes));
                if ((!IsPath(path) && !(journal && path == Selection)) || files.ContainsKey(path)) throw Invalid();
                var length = reader.ReadInt32();
                files.Add(path, journal && length == -1 ? null : ReadBody(length, journal ? MaxSaveBytes : FileLimit(path)));
            }
            if (buffer.Position != buffer.Length) throw Invalid();
            return (files, selected);
        }
        catch (Exception e) when (e is EndOfStreamException or DecoderFallbackException) { throw Invalid(); }

        byte[] Read(int max) => ReadBody(reader.ReadInt32(), max);
        byte[] ReadBody(int length, int max)
        {
            if (length < 0 || length > buffer.Length - buffer.Position) throw Invalid();
            if (length > max) throw TooLarge();
            return reader.ReadBytes(length);
        }
    }

    internal static PetBundleException Invalid() => new(PetBundleProblem.Invalid);
    internal static PetBundleException TooLarge() => new(PetBundleProblem.TooLarge);
    internal static PetBundleException Newer() => new(PetBundleProblem.NewerVersion);
}
