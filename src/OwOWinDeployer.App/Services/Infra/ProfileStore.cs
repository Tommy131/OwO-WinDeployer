using System.Buffers;
using System.Buffers.Binary;
using System.Globalization;
using System.IO;
using System.Runtime.InteropServices;
using System.Text;
using System.Text.Json;
using System.Text.Json.Serialization;
using System.Windows.Media;
using System.Windows.Media.Imaging;
using OwOWinDeployer.App.Services.Link;

namespace OwOWinDeployer.App.Services.Infra;

internal sealed class ProfileStore
{
    internal const int PictureSide = 256;
    internal const int MaxPictureBytes = 512 * 1024;
    internal const int MaxMessageBytes = ((MaxPictureBytes + 2) / 3) * 4 + 2048;
    private const int MaxNameCodeUnits = 256;
    // Keep an untrusted peer from setting the version clock arbitrarily far ahead.
    private const long MaxClockLead = 7 * TimeSpan.TicksPerDay;

    // The existing profile.json already uses these Name and Picture fields (PNG as base64).
    private sealed record Data(string? Name, byte[]? Picture, long Modified = 0);
    private sealed record Snapshot(Data Data, BitmapSource? Picture);
    private static readonly JsonSerializerOptions WireJson = new()
    {
        RespectRequiredConstructorParameters = true,
        AllowDuplicateProperties = false,
        UnmappedMemberHandling = JsonUnmappedMemberHandling.Disallow,
        MaxDepth = 2,
    };

    private readonly object _gate = new();
    private readonly string _path;
    private readonly TimeProvider _clock;
    private Snapshot _current;

    internal ProfileStore(string path, TimeProvider? clock = null)
    {
        _path = path;
        _clock = clock ?? TimeProvider.System;
        _current = Read() ?? new(new(null, null), null);
    }

    internal (string? Name, BitmapSource? Picture) Profile
    {
        get { lock (_gate) return (_current.Data.Name, _current.Picture); }
    }

    internal event Action? Changed;
    internal event Action? LocallyChanged;

    internal void Save(string? name, BitmapSource? picture, bool editName = true, bool editPicture = true)
    {
        lock (_gate)
        {
            var old = _current;
            name = editName ? UserProfile.Clean(name) : old.Data.Name;
            if (!IsValidName(name)) throw new ArgumentException("Invalid nickname", nameof(name));
            if (!editPicture) picture = old.Picture;
            var png = ReferenceEquals(picture, old.Picture) ? old.Data.Picture : Encode(picture);
            if (name == old.Data.Name && png.AsSpan().SequenceEqual(old.Data.Picture)) return;
            // Advance beyond every accepted edit even if the local clock is slower or was set back.
            var modified = Math.Max(_clock.GetUtcNow().UtcTicks, old.Data.Modified + 1);
            Commit(new(name, png, modified), picture);
        }
        LocallyChanged?.Invoke();
        Changed?.Invoke();
    }

    internal byte[]? Export()
    {
        lock (_gate)
            return _current.Data.Modified == 0 ? null : JsonSerializer.SerializeToUtf8Bytes(_current.Data);
    }

    internal bool TryApply(byte[] message, CancellationToken permission = default)
    {
        if (message.Length is 0 or > MaxMessageBytes || permission.IsCancellationRequested) return false;
        Data? data;
        BitmapSource? picture;
        try
        {
            data = JsonSerializer.Deserialize<Data>(message, WireJson);
            if (data == null || data.Modified <= 0 || data.Modified > _clock.GetUtcNow().UtcTicks + MaxClockLead
                || !IsValidName(data.Name)) return false;
            picture = Decode(data.Picture);
        }
        catch (Exception ex) when (IsReadError(ex)) { return false; }

        lock (_gate)
        {
            if (permission.IsCancellationRequested || Compare(data, _current.Data) <= 0) return false;
            Commit(data, picture);
        }
        Changed?.Invoke();
        return true;
    }

    private static int Compare(Data a, Data b)
    {
        var result = a.Modified.CompareTo(b.Modified);
        if (result != 0) return result;
        // Simultaneous edits converge on the same value regardless of arrival order.
        result = string.CompareOrdinal(a.Name, b.Name);
        return result != 0 ? result : a.Picture.AsSpan().SequenceCompareTo(b.Picture);
    }

