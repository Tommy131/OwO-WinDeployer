using System.Diagnostics;
using System.Net.Http;
using System.Text;
using OwOWinDeployer.Core.I18n;

namespace OwOWinDeployer.App.Services.Net;

/// <summary>The simple network probes behind 网络工具: Ping (shells out to the OS <c>ping</c>) and a single HTTP GET "site security" probe. Each streams text lines back via a callback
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

    /// <summary>Single HTTP GET (10s timeout) — logs status + response time + all response headers. A successful
    /// TLS handshake is implicit proof of a valid cert; a bad cert / DNS / refusal surfaces as the caught error.</summary>
    public static async Task SiteTestAsync(string url, Action<string> onLine, Action<string> onLineNoStamp, CancellationToken ct)
    {
        onLine(Localizer.Format("nettools.site.start", url));
        var sw = Stopwatch.StartNew();
        try
        {
            using var http = new HttpClient { Timeout = TimeSpan.FromSeconds(10) };
            http.DefaultRequestHeaders.UserAgent.ParseAdd("OwOWinDeployer-NetTools/1.0");
            using var resp = await http.GetAsync(url, HttpCompletionOption.ResponseHeadersRead, ct);
            sw.Stop();
            var code = (int)resp.StatusCode;
            var sb = new StringBuilder();
            sb.Append('\n');
            sb.Append(Localizer.Format("nettools.site.status", code, resp.ReasonPhrase)).Append('\n');
            sb.Append(Localizer.Format("nettools.site.time", sw.ElapsedMilliseconds)).Append("\n\n");
            sb.Append(Localizer.T("nettools.site.headers")).Append('\n');
            foreach (var h in resp.Headers) sb.Append($"{h.Key}: {string.Join(", ", h.Value)}\n");
            foreach (var h in resp.Content.Headers) sb.Append($"{h.Key}: {string.Join(", ", h.Value)}\n");
            onLineNoStamp(sb.ToString());
        }
        catch (Exception ex)
        {
            sw.Stop();
            onLine(Localizer.Format("nettools.failed", ex.Message));
        }
    }
}
