namespace OwOWinDeployer.Core.DiskClean;

public enum ArtifactKind { NodeModules, PythonVenv, PythonCache, DotNet, Rust, Java, Gradle, CMake, WebBuild, Dart, TestOutput, Worktree }

/// <summary>Why a found worktree may not be removed.</summary>
public enum ArtifactBlock { None, Uncommitted, Unreachable, Locked, Unknown }

public sealed record ProjectArtifact(string Path, string Project, ArtifactKind Kind, long Bytes, DateTime LastActiveUtc,
    ArtifactBlock Block = ArtifactBlock.None);

/// <summary>Finds what builds, package managers and coding agents leave inside project folders. A folder is only
/// offered when the files beside it prove what produced it, and never when git tracks anything inside it.</summary>
public static class ProjectScanner
{
    public const long DefaultMinBytes = 1024 * 1024;

    // Installed programs and tool homes: they carry package.json + node_modules too, and deleting those breaks them.
    private static readonly HashSet<string> Skip = new(StringComparer.OrdinalIgnoreCase)
    {
        ".git", "$RECYCLE.BIN", "System Volume Information", "AppData", "ProgramData", "Program Files", "Program Files (x86)",
        "Windows", "Windows.old", "scoop", "nvm", "site-packages", "anaconda3", "miniconda3",
        ".nuget", ".cargo", ".rustup", ".m2", ".npm", ".pnpm-store", ".conda", ".vscode-server",
    };

    private static readonly string[] LockFiles = ["package-lock.json", "pnpm-lock.yaml", "yarn.lock", "bun.lockb", "bun.lock"];

    public static List<ProjectArtifact> Scan(string root, IReadOnlyList<string>? exclude = null, long minBytes = DefaultMinBytes,
        IProgress<string>? progress = null, CancellationToken ct = default)
    {
        var found = new List<ProjectArtifact>();
        var pending = new Stack<string>();
        pending.Push(Path.GetFullPath(root));
        while (pending.TryPop(out var dir))
        {
            ct.ThrowIfCancellationRequested();
            progress?.Report(dir);
            var entries = SafeFs.Children(dir).ToList();
            var files = entries.OfType<FileInfo>().Select(f => f.Name).ToList();
            foreach (var sub in entries.OfType<DirectoryInfo>())
            {
                if (SafeFs.IsLink(sub)) continue;
                if (exclude?.Any(x => x.Length > 0 && PathGuard.IsSameOrUnder(sub.FullName, x)) == true) continue;

                if (IsAgentWorktree(sub.FullName))
                {
                    var block = CheckWorktree(sub.FullName);
                    if (block != ArtifactBlock.None) pending.Push(sub.FullName);   // its build output can still go
                    Keep(sub, sub.Parent?.Parent?.Parent?.FullName ?? dir, ArtifactKind.Worktree, block);
                    continue;
                }
                if (Classify(dir, files, sub) is { } kind)
                {
                    if (!HasTrackedFiles(dir, sub.Name, kind)) Keep(sub, dir, kind, ArtifactBlock.None);
                    continue;
                }
                // Editors keep installed extensions in these; only an agent's worktrees inside them are projects.
                if (sub.Name is ".vscode" or ".cursor" && Directory.Exists(Path.Combine(sub.FullName, "extensions"))) continue;
                if (Skip.Contains(sub.Name) || IsBundledApp(sub)) continue;
                pending.Push(sub.FullName);
            }
        }
        return found.OrderByDescending(a => a.Bytes).ToList();

        void Keep(DirectoryInfo sub, string project, ArtifactKind kind, ArtifactBlock block)
        {
            var bytes = SafeFs.Measure(sub.FullName, ct: ct).Bytes;
            if (bytes >= minBytes) found.Add(new(sub.FullName, project, kind, bytes, LastActive(project, sub.FullName), block));
        }
    }

