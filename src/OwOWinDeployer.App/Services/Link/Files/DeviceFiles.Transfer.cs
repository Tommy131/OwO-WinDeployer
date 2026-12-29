using System.Diagnostics;
using System.IO;
using System.Security.Cryptography;
using System.Text;
using System.Text.Json;

namespace OwOWinDeployer.App.Services.Link.Files;

internal sealed partial class DeviceFiles
{
    private sealed record PreparedFiles(FilePlan Plan, FileOffer Offer, FileEntry[] Entries);
    private sealed class ReplySentException(FileResult reason) : IOException
    {
        public FileResult Reason { get; } = reason;
    }
    private const long Checkpoint = 32 * 1024 * 1024;
    private const string Zone = ":Zone.Identifier";
    private const string Marker = ":OwOTransfer";

    private async Task<bool> NotifyPeerAsync(FileJob job)
    {
        try
        {
            await _hub.SendFilesAsync(job.Peer, async (stream, token) =>
            {
                using var channel = new FileChannel(stream, token);
                await channel.WriteAsync(new FileOffer(job.Id, "", 0, 0, 0, Cancel: job.CancelPending,
                    Retry: job.RetryPending, FromReceiver: job.Incoming));
                await channel.ExpectAsync();
            }, _stop.Token);
            lock (_gate)
                if (_jobs.TryGetValue((job.Id, job.Incoming), out var current))
                {
                    var next = job.CancelPending ? current with { CancelPending = false } : current with { RetryPending = false };
                    Save(next);
                    if (next.Finished != null && !_active.ContainsKey((job.Id, job.Incoming))) Cleanup(next);
                }
            return true;
        }
        catch (Exception ex) when (LinkWire.IsLinkError(ex)) { return false; }
    }

    private async Task<bool> RunOutgoingAsync(FileJob job)
    {
        var state = TransferState.Waiting;
        var reason = FileResult.Ok;
        var remoteFailure = false;
        try
        {
            var stop = Begin(job, default);
            if (stop == null) return false;
            var prepared = Prepare(job, stop.Token);
            await _hub.SendFilesAsync(job.Peer, async (stream, token) =>
            {
                using var channel = new FileChannel(stream, token);
                await SendAsync(channel, job, prepared);
            }, stop.Token, clipboard: job.Clipboard);
            state = TransferState.Done;
        }
        catch (FileTransferException ex)
        {
            reason = ex.Result;
            remoteFailure = ex.FromPeer;
            state = reason switch
            {
                FileResult.Paused or FileResult.Busy or FileResult.Changed or FileResult.StateWrite
                    or FileResult.Unreachable => TransferState.Waiting,
                FileResult.Cancelled => TransferState.Cancelled,
                _ => TransferState.Failed,
            };
        }
        catch (Exception ex) when (FilePaths.IsPathError(ex) && ex is not FileNetworkException)
        {
            state = TransferState.Failed;
            reason = FileResult.Read;
        }
        catch (Exception ex) when (LinkWire.IsLinkError(ex)) { }
        finally { Finish(job, state, reason, remoteFailure); }
        return state == TransferState.Waiting;
    }

    private PreparedFiles Prepare(FileJob job, CancellationToken token)
    {
        FilePlan plan;
        try
        {
            using var file = File.OpenRead(PlanPath(job));
            plan = JsonSerializer.Deserialize<FilePlan>(file) ?? throw new FileTransferException(FileResult.Missing);
        }
        catch (Exception ex) when (StorageError(ex)) { throw new FileTransferException(FileResult.Missing); }

        var entries = new FileEntry[plan.Entries.Length];
        long total = 0;
        var skipped = plan.Skipped;
        for (var i = 0; i < entries.Length; i++)
        {
            token.ThrowIfCancellationRequested();
            var source = plan.Entries[i];
            var entry = entries[i] = Inspect(source);
            if (entry.Size < 0) skipped++;
            else if (entry.Size > long.MaxValue - total) throw new FileTransferException(FileResult.Limit);
            else total += entry.Size;
        }
        Update(job, j => j with { Total = total, Skipped = skipped }, durable: false);
        return new(plan, new(job.Id, job.Name, entries.Length, total, skipped, Flow: true, UserRetry: job.UserRetry,
            Clipboard: job.Clipboard), entries);
    }

