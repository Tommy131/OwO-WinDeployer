using System.Collections.ObjectModel;
using System.IO;
using OwOWinDeployer.App.Services.Ftp;
using OwOWinDeployer.App.Services.Net;
using OwOWinDeployer.Core.I18n;

namespace OwOWinDeployer.App.ViewModels.Ftp;

/// <summary>One step of the path shown above a file list.</summary>
public sealed record FtpCrumb(string Name, string Path);

/// <summary>A browsable place: this computer or one connected server. Either side of the FTP page can show any
/// of them, so everything that lists or changes files goes through this type.</summary>
public abstract class FtpPaneViewModel : LocalizedObject
{
    public Guid Id { get; protected init; }
    public abstract bool IsRemote { get; }
    public abstract string Title { get; }
    public abstract string Details { get; }

    /// <summary>Publishes an operation result with a key scoped to this pane.</summary>
    public event Action<string, bool, string>? Reported;
    protected void Report(string text, string operation, bool failed = false) => Reported?.Invoke(text, failed, $"ftp.client.{operation}.{Id}");

    public ObservableCollection<FtpRowVm> Entries { get; } = new();
    public ObservableCollection<FtpCrumb> Crumbs { get; } = new();
    public bool IsEmpty => !Busy && Entries.All(x => x.IsUp);

    private string _directory = "";
    public string Directory { get => _directory; protected set { if (Set(ref _directory, value)) PathText = value; } }

    private string _pathText = "";
    /// <summary>What the path box shows while editing; <see cref="NavigateAsync"/> applies it.</summary>
    public string PathText { get => _pathText; set => Set(ref _pathText, value); }

    private bool _busy;
    public bool Busy { get => _busy; private set { if (Set(ref _busy, value)) { OnPropertyChanged(nameof(IsEmpty)); Requery(); } } }

    private FtpRowVm? _selected;
    public FtpRowVm? Selected { get => _selected; set { if (Set(ref _selected, value)) Requery(); } }

    private IReadOnlyList<FtpRowVm> _selection = Array.Empty<FtpRowVm>();
    /// <summary>All selected rows without the ".." row; the view keeps it in sync.</summary>
    public IReadOnlyList<FtpRowVm> Selection => _selection;
    public void SetSelection(IEnumerable<FtpRowVm> rows) { _selection = rows.Where(x => !x.IsUp).ToList(); Requery(); }

    protected FtpPaneViewModel() { }

    // ── browsing ─────────────────────────────────────────────────────────────
    /// <summary>List a folder, returning its canonical path. Null keeps the current one.</summary>
    protected abstract Task<(string Path, IReadOnlyList<FtpRowVm> Rows)> ListAsync(string? path);
    protected abstract string? ParentOf(string path);
    protected abstract IEnumerable<FtpCrumb> CrumbsOf(string path);

    public Task RefreshAsync() => NavigateAsync(null);

    public Task UpAsync() => ParentOf(Directory) is { } parent ? NavigateAsync(parent) : Task.CompletedTask;

    public async Task NavigateAsync(string? path)
    {
        if (Busy) return;
        Busy = true;
        try
        {
            var (actual, rows) = await ListAsync(path);
            Directory = actual;
            PathText = actual;
            Entries.Clear();
            SetSelection(Array.Empty<FtpRowVm>());   // a pane that is not on screen has no list to report this
            if (ParentOf(actual) is { } parent) Entries.Add(FtpRowVm.Up(parent));
            foreach (var row in rows) Entries.Add(row);
            ShowCrumbs();
        }
        catch (Exception ex)
        {
            PathText = Directory;
            Report(Localizer.Format("ftp.client.listFailed", ex.Message), "connection", failed: true);
        }
        finally { Busy = false; }
    }

    private void ShowCrumbs()
    {
        Crumbs.Clear();
        foreach (var crumb in CrumbsOf(Directory)) Crumbs.Add(crumb);
    }

    // ── changes ──────────────────────────────────────────────────────────────
    protected abstract Task CreateFolderAsync(string name);
    protected abstract Task RenameAsync(FtpRowVm row, string name);
    protected abstract Task DeleteAsync(FtpRowVm row);
    protected abstract Task MoveAsync(FtpRowVm row, string folder);

    public Task MakeFolderAsync(string name)
        => ChangeAsync(() => CreateFolderAsync(name), Localizer.Format("ftp.client.mkdirDone", name), "ftp.client.mkdirFailed");

    public Task RenameRowAsync(FtpRowVm row, string name)
        => ChangeAsync(() => RenameAsync(row, name), Localizer.Format("ftp.client.renamed", name), "ftp.client.renameFailed");

    public Task MoveRowsAsync(IReadOnlyList<FtpRowVm> rows, string folder)
        => ChangeAsync(async () => { foreach (var row in rows) await MoveAsync(row, folder); },
            Localizer.Format("ftp.client.moved", rows.Count, folder), "ftp.client.moveFailed");

