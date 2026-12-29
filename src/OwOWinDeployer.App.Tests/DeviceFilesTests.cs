using System.Diagnostics;
using System.Net;
using System.Runtime.InteropServices;
using System.Security.Cryptography;
using System.Text;
using Microsoft.Win32.SafeHandles;
using OwOWinDeployer.App.Services.Link;
using OwOWinDeployer.App.Services.Link.Files;
using Xunit;
using Xunit.Abstractions;

namespace OwOWinDeployer.App.Tests;

public sealed class DeviceFilesTests(ITestOutputHelper output) : IAsyncLifetime
{
    private sealed class SilentDiscovery : ILinkDiscovery
    {
        public Task RunAsync(LinkPeer self, Action<LinkPeer> seen, CancellationToken ct)
            => Task.Delay(Timeout.InfiniteTimeSpan, ct);
    }

    private const int MiB = 1024 * 1024;
    private readonly string _root = Path.Combine(Path.GetTempPath(), "owo-files-" + Guid.NewGuid().ToString("N"));
    private readonly CancellationTokenSource _deadline = new(TimeSpan.FromMinutes(3));
    private DeviceHub _a = null!, _b = null!;
    private DeviceFiles A => _a.FileTransfers!;
    private DeviceFiles B => _b.FileTransfers!;
    private string ReceivedA => Path.Combine(_root, "received-a");
    private string ReceivedB => Path.Combine(_root, "received-b");
    private bool _full;
    private Action? _beforeSpaceCheck;

    public async Task InitializeAsync()
    {
        _a = Start("a", ReceivedA);
        _b = Start("b", ReceivedB, path =>
        {
            Interlocked.Exchange(ref _beforeSpaceCheck, null)?.Invoke();
            return _full ? 0 : FilePaths.Free(path);
        });
        var code = _b.OpenPairing();
        Assert.Equal(PairResult.Done, await _a.PairAddressAsync(IPAddress.Loopback, _b.Port, code, _deadline.Token));
        await Until(() => _a.Devices.Single().Online && _b.Devices.Single().Online);
    }

    private DeviceHub Start(string state, string receiver, Func<string, long>? space = null)
    {
        var hub = new DeviceHub(Path.Combine(_root, state), state, new SilentDiscovery());
        hub.EnableFileTransfers(receiver, space);
        hub.Start(0, IPAddress.Loopback);
        return hub;
    }

    private async Task AllowAsync(string feature = DeviceFiles.Feature)
    {
        Assert.True(_a.Allow(_b.Fingerprint, feature, true));
        Assert.True(_b.Allow(_a.Fingerprint, feature, true));
        await Until(() => _a.Devices.Single().Active.Contains(feature) && _b.Devices.Single().Active.Contains(feature));
    }

    private async Task Until(Func<bool> done)
    {
        for (var i = 0; i < 14000; i++)
        {
            if (done()) return;
            await Task.Delay(10, _deadline.Token);
        }
        Assert.Fail("Condition did not become true");
    }

    private string Source(string name, string text)
    {
        var file = Path.Combine(_root, name);
        Directory.CreateDirectory(Path.GetDirectoryName(file)!);
        File.WriteAllText(file, text);
        return file;
    }

    private async Task WaitDone(int sent = 1, int received = 1)
    {
        await Until(() => A.Jobs.Count(j => !j.Incoming && j.State == TransferState.Done) == sent
            && B.Jobs.Count(j => j.Incoming && j.State == TransferState.Done) == received);
    }

    private static LinkPeer Dead(LinkPeer peer) => peer with { Port = 1 };

    [Fact]
    public async Task WhenThePeerCannotBeReached_ItConnectsBack_InEitherDirection()
    {
        await AllowAsync();
        _a.FileRoute = Dead;
        await A.EnqueueAsync(_b.Fingerprint, [Source("there.txt", "over")]);
        await WaitDone();
        Assert.Equal("over", File.ReadAllText(Path.Combine(ReceivedB, "there.txt")));

        _a.FileRoute = peer => peer;
        _b.FileRoute = Dead;
        await B.EnqueueAsync(_a.Fingerprint, [Source("back.txt", "back")]);
        await Until(() => A.Jobs.Any(j => j.Incoming && j.State == TransferState.Done));
        Assert.Equal("back", File.ReadAllText(Path.Combine(ReceivedA, "back.txt")));
    }

    [Fact]
    public async Task ClipboardFilesRequireBothSwitchesAndUseTheExistingReverseConnection()
    {
        await AllowAsync();
        await AllowAsync("clipboard");
        var file = Source("clipboard/hello.txt", "hello");
        var folder = Path.Combine(_root, "clipboard");
        Directory.CreateDirectory(Path.Combine(folder, "empty"));
        var separate = Source("extra.txt", "extra");

        _a.EnableClipboardFiles(true);
        await Until(() => _b.Devices.Single().RemoteAllowed.Contains(LinkFeatures.ClipboardFiles));
        Assert.DoesNotContain(LinkFeatures.ClipboardFiles, _a.Devices.Single().Active);
        await Assert.ThrowsAnyAsync<OperationCanceledException>(() => A.EnqueueAsync(_b.Fingerprint, [file], clipboard: true));
        await A.EnqueueAsync(_b.Fingerprint, [file]);
        await WaitDone();

        _b.EnableClipboardFiles(true);
        await Until(() => _a.Devices.Single().Active.Contains(LinkFeatures.ClipboardFiles)
            && _b.Devices.Single().Active.Contains(LinkFeatures.ClipboardFiles));
        var received = new TaskCompletionSource<FileJob>(TaskCreationOptions.RunContinuationsAsynchronously);
        B.ClipboardReceived += job => received.TrySetResult(job);
        _a.FileRoute = Dead;
        await A.EnqueueAsync(_b.Fingerprint, [folder, separate], clipboard: true);
        var job = await received.Task.WaitAsync(_deadline.Token);
        await WaitDone(sent: 2, received: 2);
        Assert.Equal("hello", File.ReadAllText(Path.Combine(job.Folder!, "clipboard", "hello.txt")));
        Assert.True(Directory.Exists(Path.Combine(job.Folder!, "clipboard", "empty")));
        Assert.Equal("extra", File.ReadAllText(Path.Combine(job.Folder!, "extra.txt")));
        Assert.Equal("hello", File.ReadAllText(Path.Combine(ReceivedB, "hello.txt")));

        _b.EnableClipboardFiles(false);
        await Until(() => !_a.Devices.Single().Active.Contains(LinkFeatures.ClipboardFiles));
        Assert.Contains(DeviceFiles.Feature, _a.Devices.Single().Active);
    }

