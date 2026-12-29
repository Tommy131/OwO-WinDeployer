using System.Net;
using System.Net.Sockets;
using System.Security.Cryptography;
using OwOWinDeployer.App.Services.Ftp;
using OwOWinDeployer.App.ViewModels.Ftp;
using Xunit;

namespace OwOWinDeployer.App.Tests.Ftp;

/// <summary>Server-to-server copies between two real FTP servers on loopback.</summary>
[Collection("Language")]
public sealed class FtpRelayIntegrationTests
{
    [Theory]
    [InlineData("none", "none")]
    [InlineData("none", "explicit")]
    [InlineData("explicit", "none")]
    [InlineData("explicit", "explicit")]
    public async Task FolderTreeArrivesIntact(string sourceTls, string destinationTls)
    {
        using var a = new Site(sourceTls);
        using var b = new Site(destinationTls);
        a.Write("site/index.html", 14);
        a.Write("site/资源 文件/大 图.bin", 5_000_000);
        a.Write("site/empty.txt", 0);
        Directory.CreateDirectory(Path.Combine(a.Home, "site", "empty dir"));

        var jobs = await RelayAsync(a, b, "/", "/incoming");

        Assert.All(jobs, x => Assert.Equal((FtpTransferState.Completed, null), (x.State, x.Error)));
        Assert.Equal(Snapshot(a.Home), Snapshot(Path.Combine(b.Home, "incoming")));
        Assert.True(Directory.Exists(Path.Combine(b.Home, "incoming", "site", "empty dir")));
    }

    [Fact]
    public async Task SessionsStayIndependentWhileServersCopyBothWays()
    {
        using var a = new Site();
        using var b = new Site();
        a.Write("from-a/one.bin", 3_000_000);
        b.Write("from-b/two.bin", 3_000_000);
        var factory = new FtpTransferSessionFactory();
        using var onA = (FtpClient)await factory.ConnectAsync(a.Connection, CancellationToken.None);
        using var alsoOnA = (FtpClient)await factory.ConnectAsync(a.Connection, CancellationToken.None);
        using var onB = (FtpClient)await factory.ConnectAsync(b.Connection, CancellationToken.None);

        var copies = Task.WhenAll(RelayAsync(a, b, "/", "/"), RelayAsync(b, a, "/from-b", "/back"));
        await onA.ChangeDirAsync("from-a", CancellationToken.None);
        await onB.ChangeDirAsync("from-b", CancellationToken.None);
        Assert.Equal(("/from-a", "/", "/from-b"), (onA.CurrentDir, alsoOnA.CurrentDir, onB.CurrentDir));
        Assert.Contains(await onA.ListAsync(CancellationToken.None), x => x.Name == "one.bin");

        Assert.All((await copies).SelectMany(x => x), x => Assert.Equal(FtpTransferState.Completed, x.State));
        Assert.Equal(a.Hash("from-a/one.bin"), b.Hash("from-a/one.bin"));
        Assert.Equal(b.Hash("from-b/two.bin"), a.Hash("back/two.bin"));
    }

    [Fact]
    public async Task ExistingDestinationIsKeptUnlessOverwriteIsChosen()
    {
        using var a = new Site();
        using var b = new Site();
        a.Write("same.bin", 4000);
        b.Write("same.bin", 10);
        var before = b.Hash("same.bin");

        await Assert.ThrowsAsync<FtpDestinationExistsException>(() => Execute(a, b, "/same.bin", "/same.bin"));
        Assert.Equal(before, b.Hash("same.bin"));

        // This server refuses to rename onto an existing file, so this covers the move-aside path.
        await Execute(a, b, "/same.bin", "/same.bin", FtpConflictPolicy.Overwrite);
        Assert.Equal(a.Hash("same.bin"), b.Hash("same.bin"));
        Assert.Single(Directory.GetFiles(b.Home));
    }

    [Fact]
    public async Task CancelLeavesNothingBehind()
    {
        using var a = new Site();
        using var b = new Site();
        a.Write("big.bin", 200_000_000);
        using var cancel = new CancellationTokenSource();

        await Assert.ThrowsAnyAsync<OperationCanceledException>(() =>
            Execute(a, b, "/big.bin", "/big.bin", onProgress: _ => cancel.Cancel(), token: cancel.Token));

        Assert.Empty(Directory.GetFiles(b.Home));
    }

