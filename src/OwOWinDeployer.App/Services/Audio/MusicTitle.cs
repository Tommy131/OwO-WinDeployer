using System.Buffers.Binary;
using System.Globalization;
using System.Text;

namespace OwOWinDeployer.App.Services.Audio;

internal sealed record MusicTitle(string Title, string Artist)
{
    internal const int MaxSize = 512;
    private const byte Version = 1;
    internal const byte Kind = 7;
    private const int HeaderSize = 4;
    private static readonly UTF8Encoding Utf8 = new(false, true);

    internal static MusicTitle? Clean(string? title, string? artist)
    {
        var budget = MaxSize - HeaderSize;
        var name = CleanText(title, ref budget);
        if (name.Length == 0) return null;
        return new(name, CleanText(artist, ref budget));
    }

    private static string CleanText(string? value, ref int remaining)
    {
        if (value == null || remaining == 0) return "";
        var text = new StringBuilder();
        foreach (var rune in value.Trim().EnumerateRunes())
        {
            if (Rune.GetUnicodeCategory(rune) is UnicodeCategory.Control or UnicodeCategory.Format
                or UnicodeCategory.LineSeparator or UnicodeCategory.ParagraphSeparator) continue;
            if (rune.Utf8SequenceLength > remaining) break;
            text.Append(rune.ToString());
            remaining -= rune.Utf8SequenceLength;
        }
        return text.ToString().Trim();
    }

    internal static byte[] Encode(MusicTitle? title)
    {
        title = Clean(title?.Title, title?.Artist);
        var name = title?.Title ?? "";
        var artist = title?.Artist ?? "";
        var count = Utf8.GetByteCount(name);
        var bytes = new byte[HeaderSize + count + Utf8.GetByteCount(artist)];
        bytes[0] = Version;
        bytes[1] = Kind;
        BinaryPrimitives.WriteUInt16LittleEndian(bytes.AsSpan(2), (ushort)count);
        Utf8.GetBytes(name, bytes.AsSpan(HeaderSize));
        Utf8.GetBytes(artist, bytes.AsSpan(HeaderSize + count));
        return bytes;
    }

    internal static bool TryParse(ReadOnlySpan<byte> bytes, out MusicTitle? title)
    {
        title = null;
        if (bytes.Length is < HeaderSize or > MaxSize || bytes[0] != Version || bytes[1] != Kind) return false;
        var length = BinaryPrimitives.ReadUInt16LittleEndian(bytes[2..]);
        var text = bytes[HeaderSize..];
        if (length == 0) return text.IsEmpty;
        if (length > text.Length) return false;
        try
        {
            title = Clean(Utf8.GetString(text[..length]), Utf8.GetString(text[length..]));
            return title != null;
        }
        catch (DecoderFallbackException) { return false; }
    }
}