    private async Task SendAsync(FileChannel channel, FileJob job, PreparedFiles prepared)
    {
        var entries = prepared.Entries;
        await channel.WriteAsync(prepared.Offer);
        var reply = await channel.ReadAsync<FileReply>();
        if (reply.Result == FileResult.Complete && reply.Offset == 0) return;
        if (reply.Result != FileResult.Ok) throw FileChannel.Rejected(reply.Result);
        if (job.UserRetry) Update(job, current => current with { UserRetry = false });
        if (reply.Offset is < 0 or > FilePaths.EntryLimit) throw new FileTransferException(FileResult.Unsafe);
        var index = (int)reply.Offset;
        string? prefix = null;
        if (index <= entries.Length)
            for (var i = 0; i < index; i++)
            {
                prefix = ExtendPrefix(prefix, entries[i]);
            }
        if (index > entries.Length || reply.Committed < 0) throw new FileTransferException(FileResult.Unsafe);
        var old = Load<FileEntry[]>(PlanPath(job) + ".snapshot", long.MaxValue);
        var changed = 0;
        string? changedName = null;
        if (prefix != reply.Prefix)
            for (var i = 0; i < index; i++)
                if (old == null || i >= old.Length || old[i] != entries[i])
                {
                    changed++;
                    changedName ??= entries[i].Path.Split('/')[^1];
                }
        var bytes = reply.Committed;
        var remaining = prepared.Offer.Total - entries.Take(index).Sum(e => Math.Max(0, e.Size));
        if (remaining > long.MaxValue - bytes) throw new FileTransferException(FileResult.Limit);
        var total = bytes + remaining;
        var snapshot = entries.ToArray();
        if (old != null) Array.Copy(old, snapshot, Math.Min(index, old.Length));
        if (old == null || !old.SequenceEqual(snapshot))
            LinkState.Write(PlanPath(job) + ".snapshot", JsonSerializer.SerializeToUtf8Bytes(snapshot));
        Update(job, j => j with { ChangedFiles = changed, ChangedName = changedName, Total = total }, durable: false);
        await channel.WriteAsync(new FileCursor(index, total));
        if (await channel.ExpectAsync() != index) throw new FileTransferException(FileResult.Unsafe);
        var resumed = bytes;
        var start = Stopwatch.GetTimestamp();
        var buffer = new byte[FileChannel.BufferSize];
        for (var i = (int)index; i < entries.Length; i++)
        {
            var entry = entries[i];
            await channel.WriteAsync(entry);
            var offset = await channel.ExpectAsync();
            if (offset < 0 || offset > Math.Max(0, entry.Size)) throw new FileTransferException(FileResult.Unsafe);
            if (!entry.Directory && entry.Size >= 0)
            {
                if (i == index) resumed += offset;
                await SendFileAsync(channel, job, prepared.Plan.Entries[i], entry, offset, bytes, buffer, start, resumed);
                await channel.ExpectAsync();
                bytes += entry.Size;
            }
            Progress(job, bytes, start, resumed);
        }
        await channel.ExpectAsync();
    }

    private static FileEntry Inspect(FileSource source)
    {
        try
        {
            using var parents = new FilePaths.DirectoryGuard(Path.GetDirectoryName(source.Path)!, create: false);
            if (source.Directory)
            {
                using var folder = new FilePaths.DirectoryGuard(source.Path, create: false);
                return new(source.Name, 0, 0, Directory: true);
            }
            using var file = FilePaths.OpenSource(source.Path);
            return new(source.Name, file.Length, File.GetLastWriteTimeUtc(source.Path).Ticks);
        }
        catch (Exception ex) when (FilePaths.IsPathError(ex)) { return new(source.Name, -1, 0); }
    }

