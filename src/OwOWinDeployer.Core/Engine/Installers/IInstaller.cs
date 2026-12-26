using OwOWinDeployer.Core.Models;

namespace OwOWinDeployer.Core.Engine.Installers;

/// <summary>Shared state handed to every installer.</summary>
public sealed class EngineContext
{
    public required PathResolver Path { get; init; }
    public required string RepoRoot { get; init; }
    public CancellationToken Ct { get; init; }

    /// <summary>Resolved default download directory (settings 「软件默认下载地址」); null = use temp.</summary>
    public string? DownloadDir { get; init; }

    /// <summary>Optional granular step reporter (e.g. "开始下载 …", "解压 …") for the progress page.</summary>
    public Action<string>? Report { get; init; }

    public void Step(string msg) => Report?.Invoke(msg);

    /// <summary>Optional live progress (overwritten in place): download bytes / % / ETA.</summary>
    public Action<string>? Progress { get; init; }

    public void Live(string msg) => Progress?.Invoke(msg);

    /// <summary>The same context for one step that can be cancelled on its own.</summary>
    public EngineContext WithCancellation(CancellationToken ct) => new()
    {
        Path = Path, RepoRoot = RepoRoot, Ct = ct, DownloadDir = DownloadDir, Report = Report, Progress = Progress,
    };

    /// <summary>Resolve a repo-relative path (e.g. "configs/vscode/extensions.txt") to absolute.</summary>
    public string ResolveRepo(string relative)
        => System.IO.Path.GetFullPath(System.IO.Path.Combine(RepoRoot, relative));
}

public interface IInstaller
{
    string Method { get; }
    Task<StepOutcome> RunAsync(CatalogItem item, EngineContext ctx);
}
