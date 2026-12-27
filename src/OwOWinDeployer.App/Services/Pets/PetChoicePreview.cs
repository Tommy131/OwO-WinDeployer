using System.Buffers.Binary;
using System.Globalization;
using System.Text;

namespace OwOWinDeployer.App.Services.Pets;

internal sealed record PetChoicePreview(string Name, int Level, int DiaryDays)
{
    private const int MaxNameLength = 48, Prefix = 3;
    internal const int MaxBytes = Prefix + MaxNameLength * 4;
    private static readonly UTF8Encoding Utf8 = new(false, true);

    internal static PetChoicePreview? For(PetCare care, PetDesign design, DateOnly today)
    {
        var days = care.ChoiceDiaryDays(design.Id, today);
        var preview = new PetChoicePreview(care.DisplayName(design), care.Level(design.Id), Math.Min(days, ushort.MaxValue));
        return preview.Valid ? preview : null;
    }

    private bool Valid => Name.Length is > 0 and <= MaxNameLength && Name == Name.Trim()
        && !Name.EnumerateRunes().Any(r => Rune.GetUnicodeCategory(r) is UnicodeCategory.Control
            or UnicodeCategory.Format or UnicodeCategory.LineSeparator or UnicodeCategory.ParagraphSeparator)
        && Level >= 1 && Level <= PetCare.Levels.Length && DiaryDays is >= 0 and <= ushort.MaxValue;

    internal byte[]? Encode()
    {
        if (!Valid) return null;
        try
        {
            var bytes = new byte[Prefix + Utf8.GetByteCount(Name)];
            bytes[0] = (byte)Level;
            BinaryPrimitives.WriteUInt16LittleEndian(bytes.AsSpan(1), (ushort)DiaryDays);
            Utf8.GetBytes(Name, bytes.AsSpan(Prefix));
            return bytes;
        }
        catch (EncoderFallbackException) { return null; }
    }

    internal static PetChoicePreview? Read(ReadOnlySpan<byte> bytes)
    {
        if (bytes.Length is <= Prefix or > MaxBytes) return null;
        try
        {
            var preview = new PetChoicePreview(Utf8.GetString(bytes[Prefix..]), bytes[0], BinaryPrimitives.ReadUInt16LittleEndian(bytes[1..]));
            return preview.Valid ? preview : null;
        }
        catch (DecoderFallbackException) { return null; }
    }

    internal bool IsAheadOf(PetChoicePreview other) => Level >= other.Level && DiaryDays >= other.DiaryDays
        && (Level > other.Level || DiaryDays > other.DiaryDays);
}
