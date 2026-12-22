using System.Diagnostics;
using OwOWinDeployer.Core.DiskClean;
using OwOWinDeployer.Core.I18n;
using Xunit;

namespace OwOWinDeployer.Core.Tests;

public sealed class DiskCleanTests : IDisposable
{
    private readonly string _root = Path.Combine(Path.GetTempPath(), "owo-clean-" + Guid.NewGuid().ToString("N"));

    public DiskCleanTests() => Directory.CreateDirectory(_root);

    public void Dispose()
    {
        try { SafeFs.DeleteTree(_root); } catch { /* best effort cleanup */ }
    }

    [Fact]
    public void Cleaning_KeepsNewFiles_AndNeverFollowsAJunction()
    {
        var cache = Dir("cache");
        var precious = Dir("precious");
        var kept = Write("precious/photo.txt", old: true);
        var stale = Write("cache/sub/stale.bin", old: true);
        var fresh = Write("cache/fresh.bin", old: false);
        Junction(Path.Combine(cache, "link"), precious);

        var filter = FileFilter.OlderThan(1, DateTime.UtcNow);
        Assert.Equal(1, SafeFs.Measure(cache, filter).Files);
        var result = SafeFs.DeleteMatching(cache, filter);

        Assert.Equal(1, result.Deleted);
        Assert.False(File.Exists(stale));
        Assert.True(File.Exists(fresh));
        Assert.True(File.Exists(kept));

        SafeFs.DeleteTree(cache);
        Assert.False(Directory.Exists(cache));
        Assert.True(File.Exists(kept));
    }

    [Fact]
    public void Pattern_AndExclusions_NarrowWhatGoes()
    {
        var transcript = Write("projects/a/session.jsonl", old: true);
        var memory = Write("projects/a/memory/note.md", old: true);
        var skipped = Write("projects/claude/session.jsonl", old: true);

        SafeFs.DeleteMatching(Path.Combine(_root, "projects"), new FileFilter(Pattern: "*.jsonl", ExcludeTopLevel: ["claude"]));

        Assert.False(File.Exists(transcript));
        Assert.True(File.Exists(memory));
        Assert.True(File.Exists(skipped));
    }

