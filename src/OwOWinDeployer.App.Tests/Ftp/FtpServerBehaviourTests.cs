using OwOWinDeployer.App.Services.Ftp;
using Xunit;

namespace OwOWinDeployer.App.Tests.Ftp;

public sealed class FtpServerBehaviourTests
{
    private static readonly CancellationToken None = CancellationToken.None;

    [Theory]
    [InlineData("MLSD")]
    [InlineData("LIST")]
    [InlineData("NLST")]
    public void AnAliasHidesTheFileOrFolderOfTheSameName(string command)
    {
        foreach (var asFolder in new[] { false, true })
        {
            using var site = new FtpTestSite();
            if (asFolder) Directory.CreateDirectory(Path.Combine(site.Home, "EXTRA"));
            else File.WriteAllText(Path.Combine(site.Home, "EXTRA"), "shadowed");
            using var ftp = RawFtp.Login(site);

            var (listing, _) = ftp.Receive(command);

            var line = Assert.Single(listing.Split("\r\n", StringSplitOptions.RemoveEmptyEntries));
            Assert.EndsWith("extra", line, StringComparison.Ordinal);
        }
    }

    [Fact]
    public async Task AFailedFolderMoveSaysWhy()
    {
        using var site = new FtpTestSite();
        Directory.CreateDirectory(Path.Combine(site.Home, "a"));
        Directory.CreateDirectory(Path.Combine(site.Home, "b"));
        var open = Path.Combine(site.Home, "a", "open.txt");
        File.WriteAllText(open, "x");
        using var client = await site.ConnectAsync();

        var exists = await Assert.ThrowsAsync<IOException>(() => client.RenameAsync("/a", "/b", None));
        Assert.Contains("already exists", exists.Message);

        using (new FileStream(open, FileMode.Open, FileAccess.Read, FileShare.Read))
        {
            var busy = await Assert.ThrowsAsync<IOException>(() => client.RenameAsync("/a", "/c", None));
            Assert.Contains("in use", busy.Message);
        }
        await client.RenameAsync("/a", "/c", None);
    }

    [Fact]
    public void MoveFailuresAreToldApart()
    {
        static string Why(Exception error, string target = @"C:\nowhere\b") => FtpSession.RenameFailure(error, @"C:\nowhere\a", target);
        Assert.Contains("different drive", Why(new IOException("x"), @"D:\b"));
        Assert.Contains("in use", Why(new IOException("x", unchecked((int)0x80070020))));
        Assert.Contains("Access denied", Why(new UnauthorizedAccessException()));
        Assert.Equal("Rename failed.", Why(new IOException("x")));
    }

    [Fact]
    public void RestartOffsetsAreAppliedAndForgotten()
    {
        using var site = new FtpTestSite();
        var file = Path.Combine(site.Home, "f.bin");
        File.WriteAllText(file, "0123456789");
        using var ftp = RawFtp.Login(site);

        // STOR after REST writes from the offset and cuts off what was there before.
        Assert.StartsWith("350", ftp.Send("REST 4"));
        Assert.StartsWith("226", ftp.Store("STOR f.bin", "AB"u8.ToArray()));
        Assert.Equal("0123AB", File.ReadAllText(file));

        // Beyond the end of the file is refused, not written or sent from somewhere else.
        ftp.Send("REST 100");
        Assert.StartsWith("554", ftp.Store("STOR f.bin", "Z"u8.ToArray()));
        ftp.Send("REST 100");
        Assert.StartsWith("554", ftp.Receive("RETR f.bin").Reply);
        Assert.Equal("0123AB", File.ReadAllText(file));

        // Any command other than the ones that set up the data connection drops the offset.
        ftp.Send("REST 4");
        ftp.Send("NOOP");
        Assert.Equal("0123AB", ftp.Receive("RETR f.bin").Data);
        ftp.Send("REST 4");
        Assert.Equal("AB", ftp.Receive("RETR f.bin").Data);
    }

    [Fact]
    public void AFileIsClosedWhenTheServerSaysItIsDone()
    {
        using var site = new FtpTestSite();
        var file = Path.Combine(site.Home, "f.txt");
        using var ftp = RawFtp.Login(site);
        // The reply used to overtake the last write now and then, so once is not enough.
        for (var i = 0; i < 300; i++)
        {
            Assert.StartsWith("226", ftp.Store("STOR f.txt", "done"u8.ToArray()));
            Assert.Equal("done", File.ReadAllText(file));
            Assert.StartsWith("226", ftp.Receive("RETR f.txt").Reply);
            File.Delete(file);
        }
    }

    [Fact]
    public void FailedLoginsExpire()
    {
        using var server = new FtpServer();
        var now = new DateTime(2030, 1, 1, 0, 0, 0, DateTimeKind.Utc);
        server.UtcNow = () => now;

        for (var day = 0; day < 10; day++)
        {
            Assert.Equal((1, false), server.RecordAuthFailure("10.0.0.1"));
            now += TimeSpan.FromDays(1);
        }

        for (var i = 0; i < 4; i++) server.RecordAuthFailure("10.0.0.2");
        Assert.True(server.RecordAuthFailure("10.0.0.2").Blocked);
        Assert.True(server.IsIpBlocked("10.0.0.2"));
        now += TimeSpan.FromMinutes(2);
        Assert.False(server.IsIpBlocked("10.0.0.2"));
        Assert.Equal(1, server.RecordAuthFailure("10.0.0.2").Failures);

        server.ClearAuthFailures("10.0.0.2");
        Assert.Equal(1, server.RecordAuthFailure("10.0.0.2").Failures);

        for (var i = 0; i < 20_000; i++) server.RecordAuthFailure("10.1." + i);
        Assert.InRange(server.TrackedAuthSources, 1, 4096);
    }
}
