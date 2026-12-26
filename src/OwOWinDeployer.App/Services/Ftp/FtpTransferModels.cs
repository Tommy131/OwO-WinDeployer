using System.IO;
using OwOWinDeployer.Core.I18n;

namespace OwOWinDeployer.App.Services.Ftp;

public enum FtpTransferDirection
{
    Download,
    Upload,
    /// <summary>From one remote server to another, streamed through this process.</summary>
    Relay,
}

public enum FtpTransferEntryKind
{
    File,
    Directory,
}

public enum FtpTransferState
{
    Scanning,
    Queued,
    Connecting,
    Transferring,
    Completing,
    Completed,
    Canceling,
    Canceled,
    Failed,
}

public sealed record FtpTransferRequest(
    FtpTransferDirection Direction,
    string SourcePath,
    string DestinationPath,
    long Size,
    Guid BatchId,
    FtpTransferEntryKind Kind = FtpTransferEntryKind.File)
{
    /// <summary>What to do when the destination file exists by the time it is written.</summary>
    public FtpConflictPolicy Conflict { get; init; } = FtpConflictPolicy.Fail;

    /// <summary>The connected server on either side; <see cref="Guid.Empty"/> is this computer.</summary>
    public Guid SourceServer { get; init; }
    public Guid DestinationServer { get; init; }
    /// <summary>When the source file was last changed, where that is known; shown when the destination exists.</summary>
    public DateTime? SourceModified { get; init; }
    /// <summary>Whether what arrived of a broken transfer is kept, to continue from there next time.</summary>
    public bool Resumable { get; init; } = true;
    /// <summary>Name of the destination server for display.</summary>
    public string DestinationName { get; init; } = "";
}

public sealed record FtpConnectionSnapshot(
    string Host,
    int Port,
    string TlsMode,
    string UserName,
    string Password,
    string DisplayName)
{
    /// <summary>SFTP only: the private key to log in with; the password is then its passphrase.</summary>
    public string KeyPath { get; init; } = "";
    public bool IsSftp => TlsMode == FtpModes.Sftp;

    public override string ToString() => $"{DisplayName} ({UserName}@{Host}:{Port}, {TlsMode})";
}

public sealed class FtpTransferJob
{
    private readonly object _gate = new();
    private readonly CancellationTokenSource _cancellation = new();
    private readonly TaskCompletionSource _completion = new(TaskCreationOptions.RunContinuationsAsynchronously);
    private FtpTransferState _state = FtpTransferState.Queued;
    private long _bytesTransferred;
    private string? _error;
    private string? _residualPath;

    internal FtpTransferJob(FtpTransferRequest request)
    {
        Id = Guid.NewGuid();
        Request = request;
    }

    public Guid Id { get; }
    public FtpTransferRequest Request { get; }
    public FtpTransferState State { get { lock (_gate) return _state; } }
    public long BytesTransferred => Interlocked.Read(ref _bytesTransferred);
    public string? Error { get { lock (_gate) return _error; } }
    public string? ResidualPath { get { lock (_gate) return _residualPath; } }
    public Task Completion => _completion.Task;
    internal CancellationToken CancellationToken => _cancellation.Token;

    internal event Action<FtpTransferJob>? Changed;

    internal bool TrySetState(FtpTransferState state, string? error = null, string? residualPath = null)
    {
        lock (_gate)
        {
            if (!CanTransition(_state, state))
                return false;
            _state = state;
            _error = error;
            _residualPath = residualPath;
        }
        Changed?.Invoke(this);
        if (state is FtpTransferState.Completed or FtpTransferState.Canceled or FtpTransferState.Failed)
            _completion.TrySetResult();
        return true;
    }

    private static bool CanTransition(FtpTransferState from, FtpTransferState to)
        => from switch
        {
            FtpTransferState.Queued => to is FtpTransferState.Connecting or FtpTransferState.Canceling
                or FtpTransferState.Canceled or FtpTransferState.Failed,
            FtpTransferState.Connecting => to is FtpTransferState.Transferring or FtpTransferState.Canceling
                or FtpTransferState.Canceled or FtpTransferState.Failed,
            FtpTransferState.Transferring => to is FtpTransferState.Completing or FtpTransferState.Canceling
                or FtpTransferState.Canceled or FtpTransferState.Failed,
            FtpTransferState.Completing => to is FtpTransferState.Completed or FtpTransferState.Canceling
                or FtpTransferState.Canceled or FtpTransferState.Failed,
            FtpTransferState.Canceling => to == FtpTransferState.Canceled,
            _ => false,
        };

    internal void SetBytes(long value)
    {
        Interlocked.Exchange(ref _bytesTransferred, Math.Max(0, value));
        Changed?.Invoke(this);
    }

