using System.Collections.Concurrent;
using System.Diagnostics;
using System.Security.Cryptography;
using OwOWinDeployer.App.Services.Ftp;
using OwOWinDeployer.App.ViewModels.Ftp;
using Xunit;

namespace OwOWinDeployer.App.Tests.Ftp;

/// <summary>Runs only where Python and paramiko are installed, which provide the SFTP server.</summary>
public sealed class SftpFactAttribute : FactAttribute
{
    private static readonly Lazy<bool> Available = new(() =>
    {
        try
        {
            using var probe = Process.Start(new ProcessStartInfo("python", "-c \"import paramiko\"") { CreateNoWindow = true, RedirectStandardError = true })!;
            return probe.WaitForExit(20_000) && probe.ExitCode == 0;
        }
        catch (System.ComponentModel.Win32Exception) { return false; }
    });

    public SftpFactAttribute() { if (!Available.Value) Skip = "Needs Python with paramiko (pip install paramiko)."; }
}

/// <summary>The SFTP client against a real SSH server on loopback.</summary>
[Collection("Language")]
public sealed class SftpIntegrationTests
{
    private static readonly CancellationToken None = CancellationToken.None;

    [SftpFact]
    public async Task FolderTreeGoesUpAndComesBackIntact()
    {
        using var site = new SftpSite();
        var local = Directory.CreateTempSubdirectory("OwOSftp").FullName;
        try
        {
            Fill(Path.Combine(local, "out", "站点", "index.html"), 14);
            Fill(Path.Combine(local, "out", "站点", "大 图.bin"), 5_000_000);
            Fill(Path.Combine(local, "out", "empty.txt"), 0);
            Directory.CreateDirectory(Path.Combine(local, "out", "empty dir"));
            var factory = new FtpTransferSessionFactory();
            var planner = new FtpTransferPlanner(factory);
            using var executor = new FtpTransferExecutor(site.Connection, factory);
            await using var queue = new FtpTransferCoordinator(executor);

            var up = new List<FtpTransferRequest>();
            await foreach (var x in planner.PlanUploadsAsync([Path.Combine(local, "out")], "/deep/er", Guid.NewGuid(), None)) up.Add(x);
            await RunAsync(queue, up);
            Assert.Equal(Snapshot(Path.Combine(local, "out")), Snapshot(Path.Combine(site.Home, "deep", "er", "out")));

            using var browser = await ConnectAsync(site);
            await browser.ChangeDirAsync("/deep/er", None);
            var down = new List<FtpTransferRequest>();
            await foreach (var x in planner.PlanDownloadsAsync(site.Connection, await browser.ListAsync(None), "/deep/er", Path.Combine(local, "back"), Guid.NewGuid(), None)) down.Add(x);
            await RunAsync(queue, down);
            Assert.Equal(Snapshot(Path.Combine(local, "out")), Snapshot(Path.Combine(local, "back", "out")));
            Assert.True(Directory.Exists(Path.Combine(local, "back", "out", "empty dir")));
        }
        finally { Directory.Delete(local, true); }
    }

    [SftpFact]
    public async Task LargeFileArrivesInSegmentsWithExactProgress()
    {
        using var site = new SftpSite();
        Fill(Path.Combine(site.Home, "big.bin"), 9_000_001);
        var target = Path.GetTempFileName();
        File.Delete(target);
        try
        {
            using var executor = new FtpTransferExecutor(site.Connection, new FtpTransferSessionFactory(), largeFileThreshold: 3_000_000);
            long reported = 0;
            await executor.ExecuteAsync(new FtpTransferRequest(FtpTransferDirection.Download, "/big.bin", target, 9_000_001, Guid.NewGuid()),
                new Inline(x => { lock (site) reported = Math.Max(reported, x); }), None);
            Assert.Equal(Hash(Path.Combine(site.Home, "big.bin")), Hash(target));
            Assert.Equal(9_000_001, reported);
        }
        finally { File.Delete(target); }
    }