    [Fact]
    public async Task ClipboardManifestCanBePulledInRangesAndSurvivesAReconnect()
    {
        await AllowAsync();
        await AllowAsync("clipboard");
        _a.EnableClipboardFiles(true);
        _b.EnableClipboardFiles(true);
        await Until(() => _a.Devices.Single().Active.Contains(LinkFeatures.ClipboardFiles)
            && _b.Devices.Single().Active.Contains(LinkFeatures.ClipboardFiles));

        var path = Source("clipboard/sub/file.txt", "abcdefghij");
        var folder = Path.Combine(_root, "clipboard");
        Directory.CreateDirectory(Path.Combine(folder, "empty"));
        var offered = new TaskCompletionSource<ClipboardManifest>(TaskCreationOptions.RunContinuationsAsynchronously);
        B.ClipboardOffered += (manifest, _) =>
        {
            offered.TrySetResult(manifest);
            return Task.CompletedTask;
        };
        Source(Path.Combine("long", new string('a', 130), new string('b', 130) + ".txt"), "long");
        Assert.False(await A.OfferClipboardAsync(_b.Fingerprint, [Path.Combine(_root, "long")]));
        Assert.False(offered.Task.IsCompleted);
        _a.FileRoute = Dead;
        Assert.True(await A.OfferClipboardAsync(_b.Fingerprint, [folder]));
        var manifest = await offered.Task.WaitAsync(_deadline.Token);
        Assert.Contains(new ClipboardFile("clipboard/empty", 0, true), manifest.Entries);
        Assert.Contains(new ClipboardFile("clipboard/sub", 0, true), manifest.Entries);
        var index = Array.IndexOf(manifest.Entries, new ClipboardFile("clipboard/sub/file.txt", 10, false));
        Assert.True(index >= 0);
        Assert.Empty(A.Jobs);
        Assert.Empty(B.Jobs);

        _a.FileRoute = peer => peer;
        _b.FileRoute = Dead;
        var bytes = new byte[10];
        using var paste = B.OpenClipboard(manifest);
        await paste.ReadAsync(index, 0, bytes.AsMemory(0, 3), _deadline.Token);
        Assert.Equal("abc", Encoding.ASCII.GetString(bytes, 0, 3));
        var port = _a.Port;
        _a.Stop();
        await Until(() => !_b.Devices.Single().Online);
        var resume = paste.ReadAsync(index, 3, bytes.AsMemory(3), _deadline.Token);
        Assert.False(resume.IsCompleted);
        _a.Start(port, IPAddress.Loopback);
        await resume;
        Assert.Equal("abcdefghij", Encoding.ASCII.GetString(bytes));

        async Task Reject(DeviceFiles.ClipboardReader reader, int item, FileResult expected)
        {
            var failure = await Assert.ThrowsAsync<FileTransferException>(
                () => reader.ReadAsync(item, 0, bytes, _deadline.Token));
            Assert.Equal(expected, failure.Result);
        }

        var originalTime = File.GetLastWriteTimeUtc(path);
        File.WriteAllText(path, "0123456789");
        File.SetLastWriteTimeUtc(path, originalTime);
        await Reject(paste, index, FileResult.Changed);
        File.Delete(path);
        await Reject(paste, index, FileResult.Changed);

        using var unknown = B.OpenClipboard(manifest with { Id = Guid.NewGuid() });
        await Reject(unknown, index, FileResult.Missing);
        await Reject(paste, manifest.Entries.Length, FileResult.Unsafe);

        _a.EnableClipboardFiles(false);
        await Until(() => !_b.Devices.Single().Active.Contains(LinkFeatures.ClipboardFiles));
        await Reject(paste, index, FileResult.Cancelled);
        _a.EnableClipboardFiles(true);
        await Until(() => _b.Devices.Single().Active.Contains(LinkFeatures.ClipboardFiles));
        await Reject(paste, index, FileResult.Cancelled);
    }

    [Fact]
    public async Task ClipboardPasteHistoryRecordsEachAttemptOnBothDevices()
    {
        await AllowAsync();
        await AllowAsync("clipboard");
        _a.EnableClipboardFiles(true);
        _b.EnableClipboardFiles(true);
        await Until(() => _a.Devices.Single().Active.Contains(LinkFeatures.ClipboardFiles)
            && _b.Devices.Single().Active.Contains(LinkFeatures.ClipboardFiles));

        var offers = new Queue<ClipboardManifest>();
        B.ClipboardOffered += (manifest, _) =>
        {
            offers.Enqueue(manifest);
            return Task.CompletedTask;
        };
        var source = Source("paste/file.txt", "abcdefghij");
        Source("paste/empty.txt", "");
        var folder = Path.GetDirectoryName(source)!;
        Assert.True(await A.OfferClipboardAsync(_b.Fingerprint, [folder]));
        var selection = offers.Dequeue();
        Assert.Empty(A.Jobs);
        Assert.Empty(B.Jobs);
        var file = Array.FindIndex(selection.Entries, entry => entry.Path == "paste/file.txt");
        var empty = Array.FindIndex(selection.Entries, entry => entry.Path == "paste/empty.txt");

        await PasteAsync(FileResult.Complete, TransferState.Done, FileResult.Ok, 10, async paste =>
        {
            // A read-ahead request transfers all bytes, but only the bytes read by the Shell count.
            await paste.ReadAsync(file, 0, new byte[10], _deadline.Token);
            paste.Delivered(file, 5, 5);
            paste.Delivered(file, 5, 5);
            paste.Delivered(file, 2, 5);
            paste.Delivered(file, 0, 3);
            await paste.ReadAsync(empty, 0, Memory<byte>.Empty, _deadline.Token);
            paste.Delivered(empty, 0, 0);
        });
        foreach (var outcome in new[] { FileResult.Cancelled, FileResult.Complete })
        {
            await PasteAsync(outcome, TransferState.Cancelled, FileResult.Ok, 3, async paste =>
            {
                await paste.ReadAsync(file, 0, new byte[10], _deadline.Token);
                paste.Delivered(file, 0, 3);
            });
        }
        File.AppendAllText(source, "changed");
        var failed = await PasteAsync(FileResult.Cancelled, TransferState.Failed, FileResult.Changed, 0, async paste =>
        {
            var error = await Assert.ThrowsAsync<FileTransferException>(
                () => paste.ReadAsync(file, 0, new byte[10], _deadline.Token));
            Assert.Equal(FileResult.Changed, error.Result);
        });

        var directory = Directory.CreateDirectory(Path.Combine(_root, "folders-only"));
        directory.CreateSubdirectory("empty-folder");
        Assert.True(await A.OfferClipboardAsync(_b.Fingerprint, [directory.FullName]));
        selection = offers.Dequeue();
        await PasteAsync(FileResult.Complete, TransferState.Done, FileResult.Ok, 0, _ => Task.CompletedTask);
        Assert.Equal(5, A.Jobs.Length);
        Assert.Equal(5, B.Jobs.Length);

        var originalState = A.Jobs.Single(job => job.Id == failed);
        A.Act(originalState, TransferState.Waiting);
        B.Act(B.Jobs.Single(job => job.Id == failed), TransferState.Waiting);
        Assert.Equal(originalState, A.Jobs.Single(job => job.Id == failed));
        Assert.Equal(TransferState.Failed, B.Jobs.Single(job => job.Id == failed).State);
        Assert.Empty(Directory.GetFiles(Path.Combine(_root, "a", "device-files"), "*.plan"));
        var stored = Path.Combine(_root, "b", "device-files", $"in-{failed:N}.job");
        var reopened = System.Text.Json.JsonSerializer.Deserialize<FileJob>(await File.ReadAllTextAsync(stored, _deadline.Token));
        Assert.Equal(B.Jobs.Single(job => job.Id == failed), reopened);

        async Task<Guid> PasteAsync(FileResult outcome, TransferState state, FileResult reason, long bytes,
            Func<DeviceFiles.ClipboardPaste, Task> read)
        {
            var known = B.Jobs.Select(job => job.Id).ToHashSet();
            var paste = B.OpenPaste(selection, _deadline.Token, shellAsync: true);
            await paste.StartAsync();
            var receiving = Assert.Single(B.Jobs, job => !known.Contains(job.Id));
            var sending = Assert.Single(A.Jobs, job => job.Id == receiving.Id);
            Assert.True(receiving.Incoming);
            Assert.False(sending.Incoming);
            Assert.Null(receiving.Folder);
            Assert.NotNull(sending.Folder);
            Assert.Equal(receiving.Name, sending.Name);
            Assert.Equal(receiving.FileCount, sending.FileCount);
            Assert.Equal(selection.Entries.Sum(entry => entry.Size), sending.Total);
            Assert.Equal(sending.Total, receiving.Total);
            Assert.Equal(TransferState.Running, sending.State);
            A.Act(sending, TransferState.Paused);
            Assert.Equal(TransferState.Running, A.Jobs.Single(job => job.Id == sending.Id).State);
            if (sending.Total != 0)
            {
                await _b.SendFilesAsync(_a.Fingerprint, async (stream, token) =>
                {
                    using var channel = new FileChannel(stream, token);
                    await channel.WriteAsync(new FileOffer(selection.Id, "", 0, 0, 0, Version: 2, Clipboard: true,
                        Paste: new(receiving.Id, sending.Total, FileResult.Complete)));
                    Assert.Equal(FileResult.Unsafe, (await channel.ReadAsync<FileReply>()).Result);
                }, _deadline.Token, clipboard: true);
                Assert.Equal(TransferState.Running, A.Jobs.Single(job => job.Id == sending.Id).State);
            }
            await read(paste);
            await paste.EndAsync(outcome);
            foreach (var job in new[] { A.Jobs.Single(job => job.Id == receiving.Id), B.Jobs.Single(job => job.Id == receiving.Id) })
            {
                Assert.Equal(state, job.State);
                Assert.Equal(reason, job.Reason);
                Assert.Equal(bytes, job.Bytes);
                Assert.NotNull(job.Finished);
            }
            return receiving.Id;
        }
    }

