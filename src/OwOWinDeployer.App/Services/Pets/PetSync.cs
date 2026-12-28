using System.Buffers.Binary;
using System.IO;
using System.Security.Cryptography;
using System.Text;

namespace OwOWinDeployer.App.Services.Pets;

internal sealed class PetSync
{
    internal sealed record Part(string Path, int Size, byte[] Hash);
    internal const int ManifestLimit = 12 + (40 + 1024) * (PetBundle.MaxFiles + 1);
    private static readonly UTF8Encoding Utf8 = new(false, true);

    internal static Dictionary<string, byte[]?> Divide(byte[] bundle)
    {
        var (files, selected) = PetBundle.Decode(bundle);
        files.Add(PetBundle.Selection, Utf8.GetBytes(selected));
        return files;
    }

    internal static byte[] Assemble(Dictionary<string, byte[]?> parts)
    {
        var files = new Dictionary<string, byte[]?>(parts, StringComparer.OrdinalIgnoreCase);
        if (!files.Remove(PetBundle.Selection, out var selection) || selection == null) throw PetBundle.Invalid();
        return PetBundle.Encode(files.OrderBy(f => f.Key, StringComparer.OrdinalIgnoreCase)
            .ToDictionary(f => f.Key, f => f.Value, StringComparer.OrdinalIgnoreCase), PetBundle.DecodeText(selection));
    }

    internal static Part[] Describe(Dictionary<string, byte[]?> files) => files
        .OrderBy(f => f.Key, StringComparer.OrdinalIgnoreCase)
        .Select(f => new Part(f.Key, f.Value!.Length, SHA256.HashData(f.Value))).ToArray();

    internal static byte[] Manifest(long revision, Part[] parts)
    {
        using var buffer = new MemoryStream();
        using var writer = new BinaryWriter(buffer, Utf8);
        writer.Write(revision);
        writer.Write(parts.Length);
        foreach (var part in parts)
        {
            var path = Utf8.GetBytes(part.Path);
            writer.Write(path.Length);
            writer.Write(path);
            writer.Write(part.Size);
            writer.Write(part.Hash);
        }
        return buffer.ToArray();
    }

    internal static (long Revision, Part[] Parts) ReadManifest(byte[] bytes)
    {
        if (bytes.Length is < 12 or > ManifestLimit) throw PetBundle.Invalid();
        using var reader = new BinaryReader(new MemoryStream(bytes, writable: false), Utf8);
        var revision = reader.ReadInt64();
        var count = reader.ReadInt32();
        if (revision <= 0 || count is < 2 or > PetBundle.MaxFiles + 1) throw PetBundle.Invalid();
        var parts = new Part[count];
        var seen = new HashSet<string>(StringComparer.OrdinalIgnoreCase);
        long total = 16;
        for (var i = 0; i < count; i++)
        {
            var length = reader.ReadInt32();
            if (length is < 1 or > 1024) throw PetBundle.Invalid();
            var path = Utf8.GetString(reader.ReadBytes(length));
            var size = reader.ReadInt32();
            var hash = reader.ReadBytes(32);
            if (path == PetBundle.Selection)
            {
                if (size is < 3 or > 32) throw PetBundle.Invalid();
                total += size;
            }
            else
            {
                if (!PetBundle.IsPath(path) || path.Split('\\').Any(segment => segment.Length > 255)
                    || size <= 0 || size > PetBundle.FileLimit(path)) throw PetBundle.Invalid();
                total += size + length + 8;
            }
            if (!seen.Add(path) || hash.Length != 32 || total > PetBundle.MaxBytes) throw PetBundle.Invalid();
            parts[i] = new(path, size, hash);
        }
        if (reader.BaseStream.Position != bytes.Length || !seen.Contains(PetBundle.Selection) || !seen.Contains(PetBundle.Care))
            throw PetBundle.Invalid();
        return (revision, parts);
    }

    internal static bool Matches(Part part, byte[]? bytes) =>
        bytes?.Length == part.Size && SHA256.HashData(bytes).AsSpan().SequenceEqual(part.Hash);

    internal static byte[] Request(long revision, IReadOnlyList<int> missing)
    {
        var bytes = new byte[8 + 4 * missing.Count];
        BinaryPrimitives.WriteInt64LittleEndian(bytes, revision);
        for (var i = 0; i < missing.Count; i++)
            BinaryPrimitives.WriteInt32LittleEndian(bytes.AsSpan(8 + i * 4), missing[i]);
        return bytes;
    }

    internal static byte[] Supply(byte[] request, Part[] parts, Dictionary<string, byte[]?> files)
    {
        if ((request.Length - 8) % 4 != 0 || request.Length > 8 + 4 * parts.Length) throw PetBundle.Invalid();
        using var buffer = new MemoryStream();
        buffer.Write(request.AsSpan(0, 8));
        var last = -1;
        for (var at = 8; at < request.Length; at += 4)
        {
            var index = BinaryPrimitives.ReadInt32LittleEndian(request.AsSpan(at));
            if (index <= last || index >= parts.Length) throw PetBundle.Invalid();
            buffer.Write(files[parts[index].Path]!);
            last = index;
        }
        return buffer.ToArray();
    }

    internal static Dictionary<string, byte[]?> Accept(byte[] supply, Part[] parts, Dictionary<string, byte[]?> cached, int[] missing)
    {
        var files = new Dictionary<string, byte[]?>(cached, StringComparer.OrdinalIgnoreCase);
        var at = 8;
        foreach (var index in missing)
        {
            var part = parts[index];
            if (part.Size > supply.Length - at) throw PetBundle.Invalid();
            var body = supply.AsSpan(at, part.Size).ToArray();
            if (!Matches(part, body)) throw PetBundle.Invalid();
            files.Add(part.Path, body);
            at += part.Size;
        }
        if (at != supply.Length) throw PetBundle.Invalid();
        return files;
    }
}
