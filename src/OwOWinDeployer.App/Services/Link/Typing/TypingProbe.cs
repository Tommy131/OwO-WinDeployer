namespace OwOWinDeployer.App.Services.Link.Typing;

internal sealed class TypingProbe(ITypingSource source, Func<bool>? allowed = null)
{
    internal static readonly TimeSpan Deadline = TimeSpan.FromMilliseconds(200);
    private readonly TypingBackoff _backoff = new();
    private readonly List<Task<TypingRead>> _slow = [];

    public async Task<TypingRead> ReadAsync(TypingTarget target)
    {
        _slow.RemoveAll(t => t.IsCompleted);
        if (allowed?.Invoke() == false || _backoff.Blocked(target.Process, Environment.TickCount64) || _slow.Count >= 4) return default;
        var work = Task.Run(() => allowed?.Invoke() == false ? default : source.Read(target));
        try
        {
            var result = await work.WaitAsync(Deadline);
            _backoff.Success(target.Process);
            return allowed?.Invoke() == false ? default : result;
        }
        catch (TimeoutException)
        {
            _backoff.Timeout(target.Process, Environment.TickCount64);
            // UI Automation cannot cancel a provider call. Bound outstanding calls and forget late results.
            _slow.Add(work);
            return default;
        }
        catch (Exception) { return default; }
    }
}
