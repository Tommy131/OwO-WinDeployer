using System.Diagnostics;
using System.IO;
using System.Collections.Concurrent;
using System.Text.Json;

namespace OwOWinDeployer.App.Services.Link.Files;

internal enum TransferState { Waiting, Running, Paused, Cancelled, Failed, Done }

internal sealed record FileJob(Guid Id, string Peer, string Name, bool Incoming, DateTime Created)
{
    public TransferState State { get; init; }
    public FileResult Reason { get; init; }
    public DateTime? Finished { get; init; }
    public string? Folder { get; init; }
    public int Skipped { get; init; }
    public long Total { get; init; }
    public long Bytes { get; init; }
    public int Index { get; init; }
    public int FileCount { get; init; }
    public long Committed { get; init; }
    public long Safe { get; init; }
    public string? Prefix { get; init; }
    public FileEntry? CurrentEntry { get; init; }
    public Guid Part { get; init; }
    public string? Final { get; init; }
    public bool CancelPending { get; init; }
    public bool RetryPending { get; init; }
    public bool RemoteFailure { get; init; }
    public bool UserRetry { get; init; }
    public bool Hidden { get; init; }
    public bool Clipboard { get; init; }
    public Guid? ClipboardPaste { get; init; }
    public int HiddenFiles { get; init; }
    public bool Unmarked { get; init; }
    public bool JournalMarker { get; init; }
    public string? PartIdentity { get; init; }
    public string? VerifiedHash { get; init; }
    public string? TopSource { get; init; }
    public string? TopTarget { get; init; }
    public int ChangedFiles { get; init; }
    public string? ChangedName { get; init; }
    [System.Text.Json.Serialization.JsonIgnore]
    public double Speed { get; init; }
}

internal sealed partial class DeviceFiles : IDisposable
{
    internal const string Feature = "files";
    private const int ActiveLimit = 32;
    private const int HistoryLimit = 50;
    private readonly DeviceHub _hub;
    private readonly string _state;
    private readonly Func<string, long> _free;
    private readonly object _gate = new();
    private readonly ConcurrentDictionary<(Guid Id, bool Incoming), FileJob> _jobs = new();
    private readonly Dictionary<(Guid Id, bool Incoming), CancellationTokenSource> _active = [];
    private readonly SemaphoreSlim _wake = new(0, 1);
    private readonly CancellationTokenSource _stop = new();
    private readonly SemaphoreSlim _receiver = new(1, 1);
    private readonly Task _worker;
    private volatile string _folder;
    private readonly ConcurrentDictionary<Guid, (int Attempts, long Due)> _retry = new();
    private readonly ConcurrentDictionary<string, byte> _revoked = new();
    private static readonly int[] RetrySeconds = [1, 2, 5, 15, 30];
    private long _lastReceipt;

    public event Action<FileJob>? Received;
    internal event Action<FileJob>? ClipboardReceiving;
    internal event Action<FileJob>? ClipboardReceived;
    internal Action<string, string>? WriteMark { get; set; }
    internal Func<FileStream, ReadOnlyMemory<byte>, CancellationToken, ValueTask>? WritePart { get; set; }
    public string Folder => _folder;
    public FileJob[] Jobs
    {
        get
        {
            var jobs = _jobs.Values.Where(j => !j.Hidden).ToArray();
            return jobs.Where(j => j.Finished == null).Concat(jobs.Where(j => j.Finished != null)
                .OrderByDescending(j => j.Finished).Take(HistoryLimit)).OrderByDescending(j => j.Created).ToArray();
        }
    }

    public DeviceFiles(DeviceHub hub, string state, string folder, Func<string, long>? free)
    {
        _hub = hub;
        _state = state;
        _free = free ?? FilePaths.Free;
        _folder = folder;
        try
        {
            Directory.CreateDirectory(state);
            try
            {
                var saved = Load<string>(Path.Combine(state, "folder.json"), 256 * 1024);
                if (saved != null && Path.IsPathFullyQualified(saved)) _folder = Path.GetFullPath(saved);
                if (!File.Exists(Path.Combine(state, "folder.json"))) SetFolder(_folder);
            }
            catch (Exception ex) when (StorageError(ex)) { }
            foreach (var path in Directory.EnumerateFiles(state, "*.job"))
            {
                try
                {
                    if (Load<FileJob>(path, 512 * 1024) is not { } job || JobPath(job) != path) continue;
                    if (job.ClipboardPaste != null && job.Finished == null)
                    {
                        job = EndPasteJob(job, FileResult.Unreachable, job.Bytes);
                        _jobs[(job.Id, job.Incoming)] = job;
                        Save(job);
                    }
                    else if (job.State == TransferState.Running) job = job with { State = TransferState.Waiting, Speed = 0 };
                    _jobs[(job.Id, job.Incoming)] = job;
                }
                catch (Exception ex) when (StorageError(ex)) { }
            }
            TrimHistory();
        }
        catch (Exception ex) when (StorageError(ex)) { }
        _hub.Changed += Wake;
        _hub.Opened += ResetBackoff;
        _worker = Task.Run(WorkAsync);
    }

