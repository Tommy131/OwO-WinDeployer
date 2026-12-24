using System.Runtime.InteropServices;

namespace OwOWinDeployer.App.Services.Fleet;

/// <summary>Holds off sleep while an instance lives. The request belongs to a thread, so it gets its own.</summary>
public sealed class KeepAwake : IDisposable
{
    private const uint Continuous = 0x80000000, SystemRequired = 0x00000001;
    private readonly ManualResetEventSlim _done = new();

    public KeepAwake()
    {
        new Thread(() =>
        {
            SetThreadExecutionState(Continuous | SystemRequired);
            _done.Wait();
            SetThreadExecutionState(Continuous);
        }) { IsBackground = true, Name = "FleetKeepAwake" }.Start();
    }

    public void Dispose() => _done.Set();

    [DllImport("kernel32.dll")]
    private static extern uint SetThreadExecutionState(uint state);
}
