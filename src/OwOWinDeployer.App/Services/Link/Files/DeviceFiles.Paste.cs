using System.Diagnostics;

namespace OwOWinDeployer.App.Services.Link.Files;

internal sealed record ClipboardPasteRequest(Guid Id, long Bytes, FileResult? End, bool Begin = false);

internal sealed partial class DeviceFiles
{
    private readonly Dictionary<Guid, ServedPaste> _servedPastes = [];
    private static readonly TimeSpan PasteLease = TimeSpan.FromSeconds(30);
    private static readonly TimeSpan PasteHeartbeat = TimeSpan.FromSeconds(4);

    private sealed class ServedPaste(ClipboardSource source)
    {
        internal ClipboardSource Source { get; } = source;
        internal ClipboardCoverage Sent { get; } = new(source.Manifest.Entries);
        internal long LastRequest { get; set; } = Stopwatch.GetTimestamp();
        internal long SavedBytes { get; set; }
    }

    private FileJob CreatePasteJob(ClipboardManifest manifest, Guid id, bool incoming, string? folder)
    {
        // Caller holds the transfer gate. Paste records share retention with queued transfers.
        if (_jobs.Values.Count(j => j.Incoming == incoming && j.Finished == null) >= ActiveLimit
            || _jobs.Count >= 2 * ActiveLimit + HistoryLimit)
            throw new FileTransferException(FileResult.Busy);
        var files = manifest.Entries.Count(entry => !entry.Directory);
        var job = new FileJob(id, manifest.Peer, manifest.Entries[^1].Path.Split('/')[0], incoming, DateTime.UtcNow)
        {
            Clipboard = true, ClipboardPaste = manifest.Id, State = TransferState.Running, Folder = folder,
            Total = manifest.Entries.Sum(entry => entry.Size),
            FileCount = files > 0 ? files : manifest.Entries.Count(entry => !entry.Path.Contains('/')),
        };
        Save(job);
        return job;
    }

    private static FileJob EndPasteJob(FileJob job, FileResult result, long bytes) => job with
    {
        State = result switch
        {
            FileResult.Complete => TransferState.Done, FileResult.Cancelled => TransferState.Cancelled,
            _ => TransferState.Failed,
        },
        Reason = result is FileResult.Complete or FileResult.Cancelled ? FileResult.Ok : result,
        Bytes = bytes, Finished = DateTime.UtcNow, Speed = 0,
    };

    private FileJob FinishPaste(FileJob job, FileResult result, long? bytes = null)
    {
        lock (_gate)
        {
            var key = (job.Id, job.Incoming);
            if (!_jobs.TryGetValue(key, out var current) || current.Finished != null) return current ?? job;
            var finished = EndPasteJob(current, result, bytes ?? current.Bytes);
            try { Save(finished); }
            catch (Exception ex) when (StorageError(ex))
            {
                finished = EndPasteJob(current, FileResult.StateWrite, current.Bytes);
                _jobs[key] = finished;
            }
            if (!job.Incoming) _servedPastes.Remove(job.Id);
            TrimHistory();
            return finished;
        }
    }

    private static FileResult PasteResult(FileJob job) => job.State switch
    {
        TransferState.Done => FileResult.Complete, TransferState.Cancelled => FileResult.Cancelled, _ => job.Reason,
    };

    private bool SavePasteProgress(FileJob job)
    {
        try { Save(job); return true; }
        catch (Exception ex) when (StorageError(ex)) { return false; }
    }

    private static bool ValidPasteEnd(FileResult result) => result is FileResult.Complete or FileResult.Cancelled
        or FileResult.Write or FileResult.Unsafe or FileResult.Limit or FileResult.Missing
        or FileResult.Changed or FileResult.Unreachable or FileResult.Revoked or FileResult.Busy or FileResult.StateWrite;

