using System.Buffers.Binary;
using System.Net;
using System.Text.Json;
using System.Windows.Media;
using System.Windows.Media.Imaging;
using OwOWinDeployer.App.Services.Infra;
using OwOWinDeployer.App.Services.Link;
using Xunit;

namespace OwOWinDeployer.App.Tests;

public sealed partial class LinkTests
{
    private sealed class ProfileClock(DateTimeOffset now) : TimeProvider
    {
        private long _ticks = now.UtcTicks;
        public override DateTimeOffset GetUtcNow() => new(Interlocked.Read(ref _ticks), TimeSpan.Zero);
        public void Advance(TimeSpan by) => Interlocked.Add(ref _ticks, by.Ticks);
    }

    private string ProfilePath(string device) => Path.Combine(Dir(device), "profile.json");

    private static BitmapSource AvatarPicture()
    {
        var bitmap = BitmapSource.Create(1, 1, 96, 96, PixelFormats.Bgra32, null, new byte[] { 12, 34, 56, 255 }, 4);
        bitmap.Freeze();
        return bitmap;
    }

    [Fact]
    public async Task ProfileIsOffByDefaultAndSyncsOnlyAfterBothOptIn()
    {
        var a = Hub("a");
        var b = Hub("b");
        var first = new ProfileStore(ProfilePath("a"));
        var second = new ProfileStore(ProfilePath("b"));
        using var syncA = new ProfileSync(a, first);
        using var syncB = new ProfileSync(b, second);
        var receivedAsLocalEdit = 0;
        second.LocallyChanged += () => Interlocked.Increment(ref receivedAsLocalEdit);
        first.Save("OwO 👩‍💻", AvatarPicture());
        second.Save(" ", null);
        Assert.Null(second.Export());
        await Pair(a, b);
        Assert.DoesNotContain(ProfileSync.Feature, a.Devices.Single().Allowed);
        Assert.DoesNotContain(ProfileSync.Feature, b.Devices.Single().Allowed);
        Assert.False(await a.SendAsync(b.Fingerprint, ProfileSync.Feature, first.Export()!));
        Assert.True(a.Allow(b.Fingerprint, ProfileSync.Feature, true));
        await Until(() => b.Devices.Single().RemoteAllowed.Contains(ProfileSync.Feature));
        Assert.False(await a.SendAsync(b.Fingerprint, ProfileSync.Feature, first.Export()!));
        Assert.Null(second.Profile.Name);

        Assert.True(b.Allow(a.Fingerprint, ProfileSync.Feature, true));
        await Until(() => second.Profile.Picture != null);
        Assert.Equal("OwO 👩‍💻", second.Profile.Name);
        var pixel = new byte[4];
        second.Profile.Picture!.CopyPixels(pixel, 4, 0);
        Assert.Equal(new byte[] { 12, 34, 56, 255 }, pixel);
        Assert.Equal(0, Volatile.Read(ref receivedAsLocalEdit));

        first.Save(null, null);
        await Until(() => second.Profile == (null, null));
        var reopened = new ProfileStore(ProfilePath("b"));
        Assert.Equal((null, null), reopened.Profile);
        Assert.Equal(first.Export(), reopened.Export());
    }

    [Fact]
    public async Task ProfileReconnectUsesLaterOfflineEditAndClockSkewDoesNotUndoNextEdit()
    {
        var a = Hub("a");
        var b = Hub("b");
        var now = DateTimeOffset.UtcNow;
        var fast = new ProfileClock(now);
        var slow = new ProfileClock(now - TimeSpan.FromMinutes(10));
        var first = new ProfileStore(ProfilePath("a"), fast);
        var second = new ProfileStore(ProfilePath("b"), slow);
        using var syncA = new ProfileSync(a, first);
        using var syncB = new ProfileSync(b, second);
        first.Save("initial", null);
        await Pair(a, b);
        Assert.True(a.Allow(b.Fingerprint, ProfileSync.Feature, true));
        Assert.True(b.Allow(a.Fingerprint, ProfileSync.Feature, true));
        await Until(() => second.Profile.Name == "initial");

        b.Stop();
        await Until(() => !Online(a));
        slow.Advance(TimeSpan.FromMinutes(1));
        second.Save("earlier", null);
        var older = second.Export()!;
        fast.Advance(TimeSpan.FromMinutes(2));
        first.Save("later", AvatarPicture());
        b.Start(0, IPAddress.Loopback);
        await Until(() => second.Profile.Name == "later");
        Assert.NotNull(second.Profile.Picture);
        Assert.False(first.TryApply(older));

        // The slow clock still trails the accepted timestamp, but a subsequent edit is newer.
        second.Save("slow clock, new edit", null);
        await Until(() => first.Profile.Name == "slow clock, new edit");
        Assert.Null(first.Profile.Picture);
        Assert.Equal(first.Export(), second.Export());
    }