    private async Task SendFileAsync(FileChannel channel, FileJob job, FileSource source, FileEntry entry,
        long offset, long before, byte[] buffer, long start, long resumed)
    {
        FilePaths.DirectoryGuard parents;
        try { parents = new(Path.GetDirectoryName(source.Path)!, create: false); }
        catch (Exception ex) when (FilePaths.IsPathError(ex)) { throw new FileTransferException(FileResult.Changed); }
        using (parents)
        {
            FileStream file;
            try { file = FilePaths.OpenSource(source.Path); }
            catch (Exception ex) when (FilePaths.IsPathError(ex)) { throw new FileTransferException(FileResult.Changed); }
            await using (file)
            {
                if (file.Length != entry.Size || File.GetLastWriteTimeUtc(source.Path).Ticks != entry.Stamp)
                    throw new FileTransferException(FileResult.Changed);
                using var hash = IncrementalHash.CreateHash(HashAlgorithmName.SHA256);
                await channel.SyncHashAsync(token => HashPrefixAsync(file, hash, buffer, offset, token));
                var windowEnd = offset + Math.Min(FileChannel.WindowSize, entry.Size - offset);
                while (file.Position < entry.Size)
                {
                    var take = (int)Math.Min(buffer.Length, entry.Size - file.Position);
                    await file.ReadExactlyAsync(buffer.AsMemory(0, take), channel.Lifetime);
                    hash.AppendData(buffer.AsSpan(0, take));
                    await channel.WriteBytesAsync(buffer.AsMemory(0, take));
                    Progress(job, before + file.Position, start, resumed);
                    if (file.Position == windowEnd)
                    {
                        await channel.ExpectAsync();
                        windowEnd += Math.Min(FileChannel.WindowSize, entry.Size - windowEnd);
                    }
                }
                await channel.WriteBytesAsync(hash.GetHashAndReset());
            }
        }
    }

    public async Task AcceptAsync(LinkWire wire, CancellationToken permission)
    {
        if (!_fileConnections.Wait(0)) return;
        // Leave the hub lock before reading from the socket or touching the disk.
        await Task.CompletedTask.ConfigureAwait(ConfigureAwaitOptions.ForceYielding);
        await ReceiveConnectionAsync(wire, permission);
    }

