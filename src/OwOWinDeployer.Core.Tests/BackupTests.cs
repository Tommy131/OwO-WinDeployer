using System.Diagnostics;
using System.IO.Compression;
using System.Runtime.CompilerServices;
using System.Text.Json;
using OwOWinDeployer.Core.Backup;
using OwOWinDeployer.Core.Config;
using Xunit;

namespace OwOWinDeployer.Core.Tests;

public sealed class BackupTests : IDisposable
{
    private const string Mask = "***REDACTED***";
    private readonly string _root = Directory.CreateTempSubdirectory("owo-backup-").FullName;

    public void Dispose()
    {
        // junctions first, so deleting the tree cannot walk into their targets
        foreach (var dir in new DirectoryInfo(_root).EnumerateDirectories("*", new EnumerationOptions { RecurseSubdirectories = true, AttributesToSkip = 0 }).ToList())
            if (dir.Exists && dir.LinkTarget is not null) dir.Delete();
        Directory.Delete(_root, true);
    }

    private PathTokens Machine(string user) => new(new[] { ("%USERPROFILE%", Path.Combine(_root, user)) });
    private string At(string user, string relative) => Path.GetFullPath(Path.Combine(_root, user, relative));

    private string Put(string user, string relative, string text)
    {
        var path = At(user, relative);
        Directory.CreateDirectory(Path.GetDirectoryName(path)!);
        File.WriteAllText(path, text);
        return path;
    }

    private static readonly Recipe Tool = new()
    {
        Id = "tool",
        Name = "Tool",
        Files = { "%USERPROFILE%/.claude/settings.json", "%USERPROFILE%/.claude/skills/**", "%USERPROFILE%/.npmrc", "%USERPROFILE%/.codex/**" },
        Sensitive = { "%USERPROFILE%/.ssh/id_*" },
        Exclude = { "synced" },
        Sections = { new JsonSection { File = "%USERPROFILE%/.claude.json", Keys = { "mcpServers" } } },
    };

    private BackupReport Back(string user, bool secrets = false, params CustomEntry[] custom)
    {
        var tokens = Machine(user);
        var sources = new List<Collected> { BackupScanner.Scan(Tool, tokens) };
        sources.AddRange(custom.Select(c => BackupScanner.Scan(c, tokens)));
        return BackupWriter.Create(Path.Combine(_root, "out", "b.zip"),
            new BackupRequest { Sources = sources, IncludeSecrets = secrets, Custom = custom.ToList() }, tokens);
    }

    private List<RestoreItem> Plan(string zip, string user, Dictionary<string, string>? moved = null)
        => Restore.Plan(zip, new[] { Tool }, Machine(user), moved);

    private static string Entry(string zip, BackupFile file)
    {
        using var archive = ZipFile.OpenRead(zip);
        using var reader = new StreamReader(archive.GetEntry(file.Entry)!.Open());
        return reader.ReadToEnd();
    }

    [Fact]
    public void RestoresForAnotherUser_AndUndoPutsEverythingBack()
    {
        Put("alice", ".claude/settings.json", "{ \"theme\": \"dark\" }");
        Put("alice", ".claude/skills/review/SKILL.md", "review");
        Put("alice", ".claude/skills/synced/other/SKILL.md", "from the account");
        var zip = Back("alice").File;
        var old = Put("bob", ".claude/settings.json", "{ \"theme\": \"light\" }");

        var plan = Plan(zip, "bob");
        Assert.Equal(2, plan.Count);
        Assert.Equal(RestoreStatus.Changed, plan.Single(i => i.Target == old).Status);
        var report = Restore.Apply(plan, Path.Combine(_root, "undo"));

        Assert.Equal(2, report.Written);
        Assert.Contains("dark", File.ReadAllText(old));
        Assert.True(File.Exists(At("bob", ".claude/skills/review/SKILL.md")));
        Assert.All(Plan(zip, "bob"), i => Assert.Equal(RestoreStatus.Same, i.Status));

        Assert.Empty(Restore.Undo(report.UndoFile!));
        Assert.Contains("light", File.ReadAllText(old));
        Assert.False(File.Exists(At("bob", ".claude/skills/review/SKILL.md")));
    }