    /// <summary>Delete one result, checking again that it is still what the scan said it was.</summary>
    public static DeleteResult Delete(ProjectArtifact artifact, CancellationToken ct = default)
    {
        var dir = new DirectoryInfo(artifact.Path);
        if (!dir.Exists || SafeFs.IsLink(dir) || dir.Parent == null) return default;
        if (artifact.Kind == ArtifactKind.Worktree) return RemoveWorktree(dir.FullName, ct);

        var parent = dir.Parent.FullName;
        var files = SafeFs.Children(parent).OfType<FileInfo>().Select(f => f.Name).ToList();
        if (Classify(parent, files, dir) != artifact.Kind || HasTrackedFiles(parent, dir.Name, artifact.Kind))
            return new(0, 0, 1);
        return SafeFs.DeleteTree(dir.FullName, ct);
    }

    private static ArtifactKind? Classify(string parent, IReadOnlyList<string> siblings, DirectoryInfo dir)
    {
        bool Has(string name) => siblings.Contains(name, StringComparer.OrdinalIgnoreCase);
        bool HasExt(params string[] exts) => siblings.Any(s => exts.Any(e => s.EndsWith(e, StringComparison.OrdinalIgnoreCase)));
        bool Inside(string name) => File.Exists(Path.Combine(dir.FullName, name));
        bool DotNetProject() => HasExt(".csproj", ".fsproj", ".vbproj", ".vcxproj");
        bool Gradle() => Has("build.gradle") || Has("build.gradle.kts") || Has("settings.gradle") || Has("settings.gradle.kts");
        // A package.json alone is also what an unpacked desktop app looks like.
        bool NodeProject() => Has("package.json") && (Git.IsInRepository(parent) || HasLockFileAbove(parent));

        var name = dir.Name.ToLowerInvariant();
        if (name.StartsWith("cmake-build-", StringComparison.Ordinal)) return Inside("CMakeCache.txt") ? ArtifactKind.CMake : null;
        return name switch
        {
            "node_modules" when NodeProject() => ArtifactKind.NodeModules,
            ".venv" or "venv" or "env" when Inside("pyvenv.cfg") => ArtifactKind.PythonVenv,
            "__pycache__" or ".pytest_cache" or ".mypy_cache" or ".ruff_cache" or ".tox" => ArtifactKind.PythonCache,
            "bin" or "obj" when DotNetProject() => ArtifactKind.DotNet,
            "testresults" when DotNetProject() || HasExt(".sln", ".slnx") => ArtifactKind.TestOutput,
            "target" when Has("Cargo.toml") => ArtifactKind.Rust,
            "target" when Has("pom.xml") => ArtifactKind.Java,
            ".gradle" when Gradle() => ArtifactKind.Gradle,
            "build" when Gradle() => ArtifactKind.Gradle,
            "build" when Inside("CMakeCache.txt") => ArtifactKind.CMake,
            "build" or ".dart_tool" when Has("pubspec.yaml") => ArtifactKind.Dart,
            "dist" or "build" or "out" or ".next" or ".nuxt" or ".svelte-kit" or ".turbo" or ".parcel-cache" or "coverage"
                when NodeProject() => ArtifactKind.WebBuild,
            _ => null,
        };
    }

    private static bool HasLockFileAbove(string dir)
    {
        for (var at = new DirectoryInfo(dir); at != null; at = at.Parent)
            if (LockFiles.Any(l => File.Exists(Path.Combine(at.FullName, l)))) return true;
        return false;
    }

    private static bool HasTrackedFiles(string parent, string name, ArtifactKind kind)
    {
        if (!Git.IsInRepository(parent)) return false;
        var tracked = Git.Run(parent, "ls-files", "--", name);
        // Without an answer from git, only folders nobody commits by hand are offered.
        return tracked == null
            ? kind is not (ArtifactKind.NodeModules or ArtifactKind.PythonVenv or ArtifactKind.PythonCache)
            : tracked.Length > 0;
    }

    /// <summary>An unpacked desktop app: <c>resources</c> next to an executable.</summary>
    private static bool IsBundledApp(DirectoryInfo dir)
        => dir.Name.Equals("resources", StringComparison.OrdinalIgnoreCase)
           && dir.Parent is { } parent && SafeFs.Children(parent.FullName).Any(e => e is FileInfo && e.Extension.Equals(".exe", StringComparison.OrdinalIgnoreCase));