    private async Task ReceiveConnectionAsync(LinkWire wire, CancellationToken permission)
    {
        using var lifetime = CancellationTokenSource.CreateLinkedTokenSource(permission, _stop.Token);
        using var first = new FileChannel(wire.FileStream, lifetime.Token);
        FileJob? job = null;
        FileChannel? channel = null;
        CancellationTokenSource? clipboardLifetime = null;
        var admitting = true;
        var receiving = false;
        var state = TransferState.Waiting;
        var reason = FileResult.Ok;
        try
        {
            var offer = await first.ReadAsync<FileOffer>();
            if (offer is { Version: 2, Clipboard: true })
            {
                if (offer.Range != null || offer.Paste != null)
                {
                    if (!_clipboardConnections.Wait(0)) throw new FileTransferException(FileResult.Busy);
                    _fileConnections.Release();
                    admitting = false;
                }
                await HandleClipboardOfferAsync(wire, first, offer);
                return;
            }
            if (!_receiver.Wait(0)) throw new FileTransferException(FileResult.Busy);
            receiving = true;
            var control = offer.Cancel || offer.Retry;
            if (offer.Id == Guid.Empty || offer.Version != 1 || offer.Range != null || offer.Paste != null || offer.PasteHistory
                || offer.Count is < 0 or > FilePaths.EntryLimit
                || offer.Total < 0 || offer.Skipped is < 0 or > FilePaths.EntryLimit
                || (control ? offer is not { Name: "", Count: 0, Total: 0, Skipped: 0, Clipboard: false }
                    || offer.Retry && (!offer.FromReceiver || offer.Cancel)
                    : offer.Count == 0 || offer.FromReceiver || !FilePaths.ValidName(offer.Name)))
                throw new FileTransferException(FileResult.Unsafe);
            if (control)
            {
                lifetime.Token.ThrowIfCancellationRequested();
                FileJob? existing;
                lock (_gate) existing = _jobs.GetValueOrDefault((offer.Id, !offer.FromReceiver));
                if (existing?.Peer == wire.PeerFingerprint)
                    Act(existing, offer.Cancel ? TransferState.Cancelled : TransferState.Waiting, notifyPeer: false);
                await first.WriteAsync(new FileReply(FileResult.Ok));
                return;
            }

            if (offer.Clipboard)
            {
                var clipboardPermission = _hub.ClipboardFilesPermission(wire.PeerFingerprint);
                if (clipboardPermission.IsCancellationRequested) throw new FileTransferException(FileResult.Paused);
                clipboardLifetime = CancellationTokenSource.CreateLinkedTokenSource(lifetime.Token, clipboardPermission);
            }
            var transferPermission = clipboardLifetime?.Token ?? lifetime.Token;
            transferPermission.ThrowIfCancellationRequested();
            lock (_gate)
            {
                if (_revoked.ContainsKey(wire.PeerFingerprint)) throw new FileTransferException(FileResult.Cancelled);
                var old = _jobs.GetValueOrDefault((offer.Id, true));
                if (old != null && (old.Peer != wire.PeerFingerprint || old.Clipboard != offer.Clipboard || old.ClipboardPaste != null))
                    throw new FileTransferException(FileResult.Unsafe);
                if (old?.State == TransferState.Done) job = old;
                else
                {
                    if (old?.State == TransferState.Cancelled) throw new FileTransferException(FileResult.Cancelled);
                    if (old?.State == TransferState.Paused) throw new FileTransferException(FileResult.Paused);
                    if (offer.Flow && !offer.UserRetry && old is { State: TransferState.Failed })
                        throw new FileTransferException(old.Reason == FileResult.StateWrite ? FileResult.Write : old.Reason);
                    if (old == null && (_jobs.Values.Count(j => j.Incoming && j.Finished == null) >= ActiveLimit
                        || _jobs.Count >= 2 * ActiveLimit + HistoryLimit))
                        throw new FileTransferException(FileResult.Busy);
                    var name = FilePaths.CleanIncoming(offer.Name);
                    if (!FilePaths.ValidName(name)) throw new FileTransferException(FileResult.Unsafe);
                    var next = old ?? new FileJob(offer.Id, wire.PeerFingerprint, name, true, DateTime.UtcNow)
                    {
                        Clipboard = offer.Clipboard,
                        Folder = offer.Clipboard ? Path.Combine(_folder, $"Clipboard-{Guid.NewGuid():N}") : _folder,
                    };
                    next = next with { State = TransferState.Waiting, Reason = FileResult.Ok };
                    Save(next);
                    job = next;
                }
            }

            if (job.State == TransferState.Done)
            {
                await first.WriteAsync(new FileReply(FileResult.Complete));
                job = null;
                return;
            }

            var token = Begin(job, transferPermission);
            if (token == null) { job = null; throw new FileTransferException(FileResult.Paused); }
            if (job.Clipboard)
                try { ClipboardReceiving?.Invoke(job); } catch (Exception) { }
            channel = new FileChannel(wire.FileStream, token.Token);
            await ReceiveAsync(channel, job, offer);
            if (job.Clipboard) channel.Lifetime.ThrowIfCancellationRequested();
            state = TransferState.Done;
            Finish(job, state);
            FileJob finished;
            lock (_gate) finished = _jobs[(job.Id, true)];
            job = null;
            if (finished.State != TransferState.Done) throw new FileTransferException(FileResult.Write);
            if (finished.Clipboard)
                try { ClipboardReceived?.Invoke(finished); } catch (Exception) { }
            if (_lastReceipt == 0 || Stopwatch.GetElapsedTime(_lastReceipt) >= TimeSpan.FromSeconds(10))
            {
                _lastReceipt = Stopwatch.GetTimestamp();
                try { Received?.Invoke(finished); } catch (Exception) { }
            }
            await first.WriteAsync(new FileReply(FileResult.Ok));
        }
        catch (ReplySentException ex)
        {
            reason = ex.Reason;
            state = TransferState.Failed;
        }
        catch (FileTransferException ex)
        {
            reason = ex.Result;
            state = TransferState.Failed;
            await ReplyErrorAsync(first, reason == FileResult.StateWrite ? FileResult.Write : reason);
        }
        catch (Exception ex) when (ex is UnauthorizedAccessException || ex is IOException && ex is not FileNetworkException)
        {
            reason = (ex.HResult & 0xFFFF) is 39 or 112 ? FileResult.Full : FileResult.Write;
            state = TransferState.Failed;
            await ReplyErrorAsync(first, reason);
        }
        catch (Exception ex) when (ex is JsonException or ArgumentException or NotSupportedException)
        {
            reason = FileResult.Unsafe;
            state = TransferState.Failed;
            await ReplyErrorAsync(first, reason);
        }
        catch (Exception ex) when (LinkWire.IsLinkError(ex)) { }
        finally
        {
            channel?.Dispose();
            clipboardLifetime?.Dispose();
            if (job != null) Finish(job, state, reason);
            if (receiving) _receiver.Release();
            if (admitting) _fileConnections.Release();
            else _clipboardConnections.Release();
        }
    }

