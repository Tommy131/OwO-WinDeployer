using System.Collections.ObjectModel;
using System.IO;
using System.Windows;
using System.Windows.Threading;
using Microsoft.Win32;
using OwOWinDeployer.App.Services.Link.Files;
using OwOWinDeployer.Core.I18n;

namespace OwOWinDeployer.App.ViewModels.Link.Files;

public sealed class FileTransfersViewModel : LocalizedObject
{
    private readonly MyDevices _devices;
    private readonly DispatcherTimer _timer = new() { Interval = TimeSpan.FromMilliseconds(350) };
    private string? _error;
    private LinkDevice? _peer;
    private string? _folder;

    public FileTransfersViewModel(MyDevices devices)
    {
        _devices = devices;
        _timer.Tick += (_, _) => Refresh();
        ChangeFolderCommand = new RelayCommand(_ => ChangeFolder());
    }

    private DeviceFiles? Service => _devices.Hub?.FileTransfers;
    public ObservableCollection<FileTransferRow> Rows { get; } = [];
    public RelayCommand ChangeFolderCommand { get; }
    /// <summary>The permission for files, set by the page that owns this list.</summary>
    public DeviceFeatureViewModel? Switch { get; internal set; }
    public bool HasPeer => _peer != null;
    public bool Empty => Rows.Count == 0;
    public bool CanSend => _peer?.Active.Contains(DeviceFiles.Feature) == true && Service != null;
    public string Folder => _folder ?? "";
    public string Message => _error == null ? "" : Localizer.T(_error);
    internal void ShowError()
    {
        _error = "deviceFiles.failed";
        OnPropertyChanged(nameof(Message));
    }
    public string Hint => Localizer.T(CanSend ? "deviceFiles.hint"
        : _peer == null ? "deviceFiles.pairFirst"
        : !_peer.Allowed.Contains(DeviceFiles.Feature) ? "deviceFiles.localOff"
        : _peer.Online ? "deviceFiles.remoteOff" : "deviceFiles.offline");

    public void Show() { Refresh(); _timer.Start(); }
    public void Hide() => _timer.Stop();

    private void Refresh()
    {
        var peer = _devices.Hub?.Devices.FirstOrDefault();
        var folder = Service?.Folder;
        var changed = _peer?.Fingerprint != peer?.Fingerprint || _peer?.Online != peer?.Online
            || !(_peer?.Allowed ?? []).SequenceEqual(peer?.Allowed ?? [])
            || !(_peer?.Active ?? []).SequenceEqual(peer?.Active ?? []) || folder != _folder;
        _peer = peer;
        _folder = folder;
        if (changed) RaiseAllPropertiesChanged();

        var jobs = Service?.Jobs ?? [];
        var keys = jobs.Select(j => (j.Id, j.Incoming)).ToHashSet();
        for (var i = Rows.Count - 1; i >= 0; i--)
            if (!keys.Contains(Rows[i].Key)) Rows.RemoveAt(i);
        for (var i = 0; i < jobs.Length; i++)
        {
            var job = jobs[i];
            if (i < Rows.Count && Rows[i].Key == (job.Id, job.Incoming)) Rows[i].Update(job);
            else Rows.Insert(i, new FileTransferRow(this, job));
        }
        OnPropertyChanged(nameof(Empty));
    }

    public async Task SendAsync(IReadOnlyList<string> paths)
    {
        if (paths.Count == 0 || !CanSend || _peer == null || Service is not { } service) return;
        _error = await QueueAsync(service, _peer.Fingerprint, paths);
        OnPropertyChanged(nameof(Message));
        Refresh();
    }

    internal static async Task<string?> QueueAsync(DeviceFiles service, string fingerprint, IReadOnlyList<string> paths)
    {
        try { await service.EnqueueAsync(fingerprint, paths); return null; }
        catch (FileTransferException ex) { return Reason(ex.Result); }
        catch (OperationCanceledException) { return "deviceFiles.offline"; }
        catch (Exception ex) when (FilePaths.IsPathError(ex)) { return "deviceFiles.write"; }
    }

    internal void Act(FileJob job, TransferState action)
    {
        if (action == TransferState.Cancelled && !Dialogs.ConfirmDanger(Localizer.T("deviceFiles.confirmCancel"),
            Localizer.T("deviceFiles.title"), Localizer.T("deviceFiles.cancel"))) return;
        Try(() => Service?.Act(job, action));
    }

    internal void Remove(FileJob job) => Try(() => Service?.Remove(job));

    private void Try(Action action)
    {
        try { action(); _error = null; }
        catch (Exception ex) when (FilePaths.IsPathError(ex)) { _error = "deviceFiles.write"; }
        OnPropertyChanged(nameof(Message));
        Refresh();
    }

    private void ChangeFolder()
    {
        var dialog = new OpenFolderDialog { Title = Localizer.T("deviceFiles.changeFolder"), InitialDirectory = Folder };
        if (dialog.ShowDialog() == true) Try(() => Service?.SetFolder(dialog.FolderName));
    }