    private async Task ServePasteAsync(FileChannel channel, string peer, long epoch, FileOffer offer)
    {
        var request = offer.Paste!;
        if (offer.Count != 0 || request.Id == Guid.Empty || request.Bytes < 0
            || request.Begin && (request.Bytes != 0 || request.End != null || offer.Range != null)
            || request.End is { } end && (offer.Range != null || end is not
                (FileResult.Complete or FileResult.Cancelled or FileResult.Write or FileResult.Limit or FileResult.Unreachable)))
            throw new FileTransferException(FileResult.Unsafe);

        var source = FindClipboardSource(peer, epoch, offer.Id);
        FileJob job;
        ServedPaste? paste;
        lock (_gate)
        {
            channel.Lifetime.ThrowIfCancellationRequested();
            if (_jobs.TryGetValue((request.Id, false), out var existing))
            {
                if (existing.Peer != peer || existing.ClipboardPaste != offer.Id)
                    throw new FileTransferException(FileResult.Unsafe);
                if (request.Bytes > existing.Total)
                    throw new FileTransferException(FileResult.Unsafe);
                job = existing;
            }
            else
            {
                // End and range frames cannot create records, including after history has been pruned.
                if (!request.Begin || source == null)
                    throw new FileTransferException(FileResult.Missing);
                job = CreatePasteJob(source.Manifest, request.Id, incoming: false,
                    System.IO.Path.GetDirectoryName(source.Sources[0].Path));
                _servedPastes.Add(job.Id, new(source));
                _ = ExpirePasteAsync(job, epoch);
            }

            paste = _servedPastes.GetValueOrDefault(job.Id);
            if (job.Finished == null)
            {
                if (paste == null || paste.Source.Manifest.Epoch != epoch)
                    throw new FileTransferException(FileResult.Revoked);
                if (request.Bytes < job.Bytes || request.Bytes > paste.Sent.Bytes
                    || request.End == FileResult.Complete && (!paste.Sent.Complete || request.Bytes != job.Total))
                    throw new FileTransferException(FileResult.Unsafe);
                paste.LastRequest = Stopwatch.GetTimestamp();
                _jobs[(job.Id, false)] = job = job with { Bytes = request.Bytes };
                if (request.End is { } result) job = FinishPaste(job, result);
                else if (offer.Range == null && !request.Begin && job.Bytes != paste.SavedBytes && SavePasteProgress(job))
                    paste.SavedBytes = job.Bytes;
            }
        }
        if (job.Finished != null)
        {
            await channel.WriteAsync(new FileReply(PasteResult(job), job.Bytes));
            return;
        }
        if (offer.Range is not { } range)
        {
            await channel.WriteAsync(new FileReply(FileResult.Ok));
            return;
        }
        try
        {
            var bytes = await ReadClipboardRangeAsync(channel, paste!.Source, range);
            lock (_gate)
            {
                channel.Lifetime.ThrowIfCancellationRequested();
                if (_servedPastes.GetValueOrDefault(job.Id) != paste)
                    throw new FileTransferException(FileResult.Unreachable);
                paste.Sent.Add(range.Index, range.Offset, range.Length);
                paste.LastRequest = Stopwatch.GetTimestamp();
            }
            await WriteClipboardRangeAsync(channel, bytes);
        }
        catch (FileTransferException ex) when (ex.Result is FileResult.Changed or FileResult.Limit)
        {
            FinishPaste(job, ex.Result);
            throw;
        }
    }

    private async Task ExpirePasteAsync(FileJob job, long epoch)
    {
        using var timer = new PeriodicTimer(PasteHeartbeat);
        try
        {
            while (await timer.WaitForNextTickAsync(_stop.Token))
            {
                // Check the authorization outside the transfer gate.
                _hub.ClipboardFilesAvailable(job.Peer, epoch);
                lock (_gate)
                {
                    if (!_servedPastes.TryGetValue(job.Id, out var paste)) return;
                    if (Stopwatch.GetElapsedTime(paste.LastRequest) < PasteLease) continue;
                    FinishPaste(job, FileResult.Unreachable);
                    return;
                }
            }
        }
        catch (FileTransferException) { FinishPaste(job, FileResult.Revoked); }
        catch (OperationCanceledException) { FinishPaste(job, FileResult.Unreachable); }
    }

    internal ClipboardPaste OpenPaste(ClipboardManifest manifest, CancellationToken lifetime, bool shellAsync)
        => new(this, manifest, lifetime, shellAsync);

