using System.Collections.Specialized;
using System.IO;
using System.Windows;
using OwOWinDeployer.App.Services.Link.Files;
using OwOWinDeployer.Core.I18n;

namespace OwOWinDeployer.App.Services.Clip;

public sealed partial class ClipSyncManager
{
    private readonly Dictionary<Guid, uint> _clipboardSequences = [];
    private VirtualClipboard? _virtualClipboard;

    private async void OnFilesCaptured(string[] paths)
    {
        var hub = _hub;
        if (!_config.ShareFiles || hub?.FileTransfers is not { } files
            || hub.Devices.FirstOrDefault(d => d.Active.Contains(LinkFeatures.ClipboardFiles)) is not { } peer) return;
        try
        {
            if (!_config.SendFilesOnCopy && await files.OfferClipboardAsync(peer.Fingerprint, paths)) return;
            await files.EnqueueAsync(peer.Fingerprint, paths, clipboard: true);
        }
        catch (OperationCanceledException) { }
        catch (Exception ex) when (FilePaths.IsPathError(ex))
        {
            Log?.Invoke(Localizer.T("clip.log.fileShareFailed"));
        }
    }

    private async Task OnClipboardOffered(ClipboardManifest manifest, uint sequence)
    {
        VirtualClipboard clipboard;
        if (_hub?.FileTransfers is not { } files || Application.Current == null) return;
        lock (_gate)
        {
            if (_disposed || !_config.ShareFiles) return;
            clipboard = _virtualClipboard ??= new();
        }
        try { await clipboard.PublishAsync(files, manifest, sequence); }
        catch (OperationCanceledException) { }
        catch (Exception ex) { Log?.Invoke(Localizer.Format("clip.log.applyFailed", ex.Message)); }
    }

    private void OnFilesReceiving(FileJob job)
    {
        lock (_gate)
        {
            if (_disposed || !_config.ShareFiles || _clipboardSequences.ContainsKey(job.Id)) return;
            // Keep the original clipboard sequence across socket reconnects and bound abandoned receipts.
            if (_clipboardSequences.Count >= 64) _clipboardSequences.Remove(_clipboardSequences.Keys.First());
            _clipboardSequences.Add(job.Id, ClipboardMonitor.GetClipboardSequenceNumber());
        }
    }

    private void OnFilesReceived(FileJob job)
    {
        uint sequence;
        lock (_gate)
            if (!_clipboardSequences.Remove(job.Id, out sequence) || sequence == 0) return;
        if (_hub is not { } hub || job.Folder is not { } folder || Application.Current?.Dispatcher is not { } ui) return;
        var permission = hub.ClipboardFilesPermission(job.Peer);
        if (permission.IsCancellationRequested) return;
        try
        {
            using var guard = new FilePaths.DirectoryGuard(folder, create: false);
            var paths = Directory.EnumerateFileSystemEntries(folder)
                .Where(path => (File.GetAttributes(path) & FileAttributes.ReparsePoint) == 0)
                .ToArray();
            if (paths.Length == 0) return;
            ui.InvokeAsync(() =>
            {
                if (_disposed || !_config.ShareFiles || permission.IsCancellationRequested
                    || ClipboardMonitor.GetClipboardSequenceNumber() != sequence) return;
                try
                {
                    var list = new StringCollection();
                    list.AddRange(paths);
                    var data = new DataObject();
                    data.SetFileDropList(list);
                    data.SetData(ClipboardMonitor.DropEffectFormat, new MemoryStream([1, 0, 0, 0]));
                    data.SetData(ClipboardMonitor.LocalOnlyFormat, new MemoryStream([0, 0, 0, 0]));
                    Clipboard.SetDataObject(data, copy: true);
                }
                catch (Exception ex) { Log?.Invoke(Localizer.Format("clip.log.applyFailed", ex.Message)); }
            });
        }
        catch (Exception ex) when (FilePaths.IsPathError(ex))
        {
            Log?.Invoke(Localizer.Format("clip.log.applyFailed", ex.Message));
        }
    }
}