    private static async Task ReplyErrorAsync(FileChannel channel, FileResult result)
    {
        try { await channel.WriteAsync(new FileReply(result)); }
        catch (Exception ex) when (LinkWire.IsLinkError(ex)) { }
    }

    private async Task ReceiveAsync(FileChannel channel, FileJob job, FileOffer offer)
    {
        var root = job.Folder!;
        await channel.WriteAsync(new FileReply(FileResult.Ok, job.Index, job.Prefix, job.Committed));
        var cursor = await channel.ReadAsync<FileCursor>();
        if (cursor.Index != job.Index || cursor.Index > offer.Count)
            throw new FileTransferException(FileResult.Unsafe);
        var total = cursor.Total ?? offer.Total;
        if (total < job.Committed || total - job.Committed > offer.Total) throw new FileTransferException(FileResult.Unsafe);
        job = Update(job, j => j with { Total = total, Skipped = offer.Skipped });
        using var rootGuard = new FilePaths.DirectoryGuard(root, create: true);
        // Check again against the actual partial before accepting its remaining bytes.
        if (_free(root) < job.Total - job.Committed - job.Safe) throw new FileTransferException(FileResult.Full);
        await channel.WriteAsync(new FileReply(FileResult.Ok, job.Index));

        var buffer = new byte[FileChannel.BufferSize];
        var start = Stopwatch.GetTimestamp();
        var resumed = job.Committed + job.Safe;
        for (var i = job.Index; i < offer.Count; i++)
        {
            var entry = await channel.ReadAsync<FileEntry>();
            if (entry.Path == null) throw new FileTransferException(FileResult.Unsafe);
            var clean = FilePaths.CleanIncoming(entry.Path);
            FilePaths.Target(root, clean);
            if (entry.Directory && clean.Count(c => c == '/') >= 64) throw new FileTransferException(FileResult.Unsafe);
            if (entry.Size < -1 || entry.Size > job.Total - job.Committed
                || entry.Stamp < 0 || entry.Stamp > DateTime.MaxValue.Ticks
                || entry.Directory && entry.Size != 0 || entry.Size < 0 && entry.Stamp != 0)
                throw new FileTransferException(FileResult.Unsafe);
            if (!entry.Directory && entry.Size >= 0 && job.FileCount >= FilePaths.Limit)
                throw new FileTransferException(FileResult.Limit);
            var separator = clean.IndexOf('/');
            if (entry.Size >= 0 && (separator >= 0 || entry.Directory))
            {
                var source = separator < 0 ? entry.Path : entry.Path[..entry.Path.IndexOf('/')];
                var top = separator < 0 ? clean : clean[..separator];
                job = ReserveTopFolder(job, source, top);
                clean = job.TopTarget + (separator < 0 ? "" : clean[separator..]);
            }
            var destination = entry with { Path = clean };
            var target = FilePaths.Target(root, clean);
            if (job.Part != Guid.Empty && job.CurrentEntry != entry)
            {
                DeletePart(job);
                job = Update(job, j => j with { Part = Guid.Empty, CurrentEntry = null, Safe = 0, Final = null,
                    JournalMarker = false, PartIdentity = null, VerifiedHash = null });
                resumed = job.Committed;
                if (_free(root) < job.Total - job.Committed) throw new FileTransferException(FileResult.Full);
            }

            if (entry.Size == -1 || entry.Directory)
            {
                if (job.Part != Guid.Empty) throw new FileTransferException(FileResult.Unsafe);
                if (entry.Directory) using (new FilePaths.DirectoryGuard(target, create: true)) { }
                job = Advance(job, entry);
                await channel.WriteAsync(new FileReply(FileResult.Ok));
                continue;
            }

            using var parents = new FilePaths.DirectoryGuard(Path.GetDirectoryName(target)!, create: true);
            if (job.Part == Guid.Empty) job = Update(job, j => j with { Part = Guid.NewGuid(), CurrentEntry = entry });
            var part = PartPath(job);
            if (job.Final != null && !FilePaths.Exists(part))
            {
                var previous = FilePaths.Target(root, job.Final);
                using var previousParents = new FilePaths.DirectoryGuard(Path.GetDirectoryName(previous)!, create: false);
                if ((!job.JournalMarker && !HasMarker(previous, job.Part)) || job.Safe != entry.Size)
                    throw new FileTransferException(FileResult.Write);
                // The move happened before the last journal entry reached disk. The sender still expects a hash exchange.
                await channel.WriteAsync(new FileReply(FileResult.Ok, entry.Size));
                await using var saved = FilePaths.OpenSource(previous);
                byte[]? actual = null;
                async Task HashSaved(CancellationToken token) { actual = await SHA256.HashDataAsync(saved, token); }
                if (offer.Flow) await channel.SyncHashAsync(HashSaved);
                else await HashSaved(channel.Lifetime);
                var expected = new byte[32];
                await channel.ReadBytesAsync(expected);
                if (job.JournalMarker && job.VerifiedHash != Convert.ToHexString(expected)
                    || !CryptographicOperations.FixedTimeEquals(actual!, expected))
                    throw new FileTransferException(FileResult.Hash);
            }
            else
            {
                if (entry.Size < job.Safe) throw new FileTransferException(FileResult.Unsafe);
                job = await ReceiveFileAsync(channel, job, entry, part, buffer, start, resumed, offer.Flow);
                channel.Lifetime.ThrowIfCancellationRequested();
                job = Publish(job, destination, part, channel.Lifetime);
            }

            job = Advance(job, entry);
            await channel.WriteAsync(new FileReply(FileResult.Ok));
        }
        if (job.Committed != job.Total) throw new FileTransferException(FileResult.Unsafe);
    }

