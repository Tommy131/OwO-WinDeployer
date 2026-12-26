namespace OwOWinDeployer.Core.Util;

/// <summary>Adds to the user's PATH and sets user variables. Entries that are already there keep the way they are
/// written (see <see cref="EnvStore"/>).</summary>
public static class EnvPath
{
    /// <summary>Appends <paramref name="dir"/> to the user PATH if absent. Returns true if changed.</summary>
    public static bool AddToUserPath(string dir)
    {
        if (!AddToPath(EnvStore.For(machine: false), dir)) return false;

        // Reflect into the current process so subsequent detection in this run sees it.
        var proc = Environment.GetEnvironmentVariable("PATH") ?? "";
        Environment.SetEnvironmentVariable("PATH", proc.TrimEnd(';') + ";" + dir.TrimEnd('\\', '/'));
        return true;
    }

    public static bool AddToPath(EnvStore store, string dir)
    {
        dir = dir.TrimEnd('\\', '/');
        if (dir.Length == 0) return false;

        var before = store.Get("Path");
        var current = before?.Raw ?? "";
        if (Split(current).Any(p => string.Equals(Environment.ExpandEnvironmentVariables(p).TrimEnd('\\', '/'), dir, StringComparison.OrdinalIgnoreCase)))
            return false;

        var updated = current.Length == 0 ? dir : current.TrimEnd(';') + ";" + dir;
        // Windows creates it as an expandable text itself.
        store.Apply(new[] { new EnvChange("Path", before, new EnvValue(before?.Name ?? "Path", updated, before?.Expand ?? true)) });
        return true;
    }

    public static void SetUserVar(string name, string value) => SetVar(EnvStore.For(machine: false), name, value);

    public static void SetVar(EnvStore store, string name, string value)
    {
        var before = store.Get(name);
        if (before != null && Environment.ExpandEnvironmentVariables(before.Raw) == value) return;
        store.Apply(new[] { new EnvChange(name, before, EnvStore.Make(name, value, before: null)) });
    }

    public static string[] Split(string path) => path.Split(';', StringSplitOptions.RemoveEmptyEntries | StringSplitOptions.TrimEntries);
}