    public async Task DeleteRowsAsync(IReadOnlyList<FtpRowVm> rows)
    {
        if (Busy) return;
        Busy = true;
        var done = 0;
        try
        {
            foreach (var row in rows) { await DeleteAsync(row); done++; }
            AuditLog.Action($"FTP 页面删除 {done} 项 · {Title}");
            Report(Localizer.Format("ftp.client.deleted", done), "delete");
        }
        catch (Exception ex) { Report(Localizer.Format("ftp.client.deleteFailed", done, ex.Message), "delete", failed: true); }
        finally { Busy = false; }
        await RefreshAsync();
    }

    private async Task ChangeAsync(Func<Task> change, string done, string failedKey)
    {
        if (Busy) return;
        Busy = true;
        try { await change(); Report(done, failedKey); }
        catch (Exception ex) { Report(Localizer.Format(failedKey, ex.Message), failedKey, failed: true); }
        finally { Busy = false; }
        await RefreshAsync();
    }

    protected static string CheckName(string name)
        => name.Length > 0 && name is not ("." or "..") && name.IndexOfAny(['/', '\\', '\r', '\n']) < 0
            ? name : throw new IOException(Localizer.T("ftp.client.badName"));

    protected static void Requery() => System.Windows.Input.CommandManager.InvalidateRequerySuggested();

    protected override void OnCultureChanged()
    {
        base.OnCultureChanged();
        ShowCrumbs();
        foreach (var row in Entries.ToList()) row.RaiseAllPropertiesChanged();
    }
}

/// <summary>This computer. An empty path is the list of drives.</summary>
public sealed class FtpLocalPaneViewModel : FtpPaneViewModel
{
    public override bool IsRemote => false;
    public override string Title => Localizer.T("ftp.client.local");
    public override string Details => Environment.MachineName;

    /// <summary>Starts explorer.exe with these arguments; replaced in tests.</summary>
    internal Action<string> StartExplorer { get; set; } = ShellOps.StartExplorer;

    /// <param name="row">The row the menu was opened on; null for the empty area.</param>
    public void ShowInExplorer(FtpRowVm? row)
    {
        var path = row?.Path ?? Directory;
        // A folder is opened; a file, or one of several selected, is marked in the folder around it. One window either way.
        var select = row != null && (!row.IsDir || Selection.Count > 1);
        if (path.Length > 0 && !System.IO.Directory.Exists(path) && !File.Exists(path))
        {
            Report(Localizer.Format("ftp.client.showMissing", path), "show", failed: true);
            return;
        }
        try { StartExplorer(ShellOps.ExplorerArguments(path, select)); }
        catch (Exception ex) { Report(Localizer.Format("ftp.client.showFailed", ex.Message), "show", failed: true); }
    }

    protected override async Task<(string, IReadOnlyList<FtpRowVm>)> ListAsync(string? path)
    {
        var target = path ?? Directory;
        if (target.Length == 0)
            return ("", await Task.Run<IReadOnlyList<FtpRowVm>>(() => DriveInfo.GetDrives().Where(d => d.IsReady)
                .Select(d => new FtpRowVm(d.RootDirectory)).ToList()));
        var folder = new DirectoryInfo(Environment.ExpandEnvironmentVariables(target.Trim().Trim('"')));
        var rows = await Task.Run(() => folder.EnumerateFileSystemInfos()
            .OrderBy(x => x is FileInfo).ThenBy(x => x.Name, StringComparer.OrdinalIgnoreCase)
            .Select(x => new FtpRowVm(x)).ToList());
        return (folder.FullName, rows);
    }

    protected override string? ParentOf(string path)
        => path.Length == 0 ? null : System.IO.Directory.GetParent(path.Length > 3 ? path.TrimEnd('\\') : path)?.FullName ?? "";

    protected override IEnumerable<FtpCrumb> CrumbsOf(string path)
    {
        yield return new FtpCrumb(Localizer.T("ftp.client.thisPc"), "");
        if (path.Length == 0) yield break;
        var root = Path.GetPathRoot(path)!;
        yield return new FtpCrumb(root.TrimEnd('\\'), root);
        var at = root;
        foreach (var part in path[root.Length..].Split('\\', StringSplitOptions.RemoveEmptyEntries))
            yield return new FtpCrumb(part, at = Path.Combine(at, part));
    }

    protected override Task CreateFolderAsync(string name)
    {
        System.IO.Directory.CreateDirectory(Path.Combine(Directory, CheckName(name)));
        return Task.CompletedTask;
    }

    protected override Task RenameAsync(FtpRowVm row, string name)
        => MoveTo(row, Path.Combine(Path.GetDirectoryName(row.Path)!, CheckName(name)));

    protected override Task MoveAsync(FtpRowVm row, string folder) => MoveTo(row, Path.Combine(folder, row.Name));

    private static Task MoveTo(FtpRowVm row, string target) => Task.Run(() =>
    {
        if (row.IsDir) System.IO.Directory.Move(row.Path, target); else File.Move(row.Path, target);
    });

