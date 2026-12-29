using OwOWinDeployer.App.Services.Infra;
using OwOWinDeployer.App.Services.Ftp;
using Xunit;

namespace OwOWinDeployer.App.Tests.Ftp;

[Collection("Language")]
public sealed class FtpResumeTests
{
    private const int Size = 3_000_000;
    private static readonly CancellationToken None = CancellationToken.None;

    [Theory]
    [InlineData(false, long.MaxValue)]
    [InlineData(true, long.MaxValue)]
    [InlineData(false, 1_000_000)]   // in segments
    public async Task ACanceledTransferContinuesWhereItStopped(bool upload, long segmentFrom)
    {
        using var site = new FtpTestSite();
        var (source, target, request) = Prepare(site, upload);
        using var executor = new FtpTransferExecutor(site.Connection, new FtpTransferSessionFactory(), largeFileThreshold: segmentFrom);

        await CancelHalfway(executor, request);
        Assert.False(File.Exists(target));
        var partial = Assert.Single(Directory.GetFiles(Path.GetDirectoryName(target)!));
        var kept = new FileInfo(partial).Length;
        Assert.InRange(kept, 1, Size - 1);

        var reports = new List<long>();
        await executor.ExecuteAsync(request, new Inline(reports.Add), None);

        Assert.Equal(await File.ReadAllBytesAsync(source), await File.ReadAllBytesAsync(target));
        Assert.Single(Directory.GetFiles(Path.GetDirectoryName(target)!));
        Assert.Equal(kept, reports.First(x => x > 0));   // it did not start at the beginning
        Assert.Equal(File.GetLastWriteTimeUtc(source), File.GetLastWriteTimeUtc(target), TimeSpan.FromSeconds(1));
    }

    [Theory]
    [InlineData(false)]
    [InlineData(true)]
    public async Task AChangedSourceStartsOverAndKeepsTheExistingFileUntilDone(bool upload)
    {
        using var site = new FtpTestSite();
        var (source, target, request) = Prepare(site, upload);
        request = request with { Conflict = FtpConflictPolicy.Overwrite };
        await File.WriteAllTextAsync(target, "old");
        using var executor = new FtpTransferExecutor(site.Connection, new FtpTransferSessionFactory(), largeFileThreshold: long.MaxValue);
        await CancelHalfway(executor, request);
        Assert.Equal("old", await File.ReadAllTextAsync(target));

        var changed = await File.ReadAllBytesAsync(source);
        Array.Reverse(changed);
        await File.WriteAllBytesAsync(source, changed);
        File.SetLastWriteTimeUtc(source, DateTime.UtcNow.AddMinutes(-5));
        await executor.ExecuteAsync(request, new Inline(_ => { }), None);

        Assert.Equal(changed, await File.ReadAllBytesAsync(target));
        Assert.Single(Directory.GetFiles(Path.GetDirectoryName(target)!));   // the outdated partial file is gone too
    }

    private static (string Source, string Target, FtpTransferRequest Request) Prepare(FtpTestSite site, bool upload)
    {
        var local = Directory.CreateDirectory(Path.Combine(site.Root, "local")).FullName;
        var content = new byte[Size];
        new Random(1).NextBytes(content);
        var source = Path.Combine(upload ? local : site.Home, "f.bin");
        var target = Path.Combine(upload ? site.Home : local, "f.bin");
        File.WriteAllBytes(source, content);
        File.SetLastWriteTimeUtc(source, new DateTime(2025, 3, 4, 5, 6, 7, DateTimeKind.Utc));
        var request = upload
            ? new FtpTransferRequest(FtpTransferDirection.Upload, source, "/f.bin", Size, Guid.NewGuid())
            : new FtpTransferRequest(FtpTransferDirection.Download, "/f.bin", target, Size, Guid.NewGuid());
        return (source, target, request);
    }

    private static async Task CancelHalfway(FtpTransferExecutor executor, FtpTransferRequest request)
    {
        using var cancel = new CancellationTokenSource();
        await Assert.ThrowsAnyAsync<OperationCanceledException>(() => executor.ExecuteAsync(request,
            new Inline(x => { if (x > Size / 3) { Thread.Sleep(100); cancel.Cancel(); } }), cancel.Token));
        // The server notices the dropped connection a moment later and only then lets go of the file.
        await Task.Delay(300);
    }

    private sealed class Inline(Action<long> report) : IProgress<long>
    {
        private readonly object _gate = new();
        public void Report(long value) { lock (_gate) report(value); }
    }
}

[Collection("Operation feedback")]
public sealed class FtpTransferFeedbackTests
{
    [Fact]
    public async Task SaysWhatCameOfATransferAndMarksAFailure()
    {
        using var site = new FtpTestSite();
        var local = Directory.CreateDirectory(Path.Combine(site.Root, "local")).FullName;
        File.WriteAllText(Path.Combine(local, "a.txt"), "a");
        var workspace = new OwOWinDeployer.App.ViewModels.Ftp.FtpClientViewModel();
        var bubbles = new List<BubbleItem>();
        Bubble.Shown = bubbles.Add;
        try
        {
            (workspace.Host, workspace.Port, workspace.UserName, workspace.Password) = ("127.0.0.1", site.Port, "tester", "secret");
            workspace.Mode = FtpModes.Plain;
            Assert.True(await workspace.ConnectAsync(), workspace.FormNote);
            var server = workspace.Sessions.Single();
            var files = OwOWinDeployer.App.ViewModels.Ftp.FtpDrag.FromFiles([Path.Combine(local, "a.txt")]);

            await workspace.DropAsync(files, server, "/");
            var done = Assert.Single(bubbles, b => b.Key == $"ftp.transfer.batch.{server.Id}");
            Assert.False(done.Failed);
            Assert.Equal(OwOWinDeployer.Core.I18n.Localizer.Format("ftp.transfer.batchDone", 1, server.Title), done.Text);
            Assert.Empty(workspace.Note);

            await workspace.DropAsync(files, server, "/missing/..\u0020");
            Assert.Contains(bubbles, b => b.Failed && b.Key.StartsWith("ftp.transfer.", StringComparison.Ordinal));
            Assert.Empty(workspace.Note);
        }
        finally { Bubble.Shown = null; workspace.Shutdown(); }
    }
}
