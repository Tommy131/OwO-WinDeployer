using OwOWinDeployer.Core.DiskClean;
using OwOWinDeployer.Core.Engine;
using OwOWinDeployer.Core.Models;
using Xunit;

namespace OwOWinDeployer.Core.Tests;

/// <summary>An uninstall takes the program and nothing else. Nothing here reaches the real Recycle Bin.</summary>
public sealed class UninstallSafetyTests : IDisposable
{
    private readonly string _root = Directory.CreateTempSubdirectory("owo-uninstall-").FullName;
    private readonly List<string> _trashed = new();

    public void Dispose() => Directory.Delete(_root, recursive: true);

    private string Tools => Path.Combine(_root, "Tools");
    private PathResolver Paths => new(new Dictionary<string, string> { ["ToolsDir"] = Tools });

    private bool Trash(IReadOnlyCollection<string> paths)
    {
        foreach (var path in paths)
        {
            _trashed.Add(path);
            if (Directory.Exists(path)) Directory.Delete(path, recursive: true); else File.Delete(path);
        }
        return true;
    }

    private static CatalogItem Nginx() => new() { Id = "nginx", Name = "Nginx", Install = new() { Method = "portable", ExtractTo = "${ToolsDir}/nginx" } };

    private string Put(string relative, string text = "x")
    {
        var path = Path.Combine(_root, relative);
        Directory.CreateDirectory(Path.GetDirectoryName(path)!);
        File.WriteAllText(path, text);
        return path;
    }

    private void Unpack(string folder, bool updating = false, params string[] files)
    {
        var record = InstallRecord.Begin("nginx", folder, updating);
        foreach (var file in files) record.Copy(Put("source/" + file, "new"), file);
        record.Save();
    }

    // From the source file: the output can be anywhere.
    private static string RepoRoot([System.Runtime.CompilerServices.CallerFilePath] string here = "")
        => Path.GetFullPath(Path.Combine(Path.GetDirectoryName(here)!, "..", ".."));

    [Fact]
    public void Deleting_configuration_never_takes_a_shared_folder()
    {
        var catalog = CatalogLoader.Load(Path.Combine(RepoRoot(), "catalog", "catalog.json"));
        var paths = new PathResolver(catalog.PathVars);
        var seen = 0;
        foreach (var item in catalog.Items.Where(i => i.Config?.Target != null))
        {
            seen++;
            foreach (var path in OwnFolder.ExistingConfig(item, paths))
            {
                Assert.False(PathGuard.IsShared(path), $"{item.Id}: {path}");
                Assert.True(File.Exists(path) && !Directory.Exists(path), $"{item.Id}: {path}");
            }
        }
        Assert.True(seen >= 9);
    }

    [Fact]
    public void The_catalog_names_the_files_wherever_the_folder_is_shared()
    {
        var root = RepoRoot();
        var catalog = CatalogLoader.Load(Path.Combine(root, "catalog", "catalog.json"));
        Assert.DoesNotContain(CatalogValidator.Validate(catalog, root), i => i.Level == IssueLevel.Error);
        catalog.Items.First(i => i.Id == "git").Config!.Files = null;
        Assert.Contains(CatalogValidator.Validate(catalog, root), i => i is { Level: IssueLevel.Error, ItemId: "git" });
    }