    [Fact]
    public async Task SourceLostMidwayIsAnErrorAndNotAShortFile()
    {
        using var a = new Site();
        using var b = new Site();
        a.Write("big.bin", 200_000_000);

        await Assert.ThrowsAnyAsync<Exception>(() =>
            Execute(a, b, "/big.bin", "/big.bin", onProgress: _ => a.Server.Stop()).WaitAsync(TimeSpan.FromSeconds(20)));

        Assert.Empty(Directory.GetFiles(b.Home));
    }

    [Fact]
    public async Task ReadOnlyDestinationFailsPromptly()
    {
        using var a = new Site();
        using var b = new Site(permissions: FtpPerm.ReadOnly);
        a.Write("big.bin", 50_000_000);

        await Assert.ThrowsAsync<IOException>(() =>
            Execute(a, b, "/big.bin", "/big.bin").WaitAsync(TimeSpan.FromSeconds(20)));

        Assert.Empty(Directory.GetFiles(b.Home));
    }

    [Fact]
    public async Task CopyingAFolderIntoItselfEnds()
    {
        using var a = new Site();
        a.Write("dir/file.bin", 100);
        Directory.CreateDirectory(Path.Combine(a.Home, "dir", "inner"));

        await RelayAsync(a, a, "/", "/dir/inner");

        Assert.Equal(a.Hash("dir/file.bin"), a.Hash("dir/inner/dir/file.bin"));
        Assert.False(Directory.Exists(Path.Combine(a.Home, "dir", "inner", "dir", "inner", "dir")));
    }

    [Theory]
    [InlineData("/in/../../evil")]
    [InlineData("/in/..\\evil")]
    [InlineData("/in/a\r\nDELE b")]
    public async Task UnsafeNamesAreRejected(string destination)
    {
        using var a = new Site();
        using var b = new Site();
        await Assert.ThrowsAsync<IOException>(() => Execute(a, b, "/x", destination));
    }

    [Fact]
    public async Task WorkspaceConnectsTwoServersAndCopiesBetweenThem()
    {
        using var a = new Site();
        using var b = new Site();
        a.Write("site/new.txt", 20);
        a.Write("site/same.txt", 30);
        b.Write("site/same.txt", 5);
        var workspace = new FtpClientViewModel { AskConflict = found => { Assert.Equal("/site/same.txt", Assert.Single(found).Request.DestinationPath); return [FtpConflictChoice.KeepBoth]; } };
        try
        {
            foreach (var site in new[] { a, b })
            {
                (workspace.Host, workspace.Port, workspace.UserName, workspace.Password) = ("127.0.0.1", site.Connection.Port, "tester", "secret");
                workspace.Mode = FtpModes.Plain;
                Assert.True(await workspace.ConnectAsync(), workspace.FormNote);
            }
            var sessions = workspace.Sessions.ToList();
            Assert.Equal(2, sessions.Count);

            await workspace.DropAsync(new FtpDrag(sessions[0], sessions[0].Entries.ToList()), sessions[1], "/");

            Assert.Equal(a.Hash("site/new.txt"), b.Hash("site/new.txt"));
            Assert.Equal(a.Hash("site/same.txt"), b.Hash("site/same (2).txt"));
            Assert.Equal(5, new FileInfo(Path.Combine(b.Home, "site", "same.txt")).Length);

            // Closing a session asks first: canceling leaves it connected, confirming closes only that one.
            workspace.ConfirmDisconnect = (_, _) => false;
            workspace.DisconnectCommand.Execute(sessions[1]);
            Assert.Equal(sessions, workspace.Sessions);
            Assert.False(sessions[1].Closed.IsCancellationRequested);
            workspace.ConfirmDisconnect = (session, running) => ReferenceEquals(session, sessions[1]) && running == 0;
            workspace.DisconnectCommand.Execute(sessions[1]);
            Assert.Same(sessions[0], Assert.Single(workspace.Sessions));
            Assert.True(sessions[1].Closed.IsCancellationRequested);
        }
        finally { workspace.Shutdown(); }
    }

