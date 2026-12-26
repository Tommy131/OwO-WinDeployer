using System.Diagnostics;
using OwOWinDeployer.Core.Engine.Installers;
using OwOWinDeployer.Core.I18n;
using OwOWinDeployer.Core.Models;
using OwOWinDeployer.Core.Util;

namespace OwOWinDeployer.Core.Engine;

/// <summary>Updates an already-installed item to the latest version.
/// Packages the update check matched are upgraded under the id and source they are installed with; otherwise
/// winget → <c>winget upgrade</c>; git → <c>git pull</c>; portable/vscode-ext → re-run the installer
/// (idempotent, fetches the latest). "No applicable upgrade" is reported as success, not failure.</summary>
public static class Updater
{
    public static readonly string[] SupportedMethods = { "winget", "winget-bundle", "git", "portable", "vscode-ext", "github-setup" };

    public static bool CanUpdate(CatalogItem item)
        => SupportedMethods.Contains(item.Install.Method) || item.PendingUpgrades.Count > 0;

    public static async Task<StepOutcome> UpdateAsync(CatalogItem item, EngineContext ctx)
    {
        var ins = item.Install;
        ctx.Step(Localizer.T("engine.update.checking"));
        if (item.PendingUpgrades is { Count: > 0 } pending)
            return pending.Count == 1
                ? Interpret(await Upgrade(pending[0].Id, pending[0].Source, ctx))
                : await UpgradeAll(pending.Select(p => (p.Id, p.Source)), ctx);

        switch (ins.Method)
        {
            case "winget" when ins.Id != null:
                return Interpret(await Upgrade(await Detection.InstalledIdAsync(ins.Id) ?? ins.Id, null, ctx));

            case "winget-bundle" when ins.Ids is { Count: > 0 } ids:
                return await UpgradeAll(ids.Select(id => (id, "")), ctx);

            case "git" when ins.Repo != null && ins.Dest != null:
            {
                var dest = ctx.Path.Resolve(item.InstallPathOverride ?? ins.Dest);
                if (!Directory.Exists(System.IO.Path.Combine(dest, ".git")))
                    return StepOutcome.Fail(Localizer.T("engine.update.noRepo"));
                var r = await Proc.RunAsync("git", new[] { "-C", dest, "pull", "--ff-only" }, ct: ctx.Ct);
                if (!r.Ok) return StepOutcome.Fail(Localizer.Format("engine.update.gitPullExit", r.ExitCode));
                // MATCHED: git's own stdout (EN + zh-CN), not user-facing — do not localize these literals.
                var same = r.StdOut.Contains("up to date", StringComparison.OrdinalIgnoreCase)
                           || r.StdOut.Contains("已经是最新");
                return StepOutcome.Done(same ? UpToDate : Updated);
            }

            case "portable" when ins.Url != null && ins.ExtractTo != null:
            {
                var o = await new PortableInstaller { Updating = true }.RunAsync(item, ctx);
                return o.Status == StepStatus.Ok ? StepOutcome.Done(Localizer.T("engine.update.portableRefetched")) : o;
            }

            case "vscode-ext":
                return await new VscodeExtInstaller().RunAsync(item, ctx);

            case "github-setup":
                return await new GithubSetupInstaller().RunAsync(item, ctx);

            default:
                return StepOutcome.Fail(Localizer.T("engine.update.unsupported"));
        }
    }

    /// <summary>Install a specific (older) version over the installed one — winget only.</summary>
    public static async Task<StepOutcome> DowngradeAsync(CatalogItem item, EngineContext ctx)
    {
        var ins = item.Install;
        if (ins.Method != "winget" || ins.Id == null) return StepOutcome.Fail(Localizer.T("engine.update.onlyWingetDowngrade"));
        var v = item.Version;
        if (string.IsNullOrEmpty(v)) return StepOutcome.Fail(Localizer.T("engine.update.noTargetVersion"));
        ctx.Step(Localizer.Format("engine.update.downgradeTo", v));
        var r = await Proc.RunAsync("winget", new[]
        {
            "install", "--id", ins.Id, "-e", "--version", v, "--force",
            "--accept-source-agreements", "--accept-package-agreements", "--disable-interactivity",
        }, ct: ctx.Ct);
        return r.Ok ? StepOutcome.Done(Localizer.Format("engine.update.downgraded", v)) : StepOutcome.Fail(Localizer.Format("engine.update.downgradeExit", r.ExitCode));
    }