    [Fact]
    public void No_program_of_the_catalog_takes_a_file_that_is_not_its_own()
    {
        var home = Path.Combine(_root, "home");
        string Moved(string path) => path.Replace("%USERPROFILE%", home, StringComparison.OrdinalIgnoreCase)
            .Replace("%APPDATA%", Path.Combine(home, "AppData", "Roaming"), StringComparison.OrdinalIgnoreCase)
            .Replace("%LOCALAPPDATA%", Path.Combine(home, "AppData", "Local"), StringComparison.OrdinalIgnoreCase);
        bool Delete(IReadOnlyCollection<string> paths)
        {
            foreach (var p in paths) { if (Directory.Exists(p)) Directory.Delete(p, true); else File.Delete(p); }
            return true;
        }

        var (configs, folders) = (0, 0);
        var paths = new PathResolver(new Dictionary<string, string> { ["ToolsDir"] = Tools, ["DevRoot"] = Path.Combine(_root, "Dev") });
        foreach (var item in CatalogLoader.Load(Path.Combine(RepoRoot(), "catalog", "catalog.json")).Items)
        {
            var strangers = new List<string>();
            // Somebody else's file in every folder on the way down.
            void Surround(string dir)
            {
                for (var d = Path.GetDirectoryName(Path.GetFullPath(dir)); d != null && d.Length >= _root.Length; d = Path.GetDirectoryName(d))
                    strangers.Add(Put(Path.GetRelativePath(_root, Path.Combine(d, "stranger.txt"))));
            }

            if (item.Config?.Target is { } target)
            {
                item.Config.Target = Moved(target);
                var dir = paths.Resolve(item.Config.Target);
                Assert.True(dir.StartsWith(_root, StringComparison.OrdinalIgnoreCase), $"{item.Id}: {dir}");
                Surround(dir);
                foreach (var f in item.Config.Files ?? new()) Put(Path.GetRelativePath(_root, Path.Combine(dir, f)));
                strangers.Add(Put(Path.GetRelativePath(_root, Path.Combine(dir, "stranger.txt"))));
                var found = OwnFolder.ExistingConfig(item, paths);
                Assert.Equal(item.Config.Files?.Count ?? 0, found.Count);
                Delete(found);
                configs++;
            }
            if ((item.Install.Dest ?? item.Install.ExtractTo) is { } place)
            {
                var dir = paths.Resolve(Moved(place));
                Assert.True(dir.StartsWith(_root, StringComparison.OrdinalIgnoreCase), $"{item.Id}: {dir}");
                Surround(dir);
                Put(Path.GetRelativePath(_root, Path.Combine(dir, item.Install.Method == "git" ? ".git/HEAD" : "own.exe")));
                OwnFolder.Remove(item, dir, paths, Delete);
                folders++;
            }
            Assert.All(strangers, s => Assert.True(File.Exists(s), $"{item.Id}: {s}"));
        }
        Assert.True(configs > 0 && folders > 0);
    }

    [Fact]
    public void Listed_configuration_files_go_and_their_neighbours_stay()
    {
        var item = new CatalogItem { Id = "git", Name = "Git", Config = new() { Target = Path.Combine(_root, "home"), Files = new() { ".gitconfig", "../outside.txt", "missing" } } };
        var own = Put("home/.gitconfig");
        Put("home/photo.jpg");
        Put("outside.txt");
        Assert.Equal(new[] { Path.GetFullPath(own) }, OwnFolder.ExistingConfig(item, Paths));
    }

    /// <summary>The folder has the name of the program, but there is more in it than settings.</summary>
    [Fact]
    public void Without_a_list_of_files_there_is_no_configuration_to_delete()
    {
        var item = new CatalogItem { Id = "lmstudio", Name = "LM Studio", Config = new() { Target = Path.Combine(_root, "home/.lmstudio") } };
        Put("home/.lmstudio/settings.json");
        Put("home/.lmstudio/conversations/chat.json");
        Assert.Empty(OwnFolder.ExistingConfig(item, Paths));
    }

    [Theory]
    [InlineData(Environment.SpecialFolder.UserProfile)]
    [InlineData(Environment.SpecialFolder.DesktopDirectory)]
    [InlineData(Environment.SpecialFolder.MyDocuments)]
    [InlineData(Environment.SpecialFolder.LocalApplicationData)]
    [InlineData(Environment.SpecialFolder.ProgramFiles)]
    [InlineData(Environment.SpecialFolder.System)]
    public void Folders_of_the_user_and_of_Windows_are_shared(Environment.SpecialFolder folder)
        => Assert.True(PathGuard.IsShared(Environment.GetFolderPath(folder)));

