namespace OwOWinDeployer.Core.DiskClean;

public enum CacheGroup { System, Apps, Dev, Ai }

/// <summary>What deleting an entry costs. Only <see cref="Safe"/> is ticked for the user.</summary>
public enum CacheSafety
{
    /// <summary>Rebuilt on its own; nothing is noticed beyond a slower first start.</summary>
    Safe,
    /// <summary>Downloaded or built again on next use; costs time and traffic.</summary>
    Redownload,
    /// <summary>History or files the user made; gone for good.</summary>
    Personal,
}

/// <summary>One cleanable entry. Names and descriptions live in the language files under <c>clean.item.{Id}</c>.</summary>
public sealed record CacheItem(string Id, CacheGroup Group, CacheSafety Safety, IReadOnlyList<string> Paths)
{
    public int MinAgeDays { get; init; }
    public string? Pattern { get; init; }
    public IReadOnlyList<string> Exclude { get; init; } = [];
    public bool NeedsAdmin { get; init; }
    public bool RemoveRoot { get; init; }

    public Measure Measure(DateTime nowUtc, CancellationToken ct = default)
    {
        var total = default(Measure);
        foreach (var path in Paths)
            if (Directory.Exists(path)) total += SafeFs.Measure(path, Filter(nowUtc), ct);
        return total;
    }

    public DeleteResult Clean(DateTime nowUtc, CancellationToken ct = default)
    {
        var total = default(DeleteResult);
        foreach (var path in Paths)
            if (Directory.Exists(path))
                total += RemoveRoot ? SafeFs.DeleteTree(path, ct) : SafeFs.DeleteMatching(path, Filter(nowUtc), ct);
        return total;
    }

    private FileFilter Filter(DateTime nowUtc) => FileFilter.OlderThan(MinAgeDays, nowUtc, Pattern, Exclude);
}

/// <summary>The folders entries are resolved against, so tests can point them at a scratch directory.</summary>
public sealed record CleanRoots(string UserProfile, string LocalAppData, string AppData, string Temp, string Windows,
    Func<string, string?> Env)
{
    public static CleanRoots Current() => new(
        Environment.GetFolderPath(Environment.SpecialFolder.UserProfile),
        Environment.GetFolderPath(Environment.SpecialFolder.LocalApplicationData),
        Environment.GetFolderPath(Environment.SpecialFolder.ApplicationData),
        Path.GetTempPath(),
        Environment.GetFolderPath(Environment.SpecialFolder.Windows),
        Environment.GetEnvironmentVariable);
}

