using System.IO;

namespace OwOWinDeployer.App.Services.Ftp;

public enum FtpConflictChoice
{
    Cancel,
    Overwrite,
    Skip,
    KeepBoth,
    /// <summary>Overwrite when the existing file is known to be older than the source, otherwise skip.</summary>
    OverwriteOlder,
}

/// <summary>One existing name in a destination folder.</summary>
public readonly record struct FtpExistingName(string Name, bool IsDir, long Size = 0, DateTime? Modified = null);

/// <summary>A planned file whose destination exists, with size and time of what is there.</summary>
public sealed record FtpConflict(FtpTransferRequest Request, long Size, DateTime? Modified)
{
    // Listings give whole seconds, and FAT drives only every other one.
    public bool TargetIsOlder => Request.SourceModified - Modified > TimeSpan.FromSeconds(2);
}

/// <summary>Finds planned files whose destination already exists, before anything is transferred, and applies the
/// user's answer to the plan. Lists each destination folder at most once.</summary>
public sealed class FtpConflicts
{
    private readonly string _root;
    private readonly bool _local;
    private readonly Func<string, Task<IReadOnlyList<FtpExistingName>>> _list;
    private readonly Dictionary<string, Folder?> _folders;
    private readonly StringComparer _names;

    private sealed record Folder(Dictionary<string, FtpExistingName> Files, HashSet<string> Dirs);

    /// <param name="root">The existing folder everything is written into.</param>
    /// <param name="local">Windows path rules (backslash, case-insensitive) instead of server rules.</param>
    public FtpConflicts(string root, bool local, Func<string, Task<IReadOnlyList<FtpExistingName>>> list)
    {
        _local = local;
        _names = local ? StringComparer.OrdinalIgnoreCase : StringComparer.Ordinal;
        _folders = new Dictionary<string, Folder?>(_names);
        _root = Trim(root);
        _list = list;
    }

    public async Task<IReadOnlyList<FtpConflict>> FindAsync(IEnumerable<FtpTransferRequest> plan)
    {
        var found = new List<FtpConflict>();
        foreach (var request in plan)
        {
            if (request.Kind != FtpTransferEntryKind.File) continue;
            var (parent, name) = Split(request.DestinationPath);
            if (await FolderAsync(parent).ConfigureAwait(false) is { } folder && folder.Files.TryGetValue(name, out var there))
                found.Add(new FtpConflict(request, there.Size, there.Modified));
        }
        return found;
    }

    /// <param name="choices">One answer for each of <paramref name="conflicts"/>, in the same order.</param>
    public IReadOnlyList<FtpTransferRequest> Apply(
        IReadOnlyList<FtpTransferRequest> plan, IReadOnlyList<FtpConflict> conflicts, IReadOnlyList<FtpConflictChoice> choices)
    {
        if (choices.Contains(FtpConflictChoice.Cancel)) return Array.Empty<FtpTransferRequest>();
        var hit = new Dictionary<FtpTransferRequest, FtpConflictChoice>(ReferenceEqualityComparer.Instance);
        for (var i = 0; i < conflicts.Count; i++)
            hit[conflicts[i].Request] = choices[i] != FtpConflictChoice.OverwriteOlder ? choices[i]
                : conflicts[i].TargetIsOlder ? FtpConflictChoice.Overwrite : FtpConflictChoice.Skip;
        var taken = new HashSet<string>(plan.Select(x => x.DestinationPath), _names);
        var result = new List<FtpTransferRequest>(plan.Count);
        foreach (var request in plan)
        {
            if (!hit.TryGetValue(request, out var choice)) result.Add(request);
            else if (choice == FtpConflictChoice.Overwrite) result.Add(request with { Conflict = FtpConflictPolicy.Overwrite });
            else if (choice == FtpConflictChoice.KeepBoth) result.Add(request with { DestinationPath = FreeName(request.DestinationPath, taken) });
        }
        return result;
    }

    private string FreeName(string path, HashSet<string> taken)
    {
        var (parent, name) = Split(path);
        var files = _folders[parent]!;
        var dot = name.LastIndexOf('.');
        var stem = dot > 0 ? name[..dot] : name;
        var extension = dot > 0 ? name[dot..] : "";
        for (var i = 2; ; i++)
        {
            var candidate = $"{stem} ({i}){extension}";
            if (files.Files.ContainsKey(candidate) || files.Dirs.Contains(candidate)) continue;
            var full = path[..^name.Length] + candidate;
            if (taken.Add(full)) return full;
        }
    }

    // A folder is only listed when its parent shows it exists, so new folders cost no round trip.
    private async Task<Folder?> FolderAsync(string path)
    {
        if (_folders.TryGetValue(path, out var known)) return known;
        Folder? folder = null;
        var exists = _names.Equals(path, _root);
        if (!exists && path.Length > _root.Length)
        {
            var (parent, name) = Split(path);
            exists = await FolderAsync(parent).ConfigureAwait(false) is { } above && above.Dirs.Contains(name);
        }
        if (exists)
        {
            var names = await _list(path.Length == 0 ? "/" : path).ConfigureAwait(false);
            var files = new Dictionary<string, FtpExistingName>(_names);
            foreach (var file in names.Where(x => !x.IsDir)) files[file.Name] = file;
            folder = new Folder(files,
                names.Where(x => x.IsDir).Select(x => x.Name).ToHashSet(_names));
        }
        return _folders[path] = folder;
    }

    private string Trim(string path) => _local ? path.TrimEnd('\\', '/') : path.TrimEnd('/');

    private (string Parent, string Name) Split(string path)
    {
        var at = _local ? path.LastIndexOfAny(['\\', '/']) : path.LastIndexOf('/');
        return at < 0 ? ("", path) : (Trim(path[..at]), path[(at + 1)..]);
    }
}
