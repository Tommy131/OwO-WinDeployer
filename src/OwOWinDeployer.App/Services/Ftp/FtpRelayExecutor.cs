using System.IO;
using System.IO.Pipelines;
using OwOWinDeployer.Core.I18n;

namespace OwOWinDeployer.App.Services.Ftp;

/// <summary>Copies files from one FTP server to another through a bounded in-memory pipe, so nothing is written
/// to the local disk. Direct server-to-server transfer (FXP) is not used: it needs a PORT command that names a
/// third machine, which servers commonly refuse because it enables bounce attacks.</summary>
public sealed class FtpRelayExecutor : IFtpTransferExecutor
{
    private const int BufferLimit = 1024 * 1024;

    private readonly FtpConnectionSnapshot _source;
    private readonly FtpConnectionSnapshot _destination;
    private readonly IFtpRelaySessionFactory _sessions;
    private readonly TimeSpan _cleanupTimeout;

    public FtpRelayExecutor(
        FtpConnectionSnapshot source,
        FtpConnectionSnapshot destination,
        IFtpRelaySessionFactory sessions,
        TimeSpan? cleanupTimeout = null)
    {
        ArgumentNullException.ThrowIfNull(source);
        ArgumentNullException.ThrowIfNull(destination);
        ArgumentNullException.ThrowIfNull(sessions);
        _source = source;
        _destination = destination;
        _sessions = sessions;
        _cleanupTimeout = cleanupTimeout ?? TimeSpan.FromSeconds(5);
    }

    public async Task ExecuteAsync(FtpTransferRequest request, IProgress<long> progress, CancellationToken cancellationToken)
    {
        if (request.Direction != FtpTransferDirection.Relay)
            throw new ArgumentException("Only server-to-server requests are supported.", nameof(request));
        RejectUnsafePath(request.DestinationPath);

        using var destination = await _sessions.ConnectAsync(_destination, cancellationToken).ConfigureAwait(false);
        if (request.Kind == FtpTransferEntryKind.Directory)
        {
            await destination.EnsureDirectoryAsync(request.DestinationPath, cancellationToken).ConfigureAwait(false);
            return;
        }

        await FtpRemotePublisher.EnsureNoConflictAsync(destination, request.DestinationPath, request.Conflict, cancellationToken).ConfigureAwait(false);
        using var source = await _sessions.ConnectAsync(_source, cancellationToken).ConfigureAwait(false);
        var slash = request.DestinationPath.LastIndexOf('/');
        if (slash > 0)
            await destination.EnsureDirectoryAsync(request.DestinationPath[..slash], cancellationToken).ConfigureAwait(false);

        var temporaryPath = FtpRemotePublisher.SiblingPath(request.DestinationPath, "owo-relay");
        try
        {
            var copied = await CopyAsync(source, request.SourcePath, destination, temporaryPath, progress,
                cancellationToken).ConfigureAwait(false);
            if (request.Size > 0 && copied != request.Size)
                throw new IOException(Localizer.Format("ftp.error.sizeCopied", request.Size, copied));
            var stored = await destination.GetFileSizeAsync(temporaryPath, cancellationToken).ConfigureAwait(false);
            if (stored != null && stored != copied)
                throw new IOException(Localizer.Format("ftp.error.sizeStored", copied, stored));
            await FtpRemotePublisher.PublishAsync(destination, temporaryPath, request.DestinationPath, request.Conflict,
                cancellationToken).ConfigureAwait(false);
        }
        catch (Exception error)
        {
            destination.Dispose();   // lets the server release the partial file before it is deleted
            if (!await FtpRemotePublisher.TryRemoveAsync(
                    async token => await _sessions.ConnectAsync(_destination, token).ConfigureAwait(false), temporaryPath, _cleanupTimeout).ConfigureAwait(false))
                throw new FtpUploadCleanupException(temporaryPath, error);
            cancellationToken.ThrowIfCancellationRequested();
            throw;
        }
    }

    private static async Task<long> CopyAsync(
        IFtpRelaySession source, string sourcePath, IFtpRelaySession destination, string destinationPath,
        IProgress<long> progress, CancellationToken cancellationToken)
    {
        var pipe = new Pipe(new PipeOptions(pauseWriterThreshold: BufferLimit, resumeWriterThreshold: BufferLimit / 2,
            useSynchronizationContext: false));
        using var stop = CancellationTokenSource.CreateLinkedTokenSource(cancellationToken);
        long copied = 0;
        Exception? firstError = null;

        try
        {
            await Task.WhenAll(PullAsync(), PushAsync()).ConfigureAwait(false);
        }
        catch when (firstError != null)
        {
            // Whichever side broke first is the cause; the other one only failed because it was stopped.
            cancellationToken.ThrowIfCancellationRequested();
            System.Runtime.ExceptionServices.ExceptionDispatchInfo.Capture(firstError).Throw();
        }
        return copied;

        async Task PullAsync()
        {
            try
            {
                await using var output = pipe.Writer.AsStream(leaveOpen: true);
                await source.DownloadToAsync(sourcePath, output, null, stop.Token).ConfigureAwait(false);
                await pipe.Writer.CompleteAsync().ConfigureAwait(false);
            }
            catch (Exception ex)
            {
                Interlocked.CompareExchange(ref firstError, ex, null);
                // Completing with the error stops the upload from treating a broken download as end of file.
                await pipe.Writer.CompleteAsync(ex).ConfigureAwait(false);
                stop.Cancel();
                throw;
            }
        }

        async Task PushAsync()
        {
            try
            {
                await using var input = pipe.Reader.AsStream(leaveOpen: true);
                var counter = new FtpInlineProgress<long>(delta => progress.Report(copied += delta));
                await destination.UploadFromAsync(input, destinationPath, counter, stop.Token).ConfigureAwait(false);
                await pipe.Reader.CompleteAsync().ConfigureAwait(false);
            }
            catch (Exception ex)
            {
                Interlocked.CompareExchange(ref firstError, ex, null);
                await pipe.Reader.CompleteAsync(ex).ConfigureAwait(false);
                stop.Cancel();
                throw;
            }
        }
    }

    /// <summary>File names come from the source server, so one of them must not reach outside the target folder.</summary>
    private static void RejectUnsafePath(string path)
    {
        if (path.IndexOfAny(['\\', '\r', '\n', '\0']) >= 0 || path.Split('/').Any(x => x is ".." or "."))
            throw new IOException(Localizer.Format("ftp.error.unsafeName", path));
    }
}