    [Fact]
    public void MaskedValues_KeepThisMachinesOwn_AndReportWhatIsMissing()
    {
        Put("alice", ".npmrc", "registry=https://example.test\r\n//example.test/:_authToken=alice-token\r\n");
        var report = Back("alice");
        var stored = Entry(report.File, report.Manifest.Files.Single());
        Assert.DoesNotContain("alice-token", stored);
        Assert.Contains(Mask + "\r\n", stored);

        var local = Put("bob", ".npmrc", "//example.test/:_authToken=bob-token\r\n");
        Restore.Apply(Plan(report.File, "bob"), Path.Combine(_root, "undo"));
        Assert.Equal("registry=https://example.test\r\n//example.test/:_authToken=bob-token\r\n", File.ReadAllText(local));

        var fresh = Plan(report.File, "carol").Single();
        Assert.Equal(1, fresh.MissingSecrets);
    }

    [Fact]
    public void JsonSection_TravelsAlone_AndMergesByName()
    {
        Put("alice", ".claude.json", """{ "oauthAccount": { "emailAddress": "a@example.test" }, "mcpServers": { "docs": { "url": "u1", "apiKey": "alice-key" } } }""");
        var report = Back("alice");
        var stored = Entry(report.File, report.Manifest.Files.Single());
        Assert.DoesNotContain("oauthAccount", stored);
        Assert.DoesNotContain("alice-key", stored);

        var local = Put("bob", ".claude.json", """{ "numStartups": 7, "mcpServers": { "mine": { "url": "u2" }, "docs": { "url": "old", "apiKey": "bob-key" } } }""");
        Restore.Apply(Plan(report.File, "bob"), Path.Combine(_root, "undo"));

        using var result = JsonDocument.Parse(File.ReadAllText(local));
        var servers = result.RootElement.GetProperty("mcpServers");
        Assert.Equal(7, result.RootElement.GetProperty("numStartups").GetInt32());
        Assert.Equal("u2", servers.GetProperty("mine").GetProperty("url").GetString());
        Assert.Equal("u1", servers.GetProperty("docs").GetProperty("url").GetString());
        Assert.Equal("bob-key", servers.GetProperty("docs").GetProperty("apiKey").GetString());
    }

    [Fact]
    public void AgentLogins_AreNeverTaken_EvenWhenPicked()
    {
        Put("alice", ".codex/auth.json", "{}");
        Put("alice", ".codex/config.toml", "model = \"x\"");
        Put("alice", ".claude/.credentials.json", "{}");
        var folder = new CustomEntry { Name = "home", Path = "%USERPROFILE%", IsFolder = true };
        var paths = Back("alice", secrets: true, folder).Manifest.Files.Select(f => f.Path).ToList();

        Assert.Contains(paths, p => p.EndsWith("config.toml"));
        Assert.DoesNotContain(paths, p => p.EndsWith("auth.json") || p.EndsWith(".credentials.json"));
    }

    [Fact]
    public void Keys_GoOnlyWhenAsked()
    {
        Put("alice", ".ssh/id_ed25519", "private");
        Assert.Empty(Back("alice").Manifest.Files);
        Assert.Single(Back("alice", secrets: true).Manifest.Files);
    }

    [Theory]
    [InlineData("%USERPROFILE%\\evil.cmd")]
    [InlineData("%USERPROFILE%\\.claude\\skills\\..\\..\\evil.cmd")]
    [InlineData("%USERPROFILE%\\.codex\\auth.json")]
    public void ABackupCannotWriteOutsideItsRecipe(string path)
    {
        Put("alice", ".claude/settings.json", "{}");
        var zip = Back("alice").File;
        Rewrite(zip, m => m.Files[0].Path = path);
        var item = Plan(zip, "bob").Single();
        Assert.Equal(RestoreStatus.Blocked, item.Status);
        Assert.False(item.Selected);
    }