    [Fact]
    public async Task ClipboardPasteReusesOneReverseConnectionForThirtyTwoMiB()
    {
        await AllowAsync();
        await AllowAsync("clipboard");
        _a.EnableClipboardFiles(true);
        _b.EnableClipboardFiles(true);
        await Until(() => _a.Devices.Single().Active.Contains(LinkFeatures.ClipboardFiles)
            && _b.Devices.Single().Active.Contains(LinkFeatures.ClipboardFiles));

        var expected = new byte[32 * MiB];
        new Random(31).NextBytes(expected);
        var path = Path.Combine(_root, "large.bin");
        await File.WriteAllBytesAsync(path, expected, _deadline.Token);
        var offered = new TaskCompletionSource<ClipboardManifest>(TaskCreationOptions.RunContinuationsAsynchronously);
        B.ClipboardOffered += (manifest, _) =>
        {
            offered.TrySetResult(manifest);
            return Task.CompletedTask;
        };
        Assert.True(await A.OfferClipboardAsync(_b.Fingerprint, [path]));
        var manifest = await offered.Task.WaitAsync(_deadline.Token);

        // TCP connects but TLS never answers, so the first range has to wait for the direct dial timeout.
        using var silent = new System.Net.Sockets.TcpListener(IPAddress.Loopback, 0);
        silent.Start();
        var directDials = 0;
        var reverseDials = 0;
        _b.FileRoute = peer =>
        {
            Interlocked.Increment(ref directDials);
            return peer with { Port = ((IPEndPoint)silent.LocalEndpoint).Port };
        };
        _a.FileRoute = peer =>
        {
            Interlocked.Increment(ref reverseDials);
            return peer;
        };

        var buffer = new byte[DeviceFiles.ClipboardReadSize];
        using var paste = B.OpenClipboard(manifest);
        for (var offset = 0; offset < expected.Length; offset += buffer.Length)
        {
            await paste.ReadAsync(0, offset, buffer, _deadline.Token);
            Assert.True(expected.AsSpan(offset, buffer.Length).SequenceEqual(buffer));
            Assert.Equal(1, Volatile.Read(ref directDials));
            Assert.Equal(1, Volatile.Read(ref reverseDials));
        }

        var stalledRoute = _b.FileRoute;
        _b.FileRoute = peer => peer;
        await B.EnqueueAsync(_a.Fingerprint, [Source("ordinary.txt", "ordinary transfer")]);
        await Until(() => A.Jobs.Any(j => j.Incoming && j.State == TransferState.Done));
        Assert.Equal("ordinary transfer", File.ReadAllText(Path.Combine(ReceivedA, "ordinary.txt")));
        _b.FileRoute = stalledRoute;
        await paste.ReadAsync(0, 0, buffer, _deadline.Token);
        Assert.True(expected.AsSpan(0, buffer.Length).SequenceEqual(buffer));
        Assert.Equal(1, Volatile.Read(ref directDials));
        Assert.Equal(1, Volatile.Read(ref reverseDials));
    }

    [Fact]
    public async Task WhenNeitherWayConnects_TheJobSaysSo_AndKeepsWaiting()
    {
        await AllowAsync();
        _a.FileRoute = Dead;
        _b.FileRoute = Dead;          // the connection back fails too
        _a.CallbackTimeout = TimeSpan.FromSeconds(1);
        await A.EnqueueAsync(_b.Fingerprint, [Source("stuck.txt", "x")]);
        await Until(() => A.Jobs.Any(j => j.State == TransferState.Waiting && j.Reason == FileResult.Unreachable));
    }

    [Theory]
    [InlineData(0, 400_000_000, false)]
    [InlineData(900, 400_000_000, false)]             // the first moments: would say "359999 s left"
    [InlineData(50_000, 40_000_000_000, false)]
    [InlineData(20_000_000, 400_000_000, true)]
    public void RemainingTimeWaitsForAUsefulSpeed(double speed, long left, bool shown)
        => Assert.Equal(shown, ViewModels.Link.Files.FileTransferRow.RateText(speed, left).Length > 0);