    [SftpFact]
    public async Task OverwriteReplacesTheFileAndACanceledUploadIsContinued()
    {
        using var site = new SftpSite();
        Fill(Path.Combine(site.Home, "kept.bin"), 10);
        var local = Path.GetTempFileName();
        try
        {
            Fill(local, 50_000_000);
            using var executor = new FtpTransferExecutor(site.Connection, new FtpTransferSessionFactory());
            var request = new FtpTransferRequest(FtpTransferDirection.Upload, local, "/kept.bin", 50_000_000, Guid.NewGuid());
            await Assert.ThrowsAsync<FtpDestinationExistsException>(() => executor.ExecuteAsync(request, new Inline(_ => { }), None));

            var overwrite = request with { Conflict = FtpConflictPolicy.Overwrite };
            using var cancel = new CancellationTokenSource();
            await Assert.ThrowsAnyAsync<OperationCanceledException>(() => executor.ExecuteAsync(overwrite, new Inline(_ => cancel.Cancel()), cancel.Token));
            Assert.Equal(10, new FileInfo(Path.Combine(site.Home, "kept.bin")).Length);
            var partial = Assert.Single(Directory.GetFiles(site.Home, ".kept.bin.owo-upload-*"));
            Assert.InRange(new FileInfo(partial).Length, 1, 49_999_999);

            long reported = 0;
            await executor.ExecuteAsync(overwrite, new Inline(x => reported = x), None);
            Assert.Equal(Hash(local), Hash(Assert.Single(Directory.GetFiles(site.Home))));
            Assert.Equal(50_000_000, reported);
        }
        finally { File.Delete(local); }
    }

    [SftpFact]
    public async Task APartialDownloadIsContinued()
    {
        using var site = new SftpSite();
        Fill(Path.Combine(site.Home, "f.bin"), 200_000);
        var local = Path.GetTempFileName();
        try
        {
            File.WriteAllBytes(local, File.ReadAllBytes(Path.Combine(site.Home, "f.bin"))[..70_000]);
            using var client = await ConnectAsync(site);
            long received = 0;
            Assert.True(await ((IFtpResumableSession)client).ResumeDownloadAsync("/f.bin", local, 70_000, new Inline(x => received += x), None));
            Assert.Equal(130_000, received);
            Assert.Equal(Hash(Path.Combine(site.Home, "f.bin")), Hash(local));
        }
        finally { File.Delete(local); }
    }

    [SftpFact]
    public async Task DeletingOrRenamingALinkNeverTouchesItsTarget()
    {
        using var site = new SftpSite("/dir/file-link=/target/data.txt", "/dir/folder-link=/target", "/top=/target", "/dir/broken=/nowhere", "/dir/moved=/target/data.txt");
        Fill(Path.Combine(site.Home, "target", "data.txt"), 100);
        Fill(Path.Combine(site.Home, "dir", "own.txt"), 1);
        using var client = await ConnectAsync(site);

        await client.ChangeDirAsync("/dir", None);
        var before = (await client.ListAsync(None)).ToDictionary(x => x.Name);
        Assert.True(before["folder-link"].IsDir);
        Assert.Equal((false, 100), (before["file-link"].IsDir, before["file-link"].Size));
        Assert.False(before["file-link"].SkipInTree);
        Assert.True(before["folder-link"].SkipInTree && before["broken"].SkipInTree);

        await client.RenameAsync("/dir/moved", "/dir/renamed", None);
        await client.DeleteAsync("/dir/file-link", None);
        await client.DeleteAsync("/dir/broken", None);
        Assert.Equal(["folder-link", "own.txt", "renamed"], (await client.ListAsync(None)).Select(x => x.Name));

        await client.DeleteDirectoryAsync("/dir", None);   // contains a link to a folder
        await client.DeleteDirectoryAsync("/top", None);   // is one
        Assert.False(Directory.Exists(Path.Combine(site.Home, "dir")));
        Assert.Equal(100, new FileInfo(Path.Combine(site.Home, "target", "data.txt")).Length);
    }

