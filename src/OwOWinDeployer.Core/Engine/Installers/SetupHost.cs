using System.Text.Json;
using OwOWinDeployer.Core.Util;

namespace OwOWinDeployer.Core.Engine.Installers;

/// <summary>A published release: its tag and the download address of every asset by file name.</summary>
public sealed record ReleaseInfo(string Tag, IReadOnlyDictionary<string, string> Assets);

/// <summary>Everything <see cref="GithubSetupInstaller"/> does outside the process: ask GitHub, download,
/// run a program. Replaced in tests so that no test touches the network or installs anything.</summary>
public sealed class SetupHost
{
    public Func<string, CancellationToken, Task<ReleaseInfo>> LatestRelease { get; init; } = GitHubLatestAsync;

    public Func<string, string, EngineContext, Task> Download { get; init; }
        = (url, dest, ctx) => Engine.Download.ToFileAsync(url, dest, ctx, ctx.Ct);

    public Func<string, IReadOnlyList<string>, CancellationToken, Task<ProcResult>> Run { get; init; }
        = (file, args, ct) => Proc.RunAsync(file, args, ct: ct);

    private static async Task<ReleaseInfo> GitHubLatestAsync(string repo, CancellationToken ct)
    {
        using var http = new HttpClient { Timeout = TimeSpan.FromSeconds(30) };
        http.DefaultRequestHeaders.UserAgent.ParseAdd("OwOWinDeployer");
        http.DefaultRequestHeaders.Accept.ParseAdd("application/vnd.github+json");
        var json = await http.GetStringAsync($"https://api.github.com/repos/{repo}/releases/latest", ct);

        using var doc = JsonDocument.Parse(json);
        var assets = new Dictionary<string, string>(StringComparer.OrdinalIgnoreCase);
        foreach (var a in doc.RootElement.GetProperty("assets").EnumerateArray())
            if (a.GetProperty("name").GetString() is { } name && a.GetProperty("browser_download_url").GetString() is { } url)
                assets[name] = url;
        return new ReleaseInfo(doc.RootElement.GetProperty("tag_name").GetString() ?? "", assets);
    }
}
