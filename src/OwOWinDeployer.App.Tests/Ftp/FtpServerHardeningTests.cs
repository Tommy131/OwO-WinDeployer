using OwOWinDeployer.App.Services.Ftp;
using Xunit;

namespace OwOWinDeployer.App.Tests.Ftp;

public sealed class FtpServerHardeningTests
{
    private static readonly CancellationToken None = CancellationToken.None;

    /// <summary>Names that Windows silently turns into another name, so that "..." is the folder it is in.</summary>
    public static TheoryData<string> Disguised => new()
    {
        "/...", "...", "/.. ", "/sub/.. ", "sub/... ", "/sub/.../.", "\\...", "sub\\.. ",
        "/extra/...", "/extra/.. .", "/extra/sub/.. ", "extra\\...", "/extra./", "/extra /x/..",
        "/a::$DATA", "/sub::$INDEX_ALLOCATION", "/CON", "/sub/nul.txt", "/COM1 .log",
    };

    [Theory, MemberData(nameof(Disguised))]
    public async Task RootAndMountCannotBeRemovedOrRenamedUnderAnotherName(string path)
    {
        using var site = new FtpTestSite();
        using var client = await site.ConnectAsync();

        await Assert.ThrowsAsync<IOException>(() => client.RemoveDirAsync(path, None));
        await Assert.ThrowsAsync<IOException>(() => client.DeleteAsync(path, None));
        await Assert.ThrowsAsync<IOException>(() => client.RenameAsync(path, "/moved", None));
        await Assert.ThrowsAsync<IOException>(() => client.MakeDirAsync(path, None));
        await Assert.ThrowsAsync<IOException>(() => client.UploadFromAsync(new MemoryStream([1]), path, null, None));

        Assert.True(Directory.Exists(site.Home));
        Assert.True(Directory.Exists(site.Extra));
    }

    /// <summary>A mounted folder inside the home is reachable under its real path as well.</summary>
    [Fact]
    public async Task MountedFolderInsideTheHomeStaysWhereItIs()
    {
        var inside = Path.Combine(Path.GetTempPath(), "OwOFtpTests", Guid.NewGuid().ToString("N"));
        using var site = new FtpTestSite(mountPath: Path.Combine(inside, "home", "a", "b"));
        // Point a second site at a home that contains the mounted folder.
        var (hash, salt) = FtpPassword.Create("secret");
        site.Server.Config.Users[0].Home = Path.Combine(inside, "home");
        using var client = await site.ConnectAsync();

        await Assert.ThrowsAsync<IOException>(() => client.RemoveDirAsync("/a/b", None));
        await Assert.ThrowsAsync<IOException>(() => client.RenameAsync("/a/b", "/c", None));
        await Assert.ThrowsAsync<IOException>(() => client.RenameAsync("/a", "/c", None));
        Assert.True(Directory.Exists(site.Extra));
        try { Directory.Delete(inside, true); } catch { }
    }
}
