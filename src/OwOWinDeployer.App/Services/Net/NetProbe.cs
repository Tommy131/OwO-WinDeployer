using System.Diagnostics;
using System.Net;
using System.Net.Http;
using System.Net.NetworkInformation;

namespace OwOWinDeployer.App.Services.Net;

/// <summary>One echo request and what came back; <paramref name="Milliseconds"/> is null without a reply.</summary>
public sealed record PingSample(int Sequence, IPAddress Address, long? Milliseconds, int? Ttl, IPStatus Status);

/// <summary>Round trips of a ping run so far.</summary>
public sealed record PingSummary(int Sent, int Received, long Min, long Average, long Max)
{
    public int LossPercent => Sent == 0 ? 0 : (int)Math.Round((Sent - Received) * 100.0 / Sent);

    public static PingSummary Of(IReadOnlyCollection<PingSample> samples)
    {
        var times = samples.Where(s => s.Milliseconds != null).Select(s => s.Milliseconds!.Value).ToList();
        return times.Count == 0
            ? new(samples.Count, 0, 0, 0, 0)
            : new(samples.Count, times.Count, times.Min(), (long)Math.Round(times.Average()), times.Max());
    }
}

/// <summary>What one GET of a site returned. <paramref name="FinalUrl"/> differs from the request after a redirect.</summary>
public sealed record SiteResult(int Code, string Reason, long Milliseconds, Uri FinalUrl, IReadOnlyList<KeyValuePair<string, string>> Headers)
{
    public static readonly string[] SecurityHeaders =
        { "Strict-Transport-Security", "Content-Security-Policy", "X-Content-Type-Options", "X-Frame-Options", "Referrer-Policy" };

    /// <summary>The value that answers for a security header, or null when nothing does.</summary>
    public string? Protection(string name)
    {
        string? Value(string header) => Headers.FirstOrDefault(h => h.Key.Equals(header, StringComparison.OrdinalIgnoreCase)).Value;
        if (Value(name) is { } value) return value;
        // frame-ancestors in the content security policy replaces X-Frame-Options.
        return name == "X-Frame-Options" && Value("Content-Security-Policy")?.Contains("frame-ancestors", StringComparison.OrdinalIgnoreCase) == true
            ? "CSP frame-ancestors" : null;
    }
}

/// <summary>The simple network probes behind 网络工具: ping and a single HTTP GET "site security" check. Both honour
/// a CancellationToken so the UI can stop them.</summary>
public static class NetProbe
{
    private static readonly TimeSpan PingTimeout = TimeSpan.FromSeconds(4), PingInterval = TimeSpan.FromSeconds(1);

    /// <summary>Send <paramref name="count"/> echo requests, one a second, and report each as it returns.</summary>
    public static async Task PingAsync(string host, int count, Action<PingSample> onReply, CancellationToken ct)
    {
        var address = await PortScanner.ResolveAsync(host, ct);
        using var ping = new Ping();
        for (var i = 1; i <= count; i++)
        {
            ct.ThrowIfCancellationRequested();
            var clock = Stopwatch.StartNew();
            var reply = await ping.SendPingAsync(address, PingTimeout, cancellationToken: ct);
            var ok = reply.Status == IPStatus.Success;
            onReply(new PingSample(i, ok ? reply.Address : address, ok ? reply.RoundtripTime : null, ok ? reply.Options?.Ttl : null, reply.Status));
            var wait = PingInterval - clock.Elapsed;
            if (i < count && wait > TimeSpan.Zero) await Task.Delay(wait, ct);
        }
    }

    /// <summary>Single HTTP GET (10s timeout). A successful TLS handshake is implicit proof of a valid certificate;
    /// a bad certificate, DNS failure or refusal surfaces as the thrown error.</summary>
    public static async Task<SiteResult> SiteTestAsync(string url, CancellationToken ct)
    {
        using var http = new HttpClient { Timeout = TimeSpan.FromSeconds(10) };
        http.DefaultRequestHeaders.UserAgent.ParseAdd("OwOWinDeployer-NetTools/1.0");
        var clock = Stopwatch.StartNew();
        using var response = await http.GetAsync(url, HttpCompletionOption.ResponseHeadersRead, ct);
        clock.Stop();
        var headers = response.Headers.Concat(response.Content.Headers)
            .Select(h => KeyValuePair.Create(h.Key, string.Join(", ", h.Value))).ToList();
        return new SiteResult((int)response.StatusCode, response.ReasonPhrase ?? "", clock.ElapsedMilliseconds,
            response.RequestMessage?.RequestUri ?? new Uri(url), headers);
    }
}
