using System.Net;
using System.Net.Sockets;
using System.Text.Json;
using OwOWinDeployer.App.Services.Ftp;
using Xunit;

namespace OwOWinDeployer.App.Tests;

public class FtpMountAndMfmtTests : IDisposable
{
    private readonly string _root = Path.Combine(Path.GetTempPath(), "owo-ftp-test-" + Guid.NewGuid().ToString("N")[..8]);

    public FtpMountAndMfmtTests() => Directory.CreateDirectory(_root);

    public void Dispose()
    {
        try { Directory.Delete(_root, recursive: true); } catch { }
    }

    [Fact]
    public void LegacyFtpJsonWithoutMounts_LoadsCleanly()
    {
        const string legacyJson = """
        {
          "Port": 2121,
          "Groups": [{ "Name": "g1", "Home": "C:\\Share", "Permissions": "ReadOnly" }],
          "Users": [{ "Name": "u1", "PasswordHash": "h", "PasswordSalt": "s", "Group": "g1", "UseGroupPermissions": true }]
        }
        """;
        var cfg = JsonSerializer.Deserialize<FtpServerConfig>(legacyJson);
        Assert.NotNull(cfg);
        Assert.Empty(cfg!.AnonymousMounts);
        Assert.Empty(cfg.Groups[0].Mounts);
        Assert.Empty(cfg.Users[0].Mounts);
        Assert.Empty(cfg.ResolveMounts(cfg.Users[0]));
    }

    [Fact]
    public void FtpVirtualFs_ResolvesMounts_AndBlocksEscapes()
    {
        var home = Directory.CreateDirectory(Path.Combine(_root, "home")).FullName;
        var shadow = Directory.CreateDirectory(Path.Combine(home, "movies")).FullName;
        File.WriteAllText(Path.Combine(shadow, "local.txt"), "home");

        var movies = Directory.CreateDirectory(Path.Combine(_root, "movies_real")).FullName;
        File.WriteAllText(Path.Combine(movies, "film.mkv"), "mount");

        var mounts = new Dictionary<string, (string Root, bool ReadOnly)>(StringComparer.OrdinalIgnoreCase)
        {
            ["movies"] = (movies, true),
        };

        // Mount alias shadows home/movies and inherits read-only flag.
        var mRoot = FtpVirtualFs.Resolve(home, mounts, "/movies");
        Assert.NotNull(mRoot);
        Assert.True(mRoot!.Value.IsMountPoint);
        Assert.True(mRoot.Value.ReadOnly);
        Assert.Equal(Path.GetFullPath(movies), mRoot.Value.RealPath);

        var mFile = FtpVirtualFs.Resolve(home, mounts, "/movies/film.mkv");
        Assert.NotNull(mFile);
        Assert.False(mFile!.Value.IsMountPoint);
        Assert.True(mFile.Value.ReadOnly);
        Assert.Equal(Path.Combine(movies, "film.mkv"), mFile.Value.RealPath);

        // Escapes via Windows-style paths / parent traversal fail or stay confined.
        Assert.Null(FtpVirtualFs.Resolve(home, mounts, "/movies/../../secret.txt"));
        Assert.Null(FtpVirtualFs.Resolve(home, mounts, "C:/Windows/win.ini"));
    }

    [Fact]
    public async Task LiveLoopback_MountsAndMfmt_PreserveTimestampsAndBlockRootDelete()
    {
        var home = Directory.CreateDirectory(Path.Combine(_root, "srv_home")).FullName;
        var extra = Directory.CreateDirectory(Path.Combine(_root, "srv_extra")).FullName;
        File.WriteAllText(Path.Combine(extra, "note.txt"), "hello-mount");

        var (hash, salt) = FtpPassword.Create("secret");
        var port = FreePort();
        var pasvMin = FreePort();
        var pasvMax = pasvMin + 10;

        var cfg = new FtpServerConfig
        {
            Port = port,
            ListenAddress = "127.0.0.1",
            TlsMode = "none",
            PassiveMin = pasvMin,
            PassiveMax = pasvMax,
            Users =
            [
                new FtpUser
                {
                    Name = "alice",
                    PasswordHash = hash,
                    PasswordSalt = salt,
                    Home = home,
                    UseGroupPermissions = false,
                    Permissions = FtpPerm.Full,
                    Mounts = [new FtpMount { Alias = "extra", Path = extra, ReadOnly = true }],
                },
            ],
        };

        using var server = new FtpServer();
        server.Start(cfg);

        using var client = new FtpClient();
        await client.ConnectAsync("127.0.0.1", port, "none", "alice", "secret", CancellationToken.None);

        var rootEntries = await client.ListAsync(CancellationToken.None);
        Assert.Contains(rootEntries, e => e.IsDir && e.Name == "extra");

        // Deleting root or mount point is forbidden.
        await Assert.ThrowsAsync<IOException>(() => client.RemoveDirAsync("/", CancellationToken.None));
        await Assert.ThrowsAsync<IOException>(() => client.RemoveDirAsync("/extra", CancellationToken.None));

        // Read-only mount forbids upload.
        var localSrc = Path.Combine(_root, "src.txt");
        File.WriteAllText(localSrc, "payload");
        var targetTime = new DateTime(2024, 5, 6, 7, 8, 9, DateTimeKind.Utc);
        File.SetLastWriteTimeUtc(localSrc, targetTime);

        await Assert.ThrowsAsync<IOException>(() => client.UploadAsync(localSrc, "/extra/blocked.txt", null, CancellationToken.None));

        // Upload to writable home preserves mtime via MFMT, download preserves it back.
        await client.UploadAsync(localSrc, "/uploaded.txt", null, CancellationToken.None);
        Assert.Equal(targetTime, File.GetLastWriteTimeUtc(Path.Combine(home, "uploaded.txt")));

        var localDst = Path.Combine(_root, "downloaded.txt");
        await client.DownloadAsync("/uploaded.txt", localDst, null, CancellationToken.None);
        Assert.Equal(targetTime, File.GetLastWriteTimeUtc(localDst));

        await client.QuitAsync(CancellationToken.None);
    }

    private static int FreePort()
    {
        var l = new TcpListener(IPAddress.Loopback, 0);
        l.Start();
        var port = ((IPEndPoint)l.LocalEndpoint).Port;
        l.Stop();
        return port;
    }
}
