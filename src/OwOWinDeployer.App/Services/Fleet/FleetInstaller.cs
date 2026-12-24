using OwOWinDeployer.Core;
using OwOWinDeployer.Core.Engine;
using OwOWinDeployer.Core.Engine.Installers;
using OwOWinDeployer.Core.Models;

namespace OwOWinDeployer.App.Services.Fleet;

/// <summary>The part of the install engine the agent uses, so tests can run a deployment without installing.</summary>
public interface IFleetInstaller
{
    Task<List<PlanItem>> PlanAsync(IEnumerable<CatalogItem> items, PathResolver paths);
    Task ApplyAsync(List<PlanItem> plan, EngineContext ctx, Action<PlanItem> onStart, Action<RunResult> onDone);
}

public sealed class EngineFleetInstaller : IFleetInstaller
{
    private readonly InstallEngine _engine = new();

    public Task<List<PlanItem>> PlanAsync(IEnumerable<CatalogItem> items, PathResolver paths)
    {
        Detection.ResetCache();   // the machine may have changed since the last look
        return _engine.BuildPlanAsync(items, paths);
    }

    public Task ApplyAsync(List<PlanItem> plan, EngineContext ctx, Action<PlanItem> onStart, Action<RunResult> onDone)
        => _engine.ApplyAsync(plan, ctx, dryRun: false, onStart, onDone);
}
