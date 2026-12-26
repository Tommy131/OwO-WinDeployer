using System.Text.Json;
using OwOWinDeployer.Core.DiskClean;

namespace OwOWinDeployer.Core.Engine;

/// <summary>What an unpacked program put into its folder. It lies in that folder, one file per program, and lets
/// an uninstall or a cancelled install take back exactly that when the folder holds other things as well.</summary>
public sealed class InstallRecord
{
    private const string Prefix = ".owowindeployer-";

    public string Id { get; set; } = "";

    /// <summary>The folder was missing or empty before the first install, so all of it came with the program.</summary>
    public bool Created { get; set; }

    /// <summary>Relative paths of the files the program added. Files that were there before are not in it.</summary>
    public List<string> Files { get; set; } = new();

    private string _folder = "";
    private bool _folderWasThere, _keep;
    private readonly List<string> _added = new();

    /// <summary>Look at the folder before anything is written. <paramref name="updating"/>: the program is already in
    /// there; without a record, nobody can tell its files from others any more, so none is started.</summary>
    public static InstallRecord Begin(string id, string folder, bool updating)
    {
        var before = Load(id, folder);
        var record = before ?? new InstallRecord { Id = id, Created = IsMissingOrEmpty(folder) };
        record._folder = folder;
        record._folderWasThere = Directory.Exists(folder);
        record._keep = before != null || record.Created || !updating;
        return record;
    }

    public static InstallRecord? Load(string id, string folder)
    {
        try
        {
            var file = FileOf(id, folder);
            return File.Exists(file) ? JsonSerializer.Deserialize<InstallRecord>(File.ReadAllText(file)) : null;
        }
        catch (Exception e) when (e is JsonException or IOException or UnauthorizedAccessException) { return null; }
    }

    public static bool IsMissingOrEmpty(string folder)
    {
        try { return !Directory.Exists(folder) || !Directory.EnumerateFileSystemEntries(folder).Any(); }
        catch (Exception e) when (e is IOException or UnauthorizedAccessException) { return false; }
    }

    /// <summary>Another program unpacked by this app shares the folder.</summary>
    public static bool HasOthers(string id, string folder)
        => Directory.EnumerateFiles(folder, Prefix + "*.json")
            .Any(f => !Path.GetFileName(f).Equals(Path.GetFileName(FileOf(id, folder)), StringComparison.OrdinalIgnoreCase));

    /// <summary>Copy a file into the folder and remember it if it is new there.</summary>
    public void Copy(string source, string relative)
    {
        var target = Path.Combine(_folder, relative);
        var isNew = !File.Exists(target);
        if (isNew) _added.Add(relative);
        Directory.CreateDirectory(Path.GetDirectoryName(target)!);
        File.Copy(source, target, overwrite: true);
    }

    public void Save()
    {
        if (!_keep) return;
        Files = Files.Union(_added, StringComparer.OrdinalIgnoreCase).ToList();
        try { File.WriteAllText(FileOf(Id, _folder), JsonSerializer.Serialize(this)); }
        catch (Exception e) when (e is IOException or UnauthorizedAccessException) { /* the uninstall is then more careful */ }
    }

    /// <summary>Take back what this run added; everything that was there before stays.</summary>
    public void RollBack()
    {
        DeleteFiles(_added);
        RemoveEmptyFolders(_added);
        if (_folderWasThere || !IsMissingOrEmpty(_folder)) return;
        try { if (Directory.Exists(_folder)) Directory.Delete(_folder); }
        catch (Exception e) when (e is IOException or UnauthorizedAccessException) { }
    }

    /// <summary>Paths of the files on record that still exist, with the record itself.</summary>
    public List<string> ExistingFiles(string folder)
        => Files.Select(f => Inside(folder, f)).OfType<string>().Append(FileOf(Id, folder)).Where(File.Exists).ToList();

    public void RemoveEmptyFolders(string folder)
    {
        _folder = folder;
        RemoveEmptyFolders(Files);
    }

    private void DeleteFiles(IEnumerable<string> relative)
    {
        foreach (var file in relative)
            try { File.Delete(Path.Combine(_folder, file)); }
            catch (Exception e) when (e is IOException or UnauthorizedAccessException) { }
    }

    private void RemoveEmptyFolders(IEnumerable<string> relative)
    {
        var folders = new HashSet<string>(StringComparer.OrdinalIgnoreCase);
        foreach (var file in relative)
            for (var dir = Path.GetDirectoryName(file); !string.IsNullOrEmpty(dir); dir = Path.GetDirectoryName(dir)) folders.Add(dir);
        foreach (var dir in folders.OrderByDescending(d => d.Length))
        {
            if (Inside(_folder, dir) is not { } full) continue;
            try { if (Directory.Exists(full) && IsMissingOrEmpty(full)) Directory.Delete(full); }
            catch (Exception e) when (e is IOException or UnauthorizedAccessException) { }
        }
    }

    /// <summary>Null for a path that leads out of the folder: the record is a file anybody can edit.</summary>
    private static string? Inside(string folder, string relative)
    {
        var full = Path.GetFullPath(Path.Combine(folder, relative));
        return PathGuard.IsSameOrUnder(full, folder) && !PathGuard.IsSameOrUnder(folder, full) ? full : null;
    }

    private static string FileOf(string id, string folder) => Path.Combine(folder, Prefix + id + ".json");
}
