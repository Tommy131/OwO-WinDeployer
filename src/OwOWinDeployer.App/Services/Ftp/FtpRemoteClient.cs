namespace OwOWinDeployer.App.Services.Ftp;

/// <summary>How a server is reached. The value is stored in <see cref="FtpClientProfile.TlsMode"/>, which kept
/// its name from the time when FTP was the only protocol.</summary>
public static class FtpModes
{
    public const string Plain = "none";
    public const string Explicit = "explicit";
    public const string Implicit = "implicit";
    public const string Sftp = "sftp";

    public static readonly IReadOnlyList<string> All = [Sftp, Explicit, Implicit, Plain];

    public static int DefaultPort(string mode) => mode switch { Implicit => 990, Sftp => 22, _ => 21 };

    public static string ProtocolName(string mode) => mode switch { Sftp => "SFTP", Plain => "FTP", _ => "FTPS" };
}

/// <summary>A server that could not prove it is the one connected to before: its TLS certificate or SSH host key
/// is unknown or has changed. Accepting it means storing the fingerprint under the key in <see cref="FtpTrustStore"/>.</summary>
public sealed record FtpServerIdentity(string TrustKey, string Fingerprint, bool IsNew);

/// <summary>The server was reached, but logging in was not possible. The message says why.</summary>
public sealed class FtpLoginException(string message, Exception? inner = null) : System.IO.IOException(message, inner);

/// <summary>One logged-in connection for browsing and changing files, whatever the protocol. Failures reported by
/// the server or the network are <see cref="System.IO.IOException"/>s.</summary>
public interface IFtpRemoteClient : IFtpResumableSession, IFtpDirectorySession, IFtpRelaySession
{
    event Action<string>? Log;

    string CurrentDir { get; }

    /// <summary>Set when connecting failed because the server's identity is not trusted.</summary>
    FtpServerIdentity? UntrustedIdentity { get; }

    Task ConnectAsync(FtpConnectionSnapshot connection, CancellationToken cancellationToken);
    Task<bool> IsAliveAsync(CancellationToken cancellationToken);
    Task<List<FtpRemoteEntry>> ListAsync(CancellationToken cancellationToken);
    Task ChangeDirAsync(string path, CancellationToken cancellationToken);
    Task MakeDirAsync(string path, CancellationToken cancellationToken);
    /// <summary>Delete a folder with everything in it.</summary>
    Task DeleteDirectoryAsync(string path, CancellationToken cancellationToken);
}

public static class FtpRemoteClients
{
    public static IFtpRemoteClient Create(FtpConnectionSnapshot connection)
        => connection.IsSftp ? new SftpRemoteClient() : new FtpClient();
}
