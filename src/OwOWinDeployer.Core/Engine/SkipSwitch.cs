using OwOWinDeployer.Core.I18n;
using OwOWinDeployer.Core.Models;

namespace OwOWinDeployer.Core.Engine;

/// <summary>Lets the running step of a batch be skipped from another thread, without cancelling the batch.</summary>
public sealed class SkipSwitch
{
    private readonly object _gate = new();
    private CancellationTokenSource? _current;
    private bool _asked;

    /// <summary>A "local" installer is a window of its own that goes on when we stop waiting for it, and the manual
    /// methods finish at once: neither can be skipped.</summary>
    public static bool Supports(CatalogItem item) => item.Install.Method is not ("local" or "manual" or "github-release");

    /// <summary>Skips the running step. False when none is running.</summary>
    public bool Skip()
    {
        CancellationTokenSource? running;
        lock (_gate)
        {
            running = _current;
            if (running == null) return false;
            _asked = true;
        }
        // Outside the lock: cancelling runs the step's continuations. The step may have ended meanwhile.
        try { running.Cancel(); }
        catch (ObjectDisposedException) { }
        return true;
    }

    /// <summary>Runs one step. Skipped is true when the user asked for it and the step did not finish anyway.</summary>
    public async Task<(StepOutcome Outcome, bool Skipped)> RunAsync(CancellationToken batch,
        Func<CancellationToken, Task<StepOutcome>> step)
    {
        var own = CancellationTokenSource.CreateLinkedTokenSource(batch);
        lock (_gate) { _current = own; _asked = false; }
        StepOutcome outcome;
        try { outcome = await step(own.Token); }
        catch (Exception ex) { outcome = StepOutcome.Fail(ex.Message); }
        bool asked;
        lock (_gate) { _current = null; asked = _asked; }
        own.Dispose();
        return asked && outcome.Status != StepStatus.Ok && !batch.IsCancellationRequested
            ? (StepOutcome.Skip(Localizer.T("engine.skippedByUser")), true)
            : (outcome, false);
    }
}