    [SftpFact]
    public async Task FolderThatLinksToItselfIsDownloadedOnce()
    {
        using var site = new SftpSite("/dir/loop=/dir");
        Fill(Path.Combine(site.Home, "dir", "file.txt"), 5);
        var planner = new FtpTransferPlanner(new FtpTransferSessionFactory());
        var skipped = new List<string>();
        planner.Skipped += skipped.Add;
        using var client = await ConnectAsync(site);

        var plan = new List<FtpTransferRequest>();
        await foreach (var x in planner.PlanDownloadsAsync(site.Connection, await client.ListAsync(None), "/", "C:\\x", Guid.NewGuid(), None)) plan.Add(x);
        Assert.Equal(["/dir", "/dir/file.txt"], plan.Select(x => x.SourcePath));
        Assert.Equal(["/dir/loop"], skipped);
    }

    [SftpFact]
    public async Task CopiesBetweenFtpAndSftp()
    {
        using var sftp = new SftpSite();
        var home = Directory.CreateTempSubdirectory("OwOFtpSide").FullName;
        using var server = new FtpServer();
        var (hash, salt) = FtpPassword.Create("secret");
        var port = FreePort();
        server.Start(new FtpServerConfig
        {
            ListenAddress = "127.0.0.1", Port = port, TlsMode = FtpModes.Plain, PassiveMin = 41800, PassiveMax = 41899,
            Users = { new FtpUser { Name = "tester", PasswordHash = hash, PasswordSalt = salt, Home = home, Permissions = FtpPerm.Full, UseGroupPermissions = false } },
        });
        try
        {
            var ftp = new FtpConnectionSnapshot("127.0.0.1", port, FtpModes.Plain, "tester", "secret", "ftp test");
            Fill(Path.Combine(sftp.Home, "a.bin"), 3_000_000);
            await CopyAsync(sftp.Connection, ftp, "/a.bin", "/new/a.bin");
            await CopyAsync(ftp, sftp.Connection, "/new/a.bin", "/back/a.bin");
            Assert.Equal(Hash(Path.Combine(sftp.Home, "a.bin")), Hash(Path.Combine(home, "new", "a.bin")));
            Assert.Equal(Hash(Path.Combine(sftp.Home, "a.bin")), Hash(Path.Combine(sftp.Home, "back", "a.bin")));
        }
        finally { server.Stop(); Directory.Delete(home, true); }

        static Task CopyAsync(FtpConnectionSnapshot from, FtpConnectionSnapshot to, string source, string target)
            => new FtpRelayExecutor(from, to, new FtpTransferSessionFactory()).ExecuteAsync(
                new FtpTransferRequest(FtpTransferDirection.Relay, source, target, 3_000_000, Guid.NewGuid()), new Inline(_ => { }), None);
    }

    private static int FreePort()
    {
        using var listener = new System.Net.Sockets.TcpListener(System.Net.IPAddress.Loopback, 0);
        listener.Start();
        return ((System.Net.IPEndPoint)listener.LocalEndpoint).Port;
    }

