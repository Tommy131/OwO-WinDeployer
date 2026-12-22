using System.Diagnostics;
using System.Net.Http;
using System.Net.Sockets;
using System.Text;

namespace OwOWinDeployer.App.Services.Net;

/// <summary>The simple network probes behind 网络工具: Ping (shells out to the OS <c>ping</c>), a sequential TCP
/// connect port-scan, and a single HTTP GET "site security" probe. Each streams text lines back via a callback
/// and honours a CancellationToken so the UI can stop it. Ported from the Flutter provider logic.</summary>
public static class NetProbe
{
    /// <summary>Run the OS <c>ping</c> and stream its stdout line-by-line. Forces UTF-8 console output
    /// (<c>chcp 65001</c>) so non-ASCII localized ping text isn't mojibake, avoiding an OEM code-page dependency.</summary>
    public static async Task PingAsync(string host, int count, Action<string> onLine, CancellationToken ct)
    {
        var psi = new ProcessStartInfo
        {
            FileName = "cmd.exe",
            Arguments = $"/c chcp 65001>nul & ping -n {count} {host}",
            RedirectStandardOutput = true,
            RedirectStandardError = true,
            UseShellExecute = false,
            CreateNoWindow = true,
            StandardOutputEncoding = Encoding.UTF8,
            StandardErrorEncoding = Encoding.UTF8,
        };
        using var proc = new Process { StartInfo = psi, EnableRaisingEvents = true };
        proc.OutputDataReceived += (_, e) => { if (e.Data != null) onLine(e.Data); };
        proc.ErrorDataReceived += (_, e) => { if (!string.IsNullOrEmpty(e.Data)) onLine(e.Data); };
        proc.Start();
        proc.BeginOutputReadLine();
        proc.BeginErrorReadLine();

        using (ct.Register(() => { try { if (!proc.HasExited) proc.Kill(true); } catch { /* already gone */ } }))
            await proc.WaitForExitAsync(CancellationToken.None);
    }

    /// <summary>Sequential TCP connect-scan (one port at a time, 1s timeout each). Reports each port open/closed
    /// through <paramref name="onLine"/> and returns (open, closed) counts for the summary.</summary>
    public static async Task<(int Open, int Closed)> PortScanAsync(
        string host, IReadOnlyList<int> ports, Action<string> onLine, CancellationToken ct)
    {
        int open = 0, closed = 0;
        foreach (var port in ports)
        {
            if (ct.IsCancellationRequested) break;
            var ok = await TryConnectAsync(host, port, TimeSpan.FromSeconds(1), ct);
            if (ok) { open++; onLine($"  [🟢 OPEN]    Port {port}"); }
            else { closed++; onLine($"  [🔴 CLOSED] Port {port}"); }
        }
        return (open, closed);
    }

    private static async Task<bool> TryConnectAsync(string host, int port, TimeSpan timeout, CancellationToken ct)
    {
        using var socket = new TcpClient();
        using var cts = CancellationTokenSource.CreateLinkedTokenSource(ct);
        cts.CancelAfter(timeout);
        try { await socket.ConnectAsync(host, port, cts.Token); return socket.Connected; }
        catch { return false; }
    }

    /// <summary>Single HTTP GET (10s timeout) — logs status + response time + all response headers. A successful
    /// TLS handshake is implicit proof of a valid cert; a bad cert / DNS / refusal surfaces as the caught error.</summary>
    public static async Task SiteTestAsync(string url, Action<string> onLine, Action<string> onLineNoStamp, CancellationToken ct)
    {
        onLine($"Initializing security scan for: {url}");
        var sw = Stopwatch.StartNew();
        try
        {
            using var http = new HttpClient { Timeout = TimeSpan.FromSeconds(10) };
            http.DefaultRequestHeaders.UserAgent.ParseAdd("OwOWinDeployer-NetTools/1.0");
            using var resp = await http.GetAsync(url, HttpCompletionOption.ResponseHeadersRead, ct);
            sw.Stop();
            var code = (int)resp.StatusCode;
            var emoji = code is >= 200 and < 300 ? "✅" : "⚠️";
            var sb = new StringBuilder();
            sb.Append("\n--- Scan Results ---\n");
            sb.Append($"Status: {emoji} {code}\n");
            sb.Append($"Response Time: {sw.ElapsedMilliseconds}ms\n\n");
            sb.Append("--- HTTP Headers ---\n");
            foreach (var h in resp.Headers) sb.Append($"{h.Key}: {string.Join(", ", h.Value)}\n");
            foreach (var h in resp.Content.Headers) sb.Append($"{h.Key}: {string.Join(", ", h.Value)}\n");
            onLineNoStamp(sb.ToString());
        }
        catch (Exception ex)
        {
            sw.Stop();
            onLine($"❌ Error: {ex.Message}");
        }
    }
}