    private static DateTime LastActive(string project, string artifact)
    {
        var newest = SafeFs.Children(project)
            .Where(e => !e.FullName.Equals(artifact, StringComparison.OrdinalIgnoreCase))
            .Select(e => e.LastWriteTimeUtc)
            .Append(File.GetLastWriteTimeUtc(Path.Combine(project, ".git", "index")))
            .Max();
        return newest.Year > 1980 ? newest : Directory.GetLastWriteTimeUtc(artifact);
    }

    // ── Agent worktrees ────────────────────────────────────────────────────
    /// <summary>A git worktree a coding agent made for itself. Worktrees the user set up elsewhere are not listed.</summary>
    private static bool IsAgentWorktree(string dir)
    {
        var path = dir.Replace('/', '\\');
        if (!new[] { @"\.claude\worktrees\", @"\.codex\worktrees\", @"\.cursor\worktrees\" }
                .Any(m => path.Contains(m, StringComparison.OrdinalIgnoreCase))) return false;
        var link = Path.Combine(dir, ".git");
        try { return File.Exists(link) && File.ReadAllText(link).Replace('\\', '/').Contains("/worktrees/", StringComparison.Ordinal); }
        catch (Exception e) when (e is IOException or UnauthorizedAccessException) { return false; }
    }

    private static ArtifactBlock CheckWorktree(string dir)
    {
        var gitDir = Git.Run(dir, "rev-parse", "--absolute-git-dir")?.Trim();
        if (string.IsNullOrEmpty(gitDir)) return ArtifactBlock.Unknown;
        if (File.Exists(Path.Combine(gitDir, "locked"))) return ArtifactBlock.Locked;
        var status = Git.Run(dir, "status", "--porcelain", "--untracked-files=normal");
        if (status == null) return ArtifactBlock.Unknown;
        if (status.Trim().Length > 0) return ArtifactBlock.Uncommitted;
        // Commits on a detached HEAD are held by nothing but the worktree itself.
        var holders = Git.Run(dir, "for-each-ref", "--count=1", "--contains", "HEAD", "refs/heads", "refs/remotes", "refs/tags");
        if (holders == null) return ArtifactBlock.Unknown;
        return holders.Trim().Length == 0 ? ArtifactBlock.Unreachable : ArtifactBlock.None;
    }

    /// <summary>Through <c>git worktree remove</c> without --force: the branch and its commits stay.</summary>
    private static DeleteResult RemoveWorktree(string dir, CancellationToken ct)
    {
        if (!IsAgentWorktree(dir) || CheckWorktree(dir) != ArtifactBlock.None) return new(0, 0, 1);
        var common = Git.Run(dir, "rev-parse", "--path-format=absolute", "--git-common-dir")?.Trim();
        var index = Git.Run(dir, "ls-files", "-s");
        if (string.IsNullOrEmpty(common) || index == null) return new(0, 0, 1);

        var bytes = SafeFs.Measure(dir, ct: ct).Bytes;
        RemoveJunctions(dir, index, ct);
        if (Git.Run(common, "worktree", "remove", dir) == null) return new(0, 0, 1);
        return new(bytes, 1, 0);
    }

    /// <summary>Unlink ignored junctions first (pnpm, shared dependency folders), so git cannot walk into them.
    /// Symlinks that are part of the repository are left for git.</summary>
    private static void RemoveJunctions(string root, string lsFiles, CancellationToken ct)
    {
        var tracked = lsFiles.Split('\n').Where(l => l.StartsWith("120000 ", StringComparison.Ordinal))
            .Select(l => Path.GetFullPath(Path.Combine(root, l[(l.IndexOf('\t') + 1)..].Trim())))
            .ToHashSet(StringComparer.OrdinalIgnoreCase);
        var pending = new Stack<string>();
        pending.Push(root);
        while (pending.TryPop(out var dir))
        {
            ct.ThrowIfCancellationRequested();
            foreach (var sub in SafeFs.Children(dir).OfType<DirectoryInfo>())
            {
                if (!SafeFs.IsLink(sub)) pending.Push(sub.FullName);
                else if (!tracked.Contains(sub.FullName))
                    try { sub.Delete(); } catch (Exception e) when (e is IOException or UnauthorizedAccessException) { }
            }
        }
    }
}
