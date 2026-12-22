using System.IO.Compression;
using System.IO.Enumeration;
using System.Security.Cryptography;
using OwOWinDeployer.Core.I18n;
using OwOWinDeployer.Core.Models;
using OwOWinDeployer.Core.Util;

namespace OwOWinDeployer.Core.Engine.Installers;

/// <summary>Deploys a program published as a GitHub release archive that carries its own setup program:
/// download the latest release, verify it against the release's checksum list (mandatory, because the
/// program is about to run), then let the program install itself. <c>detect.path</c> is where it ends up;
/// running this again updates an older install and leaves a current one alone.</summary>
public sealed class GithubSetupInstaller : IInstaller
{
    public const string Name = "github-setup";

    private readonly SetupHost _host;

    public GithubSetupInstaller(SetupHost? host = null) => _host = host ?? new SetupHost();

    public string Method => Name;

    public async Task<StepOutcome> RunAsync(CatalogItem item, EngineContext ctx)
    {
        var ins = item.Install;
        if (ins.Repo is null || ins.Asset is null || ins.Sums is null || ins.Run is null || item.Detect?.Path is null)
            return StepOutcome.Fail(Localizer.T("engine.setup.incomplete"));
        var installed = ctx.Path.Resolve(item.Detect.Path);

        ReleaseInfo release;
        try
        {
            ctx.Step(Localizer.Format("engine.setup.query", ins.Repo));
            release = await _host.LatestRelease(ins.Repo, ctx.Ct);
        }
        catch (Exception ex) when (!ctx.Ct.IsCancellationRequested)
        {
            return StepOutcome.Fail(Localizer.Format("engine.setup.queryFail", ex.Message));
        }

        if (!File.Exists(installed)) return await InstallAsync(item, release, installed, ctx);

        var current = await VersionAsync(installed, ctx.Ct);
        if (current != null && SemVer.Compare(current, release.Tag) >= 0)
            return StepOutcome.Done(Localizer.T("engine.update.upToDate"));
        if (ins.UpdateArgs is null) return await InstallAsync(item, release, installed, ctx);

        ctx.Step(Localizer.Format("engine.setup.updating", release.Tag));
        var update = await RunReportedAsync(installed, ins.UpdateArgs, ctx);
        return update.Ok ? StepOutcome.Done(Localizer.T("engine.update.updated")) : Failed(update);
    }

    /// <summary>Runs the program's own uninstaller. It runs from a temporary copy, because a program on
    /// Windows cannot delete the file it is running from.</summary>
    public async Task<StepOutcome> UninstallAsync(CatalogItem item, PathResolver pr, bool purge,
        CancellationToken ct, Action<string>? report)
    {
        var args = purge ? item.Install.PurgeArgs ?? item.Install.UninstallArgs : item.Install.UninstallArgs;
        if (args is null || item.Detect?.Path is null) return StepOutcome.Fail(Localizer.T("engine.uninstall.unsupported"));
        var installed = pr.Resolve(item.Detect.Path);
        if (!File.Exists(installed)) return StepOutcome.Fail(Localizer.Format("engine.setup.notInstalled", installed));

        var work = Directory.CreateTempSubdirectory("owowindeployer_setup_").FullName;
        try
        {
            var copy = Path.Combine(work, Path.GetFileName(installed));
            File.Copy(installed, copy);
            var ctx = new EngineContext { Path = pr, RepoRoot = work, Ct = ct, Report = report };
            var r = await RunReportedAsync(copy, args, ctx);
            return r.Ok
                ? StepOutcome.Done(Localizer.T(purge ? "engine.uninstall.donePurged" : "engine.uninstall.done"))
                : Failed(r);
        }
        finally { TryDelete(work); }
    }

