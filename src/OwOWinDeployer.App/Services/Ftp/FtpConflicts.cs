using System.IO;

namespace OwOWinDeployer.App.Services.Ftp;

public enum FtpConflictChoice
{
    Cancel,
    Overwrite,
    Skip,
    KeepBoth,
}

/// <summary>One existing name in a destination folder.</summary>
public readonly record struct FtpExistingName(string Name, bool IsDir);

/// <summary>Finds planned files whose destination already exists, before anything is transferred, and applies the
/// user's answer to the plan. Lists each destination folder at most once.</summary>
public sealed class FtpConflicts
{
    private readonly string _root;
    private readonly bool _local;
    private readonly Func<string, Task<IReadOnlyList<FtpExistingName>>> _list;
    private readonly Dictionary<string, Folder?> _folders;
    private readonly StringComparer _names;

    private sealed record Folder(HashSet<string> Files, HashSet<string> Dirs);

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

    public async Task<IReadOnlyList<FtpTransferRequest>> FindAsync(IEnumerable<FtpTransferRequest> plan)
    {
        var found = new List<FtpTransferRequest>();
        foreach (var request in plan)
        {
            if (request.Kind != FtpTransferEntryKind.File) continue;
            var (parent, name) = Split(request.DestinationPath);
            if (await FolderAsync(parent).ConfigureAwait(false) is { } folder && folder.Files.Contains(name))
                found.Add(request);
        }
        return found;
    }

    public IReadOnlyList<FtpTransferRequest> Apply(
        IReadOnlyList<FtpTransferRequest> plan, IReadOnlyList<FtpTransferRequest> conflicts, FtpConflictChoice choice)
    {
        if (choice == FtpConflictChoice.Cancel) return Array.Empty<FtpTransferRequest>();
        var hit = new HashSet<FtpTransferRequest>(conflicts, ReferenceEqualityComparer.Instance);
        var taken = new HashSet<string>(plan.Select(x => x.DestinationPath), _names);
        var result = new List<FtpTransferRequest>(plan.Count);
        foreach (var request in plan)
        {
            if (!hit.Contains(request)) result.Add(request);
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
            if (files.Files.Contains(candidate) || files.Dirs.Contains(candidate)) continue;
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
            folder = new Folder(names.Where(x => !x.IsDir).Select(x => x.Name).ToHashSet(_names),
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