    [SftpFact]
    public async Task KeyLoginNeverSendsThePassphrase()
    {
        using var site = new SftpSite();
        var plain = site.Connection with { KeyPath = site.KeyPath, Password = "" };
        using (var client = FtpRemoteClients.Create(plain)) await client.ConnectAsync(plain, None);

        var locked = Path.Combine(site.Home, "..", Path.GetFileName(site.Home) + "-locked.pem");
        File.WriteAllText(locked, site.Key.ExportEncryptedPkcs8PrivateKeyPem("open sesame", new PbeParameters(PbeEncryptionAlgorithm.Aes256Cbc, HashAlgorithmName.SHA256, 1000)));
        try
        {
            var right = plain with { KeyPath = locked, Password = "open sesame" };
            using (var client = FtpRemoteClients.Create(right)) await client.ConnectAsync(right, None);
            foreach (var wrong in new[] { "", "wrong" })
                using (var client = FtpRemoteClients.Create(right)) await Assert.ThrowsAsync<FtpLoginException>(() => client.ConnectAsync(right with { Password = wrong }, None));
        }
        finally { File.Delete(locked); }

        using var stranger = RSA.Create(2048);
        File.WriteAllText(locked, stranger.ExportRSAPrivateKeyPem());
        try
        {
            var refused = plain with { KeyPath = locked, Password = "open sesame" };
            using var client = FtpRemoteClients.Create(refused);
            await Assert.ThrowsAsync<IOException>(() => client.ConnectAsync(refused, None));
        }
        finally { File.Delete(locked); }
        Assert.Empty(site.OfferedPasswords);
    }

    [SftpFact]
    public async Task UnknownOrChangedHostKeyIsRefusedBeforeThePasswordIsSent()
    {
        using var site = new SftpSite(trusted: false);
        using var first = FtpRemoteClients.Create(site.Connection);
        await Assert.ThrowsAsync<FtpLoginException>(() => first.ConnectAsync(site.Connection, None));
        Assert.True(first.UntrustedIdentity is { IsNew: true } identity && identity.Fingerprint.StartsWith("SHA256:"));

        FtpTrustStore.Set(first.UntrustedIdentity!.TrustKey, "SHA256:somebody-else");
        using var second = FtpRemoteClients.Create(site.Connection);
        await Assert.ThrowsAsync<FtpLoginException>(() => second.ConnectAsync(site.Connection, None));
        Assert.False(second.UntrustedIdentity!.IsNew);
        Assert.Equal(first.UntrustedIdentity.Fingerprint, second.UntrustedIdentity.Fingerprint);
        Assert.Empty(site.OfferedPasswords);
    }

    [SftpFact]
    public async Task WorkspaceAsksOnceThenConnectsAndReconnects()
    {
        using var site = new SftpSite(trusted: false);
        Fill(Path.Combine(site.Home, "old.txt"), 3);
        var asked = 0;
        var accept = false;
        var workspace = new FtpClientViewModel { ConfirmIdentity = (_, identity) => { asked++; Assert.True(identity.IsNew); return accept; } };
        try
        {
            workspace.Mode = FtpModes.Sftp;
            Assert.Equal(22, workspace.Port);
            workspace.Host = "127.0.0.1";
            workspace.Port = site.Connection.Port;
            Assert.False(await workspace.ConnectAsync());   // SFTP needs a user name
            Assert.True(workspace.FormFailed);
            (workspace.UserName, workspace.Password) = ("tester", "secret");
            Assert.False(await workspace.ConnectAsync());
            Assert.Equal((1, "127.0.0.1"), (asked, workspace.Host));   // refused, and the form keeps its values
            accept = true;
            Assert.True(await workspace.ConnectAsync(), workspace.FormNote);
            Assert.Equal((2, "", ""), (asked, workspace.Host, workspace.Password));

            var session = Assert.Single(workspace.Sessions);
            Assert.Same(session, workspace.Right.Pane);
            var row = Assert.Single(session.Entries, x => !x.IsUp);
            await session.RenameRowAsync(row, "new.txt");
            await session.MakeFolderAsync("folder");
            Assert.Equal(["folder", "new.txt"], session.Entries.Where(x => !x.IsUp).Select(x => x.Name));
            await session.DeleteRowsAsync(session.Entries.Where(x => !x.IsUp).ToList());
            Assert.Empty(Directory.GetFileSystemEntries(site.Home));
            Assert.False(session.IsLost);
            site.Dispose();
            await session.RefreshAsync();
            Assert.True(session.IsLost);      // the status bar tells that the server is gone
        }
        finally { workspace.Shutdown(); }
    }

