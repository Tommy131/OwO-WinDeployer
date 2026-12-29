using System.Runtime.InteropServices;
using System.Runtime.InteropServices.ComTypes;
using System.Windows.Threading;
using OwOWinDeployer.App.Services.Link.Files;

namespace OwOWinDeployer.App.Services.Clip;

internal sealed class VirtualClipboard : IDisposable
{
    private readonly CancellationTokenSource _stop = new();
    private readonly CancellationToken _lifetime;
    private readonly TaskCompletionSource<Dispatcher> _ready = new(TaskCreationOptions.RunContinuationsAsynchronously);
    private VirtualClipboardFiles? _current;

    internal VirtualClipboard()
    {
        _lifetime = _stop.Token;
        var thread = new Thread(Run) { IsBackground = true, Name = "Clipboard files" };
        thread.SetApartmentState(ApartmentState.STA);
        thread.Start();
    }

    private void Run()
    {
        var result = OleInitialize(IntPtr.Zero);
        if (result < 0)
        {
            _ready.SetException(Marshal.GetExceptionForHR(result)!);
            return;
        }
        try
        {
            var dispatcher = Dispatcher.CurrentDispatcher;
            _ready.SetResult(dispatcher);
            Dispatcher.Run();
        }
        finally
        {
            if (_current != null && OleIsCurrentClipboard(_current) == 0) OleSetClipboard(null);
            OleUninitialize();
        }
    }

    internal async Task PublishAsync(DeviceFiles files, ClipboardManifest manifest, uint sequence)
    {
        var dispatcher = await _ready.Task;
        await dispatcher.InvokeAsync(() =>
        {
            if (sequence == 0 || ClipboardMonitor.GetClipboardSequenceNumber() != sequence) return;
            files.ClipboardAvailable(manifest); // Throws if the grant was revoked while queued.
            var data = new VirtualClipboardFiles(manifest.Entries,
                stop =>
                {
                    var reader = files.OpenClipboard(manifest, stop);
                    return (reader.ReadAsync, reader);
                },
                () => files.ClipboardAvailable(manifest), _lifetime,
                manifest.PasteHistory ? shellAsync => files.OpenPaste(manifest, _lifetime, shellAsync) : null);
            Marshal.ThrowExceptionForHR(OleSetClipboard(data));
            _current = data;
        }, DispatcherPriority.Normal, _lifetime);
    }

    public void Dispose()
    {
        _stop.Cancel();
        try
        {
            var dispatcher = _ready.Task.GetAwaiter().GetResult();
            dispatcher.Invoke(() =>
            {
                if (_current != null && OleIsCurrentClipboard(_current) == 0) OleSetClipboard(null);
                _current = null;
                dispatcher.InvokeShutdown();
            });
        }
        catch (COMException) { }
        finally { _stop.Dispose(); }
    }

    [DllImport("ole32.dll")] private static extern int OleInitialize(IntPtr reserved);
    [DllImport("ole32.dll")] private static extern void OleUninitialize();
    [DllImport("ole32.dll")] private static extern int OleSetClipboard([MarshalAs(UnmanagedType.Interface)] IDataObject? data);
    [DllImport("ole32.dll")] private static extern int OleIsCurrentClipboard([MarshalAs(UnmanagedType.Interface)] IDataObject data);
}