    [Fact]
    public async Task BothPermissionsAreRequiredAndRevocationStopsTheBulkSocket()
    {
        Assert.DoesNotContain(DeviceFiles.Feature, _a.Devices.Single().Allowed);
        Assert.DoesNotContain(DeviceFiles.Feature, _b.Devices.Single().Allowed);
        _a.Allow(_b.Fingerprint, DeviceFiles.Feature, true);
        var path = Source("private.txt", "a");
        await Assert.ThrowsAsync<FileTransferException>(() => A.EnqueueAsync(_b.Fingerprint, [path]));
        Assert.Empty(B.Jobs);
        await AllowAsync();
        Assert.False(await _a.SendAsync(_b.Fingerprint, DeviceFiles.Feature, new byte[] { 1 }));

        var id = Guid.NewGuid();
        await Assert.ThrowsAnyAsync<OperationCanceledException>(() => Raw(async channel =>
        {
            Assert.Equal(0, await Offer(channel, id, "private.txt", 2));
            await channel.WriteAsync(new FileEntry("private.txt", 2, 0));
            Assert.Equal(0, await channel.ExpectAsync());
            await channel.WriteBytesAsync(new byte[] { 1 });
            _a.Allow(_b.Fingerprint, DeviceFiles.Feature, false);
            await Until(() => channel.Lifetime.IsCancellationRequested);
            await channel.WriteBytesAsync(new byte[] { 2 });
        }));
        await Until(() => B.Jobs.Single().State == TransferState.Waiting);
        Assert.False(File.Exists(Path.Combine(ReceivedB, "private.txt")));
        Assert.True(_b.Devices.Single().Online);
    }

    [Fact]
    public async Task ATrialPeerWithoutTheFilePermissionStillExchangesMessages()
    {
        var state = Path.Combine(_root, "legacy-receiver");
        using var legacy = LinkIdentity.Open(Path.Combine(_root, "legacy-sender"));
        using var identity = LinkIdentity.Open(state);
        LinkState.Save(Path.Combine(state, "devices.json"), identity.Fingerprint,
            [new(legacy.Fingerprint, "trial", LinkFeatures.All) { TypingConsent = true }]);
        using var receiver = Start("legacy-receiver", Path.Combine(_root, "legacy-files"));
        var peer = new LinkPeer(receiver.Fingerprint, "receiver", IPAddress.Loopback, receiver.Port);
        using var wire = await LinkWire.DialAsync(peer, legacy, _deadline.Token);
        await wire.WriteHelloAsync(new(LinkKind.Connect), _deadline.Token);
        await wire.ExpectAsync(LinkKind.Ready, _deadline.Token);
        await wire.WritePermissionsAsync(LinkFeatures.Bit("clipboard") | LinkFeatures.Bit("pets") | LinkFeatures.Bit("music"),
            _deadline.Token);
        await Until(() => receiver.Devices.Single().Active.Contains("music"));
        Assert.Null(DeviceFiles.AllowedPeer(receiver));
        var delivered = new TaskCompletionSource<byte[]>(TaskCreationOptions.RunContinuationsAsynchronously);
        receiver.Received += (_, feature, data) => { if (feature == "music") delivered.TrySetResult(data); };
        await wire.WriteDataAsync("music", new byte[] { 1, 2 }, _deadline.Token);
        Assert.Equal(new byte[] { 1, 2 }, await delivered.Task.WaitAsync(_deadline.Token));
        receiver.Dispose();
        await receiver.FileTransfers!.DrainAsync();
    }

    [Fact]
    public async Task SendsSmallEmptyAndManyFilesInBothDirectionsWithOneReceiptPerSelection()
    {
        await AllowAsync();
        var bundle = Path.Combine(_root, "资料");
        Directory.CreateDirectory(Path.Combine(bundle, "leer"));
        var deutsch = Source("资料/Größe.txt", "Hallo");
        Source("资料/空.txt", "");
        for (var i = 0; i < 96; i++) Source($"资料/更多/{i}.txt", i.ToString());

        var back = Source("zurück.txt", "zurück");
        Directory.CreateDirectory(Path.Combine(ReceivedB, "资料"));
        File.WriteAllText(Path.Combine(ReceivedB, "资料", "Größe.txt"), "already there");

        var notifications = 0;
        B.Received += _ => Interlocked.Increment(ref notifications);
        await Task.WhenAll(A.EnqueueAsync(_b.Fingerprint, [bundle]), B.EnqueueAsync(_a.Fingerprint, [back]));
        await WaitDone();
        await Until(() => A.Jobs.Any(j => j.Incoming && j.State == TransferState.Done)
            && B.Jobs.Any(j => !j.Incoming && j.State == TransferState.Done));
        Assert.Equal(1, notifications);
        Assert.Equal("already there", File.ReadAllText(Path.Combine(ReceivedB, "资料", "Größe.txt")));
        var landed = Path.Combine(ReceivedB, "资料 (2)", "Größe.txt");
        Assert.Equal(File.ReadAllText(deutsch), File.ReadAllText(landed));
        Assert.Contains("ZoneId=3", File.ReadAllText(landed + ":Zone.Identifier"));
        Assert.Empty(File.ReadAllBytes(Path.Combine(ReceivedB, "资料 (2)", "空.txt")));
        Assert.True(Directory.Exists(Path.Combine(ReceivedB, "资料 (2)", "leer")));
        Assert.Equal(96, Directory.GetFiles(Path.Combine(ReceivedB, "资料 (2)", "更多")).Length);
        Assert.Equal("zurück", File.ReadAllText(Path.Combine(ReceivedA, "zurück.txt")));
        Assert.Empty(Directory.GetFiles(ReceivedB, "*.part"));
    }

    [Fact]
    public async Task DotFilesAreNumberedAtBothEndsAndUnsupportedStreamsDoNotBlockReceipt()
    {
        await AllowAsync();
        B.WriteMark = (_, _) => throw new NotSupportedException();
        var first = Source("one/.env", "one");
        var second = Source("two/.env", "two");
        File.SetAttributes(first, File.GetAttributes(first) | FileAttributes.Hidden);
        Directory.CreateDirectory(ReceivedB);
        File.WriteAllText(Path.Combine(ReceivedB, ".env"), "original");
        await A.EnqueueAsync(_b.Fingerprint, [first, second]);
        await WaitDone();
        Assert.Equal(".env (2)", FilePaths.Numbered(".env", 2));
        Assert.Equal("original", File.ReadAllText(Path.Combine(ReceivedB, ".env")));
        Assert.Equal(new[] { "one", "two" }, Directory.GetFiles(ReceivedB, ".env (*)").Select(File.ReadAllText).Order().ToArray());
        Assert.True(B.Jobs.Single().Unmarked);
        Assert.Equal(1, A.Jobs.Single().HiddenFiles);
    }