    [Fact]
    public void Downloads_the_drive_and_the_tools_folder_are_shared()
    {
        Assert.True(PathGuard.IsShared(Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.UserProfile), "Downloads")));
        Assert.True(PathGuard.IsShared(Path.GetPathRoot(_root)!));
        Assert.True(OwnFolder.IsShared(Tools, Paths));
        Assert.True(OwnFolder.IsShared(_root, Paths));
        Assert.False(OwnFolder.IsShared(Path.Combine(Tools, "nginx"), Paths));
    }

    [Theory]
    [InlineData("nginx", true)]
    [InlineData("nginx-1.27.4", true)]
    [InlineData("Nginx/1.27", true)]
    [InlineData("nginx sites", false)]
    [InlineData("stuff", false)]
    [InlineData("nginx/conf", false)]
    public void A_folder_is_the_programs_own_by_its_name(string folder, bool own)
        => Assert.Equal(own, OwnFolder.IsDedicated(Path.Combine(Tools, folder), Nginx(), Paths));

    [Fact]
    public void Git_does_not_own_a_GitHub_folder()
        => Assert.False(OwnFolder.IsDedicated(Path.Combine(_root, "GitHub"), new CatalogItem { Id = "git", Name = "Git" }, Paths));

    [Fact]
    public void The_programs_own_folder_goes_as_a_whole()
    {
        var folder = Path.Combine(Tools, "nginx");
        Unpack(folder, false, "nginx.exe", "conf/nginx.conf");
        Assert.Equal(StepStatus.Ok, OwnFolder.Remove(Nginx(), folder, Paths, Trash).Status);
        Assert.Equal(new[] { folder }, _trashed);
    }

    [Fact]
    public void Installed_right_into_the_tools_folder_only_its_own_files_go()
    {
        Put("Tools/other/keep.txt");
        Put("Tools/readme.txt", "mine");
        Unpack(Tools, false, "nginx.exe", "conf/nginx.conf", "readme.txt");
        Assert.Equal(StepStatus.Ok, OwnFolder.Remove(Nginx(), Tools, Paths, Trash).Status);
        Assert.Equal(new[] { "other", "readme.txt" }, Directory.EnumerateFileSystemEntries(Tools).Select(Path.GetFileName).Order());
        Assert.True(File.Exists(Path.Combine(Tools, "other", "keep.txt")));
    }

    [Fact]
    public void Two_programs_in_one_folder_leave_each_other_alone()
    {
        var folder = Path.Combine(Tools, "nginx");
        Unpack(folder, false, "nginx.exe");
        var other = InstallRecord.Begin("php", folder, updating: false);
        other.Copy(Put("source/php.exe"), "php.exe");
        other.Save();
        Assert.Equal(StepStatus.Ok, OwnFolder.Remove(Nginx(), folder, Paths, Trash).Status);
        Assert.True(File.Exists(Path.Combine(folder, "php.exe")));
        Assert.False(File.Exists(Path.Combine(folder, "nginx.exe")));
    }

    [Fact]
    public void Without_a_record_a_folder_with_another_name_is_refused()
    {
        var file = Put("Portable apps/nginx.exe");
        var outcome = OwnFolder.Remove(Nginx(), Path.GetDirectoryName(file)!, Paths, Trash);
        Assert.Equal(StepStatus.Failed, outcome.Status);
        Assert.Empty(_trashed);
        Assert.True(File.Exists(file));
    }

    [Fact]
    public void A_record_cannot_point_out_of_its_folder()
    {
        var outside = Put("private.txt");
        Unpack(Tools, false, "nginx.exe");
        Put("Tools/other.txt");
        var file = Path.Combine(Tools, ".owowindeployer-nginx.json");
        File.WriteAllText(file, File.ReadAllText(file).Replace("\"nginx.exe\"", "\"nginx.exe\",\"../private.txt\""));
        OwnFolder.Remove(Nginx(), Tools, Paths, Trash);
        Assert.True(File.Exists(outside));
    }

    [Fact]
    public void A_cancelled_install_takes_back_only_what_it_added()
    {
        Put("Tools/mine.txt", "mine");
        var record = InstallRecord.Begin("nginx", Tools, updating: false);
        record.Copy(Put("source/a.txt"), "sub/deep/a.txt");
        record.RollBack();
        Assert.Equal(new[] { "mine.txt" }, Directory.EnumerateFileSystemEntries(Tools).Select(Path.GetFileName));

        var fresh = Path.Combine(_root, "fresh");
        record = InstallRecord.Begin("nginx", fresh, updating: false);
        record.Copy(Put("source/b.txt"), "b.txt");
        record.RollBack();
        Assert.False(Directory.Exists(fresh));
    }

    [Fact]
    public void Updating_an_install_from_before_there_were_records_starts_none()
    {
        Put("Tools/nginx/nginx.exe", "old");
        Unpack(Path.Combine(Tools, "nginx"), updating: true, "nginx.exe", "new.dll");
        Assert.Null(InstallRecord.Load("nginx", Path.Combine(Tools, "nginx")));
        Assert.Equal(StepStatus.Ok, OwnFolder.Remove(Nginx(), Path.Combine(Tools, "nginx"), Paths, Trash).Status);
    }

    [Fact]
    public void Cancelling_leaves_the_install_folder_alone()
    {
        var file = Put("Tools/nginx/nginx.exe");
        Cleanup.RemoveInstallResidue(Nginx());
        Assert.True(File.Exists(file));
    }
}
