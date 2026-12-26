using System.IO.Compression;
using System.Security.Cryptography;
using OwOWinDeployer.Core;
using OwOWinDeployer.Core.Engine;
using OwOWinDeployer.Core.Engine.Installers;
using OwOWinDeployer.Core.Models;
using OwOWinDeployer.Core.Util;
using Xunit;

namespace OwOWinDeployer.Core.Tests;

/// <summary>The github-setup method against a fake GitHub and a fake program: nothing is downloaded,
/// executed or installed.</summary>
public sealed class GithubSetupTests : IDisposable
{
    private const string Archive = "tool-v1.2.0-windows-x64.zip";
    private const string Secret = "Panel address: https://192.168.1.5:8443/s3cret";

    private readonly string _root = Directory.CreateTempSubdirectory("owo_setup_test_").FullName;
    private readonly List<(string File, string Args)> _runs = new();
    private readonly List<string> _steps = new();
    private int _downloads;
    private string _installedVersion = "v1.2.0";
    private string? _sums;          // null → the correct list
    private int _exitCode;

    private string Installed => Path.Combine(_root, "installed", "toolctl.exe");
    private string Requirement => Path.Combine(_root, "vmrest.exe");

    public void Dispose()
    {
        try { Directory.Delete(_root, true); } catch { /* temp folder */ }
    }

    private CatalogItem Item() => new()
    {
        Id = "tool",
        Name = "Tool",
        Install = new InstallSpec
        {
            Method = GithubSetupInstaller.Name, Repo = "o/tool", Asset = "tool-*-windows-x64.zip",
            Sums = "SHA256SUMS.txt", Run = "toolctl.exe", Args = "install -source vmware",
            FallbackArgs = "install -source none", Requires = Requirement,
            UpdateArgs = "update -yes", UninstallArgs = "uninstall -yes", PurgeArgs = "uninstall -yes -purge",
        },
        Detect = new DetectSpec { Path = Installed },
    };

    private EngineContext Context() => new()
    {
        Path = new PathResolver(new Dictionary<string, string>()), RepoRoot = _root, Report = _steps.Add,
    };

    private static string Here([System.Runtime.CompilerServices.CallerFilePath] string path = "") => path;

    private GithubSetupInstaller Installer() => new(new SetupHost
    {
        LatestRelease = (_, _) => Task.FromResult(new ReleaseInfo("v1.2.0", new Dictionary<string, string>
        {
            [Archive] = "https://example.invalid/archive",
            ["SHA256SUMS.txt"] = "https://example.invalid/sums",
        })),
        Download = async (url, dest, _) =>
        {
            _downloads++;
            var zip = Package();
            if (url.EndsWith("archive", StringComparison.Ordinal)) await File.WriteAllBytesAsync(dest, zip);
            else await File.WriteAllTextAsync(dest, _sums ?? $"{Convert.ToHexString(SHA256.HashData(zip))}  {Archive}\n");
        },
        Run = (file, args, _) =>
        {
            var line = string.Join(' ', args);
            _runs.Add((file, line));
            if (line == "version") return Task.FromResult(new ProcResult(0, "toolctl " + _installedVersion + "\n", ""));
            if (line.StartsWith("install", StringComparison.Ordinal) && _exitCode == 0) PutInstalled();
            return Task.FromResult(new ProcResult(_exitCode, "Installation finished.\n" + Secret + "\n", ""));
        },
    });

    private byte[]? _package;

    private byte[] Package()
    {
        if (_package != null) return _package;
        using var memory = new MemoryStream();
        using (var zip = new ZipArchive(memory, ZipArchiveMode.Create, leaveOpen: true))
        using (var entry = new StreamWriter(zip.CreateEntry("tool-v1.2.0/toolctl.exe").Open()))
            entry.Write("not a real program");
        return _package = memory.ToArray();
    }

    private void PutInstalled()
    {
        Directory.CreateDirectory(Path.GetDirectoryName(Installed)!);
        File.WriteAllText(Installed, "installed");
    }

    [Fact]
    public async Task Fresh_install_verifies_then_runs_the_packaged_program()
    {
        File.WriteAllText(Requirement, "");

        var outcome = await Installer().RunAsync(Item(), Context());

        Assert.Equal(StepStatus.Ok, outcome.Status);
        var run = Assert.Single(_runs);
        Assert.Equal("install -source vmware", run.Args);
        Assert.False(File.Exists(run.File), "the temporary package should be removed");
    }

    [Fact]
    public async Task Missing_requirement_uses_the_fallback_arguments()
    {
        await Installer().RunAsync(Item(), Context());

        Assert.Equal("install -source none", Assert.Single(_runs).Args);
    }

    [Theory]
    [InlineData("0000000000000000000000000000000000000000000000000000000000000000  tool-v1.2.0-windows-x64.zip")]
    [InlineData("")]
    public async Task Nothing_runs_unless_the_checksum_matches(string sums)
    {
        _sums = sums;

        var outcome = await Installer().RunAsync(Item(), Context());

        Assert.Equal(StepStatus.Failed, outcome.Status);
        Assert.Empty(_runs);
    }

    [Fact]
    public async Task A_failing_setup_program_fails_the_step()
    {
        _exitCode = 1;

        var outcome = await Installer().RunAsync(Item(), Context());

        Assert.Equal(StepStatus.Failed, outcome.Status);
    }

    [Fact]
    public async Task Lines_with_an_address_are_not_reported()
    {
        await Installer().RunAsync(Item(), Context());

        Assert.Contains("Installation finished.", _steps);
        Assert.DoesNotContain(_steps, s => s.Contains("s3cret", StringComparison.Ordinal));
    }

    [Fact]
    public async Task A_current_install_is_left_alone()
    {
        PutInstalled();

        var outcome = await Installer().RunAsync(Item(), Context());

        Assert.Equal(StepStatus.Ok, outcome.Status);
        Assert.Equal(0, _downloads);
        Assert.Equal("version", Assert.Single(_runs).Args);
    }

    [Fact]
    public async Task An_older_install_updates_itself()
    {
        PutInstalled();
        _installedVersion = "v1.1.0";

        await Installer().RunAsync(Item(), Context());

        Assert.Equal(new[] { "version", "update -yes" }, _runs.Select(r => r.Args));
        Assert.Equal(0, _downloads);
    }

    [Theory]
    [InlineData(false, "uninstall -yes")]
    [InlineData(true, "uninstall -yes -purge")]
    public async Task Uninstall_runs_a_copy_of_the_installed_program(bool purge, string expected)
    {
        PutInstalled();
        var context = Context();

        var outcome = await Installer().UninstallAsync(Item(), context.Path, purge, CancellationToken.None, null);

        Assert.Equal(StepStatus.Ok, outcome.Status);
        var run = Assert.Single(_runs);
        Assert.Equal(expected, run.Args);
        Assert.NotEqual(Installed, run.File);
    }

    [Fact]
    public void The_shipped_OwO_Host_entry_is_complete()
    {
        var dir = new DirectoryInfo(Path.GetDirectoryName(Here())!);
        while (dir != null && !File.Exists(Path.Combine(dir.FullName, "catalog", "catalog.json"))) dir = dir.Parent;
        Assert.NotNull(dir);
        var catalog = CatalogLoader.Load(Path.Combine(dir!.FullName, "catalog", "catalog.json"));

        var item = Assert.Single(catalog.Items, i => i.Id == "owo-host");

        Assert.Equal(GithubSetupInstaller.Name, item.Install.Method);
        Assert.DoesNotContain(CatalogValidator.Validate(catalog, dir.FullName), i => i.ItemId == "owo-host");
    }
}