    [Fact]
    public void FtpSendUsesTheSelectedRowsOnlyWhenTheClickedRowIsSelected()
    {
        var first = new OwOWinDeployer.App.ViewModels.Ftp.FtpRowVm(new FileInfo(Source("first.txt", "a")));
        var second = new OwOWinDeployer.App.ViewModels.Ftp.FtpRowVm(new FileInfo(Source("second.txt", "b")));
        var outside = new OwOWinDeployer.App.ViewModels.Ftp.FtpRowVm(new FileInfo(Source("outside.txt", "c")));
        Assert.Equal(new[] { first.Path, second.Path },
            OwOWinDeployer.App.Views.Ftp.FtpPaneView.DeviceSendPaths(second, [first, second]));
        Assert.Equal(new[] { outside.Path }, OwOWinDeployer.App.Views.Ftp.FtpPaneView.DeviceSendPaths(outside, [first, second]));
    }

    [Fact]
    public async Task MidFileDiskFailureReachesBothSidesAndRetryKeepsEarlierReceipts()
    {
        await AllowAsync();
        var first = Source("first-verified.txt", "original");
        var second = Source("later.bin", new string('x', 6 * MiB));
        var writes = 0;
        B.WritePart = (file, bytes, token) => Interlocked.Increment(ref writes) <= 2
            ? file.WriteAsync(bytes, token) : throw new IOException("Injected full disk", unchecked((int)0x80070070));
        await A.EnqueueAsync(_b.Fingerprint, [second, first]);
        await Until(() => A.Jobs.Single().State == TransferState.Failed && B.Jobs.Single().State == TransferState.Failed);
        Assert.Equal(FileResult.Full, A.Jobs.Single().Reason);
        Assert.Equal(FileResult.Full, B.Jobs.Single().Reason);
        File.WriteAllText(first, "changed after receipt");
        B.WritePart = null;
        B.Act(B.Jobs.Single(), TransferState.Waiting);
        await WaitDone();
        Assert.Equal(1, A.Jobs.Single().ChangedFiles);
        Assert.Equal(FileResult.Ok, A.Jobs.Single().Reason);
        Assert.Equal("original", File.ReadAllText(Path.Combine(ReceivedB, "first-verified.txt")));
        Assert.False(File.Exists(Path.Combine(ReceivedB, "first-verified (2).txt")));
    }

    [Fact]
    public async Task DamagedFolderSettingDoesNotHideFinishedJobs()
    {
        await AllowAsync();
        await A.EnqueueAsync(_b.Fingerprint, [Source("retained.txt", "keep")]);
        await WaitDone();
        File.WriteAllText(Path.Combine(_root, "b", "device-files", "folder.json"), "{invalid");
        await RestartAsync(receiver: true);
        Assert.Equal("retained.txt", B.Jobs.Single().Name);
        Assert.Equal(ReceivedB, B.Folder);
    }

    [Fact]
    public async Task BidiControlsAreRemovedBeforePublishing()
    {
        await AllowAsync();
        var file = Source("Report\u202e\u2066\u200f\u061c.txt", "text");
        await A.EnqueueAsync(_b.Fingerprint, [file]);
        await WaitDone();
        Assert.Equal("Report.txt", B.Jobs.Single().Name);
        Assert.Equal("text", File.ReadAllText(Path.Combine(ReceivedB, "Report.txt")));
        Assert.Throws<FileTransferException>(() => FilePaths.Target(ReceivedB, string.Concat(Enumerable.Repeat("a/", 65)) + "file"));
    }

    [Fact]
    public async Task ARemotePauseDoesNotBlockTheNextJob()
    {
        await AllowAsync();
        using var release = new ManualResetEventSlim();
        var checking = new TaskCompletionSource(TaskCreationOptions.RunContinuationsAsynchronously);
        _beforeSpaceCheck = () =>
        {
            checking.SetResult();
            release.Wait(TimeSpan.FromSeconds(15), _deadline.Token);
        };
        await A.EnqueueAsync(_b.Fingerprint, [Source("paused.txt", "paused")]);
        try
        {
            await checking.Task.WaitAsync(_deadline.Token);
            B.Act(B.Jobs.Single(), TransferState.Paused);
            await A.EnqueueAsync(_b.Fingerprint, [Source("next.txt", "next")]);
        }
        finally { release.Set(); }
        await Until(() => A.Jobs.Any(j => j.Name == "next.txt" && j.State == TransferState.Done));
        Assert.Equal(TransferState.Paused, B.Jobs.Single(j => j.Name == "paused.txt").State);
    }

    [Fact]
    public async Task UnpairCancelsBothQueuesAndRemovesTheOwnedPartial()
    {
        await AllowAsync();
        await WritePartial(Guid.NewGuid(), 0, 33 * MiB);
        Assert.NotEmpty(Directory.GetFiles(ReceivedB, "*.part"));
        Assert.True(_a.Unpair(_b.Fingerprint));
        await Until(() => B.Jobs.Single().State == TransferState.Cancelled && Directory.GetFiles(ReceivedB, "*.part").Length == 0);
    }

    [Fact]
    public async Task ABlockedJournalShowsWriteErrorAndLetsAnotherJobRun()
    {
        await AllowAsync();
        using var release = new ManualResetEventSlim();
        var checking = new TaskCompletionSource(TaskCreationOptions.RunContinuationsAsynchronously);
        _beforeSpaceCheck = () =>
        {
            checking.SetResult();
            release.Wait(TimeSpan.FromSeconds(15), _deadline.Token);
        };
        await A.EnqueueAsync(_b.Fingerprint, [Source("gate.txt", "gate")]);
        FileStream? blocked = null;
        try
        {
            await checking.Task.WaitAsync(_deadline.Token);
            await A.EnqueueAsync(_b.Fingerprint, [Source("blocked.txt", "blocked")]);
            var job = A.Jobs.Single(j => j.Name == "blocked.txt");
            blocked = File.Open(Path.Combine(_root, "a", "device-files", $"out-{job.Id:N}.job.tmp"),
                FileMode.OpenOrCreate, FileAccess.ReadWrite, FileShare.None);
            await A.EnqueueAsync(_b.Fingerprint, [Source("unblocked.txt", "unblocked")]);
            release.Set();
            await Until(() => A.Jobs.Any(j => j.Name == "unblocked.txt" && j.State == TransferState.Done));
            Assert.Equal(FileResult.Write, A.Jobs.Single(j => j.Name == "blocked.txt").Reason);
        }
        finally { release.Set(); blocked?.Dispose(); }
        await WaitDone(3, 3);
    }