    [Fact]
    public async Task UploadKeepsOrReplacesAnExistingFileAndLeavesNoTemporaryFile()
    {
        using var a = new Site();
        a.Write("kept.bin", 10);
        var before = a.Hash("kept.bin");
        var local = Path.GetTempFileName();
        try
        {
            await File.WriteAllBytesAsync(local, new byte[5000]);
            using var executor = new FtpTransferExecutor(a.Connection, new FtpTransferSessionFactory());
            var request = new FtpTransferRequest(FtpTransferDirection.Upload, local, "/kept.bin", 5000, Guid.NewGuid());

            await Assert.ThrowsAsync<FtpDestinationExistsException>(
                () => executor.ExecuteAsync(request, new Inline(_ => { }), CancellationToken.None));
            Assert.Equal(before, a.Hash("kept.bin"));

            await executor.ExecuteAsync(request with { Conflict = FtpConflictPolicy.Overwrite }, new Inline(_ => { }), CancellationToken.None);
            Assert.Equal(HashFile(local), a.Hash("kept.bin"));
            Assert.Single(Directory.GetFiles(a.Home));
        }
        finally { File.Delete(local); }
    }

    [Fact]
    public async Task DataChannelWithAnotherCertificateIsRefused()
    {
        using var a = new Site("explicit");
        a.Write("secret.txt", 100);
        using var client = new FtpClient();
        await client.ConnectAsync("127.0.0.1", a.Connection.Port, "explicit", "tester", "secret", CancellationToken.None);
        await client.DownloadToAsync("secret.txt", new MemoryStream(), null, CancellationToken.None);

        using var key = RSA.Create(2048);
        using var other = new System.Security.Cryptography.X509Certificates.CertificateRequest(
            "CN=attacker", key, HashAlgorithmName.SHA256, RSASignaturePadding.Pkcs1)
            .CreateSelfSigned(DateTimeOffset.Now.AddDays(-1), DateTimeOffset.Now.AddDays(1));
        var usable = System.Security.Cryptography.X509Certificates.X509CertificateLoader.LoadPkcs12(
            other.Export(System.Security.Cryptography.X509Certificates.X509ContentType.Pfx), null);
        typeof(FtpServer).GetProperty(nameof(FtpServer.Certificate))!.SetValue(a.Server, usable);

        var received = new MemoryStream();
        await Assert.ThrowsAnyAsync<Exception>(() => client.DownloadToAsync("secret.txt", received, null, CancellationToken.None));
        Assert.Equal(0, received.Length);
    }

    [Fact]
    public void SelfSignedCertificateSurvivesARestart()
    {
        string first;
        using (var a = new Site("explicit")) first = a.Server.Certificate!.Thumbprint;
        using var b = new Site("explicit");
        Assert.Equal(first, b.Server.Certificate!.Thumbprint);
    }

    [Theory]
    [InlineData(null)]
    [InlineData("pfx-password")]
    public async Task ConfiguredPfxIsServed(string? password)
    {
        using var key = RSA.Create(2048);
        using var own = new System.Security.Cryptography.X509Certificates.CertificateRequest(
            "CN=own", key, HashAlgorithmName.SHA256, RSASignaturePadding.Pkcs1)
            .CreateSelfSigned(DateTimeOffset.Now.AddDays(-1), DateTimeOffset.Now.AddDays(1));
        var pfx = Path.GetTempFileName() + ".pfx";
        File.WriteAllBytes(pfx, own.Export(System.Security.Cryptography.X509Certificates.X509ContentType.Pfx, password));
        try
        {
            using var a = new Site("explicit", certPath: pfx, certPassword: password);
            a.Write("file.txt", 100);
            using var client = new FtpClient();
            await client.ConnectAsync("127.0.0.1", a.Connection.Port, "explicit", "tester", "secret", CancellationToken.None);
            var received = new MemoryStream();
            await client.DownloadToAsync("file.txt", received, null, CancellationToken.None);

            Assert.Equal(100, received.Length);
            Assert.Equal(own.Thumbprint, a.Server.Certificate!.Thumbprint);
        }
        finally { File.Delete(pfx); }
    }

    [Theory]
    [InlineData("PORT 10,0,0,9,200,10", "504")]
    [InlineData("EPRT |1|10.0.0.9|51210|", "504")]
    [InlineData("PORT 127,0,0,1,0,80", "504")]
    [InlineData("PORT 127,0,0,1,200,10", "200")]
    public async Task ServerOnlyDialsBackToTheClient(string command, string expected)
    {
        using var a = new Site();
        using var tcp = new TcpClient("127.0.0.1", a.Connection.Port);
        using var reader = new StreamReader(tcp.GetStream());
        await using var writer = new StreamWriter(tcp.GetStream()) { NewLine = "\r\n", AutoFlush = true };
        await ReplyAsync();
        await writer.WriteLineAsync("USER tester"); await ReplyAsync();
        await writer.WriteLineAsync("PASS secret"); Assert.StartsWith("230", await ReplyAsync());
        await writer.WriteLineAsync(command);
        Assert.StartsWith(expected, await ReplyAsync());

        async Task<string> ReplyAsync()
        {
            string line;
            do line = (await reader.ReadLineAsync())!; while (line.Length > 3 && line[3] == '-');
            return line;
        }
    }