    private static bool StorageError(Exception ex) => FilePaths.IsPathError(ex) || ex is JsonException;

    private static T? Load<T>(string path, long limit)
    {
        if (!File.Exists(path)) return default;
        using var file = File.OpenRead(path);
        if (file.Length > limit) return default;
        return JsonSerializer.Deserialize<T>(file);
    }

    public void SetFolder(string folder)
    {
        folder = Path.GetFullPath(folder);
        lock (_gate)
        {
            LinkState.Write(Path.Combine(_state, "folder.json"), JsonSerializer.SerializeToUtf8Bytes(folder));
            _folder = folder;
        }
    }

    internal static LinkDevice? AllowedPeer(DeviceHub? hub) =>
        hub?.Devices.FirstOrDefault(peer => peer.Active.Contains(Feature));

    public async Task EnqueueAsync(string fingerprint, IReadOnlyList<string> paths, bool clipboard = false)
    {
        if (AllowedPeer(_hub)?.Fingerprint != fingerprint) throw new FileTransferException(FileResult.Paused);
        var permission = clipboard ? _hub.ClipboardFilesPermission(fingerprint) : default;
        permission.ThrowIfCancellationRequested();
        var plan = await Task.Run(() => FilePaths.Scan(paths)).ConfigureAwait(false);
        if (plan.Entries.Length == 0) throw new FileTransferException(FileResult.Read);
        var job = new FileJob(Guid.NewGuid(), fingerprint,
            paths.Count == 1 ? plan.Entries[0].Name.Split('/')[0] : plan.Entries[^1].Name.Split('/')[0],
            false, DateTime.UtcNow)
        {
            Skipped = plan.Skipped, HiddenFiles = plan.Hidden, Folder = Path.GetDirectoryName(plan.Entries[0].Path),
            Clipboard = clipboard,
        };
        lock (_gate)
        {
            _stop.Token.ThrowIfCancellationRequested();
            permission.ThrowIfCancellationRequested();
            if (_revoked.ContainsKey(fingerprint)) throw new FileTransferException(FileResult.Cancelled);
            if (_jobs.Values.Count(j => !j.Incoming && j.Finished == null) >= ActiveLimit
                || _jobs.Count >= 2 * ActiveLimit + HistoryLimit)
                throw new FileTransferException(FileResult.Busy);
            try
            {
                WritePlan(job, plan);
                Save(job);
            }
            catch
            {
                try { File.Delete(PlanPath(job)); }
                catch (Exception ex) when (StorageError(ex)) { }
                throw;
            }
        }
        Wake();
    }

    private string JobPath(FileJob job) => Path.Combine(_state, $"{(job.Incoming ? "in" : "out")}-{job.Id:N}.job");
    private string PlanPath(FileJob job) => Path.Combine(_state, $"out-{job.Id:N}.plan");

    private void WritePlan(FileJob job, FilePlan plan)
    {
        var path = PlanPath(job);
        using var file = new FileStream(path, FileMode.CreateNew);
        JsonSerializer.Serialize(file, plan);
        file.Flush(flushToDisk: true);
    }

    private void Save(FileJob job)
    {
        LinkState.Write(JobPath(job), JsonSerializer.SerializeToUtf8Bytes(job));
        _jobs[(job.Id, job.Incoming)] = job;
    }

    private FileJob Update(FileJob job, Func<FileJob, FileJob> update, bool durable = true)
    {
        lock (_gate)
        {
            var next = update(_jobs[(job.Id, job.Incoming)]);
            if (durable) Save(next);
            else _jobs[(job.Id, job.Incoming)] = next;
            return next;
        }
    }

