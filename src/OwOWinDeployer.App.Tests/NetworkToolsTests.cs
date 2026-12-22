using System.Net;
using System.Net.Sockets;
using OwOWinDeployer.App.Services.Net;
using Xunit;

namespace OwOWinDeployer.App.Tests;

public class NetworkToolsTests
{
    [Theory]
    [InlineData("127.0.0.1", true)]
    [InlineData("::1", true)]
    [InlineData("[fe80::1]", true)]
    [InlineData("localhost", true)]
    [InlineData("nas", true)]
    [InlineData("example.com", true)]
    [InlineData("", false)]
    [InlineData("1.2.3", false)]
    [InlineData("300.1.1.1", false)]
    [InlineData("fe80::1%12", false)]
    [InlineData("a&calc", false)]          // shell characters are never a host name
    [InlineData("%PATH%", false)]
    [InlineData("-t", false)]
    public void Host_AcceptsAddressesAndNamesOnly(string host, bool valid) => Assert.Equal(valid, NetInputRules.IsValidHostTarget(host));

    [Fact]
    public void Ports_ExpandRangesWithoutDuplicates()
    {
        Assert.Null(NetInputRules.ValidatePortList("443, 80-83 ,82"));
        Assert.Equal(new[] { 80, 81, 82, 83, 443 }, NetInputRules.ParsePortList("443, 80-83 ,82"));
    }

    [Theory]
    [InlineData("")]
    [InlineData("80,,81")]
    [InlineData("90-80")]
    [InlineData("1-2-3")]
    [InlineData("-5")]
    [InlineData("0")]
    [InlineData("65536")]
    [InlineData("http")]
    public void Ports_RejectsMalformedLists(string ports) => Assert.NotNull(NetInputRules.ValidatePortList(ports));

    [Theory]
    [InlineData("127.0.0.1")]
    [InlineData("::1")]
    public async Task Scan_TellsOpenFromClosed(string host)
    {
        var address = IPAddress.Parse(host);
        using var open = new TcpListener(address, 0);
        open.Start();
        var openPort = ((IPEndPoint)open.LocalEndpoint).Port;
        var closedPort = FreePort(address);
        var results = new System.Collections.Concurrent.ConcurrentDictionary<int, PortState>();
        await PortScanner.ScanAsync(address, new[] { openPort, closedPort }, TimeSpan.FromSeconds(1), r => results[r.Port] = r.State, default);
        Assert.Equal(PortState.Open, results[openPort]);
        Assert.Equal(PortState.Closed, results[closedPort]);
    }

    [Theory]
    [InlineData(false)]
    [InlineData(true)]
    public async Task Perf_ClientStopsAtTheSendLimit_AndTheServerCountsIt(bool udp)
    {
        var port = FreePort(IPAddress.Loopback);
        var server = new PerfTester();
        long received = 0;
        var listening = new TaskCompletionSource();
        server.Tick += s => Interlocked.Add(ref received, s.ReceiveBytes);
        server.Message += _ => listening.TrySetResult();
        server.Start(new PerfConfig("127.0.0.1", port, udp, Server: true));
        await listening.Task.WaitAsync(TimeSpan.FromSeconds(5));

        var client = new PerfTester();
        long sent = 0;
        var ended = new TaskCompletionSource<string?>();
        client.Tick += s => Interlocked.Add(ref sent, s.SendBytes);
        client.Ended += ended.SetResult;
        client.Start(new PerfConfig("127.0.0.1", port, udp, Server: false, Connections: 4, IntervalMs: 1, SizeBytes: 1000, Seconds: 20, LimitBytes: 40_000));
        Assert.Null(await ended.Task.WaitAsync(TimeSpan.FromSeconds(10)));
        Assert.False(client.IsRunning);
        Assert.InRange(sent, 36_000, 40_000);       // a send in flight at the limit may be dropped

        await Task.Delay(1500);
        server.Stop();
        Assert.InRange(received, 30_000, 40_000);
    }

    [Fact]
    public async Task Perf_ReportsAnUnreachableTarget()
    {
        var client = new PerfTester();
        var ended = new TaskCompletionSource<string?>();
        client.Ended += ended.SetResult;
        client.Start(new PerfConfig("127.0.0.1", FreePort(IPAddress.Loopback), false, Server: false, 5, 10, 100, 5, 1000));
        Assert.False(string.IsNullOrEmpty(await ended.Task.WaitAsync(TimeSpan.FromSeconds(10))));
    }

    [Fact]
    public void Ping_SummaryCountsLossAndRoundTrips()
    {
        PingSample Sample(long? ms) => new(1, IPAddress.Loopback, ms, null, ms == null ? System.Net.NetworkInformation.IPStatus.TimedOut : System.Net.NetworkInformation.IPStatus.Success);
        var samples = new[] { Sample(10), Sample(20), Sample(30), Sample(null) };
        Assert.Equal(new PingSummary(4, 3, 10, 20, 30), PingSummary.Of(samples));
        Assert.Equal(25, PingSummary.Of(samples).LossPercent);
        Assert.Equal(100, PingSummary.Of(new[] { Sample(null) }).LossPercent);
        Assert.Equal(0, PingSummary.Of(Array.Empty<PingSample>()).LossPercent);
    }

    [Fact]
    public void Site_FrameAncestorsAnswersForXFrameOptions()
    {
        var headers = new[] { KeyValuePair.Create("content-security-policy", "default-src 'self'; frame-ancestors 'none'") };
        var result = new SiteResult(200, "OK", 1, new Uri("https://example.com"), headers);
        Assert.Equal("CSP frame-ancestors", result.Protection("X-Frame-Options"));
        Assert.StartsWith("default-src", result.Protection("Content-Security-Policy"));
        Assert.Null(result.Protection("Referrer-Policy"));
    }

    private static int FreePort(IPAddress address)
    {
        using var l = new TcpListener(address, 0);
        l.Start();
        return ((IPEndPoint)l.LocalEndpoint).Port;
    }
}
