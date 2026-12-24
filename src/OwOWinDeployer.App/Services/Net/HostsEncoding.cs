using System.Runtime.InteropServices;
using System.Text;

namespace OwOWinDeployer.App.Services.Net;

/// <summary>
/// Reads and writes a hosts file in the encoding it already uses. Windows reads hosts as the system
/// ANSI code page unless the file is UTF-8, so a GBK file must be written back as GBK or its comments
/// turn into garbage. Detection needs no extra package: strict UTF-8 first, the ANSI code page through
/// <c>MultiByteToWideChar(CP_ACP)</c> otherwise.
/// </summary>
internal static class HostsEncoding
{
    /// <summary>0 is CP_ACP, the code page of this computer. Tests set another one on their own thread, so that what
    /// a Chinese Windows does is also checked on an English one.</summary>
    [ThreadStatic] internal static uint AnsiCodePage;

    public readonly record struct Decoded(string Text, bool Utf8);

    public static Decoded Decode(byte[] bytes)
    {
        if (bytes.Length == 0) return new Decoded("", true);
        var start = 0;
        var bom = bytes.Length >= 3 && bytes[0] == 0xEF && bytes[1] == 0xBB && bytes[2] == 0xBF;
        if (bom) start = 3;

        var utf8 = new UTF8Encoding(encoderShouldEmitUTF8Identifier: false, throwOnInvalidBytes: true);
        try { return new Decoded(utf8.GetString(bytes, start, bytes.Length - start), true); }
        catch (DecoderFallbackException) { /* not UTF-8 — fall through to the ANSI code page */ }

        return new Decoded(FromAcp(bytes), false);
    }

    /// <summary>Bytes for <paramref name="text"/> in the encoding the file already had. A file that was
    /// UTF-8 keeps its BOM when it had one.</summary>
    public static byte[] Encode(string text, bool utf8, bool withBom)
    {
        if (utf8)
        {
            var body = new UTF8Encoding(false).GetBytes(text);
            if (!withBom) return body;
            var all = new byte[3 + body.Length];
            all[0] = 0xEF; all[1] = 0xBB; all[2] = 0xBF;
            body.CopyTo(all, 3);
            return all;
        }
        return ToAcp(text);
    }

    private static string FromAcp(byte[] bytes)
    {
        if (bytes.Length == 0) return "";
        var needed = MultiByteToWideChar(AnsiCodePage, 0, bytes, bytes.Length, null, 0);
        if (needed <= 0) return Encoding.Latin1.GetString(bytes);
        var chars = new char[needed];
        MultiByteToWideChar(AnsiCodePage, 0, bytes, bytes.Length, chars, chars.Length);
        return new string(chars);
    }

    private static byte[] ToAcp(string text)
    {
        if (text.Length == 0) return Array.Empty<byte>();
        var needed = WideCharToMultiByte(AnsiCodePage, 0, text, text.Length, null, 0, nint.Zero, nint.Zero);
        if (needed <= 0) return Encoding.Latin1.GetBytes(text);
        var bytes = new byte[needed];
        WideCharToMultiByte(AnsiCodePage, 0, text, text.Length, bytes, bytes.Length, nint.Zero, nint.Zero);
        return bytes;
    }

    [DllImport("kernel32.dll", CharSet = CharSet.Unicode)]
    private static extern int MultiByteToWideChar(uint codePage, uint flags, byte[] bytes, int byteCount, char[]? chars, int charCount);

    [DllImport("kernel32.dll", CharSet = CharSet.Unicode)]
    private static extern int WideCharToMultiByte(uint codePage, uint flags, string chars, int charCount, byte[]? bytes, int byteCount, nint defaultChar, nint usedDefaultChar);
}