    // ── helpers ──────────────────────────────────────────────────────────────
    private static async Task<IFtpRemoteClient> ConnectAsync(SftpSite site)
    {
        var client = FtpRemoteClients.Create(site.Connection);
        await client.ConnectAsync(site.Connection, None);
        return client;
    }

    private static async Task RunAsync(FtpTransferCoordinator queue, IEnumerable<FtpTransferRequest> plan)
    {
        var jobs = queue.Enqueue(plan);
        await queue.WhenIdleAsync().WaitAsync(TimeSpan.FromSeconds(60));
        Assert.All(jobs, x => Assert.Equal((FtpTransferState.Completed, null), (x.State, x.Error)));
    }

    private static void Fill(string path, int size)
    {
        Directory.CreateDirectory(Path.GetDirectoryName(path)!);
        var bytes = new byte[size];
        new Random(size).NextBytes(bytes);
        File.WriteAllBytes(path, bytes);
    }

    private static Dictionary<string, string> Snapshot(string root)
        => Directory.GetFiles(root, "*", SearchOption.AllDirectories).ToDictionary(x => Path.GetRelativePath(root, x), Hash);

    private static string Hash(string path)
    {
        using var file = File.OpenRead(path);
        return Convert.ToHexString(SHA256.HashData(file));
    }

    private sealed class Inline(Action<long> report) : IProgress<long>
    {
        public void Report(long value) => report(value);
    }

    private sealed class SftpSite : IDisposable
    {
        private readonly Process _server;

        public SftpSite(params string[] links) : this(true, links) { }

        public SftpSite(bool trusted, params string[] links)
        {
            Directory.CreateDirectory(Home);
            File.WriteAllText(KeyPath, Key.ExportRSAPrivateKeyPem());
            var start = new ProcessStartInfo("python") { CreateNoWindow = true, RedirectStandardOutput = true, RedirectStandardInput = true };
            foreach (var x in new[] { Path.Combine(AppContext.BaseDirectory, "Ftp", "sftp_server.py"), Home, KeyPath }.Concat(links)) start.ArgumentList.Add(x);
            _server = Process.Start(start)!;
            var port = new TaskCompletionSource<int>();
            _server.OutputDataReceived += (_, e) =>
            {
                if (e.Data?.StartsWith("AUTH ") == true) OfferedPasswords.Add(e.Data[5..]);
                if (e.Data?.StartsWith("PORT ") == true) port.SetResult(int.Parse(e.Data[5..]));
            };
            _server.BeginOutputReadLine();
            if (!port.Task.Wait(TimeSpan.FromSeconds(20))) throw new TimeoutException("The SFTP test server did not start.");
            Connection = new FtpConnectionSnapshot("127.0.0.1", port.Task.Result, FtpModes.Sftp, "tester", "secret", "sftp test");
            FtpTrustStore.Remove(TrustKey);
            if (!trusted) return;
            using var probe = FtpRemoteClients.Create(Connection);
            Assert.Throws<FtpLoginException>(() => probe.ConnectAsync(Connection, CancellationToken.None).GetAwaiter().GetResult());
            FtpTrustStore.Set(TrustKey, probe.UntrustedIdentity!.Fingerprint);
        }

        public string Home { get; } = Path.Combine(Path.GetTempPath(), "OwOSftpTests", Guid.NewGuid().ToString("N"));
        public RSA Key { get; } = RSA.Create(2048);
        public string KeyPath => Home + ".pem";
        public ConcurrentBag<string> OfferedPasswords { get; } = new();
        public FtpConnectionSnapshot Connection { get; }
        private string TrustKey => $"sftp://{Connection.Host}:{Connection.Port}";

        public void Dispose()
        {
            try { _server.Kill(); _server.WaitForExit(5000); } catch (InvalidOperationException) { }
            _server.Dispose();
            FtpTrustStore.Remove(TrustKey);
            File.Delete(KeyPath);
            try { Directory.Delete(Home, recursive: true); } catch (IOException) { }
        }
    }
}