    // Emitted result messages shown to the user. NOT the winget-stdout matchers below ("已是最新" etc.),
    // which stay Chinese because they are compared against winget's localized output on a zh-CN machine.
    private static string Updated => Localizer.T("engine.update.updated");
    private static string UpToDate => Localizer.T("engine.update.upToDate");

    private static async Task<StepOutcome> UpgradeAll(IEnumerable<(string Id, string Source)> packages, EngineContext ctx)
    {
        var failed = new List<string>();
        var changed = 0;
        foreach (var (id, source) in packages)
        {
            var o = Interpret(await Upgrade(id, source, ctx));
            if (o.Status == StepStatus.Failed) failed.Add(id);
            else if (o.Message == Updated) changed++;
        }
        if (failed.Count > 0) return StepOutcome.Fail(Localizer.Format("engine.update.failed", string.Join(", ", failed)));
        return StepOutcome.Done(changed > 0 ? Localizer.Format("engine.update.updatedCount", changed) : UpToDate);
    }

    private static Task<ProcResult> Upgrade(string id, string? source, EngineContext ctx)
    {
        var sw = Stopwatch.StartNew();
        string? last = null;
        // --include-unknown: upgrade packages whose installed version winget can't determine
        // (e.g. Sublime Merge), which winget otherwise refuses to touch.
        var args = new List<string>
        {
            "upgrade", "--id", id, "-e", "--include-unknown",
            "--accept-source-agreements", "--accept-package-agreements", "--disable-interactivity",
        };
        if (!string.IsNullOrEmpty(source)) args.AddRange(new[] { "--source", source });
        return Proc.RunStreamingAsync("winget", args.ToArray(), tok => last = WingetProgress.Handle(tok, ctx, sw, last), ct: ctx.Ct);
    }

    /// <summary>winget upgrade exits non-zero when nothing applies; treat that as "已是最新", not failure.</summary>
    private static StepOutcome Interpret(ProcResult r)
    {
        if (r.Ok) return StepOutcome.Done(Updated);
        // winget will not switch installer types (say MSI to EXE) in place. MATCHED: its stdout in Chinese and English.
        if (r.StdOut.Contains("安装技术", StringComparison.Ordinal) || r.StdOut.Contains("install technology", StringComparison.OrdinalIgnoreCase))
            return StepOutcome.Fail(Localizer.T("engine.update.differentInstaller"));
        // MATCHED: winget's own stdout (EN + zh-CN localized). These literals are compared against external
        // tool output — do NOT localize them or update detection breaks on Chinese Windows.
        var noUpgrade =
            r.StdOut.Contains("No applicable", StringComparison.OrdinalIgnoreCase)
            || r.StdOut.Contains("No available upgrade", StringComparison.OrdinalIgnoreCase)
            || r.StdOut.Contains("No newer package", StringComparison.OrdinalIgnoreCase)
            || r.StdOut.Contains("已是最新", StringComparison.OrdinalIgnoreCase)
            || r.StdOut.Contains("没有可用", StringComparison.OrdinalIgnoreCase)
            || r.StdOut.Contains("没有适用", StringComparison.OrdinalIgnoreCase);
        if (noUpgrade) return StepOutcome.Done(UpToDate);

        // Stale upstream manifest (e.g. Unity Hub's non-versioned download URL) → winget rejects the
        // download. There is no supported param to bypass the hash; surface it as a source issue.
        // MATCHED: "哈希" / "hash"+"match" are winget stdout tokens — not user-facing — leave untranslated.
        var hashMismatch = r.StdOut.Contains("哈希", StringComparison.OrdinalIgnoreCase)
            || (r.StdOut.Contains("hash", StringComparison.OrdinalIgnoreCase) && r.StdOut.Contains("match", StringComparison.OrdinalIgnoreCase));
        if (hashMismatch) return StepOutcome.Fail(Localizer.T("engine.update.hashMismatch"));

        return StepOutcome.Fail(Localizer.Format("engine.update.wingetUpgradeExit", r.ExitCode));
    }
}