    protected override Task DeleteAsync(FtpRowVm row) => Task.Run(() =>
    {
        if (row.IsDir) System.IO.Directory.Delete(row.Path, true); else File.Delete(row.Path);
    });
}

/// <summary>One connected server. Browsing uses its own control connection; transfers open separate ones.</summary>
public sealed class FtpSessionViewModel : FtpPaneViewModel
{
    private IFtpRemoteClient _client;
    private readonly CancellationTokenSource _cts = new();
    private readonly Action<string> _log;

    public FtpSessionViewModel(IFtpRemoteClient client, FtpConnectionSnapshot connection, Action<string> log)
    {
        Id = Guid.NewGuid();
        _client = client;
        Connection = connection;
        _log = log;
    }

    public FtpConnectionSnapshot Connection { get; }
    public CancellationToken Closed => _cts.Token;
    /// <summary>When the connection in use was made; a reconnect starts anew.</summary>
    public DateTime ConnectedAt { get; private set; } = DateTime.Now;

    private bool _isLost;
    /// <summary>The server dropped the connection and could not be reached again. The next action tries once more.</summary>
    public bool IsLost { get => _isLost; internal set => Set(ref _isLost, value); }
    public override bool IsRemote => true;
    public override string Title => Connection.DisplayName;
    public override string Details => Localizer.Format("ftp.client.connectedDetails",
        string.IsNullOrWhiteSpace(Connection.UserName) ? Localizer.T("ftp.client.anonymous") : Connection.UserName,
        Connection.Host, Connection.Port, FtpClientViewModel.ModeText(Connection.TlsMode));

    protected override async Task<(string, IReadOnlyList<FtpRowVm>)> ListAsync(string? path)
    {
        var client = await ReadyAsync();
        if (path != null) await client.ChangeDirAsync(path, _cts.Token);
        var entries = await client.ListAsync(_cts.Token);
        var folder = client.CurrentDir;
        return (folder, entries.Select(e => new FtpRowVm(Join(folder, e.Name), e)).ToList());
    }

    /// <summary>The control connection, reopened in the same folder when the server dropped it while idle.</summary>
    private async Task<IFtpRemoteClient> ReadyAsync()
    {
        if (await _client.IsAliveAsync(_cts.Token)) { IsLost = false; return _client; }
        Close(_client);
        var client = FtpRemoteClients.Create(Connection);
        client.Log += _log;
        try
        {
            await client.ConnectAsync(Connection, _cts.Token);
            if (Directory.Length > 0) await client.ChangeDirAsync(Directory, _cts.Token);
        }
        catch { Close(client); if (!_cts.IsCancellationRequested) IsLost = true; throw; }
        ConnectedAt = DateTime.Now;
        // Replace the failure shown when the server went away.
        if (IsLost) Report(Localizer.Format("ftp.client.connectedNote", Title), "connection");
        IsLost = false;
        return _client = client;
    }

    /// <summary>In the background: saying goodbye to a server that no longer answers takes a while.</summary>
    private static void Close(IFtpRemoteClient client) => _ = Task.Run(client.Dispose);

    internal static string Join(string folder, string name) => folder.TrimEnd('/') + "/" + name;

    protected override string? ParentOf(string path)
    {
        var trimmed = path.TrimEnd('/');
        var at = trimmed.LastIndexOf('/');
        return at < 0 ? null : at == 0 ? "/" : trimmed[..at];
    }

    protected override IEnumerable<FtpCrumb> CrumbsOf(string path)
    {
        yield return new FtpCrumb("/", "/");
        var at = "";
        foreach (var part in path.Split('/', StringSplitOptions.RemoveEmptyEntries))
            yield return new FtpCrumb(part, at += "/" + part);
    }

    protected override async Task CreateFolderAsync(string name)
        => await (await ReadyAsync()).MakeDirAsync(Join(Directory, CheckName(name)), _cts.Token);

    protected override async Task RenameAsync(FtpRowVm row, string name)
        => await MoveTo(row, Join(ParentOf(row.Path)!, CheckName(name)));

    protected override Task MoveAsync(FtpRowVm row, string folder) => MoveTo(row, Join(folder, row.Name));

    private async Task MoveTo(FtpRowVm row, string target)
    {
        var client = await ReadyAsync();
        // Some servers replace an existing file on rename without a word.
        if (!row.IsDir && await client.FileExistsAsync(target, _cts.Token)) throw new FtpDestinationExistsException(target);
        await client.RenameAsync(row.Path, target, _cts.Token);
    }

    protected override async Task DeleteAsync(FtpRowVm row)
    {
        var client = await ReadyAsync();
        if (row.IsDir) await client.DeleteDirectoryAsync(row.Path, _cts.Token);
        else await client.DeleteAsync(row.Path, _cts.Token);
    }

    public override void Dispose()
    {
        base.Dispose();
        _cts.Cancel();
        Close(_client);
    }
}