    [Theory]
    [InlineData(@"C:\")]
    [InlineData(@"D:\")]
    [InlineData("relative\\path")]
    [InlineData("")]
    public void RootsAndRelativePaths_AreNeverEmptied(string path) => Assert.True(PathGuard.IsProtected(path));

    [Fact]
    public void Profile_AndItsParents_AreProtected_ButCachesInsideAreNot()
    {
        var home = Environment.GetFolderPath(Environment.SpecialFolder.UserProfile);
        Assert.True(PathGuard.IsProtected(home));
        Assert.True(PathGuard.IsProtected(Path.GetDirectoryName(home)!));
        Assert.False(PathGuard.IsProtected(Path.Combine(home, ".npm", "_cacache")));
    }

    [Fact]
    public void Catalog_OnlyTicksWhatIsSafe_AndHasTextForEveryEntry()
    {
        var items = CacheCatalog.Build(new CleanRoots(Dir("home"), Dir("local"), Dir("roaming"), Dir("temp"), Dir("win"), _ => null));

        Assert.Equal(items.Count, items.Select(i => i.Id).Distinct().Count());
        Assert.All(items, i => Assert.True(Localizer.Has($"clean.item.{i.Id}.name") && Localizer.Has($"clean.item.{i.Id}.desc"), i.Id));
        foreach (var id in new[] { "claude-history", "codex-history", "maven", "windows-old" })
            Assert.Equal(CacheSafety.Personal, items.Single(i => i.Id == id).Safety);
    }

    [Fact]
    public void Scan_FindsBuildOutput_ButNotLookalikes()
    {
        Write("web/package.json"); Write("web/package-lock.json");
        Write("web/node_modules/a/index.js");
        Write("web/dist/app.js");
        Write("net/app.csproj"); Write("net/bin/app.dll"); Write("net/obj/x.cache");
        Write("py/.venv/pyvenv.cfg");
        // No project file beside them: these are the user's own folders.
        Write("photos/bin/holiday.jpg"); Write("photos/build/plan.pdf");
        // An unpacked desktop app carries package.json and node_modules too.
        Write("app/tool.exe"); Write("app/resources/app/package.json"); Write("app/resources/app/package-lock.json");
        Write("app/resources/app/node_modules/dep/index.js");

        var found = ProjectScanner.Scan(_root, minBytes: 0)
            .Select(a => Path.GetRelativePath(_root, a.Path).Replace('\\', '/')).Order(StringComparer.Ordinal).ToList();

        Assert.Equal(new[] { "net/bin", "net/obj", "py/.venv", "web/dist", "web/node_modules" }, found);
    }

    [Fact]
    public void TrackedFolders_AreNotOffered()
    {
        var repo = Repository("repo");
        Write("repo/package.json"); Write("repo/package-lock.json");
        Write("repo/dist/shipped.js"); Write("repo/build/generated.js");
        Git(repo, "add", "package.json", "dist/shipped.js");

        var found = ProjectScanner.Scan(repo, minBytes: 0);

        Assert.Equal("build", Path.GetFileName(Assert.Single(found).Path));
    }

    [Fact]
    public void AgentWorktrees_AreRemovedOnlyWhenNothingWouldBeLost()
    {
        var repo = Repository("main");
        Write("main/readme.md");
        Git(repo, "add", "."); Git(repo, "commit", "-m", "init");
        Git(repo, "worktree", "add", "-b", "clean-one", ".claude/worktrees/done");
        Git(repo, "worktree", "add", "-b", "dirty-one", ".claude/worktrees/busy");
        Write("main/.claude/worktrees/busy/draft.txt");

        var found = ProjectScanner.Scan(repo, minBytes: 0).Where(a => a.Kind == ArtifactKind.Worktree)
            .ToDictionary(a => Path.GetFileName(a.Path));

        Assert.Equal(ArtifactBlock.None, found["done"].Block);
        Assert.Equal(ArtifactBlock.Uncommitted, found["busy"].Block);
        Assert.Equal(1, ProjectScanner.Delete(found["done"]).Deleted);
        Assert.False(Directory.Exists(found["done"].Path));
        Assert.Equal(1, ProjectScanner.Delete(found["busy"]).Skipped);
        Assert.True(File.Exists(Path.Combine(found["busy"].Path, "draft.txt")));
    }

    private string Dir(string relative) => Directory.CreateDirectory(Path.Combine(_root, relative)).FullName;

    private string Write(string relative, bool old = false)
    {
        var path = Path.Combine(_root, relative);
        Directory.CreateDirectory(Path.GetDirectoryName(path)!);
        File.WriteAllText(path, "content");
        if (old)
        {
            var then = DateTime.UtcNow.AddDays(-90);
            File.SetCreationTimeUtc(path, then);
            File.SetLastWriteTimeUtc(path, then);
        }
        return path;
    }

    private string Repository(string name)
    {
        var dir = Dir(name);
        Git(dir, "init", "-q");
        Git(dir, "config", "user.email", "test@example.invalid");
        Git(dir, "config", "user.name", "test");
        Git(dir, "config", "commit.gpgsign", "false");
        return dir;
    }

    private static void Git(string dir, params string[] args) => Run("git", dir, args);

    private static void Junction(string link, string target) => Run("cmd", Path.GetTempPath(), "/c", "mklink", "/J", link, target);

    private static void Run(string program, string dir, params string[] args)
    {
        var psi = new ProcessStartInfo(program) { WorkingDirectory = dir, UseShellExecute = false, CreateNoWindow = true, RedirectStandardOutput = true, RedirectStandardError = true };
        foreach (var a in args) psi.ArgumentList.Add(a);
        using var process = Process.Start(psi)!;
        var error = process.StandardError.ReadToEndAsync();
        process.StandardOutput.ReadToEnd();
        process.WaitForExit();
        Assert.True(process.ExitCode == 0, $"{program} {string.Join(' ', args)}: {error.Result}");
    }
}
