using System.Collections.Concurrent;
using System.IO;
using OwOWinDeployer.Core.I18n;

namespace OwOWinDeployer.App.Services.Ftp;

/// <summary>Lets one queue serve several connected servers: hands every request to the executor for the servers
/// it names. Each server keeps its own connection budget.</summary>
public sealed class FtpTransferRouter : IFtpTransferExecutor
{
    private readonly FtpTransferSessionFactory _sessions;
    private readonly ConcurrentDictionary<Guid, (FtpConnectionSnapshot Connection, FtpTransferExecutor Executor)> _servers = new();

    public FtpTransferRouter(FtpTransferSessionFactory sessions) => _sessions = sessions;

    public void Add(Guid server, FtpConnectionSnapshot connection)
        => _servers[server] = (connection, new FtpTransferExecutor(connection, _sessions));

    /// <summary>Forget a server. Its running transfers must have been canceled; they keep their own reference
    /// until they have cleaned up.</summary>
    public void Remove(Guid server) => _servers.TryRemove(server, out _);

    public Task ExecuteAsync(FtpTransferRequest request, IProgress<long> progress, CancellationToken cancellationToken)
        => request.Direction switch
        {
            FtpTransferDirection.Download => Find(request.SourceServer).Executor.ExecuteAsync(request, progress, cancellationToken),
            FtpTransferDirection.Upload => Find(request.DestinationServer).Executor.ExecuteAsync(request, progress, cancellationToken),
            _ => new FtpRelayExecutor(Find(request.SourceServer).Connection, Find(request.DestinationServer).Connection, _sessions)
                .ExecuteAsync(request, progress, cancellationToken),
        };

    private (FtpConnectionSnapshot Connection, FtpTransferExecutor Executor) Find(Guid server)
        => _servers.TryGetValue(server, out var found) ? found
            : throw new IOException(Localizer.T("ftp.transfer.serverGone"));
}