    internal static string Reason(FileResult result) => "deviceFiles." + (result switch
    {
        FileResult.Full => "full", FileResult.Unsafe => "unsafe", FileResult.Hash => "hash", FileResult.Read => "read",
        FileResult.Write or FileResult.StateWrite => "write", FileResult.Limit => "limit", FileResult.Missing => "missing", FileResult.Busy => "busy",
        FileResult.Paused => "otherPaused", FileResult.Changed => "changed", FileResult.Unreachable => "unreachable", _ => "failed",
    });

    protected override void OnCultureChanged()
    {
        base.OnCultureChanged();
        foreach (var row in Rows) row.RaiseAllPropertiesChanged();
    }
}

public sealed class FileTransferRow : ObservableObject
{
    private FileJob _job;
    internal FileTransferRow(FileTransfersViewModel owner, FileJob job)
    {
        _job = job;
        PauseCommand = new RelayCommand(_ => owner.Act(_job, TransferState.Paused));
        CancelCommand = new RelayCommand(_ => owner.Act(_job, TransferState.Cancelled));
        RetryCommand = new RelayCommand(_ => owner.Act(_job, TransferState.Waiting));
        OpenCommand = new RelayCommand(_ => FileTransferActions.OpenFolder(_job.Folder));
        RemoveCommand = new RelayCommand(_ => owner.Remove(_job));
    }

    internal (Guid, bool) Key => (_job.Id, _job.Incoming);
    internal void Update(FileJob job)
    {
        if (_job == job && _job.Speed == job.Speed) return;
        _job = job;
        RaiseAllPropertiesChanged();
    }

    public string Name => _job.Name;
    public string Direction => Localizer.T(_job.Incoming ? "deviceFiles.incoming" : "deviceFiles.outgoing")
        + (_job.FileCount > 1 ? " · " + Localizer.Format("deviceFiles.items", _job.FileCount) : "");
    public bool CanPause => _job.ClipboardPaste == null && (_job.State is TransferState.Running or TransferState.Waiting);
    public bool CanCancel => _job.ClipboardPaste == null && _job.Finished == null;
    public bool CanRetry => _job.ClipboardPaste == null && (_job.State is TransferState.Paused or TransferState.Failed
        || _job.State == TransferState.Waiting && _job.Reason == FileResult.Write);
    public bool CanOpen => _job.State == TransferState.Done && (_job.ClipboardPaste == null || !_job.Incoming && _job.Folder != null);
    public bool CanRemove => _job.Finished != null;
    public double Progress => _job.State == TransferState.Done ? 100 : _job.Total == 0 ? 0
        : Math.Clamp(100d * _job.Bytes / _job.Total, 0, 100);
    public string Status => _job.ClipboardPaste != null && _job.State == TransferState.Failed
        ? Localizer.Format("deviceFiles.pasteFailed", Localizer.T(_job.Reason switch
        {
            FileResult.Changed => "deviceFiles.pasteChanged",
            FileResult.Unreachable => "deviceFiles.pasteUnreachable",
            FileResult.Revoked => "deviceFiles.pasteRevoked",
            FileResult.Write or FileResult.StateWrite => "deviceFiles.pasteWrite",
            _ => FileTransfersViewModel.Reason(_job.Reason),
        }))
        : Localizer.T(_job.Reason != FileResult.Ok ? FileTransfersViewModel.Reason(_job.Reason)
        : "deviceFiles." + (_job.State switch
        {
            TransferState.Running => "running", TransferState.Paused => "paused", TransferState.Done => "done",
            TransferState.Failed => "failed", TransferState.Cancelled => "cancelled", _ => "waiting",
        }));
    public string Skipped => _job.Skipped > 0 ? Localizer.Format("deviceFiles.skipped", _job.Skipped) : "";
    public string Details => string.Join(" ", new[]
    {
        _job.HiddenFiles > 0 ? Localizer.Format("deviceFiles.hidden", _job.HiddenFiles) : "",
        _job.ChangedFiles == 1 ? Localizer.Format("deviceFiles.changedFile", _job.ChangedName ?? _job.Name)
            : _job.ChangedFiles > 1 ? Localizer.Format("deviceFiles.changedFiles", _job.ChangedFiles) : "",
        _job.Unmarked ? Localizer.T("deviceFiles.unmarked") : "",
    }.Where(text => text.Length > 0));
    public string Rate => RateText(_job.Speed, _job.Total - _job.Bytes);
    /// <summary>Nothing until the speed has settled: the first measurements would promise days.</summary>
    internal static string RateText(double speed, long left)
        => speed >= 50_000 && Math.Ceiling(Math.Max(0, left) / speed) is var seconds and < 360_000
            ? Localizer.Format("deviceFiles.rate", speed / 1_000_000, seconds) : "";
    public RelayCommand PauseCommand { get; }
    public RelayCommand CancelCommand { get; }
    public RelayCommand RetryCommand { get; }
    public RelayCommand OpenCommand { get; }
    public RelayCommand RemoveCommand { get; }
}
