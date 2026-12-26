using System.IO.Compression;
using System.Text;
using System.Text.Json;
using OwOWinDeployer.Core.Config;

namespace OwOWinDeployer.Core.Backup;

public sealed class BackupRequest
{
    public required IReadOnlyList<Collected> Sources { get; init; }
    public bool IncludeSecrets { get; init; }
    public List<CustomEntry> Custom { get; init; } = new();
    public List<ExtensionList> Extensions { get; init; } = new();
    public List<string> Software { get; init; } = new();
}

public sealed record BackupReport(string File, BackupManifest Manifest, List<(string Path, string Reason)> Skipped)
{
    public int Redacted => Manifest.Files.Count(f => f.Redacted);
}

public static class BackupWriter
{
    public const long MaxFileSize = 100L * 1024 * 1024;
    internal const string ManifestName = "manifest.json";
    internal static readonly JsonSerializerOptions Json = new(CatalogLoader.Json) { WriteIndented = true };

    public static string FileName(bool automatic)
        => $"OwO-{(automatic ? "auto" : "backup")}-{Environment.MachineName}-{DateTime.Now:yyyyMMdd-HHmmss}.zip";

    public static BackupReport Create(string zipFile, BackupRequest request, PathTokens tokens)
    {
        var manifest = new BackupManifest
        {
            Machine = Environment.MachineName,
            CreatedAt = DateTime.Now,
            IncludesSecrets = request.IncludeSecrets,
            Custom = request.Custom,
            Extensions = request.Extensions,
            Software = request.Software,
            AppFormat = request.Sources.Any(s => s.Transform is not null) ? BackupManifest.CurrentAppFormat : 0,
        };
        var skipped = new List<(string, string)>();
        Directory.CreateDirectory(Path.GetDirectoryName(Path.GetFullPath(zipFile))!);
        var partial = zipFile + ".partial";   // a backup that stopped halfway must not look like a backup

        using (var zip = new ZipArchive(File.Create(partial), ZipArchiveMode.Create))
        {
            var written = new HashSet<string>(StringComparer.OrdinalIgnoreCase);
            void Add(string source, string path, byte[] content, bool redacted, List<string>? keys)
            {
                var name = $"files/{manifest.Files.Count + 1:D5}";
                using (var stream = zip.CreateEntry(name).Open()) stream.Write(content);
                manifest.Files.Add(new BackupFile { Entry = name, Path = tokens.Tokenize(path), Source = source, Size = content.Length, Redacted = redacted, Keys = keys, Modified = ModifiedUtc(path) });
            }

            foreach (var source in request.Sources)
            {
                foreach (var file in source.Files.Where(f => request.IncludeSecrets || !f.Sensitive))
                {
                    if (!written.Add(file.Path)) continue;
                    if (file.Size > MaxFileSize) { skipped.Add((file.Path, "tooLarge")); continue; }
                    // The app's data goes in through its own groups only, which take the secrets out.
                    if (source.Transform is null && tokens.InAppData(file.Path)) { skipped.Add((file.Path, "appData")); continue; }
                    try
                    {
                        var bytes = Content.ReadAll(file.Path);
                        // The user's own picks go as they are: a masked file would be useless when restored.
                        byte[]? masked;
                        if (source.Transform is { } transform)
                        {
                            if (transform(file.Path, bytes, request.IncludeSecrets) is not { } made) { skipped.Add((file.Path, "unreadable")); continue; }
                            masked = made.AsSpan().SequenceEqual(bytes) ? null : made;
                        }
                        else masked = request.IncludeSecrets || source.Custom is not null ? null : Content.Redact(file.Path, bytes);
                        Add(source.Source, file.Path, masked ?? bytes, masked is not null, null);
                    }
                    catch (Exception e) when (e is IOException or UnauthorizedAccessException) { skipped.Add((file.Path, e.Message)); }
                }

                foreach (var section in source.Sections)
                {
                    if (JsonSections.Extract(section.File, section.Keys) is not { } part) continue;
                    var text = JsonSections.Text(part);
                    var (masked, count) = request.IncludeSecrets ? (text, 0) : Secrets.Redact(text);
                    Add(source.Source, section.File, Encoding.UTF8.GetBytes(masked), count > 0, section.Keys);
                }

                manifest.Links.AddRange(source.Links.Select(l => new BackupLink
                    { Path = tokens.Tokenize(l.Path), Target = tokens.Tokenize(l.Target), Source = source.Source }));
            }

            using var entry = zip.CreateEntry(ManifestName).Open();
            JsonSerializer.Serialize(entry, manifest, Json);
        }

        File.Move(partial, zipFile, true);
        return new BackupReport(zipFile, manifest, skipped);
    }

    private static DateTime? ModifiedUtc(string path)
    {
        try { return File.Exists(path) ? File.GetLastWriteTimeUtc(path) : null; }
        catch (Exception e) when (e is IOException or UnauthorizedAccessException) { return null; }
    }

    public static BackupManifest ReadManifest(string zipFile)
    {
        using var zip = ZipFile.OpenRead(zipFile);
        var entry = zip.GetEntry(ManifestName) ?? throw new InvalidDataException("not a backup: no manifest");
        using var stream = entry.Open();
        var manifest = JsonSerializer.Deserialize<BackupManifest>(stream, Json) ?? throw new InvalidDataException("empty manifest");
        if (manifest.Schema > BackupManifest.CurrentSchema) throw new InvalidDataException("made by a newer version");
        return manifest;
    }

    /// <summary>Deletes all but the newest <paramref name="keep"/> files matching the pattern.</summary>
    public static void Prune(string folder, string pattern, int keep)
    {
        if (!Directory.Exists(folder)) return;
        foreach (var old in new DirectoryInfo(folder).GetFiles(pattern).OrderByDescending(f => f.LastWriteTimeUtc).Skip(keep))
        {
            try { old.Delete(); }
            catch (Exception e) when (e is IOException or UnauthorizedAccessException) { }
        }
    }
}