    private static void Rewrite(string zip, Action<BackupManifest> change)
    {
        var manifest = BackupWriter.ReadManifest(zip);
        change(manifest);
        using var archive = ZipFile.Open(zip, ZipArchiveMode.Update);
        archive.GetEntry("manifest.json")!.Delete();
        using var stream = archive.CreateEntry("manifest.json").Open();
        JsonSerializer.Serialize(stream, manifest, new JsonSerializerOptions { PropertyNamingPolicy = JsonNamingPolicy.CamelCase });
    }

    [Fact]
    public void UsersOwnFiles_GoUnmasked_AndAskForAPlaceWhenTheirsIsGone()
    {
        var file = Put("elsewhere", "work/app.ini", "password = keep-me");
        var entry = new CustomEntry { Name = "work", Path = file };
        var zip = Back("alice", custom: entry).File;
        Directory.Delete(At("elsewhere", "work"), true);

        Assert.Equal(RestoreStatus.NeedsLocation, Plan(zip, "bob").Single().Status);
        var moved = At("bob", "app.ini");
        Restore.Apply(Plan(zip, "bob", new() { [entry.Id] = moved }), Path.Combine(_root, "undo"));
        Assert.Equal("password = keep-me", File.ReadAllText(moved));
    }

    [Fact]
    public void Links_AreRecorded_NotCopied_AndMadeAgain()
    {
        Put("alice", "library/shared/SKILL.md", "shared");
        Directory.CreateDirectory(At("alice", ".claude/skills"));
        Process.Start(new ProcessStartInfo("cmd.exe", $"/d /c mklink /J \"{At("alice", ".claude\\skills\\shared")}\" \"{At("alice", "library\\shared")}\"") { CreateNoWindow = true, RedirectStandardOutput = true })!.WaitForExit();

        var report = Back("alice");
        Assert.Empty(report.Manifest.Files);
        Assert.Equal("%USERPROFILE%\\library\\shared", report.Manifest.Links.Single().Target);

        Assert.Equal(RestoreStatus.Unavailable, Plan(report.File, "bob").Single().Status);
        Put("bob", "library/shared/SKILL.md", "shared");
        var made = Restore.Apply(Plan(report.File, "bob"), Path.Combine(_root, "undo"));
        Assert.Equal(1, made.Links);
        Assert.True(File.Exists(At("bob", ".claude/skills/shared/SKILL.md")));

        Restore.Undo(made.UndoFile!);
        Assert.False(Directory.Exists(At("bob", ".claude/skills/shared")));
        Assert.True(File.Exists(At("bob", "library/shared/SKILL.md")));
    }

    [Theory]
    [InlineData("{\r\n  \"token\": \"abc\",\r\n  \"a\": 1\r\n}")]
    [InlineData("password = \"with quotes\"\r\nuser = x\r\n")]
    [InlineData("<server><password>s3cret</password></server>")]
    public void Unredact_GivesBackTheOriginal(string original)
    {
        var (masked, count) = Secrets.Redact(original);
        Assert.Equal(1, count);
        var (text, missing) = Secrets.Unredact(masked, original);
        Assert.Equal(original, text);
        Assert.Equal(0, missing);
    }

    [Fact]
    public void ShippedRecipes_StartFromALocation_AndHaveUniqueIds()
    {
        var recipes = RecipeList.Load(Path.Combine(Repo(), "catalog"));
        Assert.Equal(recipes.Count, recipes.Select(r => r.Id).Distinct().Count());
        Assert.Contains(recipes, r => r.Id == "antigravity");
        var patterns = recipes.SelectMany(r => r.Files.Concat(r.Sensitive).Concat(r.Sections.Select(s => s.File)));
        Assert.All(patterns, p => Assert.Matches(@"^%(USERPROFILE|APPDATA|LOCALAPPDATA|PROGRAMDATA|DOCUMENTS)%/", p));
    }

    private static string Repo([CallerFilePath] string here = "") => Path.GetFullPath(Path.Combine(Path.GetDirectoryName(here)!, "..", ".."));
}