    private async Task<StepOutcome> InstallAsync(CatalogItem item, ReleaseInfo release, string installed,
        EngineContext ctx)
    {
        var ins = item.Install;
        var asset = release.Assets.Keys.FirstOrDefault(n => FileSystemName.MatchesSimpleExpression(ins.Asset!, n));
        if (asset is null || !release.Assets.TryGetValue(ins.Sums!, out var sumsUrl))
            return StepOutcome.Fail(Localizer.Format("engine.setup.noAsset", release.Tag));

        var work = Directory.CreateTempSubdirectory("owowindeployer_setup_").FullName;
        try
        {
            var archive = Path.Combine(work, Path.GetFileName(asset));
            var sums = Path.Combine(work, "checksums.txt");
            ctx.Step(Localizer.Format("engine.install.downloadStart", $"{asset} ({release.Tag})"));
            await _host.Download(release.Assets[asset], archive, ctx);
            await _host.Download(sumsUrl, sums, ctx);

            ctx.Step(Localizer.T("engine.install.sha256"));
            var expected = ExpectedHash(await File.ReadAllLinesAsync(sums, ctx.Ct), asset);
            if (expected is null) return StepOutcome.Fail(Localizer.Format("engine.setup.noChecksum", asset));
            string actual;
            await using (var stream = File.OpenRead(archive))
                actual = Convert.ToHexString(await SHA256.HashDataAsync(stream, ctx.Ct));
            if (!actual.Equals(expected, StringComparison.OrdinalIgnoreCase))
                return StepOutcome.Fail(Localizer.Format("engine.setup.hashMismatch", asset));

            ctx.Step(Localizer.T("engine.install.extract"));
            var unpacked = Path.Combine(work, "x");
            ZipFile.ExtractToDirectory(archive, unpacked);
            var setup = Directory.EnumerateFiles(unpacked, ins.Run!, SearchOption.AllDirectories).FirstOrDefault();
            if (setup is null) return StepOutcome.Fail(Localizer.Format("engine.setup.noProgram", ins.Run!));

            var args = ins.Args;
            if (ins.Requires != null && !File.Exists(ctx.Path.Resolve(ins.Requires)))
            {
                ctx.Step(Localizer.Format("engine.setup.fallback", ctx.Path.Resolve(ins.Requires)));
                args = ins.FallbackArgs ?? ins.Args;
            }

            ctx.Step(Localizer.T("engine.install.runInstaller"));
            var result = await RunReportedAsync(setup, args, ctx);
            if (!result.Ok) return Failed(result);
            return File.Exists(installed)
                ? StepOutcome.Done(release.Tag)
                : StepOutcome.Fail(Localizer.Format("engine.setup.notInstalled", installed));
        }
        finally { TryDelete(work); }
    }

    /// <summary>Runs the program and shows its output. Lines carrying an address are held back: the
    /// panel address contains a secret sign-in path, which must not end up in a log.</summary>
    private async Task<ProcResult> RunReportedAsync(string program, string? args, EngineContext ctx)
    {
        var result = await _host.Run(program, Split(args), ctx.Ct);
        var hidden = false;
        foreach (var line in Lines(result.StdOut).Concat(Lines(result.StdErr)))
            if (line.Contains("://", StringComparison.Ordinal)) hidden = true;
            else ctx.Step(line);
        if (hidden) ctx.Step(Localizer.T("engine.setup.addressHidden"));
        return result;
    }

    private async Task<string?> VersionAsync(string program, CancellationToken ct)
    {
        using var timeout = CancellationTokenSource.CreateLinkedTokenSource(ct);
        timeout.CancelAfter(TimeSpan.FromSeconds(15));
        try
        {
            var r = await _host.Run(program, new[] { "version" }, timeout.Token);
            var last = r.StdOut.Split((char[]?)null, StringSplitOptions.RemoveEmptyEntries).LastOrDefault();
            return r.Ok && last != null && last.Any(char.IsDigit) ? last : null;
        }
        catch (Exception) when (!ct.IsCancellationRequested) { return null; }
    }

    /// <summary>The hash listed for <paramref name="file"/> in "&lt;hex&gt;  &lt;name&gt;" lines, or null.</summary>
    private static string? ExpectedHash(IEnumerable<string> lines, string file)
        => lines.Select(l => l.Split((char[]?)null, StringSplitOptions.RemoveEmptyEntries))
            .FirstOrDefault(p => p.Length == 2 && p[1].TrimStart('*').Equals(file, StringComparison.OrdinalIgnoreCase))?[0];

    private static StepOutcome Failed(ProcResult r)
        => StepOutcome.Fail(Localizer.Format("engine.install.exeExit", r.ExitCode));

    private static IEnumerable<string> Lines(string text)
        => text.Split('\n', StringSplitOptions.RemoveEmptyEntries | StringSplitOptions.TrimEntries);

    private static string[] Split(string? args)
        => args?.Split(' ', StringSplitOptions.RemoveEmptyEntries) ?? Array.Empty<string>();

    private static void TryDelete(string dir)
    {
        try { Directory.Delete(dir, true); } catch { /* best effort: it is in the temp folder */ }
    }
}
