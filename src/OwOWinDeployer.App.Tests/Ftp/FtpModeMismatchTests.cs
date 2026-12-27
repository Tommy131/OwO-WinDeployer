using System.Net;
using System.Net.Sockets;
using System.Text;
using OwOWinDeployer.App.Services.Ftp;
using OwOWinDeployer.Core.I18n;
using Xunit;

namespace OwOWinDeployer.App.Tests.Ftp;

/// <summary>A wrong protocol or encryption mode has to be named, with what to choose instead.</summary>
[Collection("Language")]
public sealed class FtpModeMismatchTests
{
    [Fact]
    public async Task ImplicitTlsAgainstAPlainGreeting()
    {
        using var server = new Greeter("220 hello\r\n");
        var error = await Fail(new FtpClient(), server.Port, FtpModes.Implicit);
        Assert.Equal(Localizer.T("ftp.client.notImplicit"), error);
    }

    [Theory, InlineData(FtpModes.Plain), InlineData(FtpModes.Explicit)]
    public async Task FtpAgainstAnSshServer(string mode)
    {
        using var server = new Greeter("SSH-2.0-OpenSSH_9.0\r\n");
        Assert.Equal(Localizer.T("ftp.client.portIsSsh"), await Fail(new FtpClient(), server.Port, mode));
    }

    [Fact]
    public async Task SftpAgainstAnFtpServer()
    {
        using var server = new Greeter("220 hello\r\n");
        Assert.Equal(Localizer.T("ftp.client.portIsFtp"), await Fail(new SftpRemoteClient(), server.Port, FtpModes.Sftp));
    }

    [Fact]
    public async Task SftpAgainstAnFtpServer_WhenTheWholeLimitEndsFirst()
    {
        using var server = new Greeter("220 hello\r\n");
        Assert.Equal(Localizer.T("ftp.client.portIsFtp"), await Fail(new SftpRemoteClient { ConnectLimit = TimeSpan.FromSeconds(1) }, server.Port, FtpModes.Sftp));
    }

    [Fact]
    public async Task ASilentServer_IsATimeout_NotAnotherService()
    {
        using var server = new Greeter("");
        using var client = new SftpRemoteClient { ConnectLimit = TimeSpan.FromSeconds(1) };
        await Assert.ThrowsAnyAsync<OperationCanceledException>(() => client.ConnectAsync(new FtpConnectionSnapshot("127.0.0.1", server.Port, FtpModes.Sftp, "u", "p", "test"), default));
    }

    [Fact]
    public async Task PlainFtpAgainstAServerThatWantsTls()
    {
        using var server = new Greeter("220 hello\r\n", "530 Please use AUTH TLS first\r\n");
        var error = await Fail(new FtpClient(), server.Port, FtpModes.Plain);
        Assert.Equal(Localizer.Format("ftp.client.needsTls", "Please use AUTH TLS first"), error);
    }

    [Fact]
    public async Task ExplicitTlsAgainstAServerWithoutIt()
    {
        using var server = new Greeter("220 hello\r\n", "502 Not implemented\r\n");
        var error = await Fail(new FtpClient(), server.Port, FtpModes.Explicit);
        Assert.Equal(Localizer.Format("ftp.error.tlsUnsupported", "Not implemented"), error);
    }

    private static async Task<string> Fail(IFtpRemoteClient client, int port, string mode)
    {
        using var _ = client;
        using var limit = new CancellationTokenSource(TimeSpan.FromSeconds(60));
        var error = await Assert.ThrowsAsync<FtpLoginException>(() =>
            client.ConnectAsync(new FtpConnectionSnapshot("127.0.0.1", port, mode, "u", "p", "test"), limit.Token));
        return error.Message;
    }

    /// <summary>Sends a greeting, then one prepared reply to each thing the client says.</summary>
    private sealed class Greeter : IDisposable
    {
        private readonly TcpListener _listener = new(IPAddress.Loopback, 0);

        public Greeter(string greeting, params string[] replies)
        {
            _listener.Start();
            _ = Task.Run(async () =>
            {
                try
                {
                    while (true)
                    {
                        var client = await _listener.AcceptTcpClientAsync();
                        _ = ServeAsync(client, greeting, replies);
                    }
                }
                catch (Exception) { /* stopped */ }
            });
        }

        public int Port => ((IPEndPoint)_listener.LocalEndpoint).Port;

        private static async Task ServeAsync(TcpClient client, string greeting, string[] replies)
        {
            using var _ = client;
            try
            {
                var stream = client.GetStream();
                await stream.WriteAsync(Encoding.ASCII.GetBytes(greeting));
                var buffer = new byte[4096];
                foreach (var reply in replies)
                {
                    if (await stream.ReadAsync(buffer) == 0) return;
                    await stream.WriteAsync(Encoding.ASCII.GetBytes(reply));
                }
                while (await stream.ReadAsync(buffer) > 0) { }
            }
            catch (IOException) { }
        }

        public void Dispose() => _listener.Stop();
    }
}