    private FileJob ReserveTopFolder(FileJob job, string source, string name)
    {
        if (job.TopSource == source) return job;
        for (var n = 1; n <= FilePaths.Limit; n++)
        {
            var candidate = FilePaths.Numbered(name, n);
            var path = FilePaths.Target(job.Folder!, candidate);
            if (FilePaths.Exists(path) && (File.GetAttributes(path) & FileAttributes.ReparsePoint) != 0)
                throw new FileTransferException(FileResult.Unsafe);
            if (!FilePaths.CreateNewDirectory(path)) continue;
            return Update(job, j => j with { TopSource = source, TopTarget = candidate });
        }
        throw new FileTransferException(FileResult.Write);
    }

    private async Task<FileJob> ReceiveFileAsync(FileChannel channel, FileJob job, FileEntry entry, string part,
        byte[] buffer, long start, long resumed, bool flow)
    {
        var exists = FilePaths.Exists(part);
        if (!exists && job.Safe != 0) job = Update(job, j => j with { Safe = 0 });
        await using var file = FilePaths.OpenPart(part, create: !exists);
        var identity = FilePaths.Identity(file);
        if (exists && job.PartIdentity != identity) throw new FileTransferException(FileResult.Unsafe);
        if (!exists) job = Update(job, j => j with { PartIdentity = identity });
        var offset = Math.Min(file.Length, job.Safe);
        file.SetLength(offset);
        if (_free(job.Folder!) < job.Total - job.Committed - offset) throw new FileTransferException(FileResult.Full);
        if (offset != job.Safe) job = Update(job, j => j with { Safe = offset });
        using var hash = IncrementalHash.CreateHash(HashAlgorithmName.SHA256);
        await channel.WriteAsync(new FileReply(FileResult.Ok, offset));
        if (flow) await channel.SyncHashAsync(token => HashPrefixAsync(file, hash, buffer, offset, token));
        else await HashPrefixAsync(file, hash, buffer, offset, channel.Lifetime);
        // The sender also rehashes its prefix. A slow disk may need longer than a regular chunk.
        TimeSpan? firstRead = offset == 0 ? null : TimeSpan.FromSeconds(Math.Clamp(offset / (8 * 1024 * 1024), 30, 1800));
        if (flow) firstRead = null;
        var windowEnd = offset + Math.Min(FileChannel.WindowSize, entry.Size - offset);
        while (file.Position < entry.Size)
        {
            var take = (int)Math.Min(buffer.Length, entry.Size - file.Position);
            await channel.ReadBytesAsync(buffer.AsMemory(0, take), firstRead);
            firstRead = null;
            var received = file.Position + take;
            try
            {
                var data = buffer.AsMemory(0, take);
                if (WritePart != null) await WritePart(file, data, channel.Lifetime);
                else await file.WriteAsync(data, channel.Lifetime);
                hash.AppendData(buffer.AsSpan(0, take));
                if (file.Position - job.Safe >= Checkpoint)
                {
                    file.Flush(flushToDisk: true);
                    job = Update(job, j => j with { Safe = file.Position });
                }
            }
            catch (Exception ex) when (flow && FilePaths.IsPathError(ex))
            {
                var failure = (ex.HResult & 0xFFFF) is 39 or 112 ? FileResult.Full : FileResult.Write;
                await ReplyErrorAsync(channel, failure);
                try
                {
                    while (received < windowEnd)
                    {
                        var drain = (int)Math.Min(buffer.Length, windowEnd - received);
                        await channel.ReadBytesAsync(buffer.AsMemory(0, drain));
                        received += drain;
                    }
                }
                catch (Exception interrupted) when (LinkWire.IsLinkError(interrupted)) { }
                throw new ReplySentException(failure);
            }
            if (flow && received == windowEnd)
            {
                await channel.WriteAsync(new FileReply(FileResult.Ok));
                windowEnd += Math.Min(FileChannel.WindowSize, entry.Size - windowEnd);
            }
            Progress(job, job.Committed + file.Position, start, resumed);
        }
        var expected = new byte[32];
        await channel.ReadBytesAsync(expected, firstRead);
        if (!CryptographicOperations.FixedTimeEquals(hash.GetHashAndReset(), expected))
        {
            Update(job, j => j with { Safe = 0 });
            file.SetLength(0);
            throw new FileTransferException(FileResult.Hash);
        }
        file.Flush(flushToDisk: true);
        return job with { Safe = file.Position, VerifiedHash = Convert.ToHexString(expected) };
    }

