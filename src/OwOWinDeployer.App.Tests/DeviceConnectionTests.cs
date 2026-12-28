using OwOWinDeployer.App.Services.Link;
using Xunit;

namespace OwOWinDeployer.App.Tests;

public sealed class DeviceConnectionTests
{
    private sealed class Clock : TimeProvider
    {
        private readonly DateTimeOffset _start = new(2026, 12, 28, 14, 3, 0, TimeSpan.Zero);
        public override TimeZoneInfo LocalTimeZone => TimeZoneInfo.Utc;
        public override long TimestampFrequency => TimeSpan.TicksPerSecond;
        public override long GetTimestamp() => Elapsed.Ticks;
        public override DateTimeOffset GetUtcNow() => _start + Elapsed;
        public TimeSpan Elapsed { get; set; }
        public void Advance(int seconds) => Elapsed += TimeSpan.FromSeconds(seconds);
    }

    [Fact]
    public void StartupAndShortLossStayQuiet()
    {
        var clock = new Clock();
        var state = new DeviceConnection(clock);
        Assert.Equal(DeviceConnectionState.NotPaired, state.Status.State);
        state.Observe(true, "peer", "Laptop", false);
        clock.Advance(100);
        Assert.Equal(new DeviceConnectionStatus("Laptop", DeviceConnectionState.Offline), state.Status);
        Assert.Null(state.TakeNotice(true, true));

        state.Observe(true, "peer", "Laptop", true);
        Assert.Equal(new DeviceConnectionStatus("Laptop", DeviceConnectionState.Connected), state.Status);
        state.Observe(true, "peer", "Laptop", false);
        clock.Advance(10);
        Assert.Equal(new DeviceConnectionStatus("Laptop", DeviceConnectionState.Reconnecting, 10), state.Status);
        Assert.Null(state.TakeNotice(true, true));
        state.Observe(true, "peer", "Laptop", true);
        Assert.Null(state.TakeNotice(true, true));
    }

    [Fact]
    public void LongLossShowsLastSeenAndNoticesAreAtLeastFiveMinutesApart()
    {
        var clock = new Clock();
        var state = new DeviceConnection(clock);
        state.Observe(true, "peer", "Laptop", true);
        state.Observe(true, "peer", "Laptop", false);
        var lastSeen = clock.GetUtcNow();
        clock.Advance(11);
        Assert.Equal(new DeviceConnectionStatus("Laptop", DeviceConnectionState.Offline, LastSeen: lastSeen), state.Status);
        Assert.Equal(DeviceConnectionNotice.Lost, state.TakeNotice(true, true));
        Assert.Null(state.TakeNotice(true, true));
        state.Observe(true, "peer", "Laptop", true);
        Assert.Equal(DeviceConnectionNotice.Returned, state.TakeNotice(true, true));
        Assert.Null(state.TakeNotice(true, true));

        state.Observe(true, "peer", "Laptop", false);
        clock.Advance(11);
        Assert.Null(state.TakeNotice(true, true));
        state.Observe(true, "peer", "Laptop", true);
        Assert.Null(state.TakeNotice(true, true));
        clock.Advance(278);
        state.Observe(true, "peer", "Laptop", false);
        clock.Advance(11);
        Assert.Equal(DeviceConnectionNotice.Lost, state.TakeNotice(true, true));
    }

    [Theory]
    [InlineData(false, true)]
    [InlineData(true, false)]
    public void FullScreenAndNoticeSwitchSuppressBothNotices(bool enabled, bool mayDisturb)
    {
        var clock = new Clock();
        var state = new DeviceConnection(clock);
        state.Observe(true, "peer", "Laptop", true);
        state.Observe(true, "peer", "Laptop", false);
        clock.Advance(11);
        Assert.Null(state.TakeNotice(enabled, mayDisturb));
        Assert.Null(state.TakeNotice(true, true));
        state.Observe(true, "peer", "Laptop", true);
        Assert.Null(state.TakeNotice(true, true));
    }

    [Theory]
    [InlineData(null)]
    [InlineData("peer")]
    public void UnpairOrSwitchOffCancelsPendingLoss(string? peer)
    {
        var clock = new Clock();
        var state = new DeviceConnection(clock);
        state.Observe(true, "peer", "Laptop", true);
        state.Observe(true, "peer", "Laptop", false);
        state.Observe(peer == null, peer, "Laptop", false);
        clock.Advance(30);
        Assert.Equal(peer == null ? DeviceConnectionState.NotPaired : DeviceConnectionState.Offline, state.Status.State);
        Assert.Null(state.TakeNotice(true, true));
        state.Observe(true, "peer", "Laptop", true);
        Assert.Null(state.TakeNotice(true, true));
    }

    [Fact]
    public void SleepDoesNotInventALossAndResumeStartsTimingWhenTheProbeFails()
    {
        var clock = new Clock();
        var state = new DeviceConnection(clock);
        state.Observe(true, "peer", "Laptop", true);
        clock.Advance(3600);
        Assert.Equal(DeviceConnectionState.Connected, state.Status.State);
        Assert.Null(state.TakeNotice(true, true));
        state.Observe(true, "peer", "Laptop", false);
        Assert.Equal(new DeviceConnectionStatus("Laptop", DeviceConnectionState.Reconnecting), state.Status);
        clock.Advance(11);
        Assert.Equal(DeviceConnectionNotice.Lost, state.TakeNotice(true, true));
        state.Observe(true, "peer", "Laptop", true);
        Assert.Equal(DeviceConnectionNotice.Returned, state.TakeNotice(true, true));
    }
}