    public void Act(FileJob job, TransferState action, bool notifyPeer = true)
    {
        lock (_gate)
        {
            var key = (job.Id, job.Incoming);
            if (!_jobs.TryGetValue(key, out job!) || job.Finished != null || job.ClipboardPaste != null) return;
            if (action == TransferState.Waiting && job.State is not (TransferState.Paused or TransferState.Failed)
                && !(job.State == TransferState.Waiting && job.Reason == FileResult.Write)) return;
            if (action == TransferState.Waiting && !notifyPeer && !job.RemoteFailure) return;
            if (action == TransferState.Paused && job.State is not (TransferState.Waiting or TransferState.Running)) return;
            Save(job with
            {
                State = action, Reason = FileResult.Ok, Speed = 0,
                Finished = action == TransferState.Cancelled ? DateTime.UtcNow : null,
                CancelPending = action == TransferState.Cancelled && notifyPeer,
                RetryPending = action == TransferState.Waiting && job.Incoming && notifyPeer,
                UserRetry = action == TransferState.Waiting && !job.Incoming && notifyPeer,
                RemoteFailure = false,
            });
            if (action != TransferState.Waiting) _active.GetValueOrDefault(key)?.Cancel();
            _retry.TryRemove(job.Id, out _);
            if (action == TransferState.Cancelled && !_active.ContainsKey(key)) Cleanup(_jobs[key]);
        }
        Wake();
    }

    public void Remove(FileJob job)
    {
        lock (_gate)
            if (_jobs.TryGetValue((job.Id, job.Incoming), out var current) && current.Finished != null)
                Save(current with { Hidden = true });
    }

    private void Cleanup(FileJob job)
    {
        try
        {
            if (job.ClipboardPaste == null && job.Incoming) DeletePart(job);
            else if (job.ClipboardPaste == null)
            {
                File.Delete(PlanPath(job));
                File.Delete(PlanPath(job) + ".snapshot");
            }
        }
        catch (Exception ex) when (StorageError(ex)) { }
        TrimHistory();
    }

    private void TrimHistory()
    {
        foreach (var old in _jobs.Values.Where(j => j.Finished != null && !j.CancelPending)
            .OrderByDescending(j => j.Finished).Skip(HistoryLimit).ToArray())
        {
            if (_active.ContainsKey((old.Id, old.Incoming))) continue;
            try { File.Delete(JobPath(old)); _jobs.TryRemove((old.Id, old.Incoming), out _); }
            catch (Exception ex) when (StorageError(ex)) { }
        }
    }

    private void Wake()
    {
        try { _wake.Release(); }
        catch (SemaphoreFullException) { }
    }

    private async Task WorkAsync()
    {
        try
        {
            var trusted = _hub.Devices.Select(peer => peer.Fingerprint).ToHashSet();
            foreach (var peer in _jobs.Values.Select(job => job.Peer).Distinct().Where(peer => !trusted.Contains(peer)))
                RevokePeer(peer);
            while (!_stop.IsCancellationRequested)
            {
                var peer = AllowedPeer(_hub);
                var now = Stopwatch.GetTimestamp();
                (FileJob Job, (int Attempts, long Due) Retry)[] candidates = peer == null || _revoked.ContainsKey(peer.Fingerprint)
                    ? [] : _jobs.Values.Where(j => j.Peer == peer.Fingerprint && j.ClipboardPaste == null
                    && (j.CancelPending || j.RetryPending || !j.Incoming && j.State == TransferState.Waiting
                        && (!j.Clipboard || peer.Active.Contains(LinkFeatures.ClipboardFiles))))
                    .Select(j => (Job: j, Retry: _retry.GetValueOrDefault(j.Id)))
                    .OrderBy(j => j.Retry.Due).ThenBy(j => j.Job.Created).ToArray();
                if (candidates.Length == 0) { await _wake.WaitAsync(_stop.Token); continue; }
                var (job, previous) = candidates[0];
                if (previous.Due > now)
                {
                    await _wake.WaitAsync(Stopwatch.GetElapsedTime(now, previous.Due), _stop.Token);
                    continue;
                }
                var retry = job.CancelPending || job.RetryPending ? !await NotifyPeerAsync(job) : await RunOutgoingAsync(job);
                if (retry)
                {
                    var attempt = Math.Min(previous.Attempts, RetrySeconds.Length - 1);
                    _retry[job.Id] = (attempt + 1, Stopwatch.GetTimestamp() + RetrySeconds[attempt] * Stopwatch.Frequency);
                }
                else _retry.TryRemove(job.Id, out _);
            }
        }
        catch (OperationCanceledException) when (_stop.IsCancellationRequested) { }
    }