    internal sealed class ClipboardPaste(DeviceFiles files, ClipboardManifest manifest,
        CancellationToken lifetime, bool shellAsync)
    {
        private readonly Guid _id = Guid.NewGuid();
        private ClipboardReader? _reader;
        private readonly SemaphoreSlim _exchange = new(1, 1);
        private readonly ClipboardCoverage _delivered = new(manifest.Entries);
        private readonly long _startedAt = Stopwatch.GetTimestamp();
        private FileJob? _job;
        private long _lastActivity = Stopwatch.GetTimestamp();
        private long _savedBytes;
        private int _ending;
        private int _ended;
        internal bool Ended => Volatile.Read(ref _ended) != 0;

        internal Task StartAsync() => UseAsync(null, Memory<byte>.Empty, lifetime, background: true);

        internal Task ReadAsync(int index, long offset, Memory<byte> buffer, CancellationToken stop)
            => UseAsync(new(index, offset, buffer.Length), buffer, stop);

        internal void Delivered(int index, long offset, int length)
        {
            try
            {
                lock (_delivered)
                {
                    if (Ended) return;
                    _delivered.Add(index, offset, length);
                    _lastActivity = Stopwatch.GetTimestamp();
                    lock (files._gate)
                        if (_job is { } job && files._jobs.GetValueOrDefault((job.Id, true)) is { Finished: null })
                            files.Progress(job, _delivered.Bytes, _startedAt, 0);
                }
            }
            catch (FileTransferException ex)
            {
                _ = EndAsync(ex.Result);
                throw;
            }
        }

        private long Bytes
        {
            get { lock (_delivered) return _delivered.Bytes; }
        }

        private async Task UseAsync(ClipboardRange? range, Memory<byte> buffer, CancellationToken stop, bool background = false)
        {
            await _exchange.WaitAsync().ConfigureAwait(false);
            try
            {
                await Task.CompletedTask.ConfigureAwait(ConfigureAwaitOptions.ForceYielding);
                if (Ended) throw new OperationCanceledException();
                stop.ThrowIfCancellationRequested();
                if (_job == null)
                {
                    lock (files._gate)
                    {
                        files._stop.Token.ThrowIfCancellationRequested();
                        _job = files.CreatePasteJob(manifest, _id, incoming: true, folder: null);
                    }
                    _reader = files.OpenClipboard(manifest);
                    await SendAsync(null, Memory<byte>.Empty, null, stop, begin: true).ConfigureAwait(false);
                    _ = MonitorAsync();
                    if (range == null) return;
                }
                await SendAsync(range, buffer, null, stop).ConfigureAwait(false);
                if (range == null)
                {
                    lock (files._gate)
                    {
                        if (_job is { } job && files._jobs.GetValueOrDefault((job.Id, true)) is { Finished: null } current
                            && current.Bytes != _savedBytes && files.SavePasteProgress(current))
                            _savedBytes = current.Bytes;
                    }
                }
            }
            catch (Exception ex) when (IsPasteError(ex))
            {
                if (!Ended && (ex is not OperationCanceledException || Volatile.Read(ref _ending) == 0))
                {
                    var reason = Failure(ex);
                    // A source rejection can already be terminal. A later Shell callback must not overwrite it.
                    FinishLocal(reason);
                }
                if (!background) throw;
            }
            finally { _exchange.Release(); }
        }

        private async Task<FileReply> SendAsync(ClipboardRange? range, Memory<byte> buffer, FileResult? end,
            CancellationToken stop, bool begin = false)
        {
            var bytes = Bytes;
            var reply = await _reader!.ExchangeAsync(range, buffer, new(_id, bytes, end, begin), stop).ConfigureAwait(false);
            if (end == null)
            {
                if (reply.Result != FileResult.Ok) throw FileChannel.Rejected(reply.Result);
            }
            else if (!ValidPasteEnd(reply.Result) || reply.Offset < 0 || reply.Offset > bytes
                || reply.Result is FileResult.Complete or FileResult.Cancelled
                    && (reply.Result != end || reply.Offset != bytes))
            {
                throw new FileTransferException(FileResult.Unsafe);
            }
            return reply;
        }

        private async Task MonitorAsync()
        {
            using var stop = CancellationTokenSource.CreateLinkedTokenSource(lifetime, files._stop.Token);
            try
            {
                using var timer = new PeriodicTimer(PasteHeartbeat);
                while (!Ended && await timer.WaitForNextTickAsync(stop.Token).ConfigureAwait(false))
                {
                    bool idle;
                    lock (_delivered) idle = Stopwatch.GetElapsedTime(_lastActivity) >= TimeSpan.FromMinutes(2);
                    if (!shellAsync && idle)
                    {
                        await EndAsync(FileResult.Complete).ConfigureAwait(false);
                        return;
                    }
                    await UseAsync(null, Memory<byte>.Empty, stop.Token, background: true).ConfigureAwait(false);
                }
            }
            catch (OperationCanceledException)
            {
                await EndAsync(files._stop.IsCancellationRequested ? FileResult.Unreachable : FileResult.Cancelled)
                    .ConfigureAwait(false);
            }
        }

        internal async Task EndAsync(FileResult result)
        {
            if (Interlocked.Exchange(ref _ending, 1) != 0) return;
            await _exchange.WaitAsync().ConfigureAwait(false);
            try
            {
                await Task.CompletedTask.ConfigureAwait(ConfigureAwaitOptions.ForceYielding);
                if (Ended) return;
                lock (_delivered)
                {
                    Volatile.Write(ref _ended, 1);
                    if (result == FileResult.Complete && !_delivered.Complete) result = FileResult.Cancelled;
                }
                long? bytes = null;
                if (_job != null)
                {
                    try
                    {
                        var reply = await SendAsync(null, Memory<byte>.Empty, result, files._stop.Token).ConfigureAwait(false);
                        result = reply.Result;
                        bytes = reply.Offset;
                    }
                    catch (Exception ex) when (IsPasteError(ex)) { result = Failure(ex); }
                }
                FinishLocal(result, bytes);
            }
            finally { _exchange.Release(); }
        }

        private void FinishLocal(FileResult result, long? bytes = null)
        {
            lock (_delivered)
            {
                Volatile.Write(ref _ended, 1);
                if (_job is { } job) files.FinishPaste(job, result, bytes);
            }
            _reader?.Dispose();
        }

        private static FileResult Failure(Exception error)
        {
            if (error is FileTransferException { Result: FileResult.Cancelled }) return FileResult.Revoked;
            if (error is FileTransferException transfer && ValidPasteEnd(transfer.Result)) return transfer.Result;
            if (error is System.Text.Json.JsonException) return FileResult.Unsafe;
            if (error is OperationCanceledException or FileNetworkException) return FileResult.Unreachable;
            return FileResult.Write;
        }

        private static bool IsPasteError(Exception ex) => StorageError(ex) || LinkWire.IsLinkError(ex);
    }
}