    private void Commit(Data data, BitmapSource? picture)
    {
        LinkState.Write(_path, JsonSerializer.SerializeToUtf8Bytes(data));
        _current = new(data, picture);
    }

    private Snapshot? Read()
    {
        try
        {
            using var file = File.OpenRead(_path);
            if (file.Length > MaxMessageBytes || JsonSerializer.Deserialize<Data>(file) is not { } data) return null;
            var name = UserProfile.Clean(data.Name);
            if (!IsValidName(name)) name = null;
            BitmapSource? picture = null;
            try { picture = Decode(data.Picture); }
            catch (Exception ex) when (IsReadError(ex)) { }

            var modified = data.Modified is > 0 && data.Modified <= DateTime.MaxValue.Ticks ? data.Modified : 0;
            if (modified == 0 && (name != null || picture != null))
                modified = File.GetLastWriteTimeUtc(_path).Ticks;
            return new(new(name, picture == null ? null : data.Picture, modified), picture);
        }
        catch (Exception ex) when (IsReadError(ex) || ex is UnauthorizedAccessException) { return null; }
    }

    internal static bool IsValidName(string? name)
    {
        if (name == null) return true;
        if (name.Length is 0 or > MaxNameCodeUnits || name != name.Trim()
            || new StringInfo(name).LengthInTextElements > UserProfile.LongestName) return false;
        var chars = name.AsSpan();
        while (!chars.IsEmpty)
        {
            if (Rune.DecodeFromUtf16(chars, out var rune, out var used) != OperationStatus.Done) return false;
            var category = Rune.GetUnicodeCategory(rune);
            if (category is UnicodeCategory.Control or UnicodeCategory.LineSeparator or UnicodeCategory.ParagraphSeparator
                || category == UnicodeCategory.Format && rune.Value is not (0x200C or 0x200D or >= 0xE0020 and <= 0xE007F))
                return false;
            chars = chars[used..];
        }
        return true;
    }

    private static byte[]? Encode(BitmapSource? picture)
    {
        if (picture == null) return null;
        var encoder = new PngBitmapEncoder();
        encoder.Frames.Add(BitmapFrame.Create(new FormatConvertedBitmap(picture, PixelFormats.Bgra32, null, 0)));
        using var stream = new MemoryStream();
        encoder.Save(stream);
        return stream.ToArray();
    }

    private static BitmapSource? Decode(byte[]? png)
    {
        if (png == null) return null;
        // All saved avatars are PNG. Check IHDR before giving the bytes to the Windows decoder.
        ReadOnlySpan<byte> signatureAndHeader = [137, 80, 78, 71, 13, 10, 26, 10, 0, 0, 0, 13, 73, 72, 68, 82];
        if (png.Length is < 33 or > MaxPictureBytes || !png.AsSpan().StartsWith(signatureAndHeader))
            throw new InvalidDataException("Invalid avatar PNG");
        var width = BinaryPrimitives.ReadUInt32BigEndian(png.AsSpan(16));
        var height = BinaryPrimitives.ReadUInt32BigEndian(png.AsSpan(20));
        if (width is 0 or > PictureSide || height != width)
            throw new InvalidDataException("Invalid avatar dimensions");

        using var stream = new MemoryStream(png, writable: false);
        var frame = new PngBitmapDecoder(stream, BitmapCreateOptions.IgnoreColorProfile, BitmapCacheOption.OnLoad).Frames[0];
        if (frame.PixelWidth != width || frame.PixelHeight != height)
            throw new InvalidDataException("Invalid avatar dimensions");
        var bitmap = new FormatConvertedBitmap(frame, PixelFormats.Bgra32, null, 0);
        var stride = bitmap.PixelWidth * 4;
        var pixels = new byte[stride * bitmap.PixelHeight];
        bitmap.CopyPixels(pixels, stride, 0);
        var picture = BitmapSource.Create(bitmap.PixelWidth, bitmap.PixelHeight, 96, 96, PixelFormats.Bgra32, null, pixels, stride);
        picture.Freeze();
        return picture;
    }

    private static bool IsReadError(Exception ex) => ex is IOException or InvalidDataException or JsonException or FormatException
        or NotSupportedException or ArgumentException or InvalidOperationException or OverflowException or COMException;
}