    private FileJob Publish(FileJob job, FileEntry entry, string part, CancellationToken permission)
    {
        bool marked, streamMarker;
        using (FilePaths.OpenSource(part))
        {
            marked = TryMark(part + Zone, "[ZoneTransfer]\r\nZoneId=3\r\n");
            streamMarker = TryMark(part + Marker, job.Part.ToString("N"));
        }
        var slash = entry.Path.LastIndexOf('/');
        var directory = entry.Path[..(slash + 1)];
        var name = entry.Path[(slash + 1)..];
        for (var n = 1; n <= FilePaths.Limit; n++)
        {
            var relative = directory + FilePaths.Numbered(name, n);
            var final = FilePaths.Target(job.Folder!, relative);
            if (FilePaths.Exists(final)) continue;
            var safe = job.Safe;
            var verified = job.VerifiedHash;
            job = Update(job, j => j with { Final = relative, Safe = safe, VerifiedHash = verified,
                Unmarked = j.Unmarked || !marked, JournalMarker = !streamMarker });
            permission.ThrowIfCancellationRequested();
            try { File.Move(part, final); return job; }
            catch (IOException ex) when ((ex.HResult & 0xFFFF) is 80 or 183) { }
        }
        throw new FileTransferException(FileResult.Write);
    }

    private bool TryMark(string path, string value)
    {
        try
        {
            if (WriteMark != null) WriteMark(path, value);
            else Mark(path, value);
            return true;
        }
        catch (Exception ex) when (FilePaths.IsPathError(ex)) { return false; }
    }

