using System.Buffers.Binary;
using System.IO;
using System.Security.Cryptography;
using System.Text;
using System.Text.Json;

namespace OwOWinDeployer.App.Services.Pets;

internal static partial class PetBundleStorage
{
    private static bool SameCopyFile(string root, string path, byte[]? content)
    {
        var target = Target(root, path);
        if (content == null) return !Exists(target);
        if (!Exists(target) || new FileInfo(target).Length != content.Length) return false;
        using var local = File.OpenRead(target);
        using var remote = new MemoryStream(content, writable: false);
        return Same(local, remote);
    }

    internal static bool CopyRemovesDesign(string file, Dictionary<string, byte[]?> files) =>
        SavePaths(Root(file)).Any(p => IsActiveDesign(p) && !files.ContainsKey(p));

    internal static PetDesign? FindCopyDesign(string file, string id)
    {
        var root = Root(file);
        foreach (var path in SavePaths(root).Where(IsActiveDesign))
            try
            {
                if (Read(Target(root, path), PetDesign.MaxFileBytes) is { } body && PetBundle.ReadDesign(body) is { } design
                    && design.Id == id) return design;
            }
            catch (Exception e) when (PetCare.KeptSaveError(e)) { }
        return null;
    }

    internal static bool CanAddCopyDesign(string file, byte[] bytes, int householdBytes)
    {
        var files = Capture(file, out _);
        return files.Count < PetBundle.MaxFiles - 2
            && files.Sum(p => (long)p.Value!.Length + 8 + Encoding.UTF8.GetByteCount(p.Key)) + bytes.Length
                < PetBundle.MaxBytes - householdBytes - 1024;
    }

    internal static string InstallCopyDesign(string file, PetDesign design, bool beside)
    {
        var root = Root(file);
        if (FindCopyDesign(file, design.Id) is { } old && old.Source != design.Source)
        {
            if (beside)
            {
                var id = design.Id[..Math.Min(design.Id.Length, 19)].TrimEnd('-') + "-" + Guid.NewGuid().ToString("N")[..12];
                design = PetDesign.Parse(System.Text.RegularExpressions.Regex.Replace(design.Source,
                    "\"id\"\\s*:\\s*\"[^\"]+\"", _ => "\"id\":" + JsonSerializer.Serialize(id),
                    System.Text.RegularExpressions.RegexOptions.None, TimeSpan.FromSeconds(1)));
            }
            else
            {
                var history = $"pets\\replaced\\{Guid.NewGuid():N}{PetLibrary.Extension}";
                Put(root, Target(root, history), Encoding.UTF8.GetBytes(old.Source));
                RemoveCopyDesign(file, old.Id);
            }
        }
        Put(root, Target(root, $"pets\\{design.Id}{PetLibrary.Extension}"), Encoding.UTF8.GetBytes(design.Source));
        return design.Id;
    }

    internal static bool RemoveCopyDesign(string file, string id)
    {
        var root = Root(file);
        foreach (var path in SavePaths(root).Where(IsActiveDesign))
        {
            var target = Target(root, path);
            if (Read(target, PetDesign.MaxFileBytes) is not { } bytes || PetBundle.ReadDesign(bytes).Id != id) continue;
            Put(root, target, null);
            return true;
        }
        return false;
    }

    internal static void SetCopySongMood(string root, string key, MusicMood? mood)
    {
        var path = Target(root, PetBundle.Moods);
        var bytes = Read(path, PetBundle.MaxSaveBytes);
        var moods = bytes == null ? new() : JsonSerializer.Deserialize<Dictionary<string, string>>(bytes, PetCare.BundleJson) ?? new();
        if (mood == null) moods.Remove(key);
        else
        {
            if (moods.Count >= 2000 && !moods.ContainsKey(key)) moods.Remove(moods.Keys.First());
            moods[key] = mood.Value.ToString();
        }
        Put(root, path, JsonSerializer.SerializeToUtf8Bytes(moods));
    }

    internal static long NextCopyRevision(string root, Guid ticket)
    {
        var path = Target(root, "pet-follow.sequence");
        var before = Read(path, 24);
        var revision = before?.Length == 24 && new Guid(before.AsSpan(0, 16)) == ticket
            ? checked(BinaryPrimitives.ReadInt64LittleEndian(before.AsSpan(16)) + 1) : 1;
        var bytes = new byte[24];
        ticket.TryWriteBytes(bytes);
        BinaryPrimitives.WriteInt64LittleEndian(bytes.AsSpan(16), revision);
        Put(root, path, bytes);
        return revision;
    }

    private static string SyncBasePath(string root, string peer, bool previous) =>
        SyncCandidatePath(root, peer, previous ? ".previous" : ".current");

    private static string SyncCandidatePath(string root, string peer, string suffix) =>
        Target(root, "pet-follow-base-" + Convert.ToHexString(SHA256.HashData(Encoding.UTF8.GetBytes(peer))) + suffix);

    internal static string SyncCandidateHash(byte[] bytes) => Convert.ToHexString(SHA256.HashData(bytes));

    internal static void WriteSyncCandidate(string root, string peer, byte[] bytes, bool offered)
        => WriteSyncEntry(root, SyncCandidatePath(root, peer, offered ? ".offered" : ".incoming"), bytes);

    internal static byte[][] RecoveryBases(string root, string peer, string? installedHash, bool includeOffer)
    {
        var candidates = ReadSyncBases(root, peer).ToList();
        try
        {
            if (installedHash != null && ReadSyncEntry(SyncCandidatePath(root, peer, ".incoming")) is { } incoming
                && SyncCandidateHash(incoming) == installedHash) candidates.Insert(0, incoming);
            if (includeOffer && ReadSyncEntry(SyncCandidatePath(root, peer, ".offered")) is { } offered)
                candidates.Insert(0, offered);
        }
        catch (Exception e) when (PetCare.KeptSaveError(e)) { }
        return candidates.DistinctBy(SyncCandidateHash).Take(2).ToArray();
    }

    internal static byte[][] ReadSyncBases(string root, string peer)
    {
        var bases = new List<byte[]>();
        foreach (var previous in new[] { false, true })
            try
            {
                if (ReadSyncEntry(SyncBasePath(root, peer, previous)) is { } bytes)
                    bases.Add(bytes);
            }
            catch (Exception e) when (PetCare.KeptSaveError(e)) { }
        return bases.ToArray();
    }

    internal static void RememberSyncBase(string root, string peer, byte[] bytes)
    {
        var current = SyncBasePath(root, peer, false);
        byte[]? prior;
        try { prior = ReadSyncEntry(current); }
        catch (PetBundleException) { prior = null; }
        if (prior != null)
        {
            if (prior.AsSpan().SequenceEqual(bytes)) return;
            WriteSyncEntry(root, SyncBasePath(root, peer, true), prior);
        }
        WriteSyncEntry(root, current, bytes);
    }

    private static byte[]? ReadSyncEntry(string path)
    {
        if (Read(path, PetBundle.MaxBytes + 32) is not { Length: > 32 } record
            || !record.AsSpan(0, 32).SequenceEqual(SHA256.HashData(record.AsSpan(32)))) return null;
        return record[32..];
    }

    private static void WriteSyncEntry(string root, string path, byte[] bytes) => PutFile(root, path, stream =>
    {
        stream.Write(SHA256.HashData(bytes));
        stream.Write(bytes);
    });
}
