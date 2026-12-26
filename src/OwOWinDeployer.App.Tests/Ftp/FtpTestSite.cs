using System.Net;
using System.Net.Sockets;
using OwOWinDeployer.App.Services.Ftp;

namespace OwOWinDeployer.App.Tests.Ftp;

/// <summary>A loopback server with one user over temp folders: an (initially empty) home and one empty mounted folder.</summary>
internal sealed class FtpTestSite : IDisposable
{
    public FtpServer Server { get; } = new();
    public string Root { get; } = Path.Combine(Path.GetTempPath(), "OwOFtpTests", Guid.NewGuid().ToString("N"));
    public string Home { get; }
    public string Extra { get; }
    public int Port { get; }

    public FtpTestSite(string tls = "none", string? mountPath = null)
    {
        Home = Directory.CreateDirectory(Path.Combine(Root, "home")).FullName;
        Extra = Directory.CreateDirectory(mountPath ?? Path.Combine(Root, "extra")).FullName;
        var (hash, salt) = FtpPassword.Create("secret");
        for (var attempt = 0; ; attempt++)
        {
            Port = FreePort();
            var passive = Random.Shared.Next(40000, 60000);
            try
            {
                Server.Start(new FtpServerConfig
                {
                    ListenAddress = "127.0.0.1", Port = Port, TlsMode = tls, PassiveMin = passive, PassiveMax = passive + 40,
                    Users =
                    {
                        new FtpUser
                        {
                            Name = "tester", PasswordHash = hash, PasswordSalt = salt, Home = Home,
                            UseGroupPermissions = false, Permissions = FtpPerm.Full,
                            Mounts = { new FtpMount { Alias = "extra", Path = Extra } },
                        },
                    },
                });
                return;
            }
            catch (InvalidOperationException) when (attempt < 5) { }
        }
    }

    public FtpConnectionSnapshot Connection => new("127.0.0.1", Port, Server.Config.TlsMode, "tester", "secret", "test");

    public async Task<FtpClient> ConnectAsync()
    {
        var client = new FtpClient();
        await client.ConnectAsync(Connection, CancellationToken.None);
        return client;
    }

    private static int FreePort()
    {
        var listener = new TcpListener(IPAddress.Loopback, 0);
        listener.Start();
        var port = ((IPEndPoint)listener.LocalEndpoint).Port;
        listener.Stop();
        return port;
    }

    public void Dispose()
    {
        Server.Dispose();
        try { Directory.Delete(Root, true); } catch { }
    }
}

/// <summary>Sends commands exactly as written, for what the app's own client never does.</summary>
internal sealed class RawFtp : IDisposable
{
    private readonly TcpClient _control = new();
    private readonly StreamReader _replies;

    private RawFtp(int port)
    {
        _control.ReceiveTimeout = 10_000;
        _control.Connect(IPAddress.Loopback, port);
        _replies = new StreamReader(_control.GetStream());
    }

    public static RawFtp Login(FtpTestSite site)
    {
        var ftp = new RawFtp(site.Port);
        ftp.Read();
        ftp.Send("USER tester");
        ftp.Send("PASS secret");
        return ftp;
    }

    public string Read() => _replies.ReadLine() ?? "";

    public string Send(string command)
    {
        _control.GetStream().Write(System.Text.Encoding.UTF8.GetBytes(command + "\r\n"));
        return Read();
    }

    public TcpClient Passive()
    {
        var reply = Send("EPSV");
        var data = new TcpClient { ReceiveTimeout = 10_000 };
        data.Connect(IPAddress.Loopback, int.Parse(reply.Split('|')[3]));
        return data;
    }

    /// <summary>A command that answers over a data connection; returns the data and the closing reply.</summary>
    public (string Data, string Reply) Receive(string command)
    {
        using var data = Passive();
        var first = Send(command);
        if (!first.StartsWith("150")) return ("", first);
        var text = new StreamReader(data.GetStream()).ReadToEnd();
        return (text, Read());
    }

    public string Store(string command, byte[] content)
    {
        using var data = Passive();
        var first = Send(command);
        if (!first.StartsWith("150")) return first;
        data.GetStream().Write(content);
        data.Client.Shutdown(SocketShutdown.Send);
        return Read();
    }

    public void Dispose() => _control.Dispose();
}