    internal void Cancel()
    {
        if (!TrySetState(FtpTransferState.Canceling)) return;
        _cancellation.Cancel();
    }

    internal void Dispose() => _cancellation.Dispose();
}

public interface IFtpTransferExecutor
{
    /// <summary>Progress values are cumulative bytes for the complete logical file.</summary>
    Task ExecuteAsync(FtpTransferRequest request, IProgress<long> progress, CancellationToken cancellationToken);
}

internal sealed class FtpInlineProgress<T>(Action<T> report) : IProgress<T>
{
    public void Report(T value) => report(value);
}

public interface IFtpTransferSessionFactory
{
    Task<IFtpTransferSession> ConnectAsync(FtpConnectionSnapshot connection, CancellationToken cancellationToken);
}

/// <summary>File operations every write to a server needs, whatever the source of the data.</summary>
public interface IFtpRemoteFiles : IDisposable
{
    Task<bool> FileExistsAsync(string remotePath, CancellationToken cancellationToken);
    Task EnsureDirectoryAsync(string remotePath, CancellationToken cancellationToken);
    Task DeleteAsync(string remotePath, CancellationToken cancellationToken);
    Task RenameAsync(string sourcePath, string destinationPath, CancellationToken cancellationToken);
}

public interface IFtpTransferSession : IFtpRemoteFiles
{
    Task DownloadAsync(string remotePath, string localPath, IProgress<long>? progress, CancellationToken cancellationToken);
    Task DownloadRangeAsync(string remotePath, string localPath, long offset, long length,
        IProgress<long>? progress, CancellationToken cancellationToken);
    Task UploadAsync(string localPath, string remotePath, IProgress<long>? progress, CancellationToken cancellationToken);
}

/// <summary>What has to be unchanged for a partial copy of a file to still be its beginning.</summary>
public sealed record FtpFileStamp(long Size, DateTime ModifiedUtc);

/// <summary>A session that can continue a file where an earlier transfer stopped.</summary>
public interface IFtpResumableSession : IFtpTransferSession
{
    /// <summary>Null when the server does not tell size and time, so nothing can be continued.</summary>
    Task<FtpFileStamp?> GetStampAsync(string remotePath, CancellationToken cancellationToken);
    Task<long?> GetFileSizeAsync(string remotePath, CancellationToken cancellationToken);
    /// <summary>Continue <paramref name="localPath"/> from <paramref name="offset"/>. False: the server cannot.</summary>
    Task<bool> ResumeDownloadAsync(string remotePath, string localPath, long offset, IProgress<long>? progress, CancellationToken cancellationToken);
    /// <summary>Continue <paramref name="remotePath"/>, which holds the first <paramref name="offset"/> bytes. False: the server cannot.</summary>
    Task<bool> ResumeUploadAsync(string localPath, string remotePath, long offset, IProgress<long>? progress, CancellationToken cancellationToken);
}

public interface IFtpDirectorySessionFactory
{
    Task<IFtpDirectorySession> ConnectAsync(FtpConnectionSnapshot connection, CancellationToken cancellationToken);
}

public interface IFtpDirectorySession : IDisposable
{
    Task<IReadOnlyList<FtpRemoteEntry>> ListAsync(string remotePath, CancellationToken cancellationToken);
}

/// <summary>What a server-to-server copy needs from either side.</summary>
public interface IFtpRelaySession : IFtpRemoteFiles
{
    Task DownloadToAsync(string remotePath, Stream output, IProgress<long>? progress, CancellationToken cancellationToken);
    Task UploadFromAsync(Stream input, string remotePath, IProgress<long>? progress, CancellationToken cancellationToken);
    Task<long?> GetFileSizeAsync(string remotePath, CancellationToken cancellationToken);
}

public interface IFtpRelaySessionFactory
{
    Task<IFtpRelaySession> ConnectAsync(FtpConnectionSnapshot connection, CancellationToken cancellationToken);
}

/// <summary>What to do when the destination file already exists.</summary>
public enum FtpConflictPolicy
{
    Fail,
    Overwrite,
}

public sealed class FtpDestinationExistsException : IOException
{
    public FtpDestinationExistsException(string remotePath)
        : base(Localizer.Format("ftp.error.exists", remotePath)) => RemotePath = remotePath;

    public string RemotePath { get; }
}

public sealed class FtpRangeNotSupportedException : IOException
{
    public FtpRangeNotSupportedException(string message) : base(message) { }
}

public sealed class FtpUploadCleanupException : IOException
{
    public FtpUploadCleanupException(string remotePath, Exception innerException)
        : base(Localizer.Format("ftp.error.cleanup", remotePath), innerException)
        => RemotePath = remotePath;

    public string RemotePath { get; }
}