    internal void RevokePeer(string fingerprint)
    {
        if (!_jobs.Values.Any(job => job.Peer == fingerprint && (job.Finished == null || job.CancelPending || job.RetryPending))
            || !_revoked.TryAdd(fingerprint, 0)) return;
        Wake();
        _ = Task.Run(() =>
        {
            try
            {
                foreach (var job in _jobs.Values.Where(j => j.Peer == fingerprint))
                {
                    try
                    {
                        if (job.ClipboardPaste != null && job.Finished == null)
                            FinishPaste(job, FileResult.Revoked);
                        else if (job.Finished == null) Act(job, TransferState.Cancelled, notifyPeer: false);
                        else if (job.CancelPending || job.RetryPending)
                            Update(job, current => current with { CancelPending = false, RetryPending = false });
                    }
                    catch (Exception ex) when (StorageError(ex))
                    {
                        lock (_gate)
                        {
                            var key = (job.Id, job.Incoming);
                            if (_jobs.TryGetValue(key, out var current) && current.Finished == null)
                                _jobs[key] = current with { State = TransferState.Cancelled, Finished = DateTime.UtcNow };
                            _active.GetValueOrDefault(key)?.Cancel();
                        }
                    }
                }
                lock (_gate)
                    foreach (var job in _jobs.Values.Where(j => j.Peer == fingerprint && j.State == TransferState.Cancelled))
                        if (!_active.ContainsKey((job.Id, job.Incoming))) Cleanup(job);
            }
            finally { _revoked.TryRemove(fingerprint, out _); Wake(); }
        });
    }

    private void ResetBackoff(LinkDevice peer, string feature)
    {
        if (feature != Feature && feature != LinkFeatures.ClipboardFiles) return;
        _retry.Clear();
        Wake();
    }

    private CancellationTokenSource? Begin(FileJob job, CancellationToken permission)
    {
        lock (_gate)
        {
            var key = (job.Id, job.Incoming);
            if (!_jobs.TryGetValue(key, out var current) || current.State != TransferState.Waiting
                || _revoked.ContainsKey(job.Peer)) return null;
            var running = current with { State = TransferState.Running, Reason = FileResult.Ok, Speed = 0, Bytes = 0 };
            try
            {
                if (job.Incoming || current.Reason == FileResult.Write || !_retry.ContainsKey(job.Id)) Save(running);
                else _jobs[key] = running;
            }
            catch (Exception ex) when (StorageError(ex))
            {
                _jobs[key] = current with { Reason = FileResult.Write, State = job.Incoming ? TransferState.Failed : TransferState.Waiting };
                throw new FileTransferException(FileResult.StateWrite);
            }
            var stop = CancellationTokenSource.CreateLinkedTokenSource(_stop.Token, permission);
            _active.Add(key, stop);
            return stop;
        }
    }

    private void Finish(FileJob job, TransferState state, FileResult reason = FileResult.Ok, bool remoteFailure = false)
    {
        lock (_gate)
        {
            var key = (job.Id, job.Incoming);
            if (_active.Remove(key, out var stop)) stop.Dispose();
            if (!_jobs.TryGetValue(key, out var current)) return;
            if (current.State == TransferState.Running)
            {
                current = current with { State = state, Reason = reason, Speed = 0, RemoteFailure = remoteFailure,
                    Finished = state is TransferState.Done or TransferState.Cancelled ? DateTime.UtcNow : null };
                try
                {
                    if (state == TransferState.Waiting && !job.Incoming) _jobs[key] = current;
                    else Save(current);
                }
                catch (Exception ex) when (StorageError(ex))
                {
                    _jobs[key] = current with { State = TransferState.Failed, Reason = FileResult.Write, Finished = null };
                    return;
                }
            }
            if (current.Finished != null) Cleanup(current);
        }
    }

    private void Progress(FileJob job, long bytes, long start, long resumed)
    {
        var seconds = Stopwatch.GetElapsedTime(start).TotalSeconds;
        Update(job, j => j with { Bytes = bytes, Speed = seconds < 0.25 ? 0 : (bytes - resumed) / seconds }, durable: false);
    }

    public void Dispose()
    {
        _hub.Changed -= Wake;
        _hub.Opened -= ResetBackoff;
        _stop.Cancel();
    }

    internal async Task DrainAsync()
    {
        await _worker;
        await WaitForReceiverAsync();
    }

    internal async Task WaitForReceiverAsync()
    {
        await _receiver.WaitAsync();
        _receiver.Release();
    }
}
