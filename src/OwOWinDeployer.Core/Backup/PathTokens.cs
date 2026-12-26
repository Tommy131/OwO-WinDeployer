
namespace OwOWinDeployer.Core.Backup;

/// <summary>Writes a path as "where it lives" (<c>%APPDATA%\…</c>) rather than "where it is on this machine",
/// so a backup made by one user restores for another.</summary>
public sealed class PathTokens
{
    private readonly List<(string Token, string Dir)> _map;

    public PathTokens(IEnumerable<(string Token, string Dir)> map)
        => _map = map.Where(m => !string.IsNullOrWhiteSpace(m.Dir))
            .Select(m => (m.Token, Trim(Normalize(m.Dir))))
            .OrderByDescending(m => m.Item2.Length)
            .ToList();

    /// <summary>This app's own data folder, wherever this installation keeps it.</summary>
    public const string AppData = "%OWODATA%";

    public static PathTokens ForMachine(PathResolver resolver, string? appData = null)
    {
        static string Folder(Environment.SpecialFolder f) => Environment.GetFolderPath(f);
        var map = new List<(string, string)>
        {
            ("%APPDATA%", Folder(Environment.SpecialFolder.ApplicationData)),
            ("%LOCALAPPDATA%", Folder(Environment.SpecialFolder.LocalApplicationData)),
            ("%PROGRAMDATA%", Folder(Environment.SpecialFolder.CommonApplicationData)),
            ("%DOCUMENTS%", Folder(Environment.SpecialFolder.MyDocuments)),   // follows OneDrive redirection
            ("%USERPROFILE%", Folder(Environment.SpecialFolder.UserProfile)),
        };
        if (appData is not null) map.Add((AppData, appData));
        foreach (var name in new[] { "DevRoot", "ToolsDir" })
        {
            var dir = resolver.Resolve("${" + name + "}");
            if (!dir.Contains("${")) map.Add(("${" + name + "}", dir));
        }
        return new PathTokens(map);
    }

    public bool InAppData(string fullPath)
        => Tokenize(Path.GetFullPath(fullPath)).StartsWith(AppData, StringComparison.Ordinal);

    public string Tokenize(string fullPath)
    {
        var path = Normalize(fullPath);
        foreach (var (token, dir) in _map)
        {
            if (path.Equals(dir, StringComparison.OrdinalIgnoreCase)) return token;
            if (path.StartsWith(dir + "\\", StringComparison.OrdinalIgnoreCase)) return token + path[dir.Length..];
        }
        return path;
    }

    /// <summary>The path on this machine, or null when it cannot be one: an unknown token, a relative path,
    /// or a <c>..</c> segment.</summary>
    public string? Expand(string tokenized)
    {
        var path = Normalize(tokenized);
        foreach (var (token, dir) in _map)
            if (path.StartsWith(token, StringComparison.OrdinalIgnoreCase) && (path.Length == token.Length || path[token.Length] == '\\'))
            {
                path = dir + path[token.Length..];
                break;
            }
        if (path.Split('\\').Contains("..") || path.StartsWith('%') || path.StartsWith('$')) return null;
        return Path.IsPathFullyQualified(path) ? path : null;
    }

    private static string Normalize(string path) => path.Replace('/', '\\');
    private static string Trim(string path) => path.TrimEnd('\\');
}