    private static void Mark(string path, string value)
    {
        using var marker = new FileStream(path, FileMode.Create, FileAccess.Write, FileShare.None);
        marker.Write(Encoding.ASCII.GetBytes(value));
        marker.Flush(flushToDisk: true);
    }

    private static bool HasMarker(string path, Guid part)
    {
        using var file = FilePaths.OpenSource(path);
        using var marker = File.OpenRead(path + Marker);
        var value = new byte[32];
        if (marker.Length != value.Length) return false;
        marker.ReadExactly(value);
        return Encoding.ASCII.GetString(value) == part.ToString("N");
    }

    // The sender can reuse completed entries only when the paths and source stamps still match.
    private static string ExtendPrefix(string? prefix, FileEntry entry)
    {
        using var hash = IncrementalHash.CreateHash(HashAlgorithmName.SHA256);
        if (prefix != null) hash.AppendData(Convert.FromHexString(prefix));
        hash.AppendData(JsonSerializer.SerializeToUtf8Bytes(entry));
        return Convert.ToHexString(hash.GetHashAndReset());
    }

    private FileJob Advance(FileJob job, FileEntry entry)
    {
        var size = Math.Max(0, entry.Size);
        return Update(job, j => j with
        {
            Index = j.Index + 1, Prefix = ExtendPrefix(j.Prefix, entry),
            Committed = j.Committed + size, Bytes = j.Committed + size,
            FileCount = j.FileCount + (!entry.Directory && entry.Size >= 0 ? 1 : 0),
            Part = Guid.Empty, CurrentEntry = null, Final = null, Safe = 0, JournalMarker = false, PartIdentity = null, VerifiedHash = null,
        }, durable: false);
    }

    private static string PartPath(FileJob job) => Path.Combine(job.Folder!, $".owo-{job.Part:N}.part");

    private static void DeletePart(FileJob job)
    {
        if (job.Part == Guid.Empty) return;
        using var guard = new FilePaths.DirectoryGuard(job.Folder!, create: false);
        FilePaths.DeleteIfOwned(PartPath(job), job.PartIdentity);
    }

    private static async Task HashPrefixAsync(FileStream file, IncrementalHash hash, byte[] buffer, long offset,
        CancellationToken token)
    {
        while (file.Position < offset)
        {
            var take = (int)Math.Min(buffer.Length, offset - file.Position);
            await file.ReadExactlyAsync(buffer.AsMemory(0, take), token);
            hash.AppendData(buffer.AsSpan(0, take));
        }
    }
}