    [Fact]
    public void ProfileRejectsInvalidPayloadsWithoutChangingItsFile()
    {
        var path = ProfilePath("a");
        var now = DateTimeOffset.UtcNow;
        var store = new ProfileStore(path, new ProfileClock(now));
        store.Save("valid", AvatarPicture());
        var original = File.ReadAllBytes(path);
        using var document = JsonDocument.Parse(original);
        var png = document.RootElement.GetProperty("Picture").GetBytesFromBase64();
        var large = png.ToArray();
        BinaryPrimitives.WriteUInt32BigEndian(large.AsSpan(16), ProfileStore.PictureSide + 1);
        var invalid = png[..33];
        byte[] Payload(string? name, byte[]? picture, long? modified = null) => JsonSerializer.SerializeToUtf8Bytes(
            new { Name = name, Picture = picture, Modified = modified ?? now.UtcTicks + 1 });

        foreach (var message in new[]
        {
            Payload(new string('a', UserProfile.LongestName + 1), null),
            Payload("a" + new string('\u0301', 256), null),
            Payload("line\nbreak", null),
            Payload("direction\u202Eoverride", null),
            Payload("valid name", [1, 2, 3]),
            Payload("valid name", large),
            Payload("valid name", invalid),
            Payload("valid name", new byte[ProfileStore.MaxPictureBytes + 1]),
            Payload("valid name", null, now.AddDays(8).UtcTicks),
            """{"Name":null,"Name":"duplicate","Picture":null,"Modified":1}"""u8.ToArray(),
            new byte[ProfileStore.MaxMessageBytes + 1],
        })
            Assert.False(store.TryApply(message));

        Assert.Equal("valid", store.Profile.Name);
        Assert.Equal(original, File.ReadAllBytes(path));
        Assert.True(store.TryApply(Payload("valid replacement", null)));
    }

    [Fact]
    public void ProfilePreservesLegacyDataAndResolvesEqualTimestampsInEitherOrder()
    {
        var path = ProfilePath("a");
        Directory.CreateDirectory(Dir("a"));
        File.WriteAllText(path, """{"Name":"legacy","Picture":null}""");
        var legacy = new ProfileStore(path);
        Assert.Equal("legacy", legacy.Profile.Name);
        Assert.NotNull(legacy.Export());

        var clock = new ProfileClock(DateTimeOffset.UtcNow);
        var first = new ProfileStore(ProfilePath("b"), clock);
        var second = new ProfileStore(ProfilePath("c"), clock);
        first.Save("a", null);
        second.Save("b", null);
        Assert.False(second.TryApply(first.Export()!));
        Assert.True(first.TryApply(second.Export()!));
        Assert.Equal(first.Export(), second.Export());
    }

    [Fact]
    public void ProfileOfflineSnapshotAndClearSurviveRestartAndRejectReplays()
    {
        var now = DateTimeOffset.UtcNow;
        var fast = new ProfileClock(now);
        var slow = new ProfileClock(now - TimeSpan.FromMinutes(10));
        var path = ProfilePath("a");
        var first = new ProfileStore(path, fast);
        var second = new ProfileStore(ProfilePath("b"), slow);
        var localEdits = 0;
        second.LocallyChanged += () => localEdits++;
        first.Save("offline", AvatarPicture());
        var original = new ProfileStore(path, fast).Export()!;
        Assert.True(second.TryApply(original));
        Assert.NotNull(second.Profile.Picture);
        Assert.Equal(0, localEdits);
        Assert.False(second.TryApply(original));

        second.Save(null, null);
        Assert.Equal(1, localEdits);
        Assert.True(first.TryApply(second.Export()!));
        var restarted = new ProfileStore(path, fast);
        Assert.Equal((null, null), restarted.Profile);
        Assert.False(restarted.TryApply(original));
        Assert.Equal(second.Export(), restarted.Export());
    }

    [Fact]
    public void ProfileFailedAtomicWriteLeavesMemoryAndDiskUnchanged()
    {
        var path = ProfilePath("a");
        var store = new ProfileStore(path);
        store.Save("before", null);
        var original = File.ReadAllBytes(path);
        Directory.CreateDirectory(path + ".tmp");
        Assert.True(Record.Exception(() => store.Save("after", AvatarPicture())) is IOException or UnauthorizedAccessException);
        Assert.Equal("before", store.Profile.Name);
        Assert.Equal(original, File.ReadAllBytes(path));
    }

    [Fact]
    public async Task ProfileGrantDoesNotAffectOtherFeaturesOnAnOlderPeer()
    {
        using var identity = LinkIdentity.Open(Dir("old"));
        var a = TrustRaw("a", identity);
        using var wire = await RawConnect(a, identity);
        await wire.WritePermissionsAsync(LinkFeatures.All & ~LinkFeatures.Bit(ProfileSync.Feature), _stop.Token);
        await Until(() => a.Devices.Single().Active.Contains("pets"));
        Assert.False(await a.SendAsync(identity.Fingerprint, ProfileSync.Feature, new byte[1]));
        Assert.True(await a.SendAsync(identity.Fingerprint, "pets", new byte[] { 1 }));
    }
}
