using System.Runtime.CompilerServices;

namespace OwOWinDeployer.App.Tests;

/// <summary>Where the sources lie, for the checks that read them.</summary>
internal static class SourceTree
{
    public static readonly string Src = Path.GetFullPath(Path.Combine(Path.GetDirectoryName(Here())!, ".."));
    public static readonly string App = Path.Combine(Src, "OwOWinDeployer.App");
    public static readonly string Core = Path.Combine(Src, "OwOWinDeployer.Core");

    public static IEnumerable<string> Files(string root, string pattern) => Directory.EnumerateFiles(root, pattern, SearchOption.AllDirectories)
        .Where(f => !f.Substring(root.Length).Split(Path.DirectorySeparatorChar).Any(p => p is "bin" or "obj"));

    private static string Here([CallerFilePath] string path = "") => path;
}