    private static Task Execute(Site from, Site to, string source, string destination,
        FtpConflictPolicy policy = FtpConflictPolicy.Fail, Action<long>? onProgress = null, CancellationToken token = default)
        => new FtpRelayExecutor(from.Connection, to.Connection, new FtpTransferSessionFactory())
            .ExecuteAsync(new FtpTransferRequest(FtpTransferDirection.Relay, source, destination, 0, Guid.NewGuid()) { Conflict = policy },
                new Inline(onProgress ?? (_ => { })), token);

    private static async Task<IReadOnlyList<FtpTransferJob>> RelayAsync(Site from, Site to, string source, string destination)
    {
        var factory = new FtpTransferSessionFactory();
        IReadOnlyList<FtpRemoteEntry> entries;
        using (var browser = await ((IFtpDirectorySessionFactory)factory).ConnectAsync(from.Connection, CancellationToken.None))
            entries = await browser.ListAsync(source, CancellationToken.None);
        var plan = await new FtpTransferPlanner(factory).PlanRelayAsync(from.Connection, entries, source, destination,
            Guid.NewGuid(), CancellationToken.None);
        await using var queue = new FtpTransferCoordinator(new FtpRelayExecutor(from.Connection, to.Connection, factory));
        var jobs = queue.Enqueue(plan);
        await queue.WhenIdleAsync().WaitAsync(TimeSpan.FromSeconds(60));
        return jobs;
    }

    private static Dictionary<string, string> Snapshot(string root)
        => Directory.GetFiles(root, "*", SearchOption.AllDirectories)
            .ToDictionary(x => Path.GetRelativePath(root, x), HashFile);

    private static string HashFile(string path)
    {
        using var file = File.OpenRead(path);
        return Convert.ToHexString(SHA256.HashData(file));
    }

    private sealed class Inline(Action<long> report) : IProgress<long>
    {
        public void Report(long value) => report(value);
    }

    private sealed class Site : IDisposable
    {
        private static int _nextPassive = 42000;

        public Site(string tls = "none", FtpPerm permissions = FtpPerm.Full, string? certPath = null, string? certPassword = null)
        {
            Directory.CreateDirectory(Home);
            var listener = new TcpListener(IPAddress.Loopback, 0);
            listener.Start();
            var port = ((IPEndPoint)listener.LocalEndpoint).Port;
            listener.Stop();
            var passive = Interlocked.Add(ref _nextPassive, 100);
            var (hash, salt) = FtpPassword.Create("secret");
            Connection = new FtpConnectionSnapshot("127.0.0.1", port, tls, "tester", "secret", "test");
            FtpTrustStore.Remove(TrustKey);
            Server.Start(new FtpServerConfig
            {
                ListenAddress = "127.0.0.1", Port = port, TlsMode = tls, MaxConnections = 100,
                PassiveMin = passive, PassiveMax = passive + 99,
                CertPath = certPath, CertPassword = certPassword,
                Users =
                {
                    new FtpUser
                    {
                        Name = "tester", PasswordHash = hash, PasswordSalt = salt, Home = Home,
                        Permissions = permissions, UseGroupPermissions = false,
                    },
                },
            });
        }

        public FtpServer Server { get; } = new();
        public string Home { get; } = Path.Combine(Path.GetTempPath(), "OwOFtpTests", Guid.NewGuid().ToString("N"));
        public FtpConnectionSnapshot Connection { get; }
        private string TrustKey => $"{Connection.Host}:{Connection.Port}";

        public void Write(string path, int size)
        {
            var full = Path.Combine(Home, path);
            Directory.CreateDirectory(Path.GetDirectoryName(full)!);
            var bytes = new byte[size];
            new Random(size).NextBytes(bytes);
            File.WriteAllBytes(full, bytes);
        }

        public string Hash(string path) => HashFile(Path.Combine(Home, path));

        public void Dispose()
        {
            Server.Dispose();
            FtpTrustStore.Remove(TrustKey);
            try { Directory.Delete(Home, recursive: true); } catch { }
        }
    }
}