/// <summary>Known cache and leftover locations. Developer tools are looked up through their own environment
/// variables first, since those caches are often moved off the system drive.</summary>
public static class CacheCatalog
{
    public static List<CacheItem> Build(CleanRoots r)
    {
        var local = r.LocalAppData;
        var roaming = r.AppData;
        var home = r.UserProfile;
        var win = r.Windows;
        var systemDrive = Path.GetPathRoot(win) ?? "";

        string Env(string name, string fallback) => r.Env(name) is { Length: > 0 } v && Path.IsPathFullyQualified(v) ? v : fallback;
        static string P(params string[] parts) => Path.Combine(parts);

        var list = new List<CacheItem>();
        void Add(CacheItem item) => list.Add(item);
        CacheItem Item(string id, CacheGroup group, CacheSafety safety, params string[] paths) => new(id, group, safety, paths);

        // ── Windows ────────────────────────────────────────────────────────
        Add(Item("user-temp", CacheGroup.System, CacheSafety.Safe, r.Temp) with { MinAgeDays = 1, Exclude = ["claude"] });
        Add(Item("win-temp", CacheGroup.System, CacheSafety.Safe, P(win, "Temp")) with { MinAgeDays = 1, NeedsAdmin = true });
        Add(Item("wu-download", CacheGroup.System, CacheSafety.Safe, P(win, "SoftwareDistribution", "Download")) with { MinAgeDays = 3, NeedsAdmin = true });
        Add(Item("delivery-opt", CacheGroup.System, CacheSafety.Safe,
            P(win, "SoftwareDistribution", "DeliveryOptimization"),
            P(win, "ServiceProfiles", "NetworkService", "AppData", "Local", "Microsoft", "Windows", "DeliveryOptimization", "Cache"))
            with { NeedsAdmin = true });
        Add(Item("thumbs", CacheGroup.System, CacheSafety.Safe, P(local, "Microsoft", "Windows", "Explorer")) with { Pattern = "*cache_*.db" });
        Add(Item("inet-cache", CacheGroup.System, CacheSafety.Safe, P(local, "Microsoft", "Windows", "INetCache")));
        Add(Item("crash-dumps", CacheGroup.System, CacheSafety.Safe,
            P(local, "CrashDumps"), P(local, "Microsoft", "Windows", "WER", "ReportArchive"), P(local, "Microsoft", "Windows", "WER", "ReportQueue")));
        Add(Item("shader-cache", CacheGroup.System, CacheSafety.Safe,
            P(local, "D3DSCache"), P(local, "NVIDIA", "DXCache"), P(local, "NVIDIA", "GLCache"), P(local, "AMD", "DxCache")));
        Add(Item("windows-old", CacheGroup.System, CacheSafety.Personal, P(systemDrive, "Windows.old")) with { NeedsAdmin = true, RemoveRoot = true });

        // ── Applications ───────────────────────────────────────────────────
        Add(Item("chrome-cache", CacheGroup.Apps, CacheSafety.Safe, ChromiumCaches(P(local, "Google", "Chrome", "User Data"))));
        Add(Item("edge-cache", CacheGroup.Apps, CacheSafety.Safe, ChromiumCaches(P(local, "Microsoft", "Edge", "User Data"))));
        Add(Item("firefox-cache", CacheGroup.Apps, CacheSafety.Safe,
            Subfolders(P(local, "Mozilla", "Firefox", "Profiles")).Select(p => P(p, "cache2")).ToArray()));
        Add(Item("vscode-cache", CacheGroup.Apps, CacheSafety.Safe, EditorCaches(P(roaming, "Code"))));
        Add(Item("cursor-cache", CacheGroup.Apps, CacheSafety.Safe, EditorCaches(P(roaming, "Cursor"))));
        Add(Item("jetbrains-cache", CacheGroup.Apps, CacheSafety.Redownload,
            Subfolders(P(local, "JetBrains")).SelectMany(p => new[] { P(p, "caches"), P(p, "log") }).ToArray()));

        // ── Developer tools ────────────────────────────────────────────────
        var npm = Env("npm_config_cache", P(local, "npm-cache"));
        Add(Item("npm", CacheGroup.Dev, CacheSafety.Safe, P(npm, "_cacache"), P(npm, "_npx")));
        Add(Item("yarn", CacheGroup.Dev, CacheSafety.Safe, P(local, "Yarn", "Cache"), P(home, ".yarn", "berry", "cache")));
        var pnpm = new List<string> { P(local, "pnpm", "store"), P(local, "pnpm-cache") };
        if (systemDrive.Length > 0) pnpm.Add(P(systemDrive, ".pnpm-store"));
        Add(Item("pnpm", CacheGroup.Dev, CacheSafety.Redownload, pnpm.ToArray()));
        var pip = Env("PIP_CACHE_DIR", P(local, "pip", "Cache"));
        Add(Item("pip", CacheGroup.Dev, CacheSafety.Safe, P(pip, "http"), P(pip, "http-v2"), P(pip, "wheels"), P(pip, "selfcheck")));
        Add(Item("uv", CacheGroup.Dev, CacheSafety.Redownload, Env("UV_CACHE_DIR", P(local, "uv", "cache"))));
        Add(Item("nuget-http", CacheGroup.Dev, CacheSafety.Safe, P(local, "NuGet", "v3-cache"), P(local, "NuGet", "plugins-cache")));
        Add(Item("nuget-packages", CacheGroup.Dev, CacheSafety.Redownload, Env("NUGET_PACKAGES", P(home, ".nuget", "packages"))));
        var gradle = Env("GRADLE_USER_HOME", P(home, ".gradle"));
        Add(Item("gradle", CacheGroup.Dev, CacheSafety.Redownload, P(gradle, "caches"), P(gradle, "daemon"), P(gradle, "wrapper", "dists")));
        // Personal: `mvn install` puts the user's own builds here and no server has a copy.
        Add(Item("maven", CacheGroup.Dev, CacheSafety.Personal, P(home, ".m2", "repository")));
        var cargo = Env("CARGO_HOME", P(home, ".cargo"));
        Add(Item("cargo", CacheGroup.Dev, CacheSafety.Redownload, P(cargo, "registry", "cache"), P(cargo, "registry", "src"), P(cargo, "git", "checkouts")));
        Add(Item("go-build", CacheGroup.Dev, CacheSafety.Safe, Env("GOCACHE", P(local, "go-build"))));
        Add(Item("go-mod", CacheGroup.Dev, CacheSafety.Redownload, Env("GOMODCACHE", P(Env("GOPATH", P(home, "go")), "pkg", "mod"))));

        // ── AI assistants and agents ───────────────────────────────────────
        var claude = Env("CLAUDE_CONFIG_DIR", P(home, ".claude"));
        Add(Item("agent-scratch", CacheGroup.Ai, CacheSafety.Safe, P(r.Temp, "claude")) with { MinAgeDays = 3 });
        Add(Item("claude-logs", CacheGroup.Ai, CacheSafety.Safe,
            P(claude, "debug"), P(claude, "shell-snapshots"), P(claude, "telemetry"), P(claude, "statsig")) with { MinAgeDays = 7 });
        // Only transcripts: the same folders hold the assistant's saved memory.
        Add(Item("claude-history", CacheGroup.Ai, CacheSafety.Personal, P(claude, "projects")) with { MinAgeDays = 30, Pattern = "*.jsonl" });
        Add(Item("claude-file-history", CacheGroup.Ai, CacheSafety.Personal, P(claude, "file-history"), P(claude, "paste-cache")) with { MinAgeDays = 30 });
        var codex = Env("CODEX_HOME", P(home, ".codex"));
        Add(Item("codex-logs", CacheGroup.Ai, CacheSafety.Safe, P(codex, "log"), P(codex, ".tmp"), P(codex, "tmp")) with { MinAgeDays = 7 });
        Add(Item("codex-history", CacheGroup.Ai, CacheSafety.Personal, P(codex, "sessions"), P(codex, "archived_sessions")) with { MinAgeDays = 30, Pattern = "*.jsonl" });
        Add(Item("gemini-tmp", CacheGroup.Ai, CacheSafety.Personal, P(home, ".gemini", "tmp")) with { MinAgeDays = 30 });
        Add(Item("agent-browsers", CacheGroup.Ai, CacheSafety.Redownload,
            Env("PLAYWRIGHT_BROWSERS_PATH", P(local, "ms-playwright")), P(home, ".cache", "puppeteer")));
        var hf = Env("HF_HOME", P(home, ".cache", "huggingface"));
        Add(Item("hf-models", CacheGroup.Ai, CacheSafety.Redownload, P(hf, "hub"), P(hf, "datasets"), P(home, ".cache", "torch")));

        return list;
    }

    private static IEnumerable<string> Subfolders(string dir)
        => SafeFs.Children(dir).OfType<DirectoryInfo>().Where(d => !SafeFs.IsLink(d)).Select(d => d.FullName);

    /// <summary>Cache folders of every profile; cookies, history and saved logins are elsewhere and stay.</summary>
    private static string[] ChromiumCaches(string userData)
        => Subfolders(userData)
            .Where(p => Path.GetFileName(p) is var n && (n == "Default" || n.StartsWith("Profile ", StringComparison.Ordinal)))
            .SelectMany(p => new[] { "Cache", "Code Cache", "GPUCache" }.Select(c => Path.Combine(p, c)))
            .ToArray();

    private static string[] EditorCaches(string dir)
        => new[] { "Cache", "CachedData", "CachedExtensionVSIXs", "Code Cache", "GPUCache", "logs" }
            .Select(c => Path.Combine(dir, c)).ToArray();
}