    [Fact]
    public async Task AHashingPeerKeepsItsWaitingPeerAlive()
    {
        var listener = new System.Net.Sockets.TcpListener(IPAddress.Loopback, 0);
        listener.Start();
        try
        {
            using var client = new System.Net.Sockets.TcpClient();
            await client.ConnectAsync(IPAddress.Loopback, ((IPEndPoint)listener.LocalEndpoint).Port, _deadline.Token);
            using var server = await listener.AcceptTcpClientAsync(_deadline.Token);
            using var waiting = new FileChannel(client.GetStream(), _deadline.Token);
            using var hashing = new FileChannel(server.GetStream(), _deadline.Token);
            var release = new TaskCompletionSource(TaskCreationOptions.RunContinuationsAsynchronously);
            var sync = hashing.SyncHashAsync(token => release.Task.WaitAsync(token));
            await waiting.WriteAsync(new FileReply(FileResult.Ok));
            Assert.Equal(FileResult.KeepAlive, (await waiting.ReadAsync<FileReply>()).Result);
            release.SetResult();
            await waiting.ExpectAsync();
            await sync;
        }
        finally { listener.Stop(); }
    }

    [Fact]
    public async Task QueuesTransfersAndKeepsHistoryAcrossRestart()
    {
        await AllowAsync();
        B.SetFolder(Path.Combine(ReceivedB, "changed"));
        await A.EnqueueAsync(_b.Fingerprint, [Source("first.txt", "1")]);
        await A.EnqueueAsync(_b.Fingerprint, [Source("second.txt", "2")]);
        await WaitDone(2, 2);
        B.Remove(B.Jobs.First(j => j.Name == "first.txt"));
        await RestartAsync(receiver: true);
        Assert.Single(B.Jobs, j => j.State == TransferState.Done);
        Assert.Equal(Path.Combine(ReceivedB, "changed"), B.Folder);
        Assert.Equal("1", File.ReadAllText(Path.Combine(B.Folder, "first.txt")));
        Assert.Equal("2", File.ReadAllText(Path.Combine(B.Folder, "second.txt")));
    }

    [Fact]
    public async Task FullDiskFailsBeforeWritingAndRetryWorksAfterFreeingSpace()
    {
        await AllowAsync();
        _full = true;
        await A.EnqueueAsync(_b.Fingerprint, [Source("space.txt", "space")]);
        await Until(() => A.Jobs.Single().State == TransferState.Failed);
        Assert.Equal(FileResult.Full, A.Jobs.Single().Reason);
        Assert.Empty(Directory.EnumerateFiles(ReceivedB));
        _full = false;
        await Until(() => B.Jobs.Single().State == TransferState.Failed);
        B.Act(B.Jobs.Single(), TransferState.Waiting);
        await WaitDone();
        Assert.Equal("space", File.ReadAllText(Path.Combine(ReceivedB, "space.txt")));
    }

    [Fact]
    public async Task WrongHashNeverPublishesAndNextAttemptStartsAtZero()
    {
        await AllowAsync();
        var id = Guid.NewGuid();
        byte[] content = [1, 2, 3];
        await Raw(async channel =>
        {
            Assert.Equal(0, await Offer(channel, id, "hash.bin", content.Length));
            await channel.WriteAsync(new FileEntry("hash.bin", content.Length, 0));
            Assert.Equal(0, await channel.ExpectAsync());
            await channel.WriteBytesAsync(content);
            await channel.WriteBytesAsync(new byte[32]);
            Assert.Equal(FileResult.Hash, (await channel.ReadAsync<FileReply>()).Result);
        });
        Assert.False(File.Exists(Path.Combine(ReceivedB, "hash.bin")));
        await Until(() => B.Jobs.Single().State == TransferState.Failed);
        await Raw(async channel =>
        {
            Assert.Equal(0, await Offer(channel, id, "hash.bin", content.Length));
            await channel.WriteAsync(new FileEntry("hash.bin", content.Length, 0));
            Assert.Equal(0, await channel.ExpectAsync());
            await channel.WriteBytesAsync(content);
            await channel.WriteBytesAsync(SHA256.HashData(content));
            await channel.ExpectAsync();
            await channel.ExpectAsync();
        });
        Assert.Equal(content, File.ReadAllBytes(Path.Combine(ReceivedB, "hash.bin")));
    }

    [Theory]
    [InlineData("../outside.txt")]
    [InlineData("D:/absolute.txt")]
    [InlineData("/absolute.txt")]
    [InlineData("a\\nested.txt")]
    [InlineData("normal.txt:stream")]
    [InlineData("sub/CON.txt")]
    [InlineData("sub/nul")]
    [InlineData("LPT¹.txt")]
    [InlineData("sub/a.")]
    [InlineData("sub/a ")]
    [InlineData("sub/control\u0001.txt")]
    [InlineData("sub//a")]
    public async Task DropsHostilePeerPathsWithoutBreakingTheMainConnection(string name)
    {
        await AllowAsync();
        await Raw(async channel =>
        {
            Assert.Equal(0, await Offer(channel, Guid.NewGuid(), "offer", 1));
            await channel.WriteAsync(new FileEntry(name, 1, 0));
            Assert.Equal(FileResult.Unsafe, (await channel.ReadAsync<FileReply>()).Result);
        });
        Assert.Empty(Directory.EnumerateFileSystemEntries(ReceivedB));
        Assert.True(_a.Devices.Single().Online);
    }

    [Fact]
    public async Task RejectsInvalidOfferSizesCountsAndWindowsPathLimits()
    {
        await AllowAsync();
        foreach (var offer in new[]
        {
            new FileOffer(Guid.NewGuid(), "files", FilePaths.EntryLimit + 1, 1, 0),
            new FileOffer(Guid.NewGuid(), "files", 1, -1, 0),
            new FileOffer(Guid.NewGuid(), "files", 1, 1, 0, Version: 2),
        })
        {
            await Raw(async channel =>
            {
                await channel.WriteAsync(offer);
                Assert.Equal(FileResult.Unsafe, (await channel.ReadAsync<FileReply>()).Result);
            });
            await Task.Delay(60, _deadline.Token);
        }
        Assert.Empty(B.Jobs);
        Assert.Throws<FileTransferException>(() => FilePaths.Target(ReceivedB, new string('x', 256)));
        var tooLong = string.Join('/', Enumerable.Repeat(new string('x', 255), 129));
        Assert.Throws<FileTransferException>(() => FilePaths.Target(ReceivedB, tooLong));
    }

    [Fact]
    public async Task SkipsSourceLinksAndUnreadableFilesAndRejectsReceiveLinks()
    {
        await AllowAsync();
        var source = Path.Combine(_root, "tree");
        Source("tree/ok.txt", "ok");
        var unreadable = Source("tree/unreadable.txt", "locked");
        var external = Path.Combine(_root, "external");
        Directory.CreateDirectory(external);
        Junction(Path.Combine(source, "link"), external);
        Directory.CreateDirectory(ReceivedB);
        Junction(Path.Combine(ReceivedB, "escape"), external);

        using (File.Open(unreadable, FileMode.Open, FileAccess.ReadWrite, FileShare.None))
        {
            await A.EnqueueAsync(_b.Fingerprint, [source]);
            await WaitDone();
        }
        Assert.Equal(2, A.Jobs.Single().Skipped);
        Assert.Equal("ok", File.ReadAllText(Path.Combine(ReceivedB, "tree", "ok.txt")));
        Assert.False(Directory.Exists(Path.Combine(ReceivedB, "tree", "link")));
        Assert.False(File.Exists(Path.Combine(ReceivedB, "tree", "unreadable.txt")));

        await Raw(async channel =>
        {
            await Offer(channel, Guid.NewGuid(), "offer", 1);
            await channel.WriteAsync(new FileEntry("escape/outside.txt", 1, 0));
            Assert.Equal(FileResult.Unsafe, (await channel.ReadAsync<FileReply>()).Result);
        });
        Assert.Empty(Directory.EnumerateFileSystemEntries(external));
        // A recursive delete stops at a link, so the clean-up needs them gone first.
        Directory.Delete(Path.Combine(source, "link"));
        Directory.Delete(Path.Combine(ReceivedB, "escape"));
    }

    [Fact]
    public async Task OutgoingQueueRestartsAutomaticallyAndUsesTheCurrentSource()
    {
        await AllowAsync();
        using var release = new ManualResetEventSlim();
        var checking = new TaskCompletionSource(TaskCreationOptions.RunContinuationsAsynchronously);
        _beforeSpaceCheck = () =>
        {
            checking.SetResult();
            release.Wait(TimeSpan.FromSeconds(15), _deadline.Token);
        };
        var path = Source("change.txt", "old");
        await A.EnqueueAsync(_b.Fingerprint, [path]);
        try
        {
            await checking.Task.WaitAsync(_deadline.Token);
            _a.Dispose();
            await A.DrainAsync();
            File.WriteAllText(path, "new contents");
        }
        finally { release.Set(); }
        await B.WaitForReceiverAsync();
        await RestartAsync(receiver: false);
        await WaitDone();
        Assert.Equal("new contents", File.ReadAllText(Path.Combine(ReceivedB, "change.txt")));
    }

    [Fact]
    public async Task CancellingFromTheSenderAlsoCancelsTheReceipt()
    {
        await AllowAsync();
        using var release = new ManualResetEventSlim();
        var checking = new TaskCompletionSource(TaskCreationOptions.RunContinuationsAsynchronously);
        _beforeSpaceCheck = () =>
        {
            checking.SetResult();
            release.Wait(TimeSpan.FromSeconds(15), _deadline.Token);
        };
        await A.EnqueueAsync(_b.Fingerprint, [Source("cancel.txt", "no receipt")]);
        try
        {
            await checking.Task.WaitAsync(_deadline.Token);
            A.Act(A.Jobs.Single(), TransferState.Cancelled);
        }
        finally { release.Set(); }
        await Until(() => B.Jobs.Single().State == TransferState.Cancelled && !A.Jobs.Single().CancelPending);
        Assert.Empty(Directory.GetFiles(ReceivedB));
    }

    [Fact]
    public async Task HistoryKeepsOnlyFiftyFinishedTransfers()
    {
        await AllowAsync();
        var plain = Source("history.txt", "");
        for (var i = 1; i <= 50; i++)
        {
            await A.EnqueueAsync(_b.Fingerprint, [plain]);
            await WaitDone(i, i);
        }
        await A.EnqueueAsync(_b.Fingerprint, [Source("latest.txt", "")]);
        await Until(() => B.Jobs.Any(j => j.Name == "latest.txt" && j.State == TransferState.Done));
        Assert.Equal(50, B.Jobs.Length);
        // The record of the oldest one goes right after the newest is done.
        await Until(() => Directory.GetFiles(Path.Combine(_root, "b", "device-files"), "*.job").Length == 50);
    }

    [Fact]
    public async Task ResumesAtTwoDurableOffsetsAfterBothHubsRestart()
    {
        await AllowAsync();
        var id = Guid.NewGuid();
        await WritePartial(id, 0, 33 * MiB);
        await RestartAsync(receiver: true);
        await WritePartial(id, 32 * MiB, 65 * MiB);
        await RestartAsync(receiver: false);
        await Raw(async channel =>
        {
            Assert.Equal(0, await Offer(channel, id, "partial.bin", 70 * MiB));
            await channel.WriteAsync(new FileEntry("partial.bin", 70 * MiB, 1));
            Assert.Equal(64 * MiB, await channel.ExpectAsync());
            await Zeroes(channel, 6 * MiB);
            await channel.WriteBytesAsync(HashZeroes(70 * MiB));
            await channel.ExpectAsync();
            await channel.ExpectAsync();
        });
        Assert.Equal(70 * MiB, new FileInfo(Path.Combine(ReceivedB, "partial.bin")).Length);
    }

    [Fact]
    public async Task ChangedSourceSnapshotRestartsThePartialFile()
    {
        await AllowAsync();
        var id = Guid.NewGuid();
        await WritePartial(id, 0, 33 * MiB);
        Assert.NotEmpty(Directory.EnumerateFiles(ReceivedB, "*.part"));
        await Raw(async channel =>
        {
            Assert.Equal(0, await Offer(channel, id, "partial.bin", 1));
            await channel.WriteAsync(new FileEntry("partial.bin", 1, 2));
            Assert.Equal(0, await channel.ExpectAsync());
            byte[] updated = [42];
            await channel.WriteBytesAsync(updated);
            await channel.WriteBytesAsync(SHA256.HashData(updated));
            await channel.ExpectAsync();
            await channel.ExpectAsync();
        });
        Assert.Equal(new byte[] { 42 }, File.ReadAllBytes(Path.Combine(ReceivedB, "partial.bin")));
        Assert.Empty(Directory.EnumerateFiles(ReceivedB, "*.part"));
    }

    [Fact]
    public async Task PauseAndCancelControlAnIncompleteReceipt()
    {
        await AllowAsync();
        var id = Guid.NewGuid();
        await WritePartial(id, 0, 33 * MiB);
        B.Act(B.Jobs.Single(), TransferState.Paused);
        await Raw(async channel =>
        {
            await channel.WriteAsync(new FileOffer(id, "partial.bin", 1, 70 * MiB, 0));
            Assert.Equal(FileResult.Paused, (await channel.ReadAsync<FileReply>()).Result);
        });
        B.Act(B.Jobs.Single(), TransferState.Waiting);
        await Raw(async channel =>
        {
            await channel.WriteAsync(new FileOffer(id, "", 0, 0, 0, Cancel: true));
            await channel.ExpectAsync();
        });
        Assert.Equal(TransferState.Cancelled, B.Jobs.Single().State);
        Assert.Empty(Directory.EnumerateFileSystemEntries(ReceivedB));
    }

    [Fact]
    public async Task StreamsTwoHundredMegabytesWhileBeatsClipboardAndPetsKeepMoving()
    {
        await AllowAsync();
        foreach (var feature in new[] { "music", "clipboard", "pets" }) await AllowAsync(feature);

        var path = Path.Combine(_root, "large.bin");
        using (var file = File.Create(path))
        {
            var random = new byte[MiB];
            for (var i = 0; i < 200; i++) { RandomNumberGenerator.Fill(random); file.Write(random); }
        }
        var receives = System.Threading.Channels.Channel.CreateUnbounded<(string Feature, TimeSpan Time)>();
        _b.Received += (_, feature, data) =>
            receives.Writer.TryWrite((feature, Stopwatch.GetElapsedTime(BitConverter.ToInt64(data))));
        var timer = Stopwatch.StartNew();
        await A.EnqueueAsync(_b.Fingerprint, [path]);
        await Until(() => A.Jobs.Any(j => j.State == TransferState.Running));
        var beats = new List<TimeSpan>();
        while (A.Jobs.All(j => j.State != TransferState.Done))
        {
            foreach (var feature in new[] { "music", "clipboard", "pets" })
            {
                Assert.True(await _a.SendAsync(_b.Fingerprint, feature, BitConverter.GetBytes(Stopwatch.GetTimestamp())));
                var received = await receives.Reader.ReadAsync(_deadline.Token);
                Assert.Equal(feature, received.Feature);
                if (feature == "music") beats.Add(received.Time);
            }
            await Task.Delay(10, _deadline.Token);
        }
        var rate = 200 * MiB / timer.Elapsed.TotalSeconds / 1_000_000;
        Assert.NotEmpty(beats);
        output.WriteLine($"Loopback: {rate:0.0} MB/s, {beats.Count} beats, max {beats.Max().TotalMilliseconds:0.0} ms");
        Assert.All(beats, delay => Assert.True(delay < TimeSpan.FromMilliseconds(50), $"Beat took {delay.TotalMilliseconds} ms"));
        using var origin = File.OpenRead(path);
        using var receipt = File.OpenRead(Path.Combine(ReceivedB, "large.bin"));
        Assert.Equal(await SHA256.HashDataAsync(origin), await SHA256.HashDataAsync(receipt));
    }

    private async Task Raw(Func<FileChannel, Task> send)
    {
        try
        {
            await _a.SendFilesAsync(_b.Fingerprint, async (stream, token) =>
            {
                using var channel = new FileChannel(stream, token);
                await send(channel);
            }, _deadline.Token);
        }
        finally { await B.WaitForReceiverAsync(); }
    }

    private static void Junction(string path, string target)
    {
        Directory.CreateDirectory(path);
        using var directory = CreateFile(path, 0x40000000, 0, IntPtr.Zero, 3, 0x02200000, IntPtr.Zero);
        Assert.False(directory.IsInvalid);
        var substitute = Encoding.Unicode.GetBytes(@"\??\" + target);
        var display = Encoding.Unicode.GetBytes(target);
        using var data = new MemoryStream();
        using var writer = new BinaryWriter(data);
        writer.Write(0xA0000003u);
        writer.Write((ushort)(substitute.Length + display.Length + 12));
        writer.Write((ushort)0);
        writer.Write((ushort)0);
        writer.Write((ushort)substitute.Length);
        writer.Write((ushort)(substitute.Length + 2));
        writer.Write((ushort)display.Length);
        writer.Write(substitute);
        writer.Write((ushort)0);
        writer.Write(display);
        writer.Write((ushort)0);
        var buffer = data.ToArray();
        Assert.True(DeviceIoControl(directory, 0x900A4, buffer, buffer.Length, IntPtr.Zero, 0, out _, IntPtr.Zero),
            $"Could not create temporary junction ({Marshal.GetLastWin32Error()})");
    }

    [DllImport("kernel32.dll", EntryPoint = "CreateFileW", CharSet = CharSet.Unicode, SetLastError = true)]
    private static extern SafeFileHandle CreateFile(string path, uint access, uint share, IntPtr security, uint disposition,
        uint flags, IntPtr template);

    [DllImport("kernel32.dll", SetLastError = true)]
    private static extern bool DeviceIoControl(SafeFileHandle file, uint control, byte[] input, int inputLength,
        IntPtr output, int outputLength, out int actualLength, IntPtr overlapped);

    private static async Task<long> Offer(FileChannel channel, Guid id, string name, long size)
    {
        await channel.WriteAsync(new FileOffer(id, name, 1, size, 0));
        var index = await channel.ExpectAsync();
        await channel.WriteAsync(new FileCursor((int)index));
        return await channel.ExpectAsync();
    }

    private async Task WritePartial(Guid id, int offset, int until)
    {
        await Raw(async channel =>
        {
            Assert.Equal(0, await Offer(channel, id, "partial.bin", 70 * MiB));
            await channel.WriteAsync(new FileEntry("partial.bin", 70 * MiB, 1));
            Assert.Equal(offset, await channel.ExpectAsync());
            await Zeroes(channel, until - offset);
            await Until(() => B.Jobs.Single().Safe >= (until / (32 * MiB)) * (32 * MiB));
        });
        await Until(() => B.Jobs.Single().State == TransferState.Waiting);
    }

    private static async Task Zeroes(FileChannel channel, int size)
    {
        var zero = new byte[FileChannel.BufferSize];
        for (var i = 0; i < size; i += zero.Length)
            await channel.WriteBytesAsync(zero.AsMemory(0, Math.Min(size - i, zero.Length)));
    }

    private static byte[] HashZeroes(int size)
    {
        using var hash = IncrementalHash.CreateHash(HashAlgorithmName.SHA256);
        var zero = new byte[MiB];
        for (var i = 0; i < size; i += zero.Length) hash.AppendData(zero, 0, Math.Min(size - i, zero.Length));
        return hash.GetHashAndReset();
    }

    private async Task RestartAsync(bool receiver)
    {
        var hub = receiver ? _b : _a;
        hub.Dispose();
        await hub.FileTransfers!.DrainAsync();
        if (receiver) _b = Start("b", ReceivedB);
        else _a = Start("a", ReceivedA);
        _a.RememberTrustedAddress(_b.Fingerprint, IPAddress.Loopback, _b.Port);
        await Until(() => DeviceFiles.AllowedPeer(_a) != null && DeviceFiles.AllowedPeer(_b) != null);
    }

    public async Task DisposeAsync()
    {
        _a?.Dispose();
        _b?.Dispose();
        if (_a?.FileTransfers is { } a) await a.DrainAsync();
        if (_b?.FileTransfers is { } b) await b.DrainAsync();
        _deadline.Dispose();
        if (Directory.Exists(_root)) Directory.Delete(_root, recursive: true);
    }
}
