using System.Collections.Concurrent;
using System.Collections.ObjectModel;
using System.IO;
using System.Windows;
using OwOWinDeployer.App.Services.Ftp;
using OwOWinDeployer.Core.I18n;

namespace OwOWinDeployer.App.ViewModels.Ftp;

/// <summary>What is being dragged, pasted or sent: rows of an open place, or files from outside the app
/// (<see cref="From"/> is null).</summary>
public sealed record FtpDrag(FtpPaneViewModel? From, IReadOnlyList<FtpRowVm> Rows)
{
    public static FtpDrag FromFiles(IEnumerable<string> paths)
        => new(null, paths.Select(p => new FtpRowVm(System.IO.Directory.Exists(p) ? new DirectoryInfo(p) : new FileInfo(p))).ToList());
}

/// <summary>The 客户端 tab: any number of connected servers next to the local disk, two of them on screen at a
/// time, and one queue for uploads, downloads and server-to-server copies.</summary>
public sealed class FtpClientViewModel : LocalizedObject
{
    private readonly FtpTransferSessionFactory _sessions = new();
    private readonly FtpTransferRouter _router;
    private readonly FtpTransferCoordinator _queue;
    private readonly FtpTransferPlanner _planner;
    private readonly FtpLogBuffer _logBuffer = new();
    private readonly ConcurrentDictionary<Guid, FtpTransferJob> _dirtyTransferJobs = new();
    private readonly HashSet<CancellationTokenSource> _planning = new();   // UI thread only
    private readonly Dictionary<Guid, FtpTransferRowViewModel> _transferRowsById = new();
    private readonly System.Windows.Threading.DispatcherTimer _transferUiTimer;
    private FtpSideViewModel _connectFor;

    public FtpClientViewModel()
    {
        _sessions.Log += AppendLog;
        _router = new FtpTransferRouter(_sessions);
        _queue = new FtpTransferCoordinator(_router, _fileConcurrency);
        _queue.JobChanged += job => _dirtyTransferJobs[job.Id] = job;
        _planner = new FtpTransferPlanner(_sessions);

        Left = new FtpSideViewModel(this, isLeft: true);
        Right = new FtpSideViewModel(this, isLeft: false);
        _connectFor = Right;
        var local = new FtpLocalPaneViewModel();
        local.Reported += text => Note = text;
        Places.Add(local);
        Left.Pane = local;
        _ = local.NavigateAsync(Environment.GetFolderPath(Environment.SpecialFolder.UserProfile));

        ConnectCommand = new RelayCommand(_ => _ = ConnectAsync(), _ => !Connecting);
        ConnectSiteCommand = new RelayCommand(p => { if (p is FtpClientProfile site) { SelectedProfile = null; SelectedProfile = site; _ = ConnectAsync(); } }, _ => !Connecting);
        CloseFormCommand = new RelayCommand(_ => FormOpen = false, _ => !Connecting);
        DisconnectCommand = new RelayCommand(p => { if (p is FtpSessionViewModel session) _ = DisconnectAsync(session); });
        SaveProfileCommand = new RelayCommand(_ => SaveProfile());
        DeleteProfileCommand = new RelayCommand(_ => DeleteProfile(), _ => SelectedProfile != null);
        CancelTransferCommand = new RelayCommand(p => { if (p is FtpTransferRowViewModel row) { _queue.Cancel(row.Id); RefreshTransferUi(); } },
            p => p is FtpTransferRowViewModel { CanCancel: true });
        CancelAllTransfersCommand = new RelayCommand(_ => CancelAllTransfers(), _ => HasActiveTransfers);
        ClearFinishedTransfersCommand = new RelayCommand(_ => RemoveRows(IsFinished), _ => TransferRows.Any(IsFinished));
        RetryFailedCommand = new RelayCommand(_ => RetryFailed(), _ => HasFailedTransfers);
        LoadProfiles();

        _transferUiTimer = new System.Windows.Threading.DispatcherTimer { Interval = TimeSpan.FromMilliseconds(250) };
        _transferUiTimer.Tick += (_, _) => RefreshTransferUi();
        _transferUiTimer.Start();
    }

    // ── places and sides ─────────────────────────────────────────────────────
    /// <summary>The local disk followed by every connected server.</summary>
    public ObservableCollection<FtpPaneViewModel> Places { get; } = new();
    public IEnumerable<FtpSessionViewModel> Sessions => Places.OfType<FtpSessionViewModel>();
    public FtpSideViewModel Left { get; }
    public FtpSideViewModel Right { get; }

    /// <summary>Windows blocks drags from a normal Explorer into an elevated window.</summary>
    public bool DragBlocked => AppInfo.IsAdministrator;

    private string _note = Localizer.T("ftp.client.note");
    public string Note { get => _note; set => Set(ref _note, value); }

    private string _logText = "";
    public string LogText { get => _logText; private set => Set(ref _logText, value); }

    // ── new connection ───────────────────────────────────────────────────────
    private bool _formOpen;
    public bool FormOpen { get => _formOpen; private set => Set(ref _formOpen, value); }

    private bool _connecting;
    public bool Connecting { get => _connecting; private set { if (Set(ref _connecting, value)) Requery(); } }

    public void ShowConnectForm(FtpSideViewModel side) { _connectFor = side; FormOpen = true; }

    // ── connection form ────────────────────────────────────────────────────────
    private string _host = ""; public string Host { get => _host; set => Set(ref _host, value); }
    private int _port = 21; public int Port { get => _port; set => Set(ref _port, value); }
    private string _userName = ""; public string UserName { get => _userName; set => Set(ref _userName, value); }
    private string _password = ""; public string Password { get => _password; set => Set(ref _password, value); }

    private string _tlsMode = "explicit";
    public bool IsTlsNone { get => _tlsMode == "none"; set { if (value) SetTls("none"); } }
    public bool IsTlsExplicit { get => _tlsMode == "explicit"; set { if (value) SetTls("explicit"); } }
    public bool IsTlsImplicit { get => _tlsMode == "implicit"; set { if (value) SetTls("implicit"); } }
    private void SetTls(string m)
    {
        _tlsMode = m;
        OnPropertyChanged(nameof(IsTlsNone)); OnPropertyChanged(nameof(IsTlsExplicit)); OnPropertyChanged(nameof(IsTlsImplicit));
        if (m == "implicit" && _port == 21) Port = 990;
        else if (m != "implicit" && _port == 990) Port = 21;
    }

    public RelayCommand ConnectCommand { get; }
    public RelayCommand ConnectSiteCommand { get; }
    public RelayCommand CloseFormCommand { get; }
    public RelayCommand DisconnectCommand { get; }
    public RelayCommand SaveProfileCommand { get; }
    public RelayCommand DeleteProfileCommand { get; }
    public RelayCommand CancelTransferCommand { get; }
    public RelayCommand CancelAllTransfersCommand { get; }
    public RelayCommand ClearFinishedTransfersCommand { get; }
    public RelayCommand RetryFailedCommand { get; }

    public async Task ConnectAsync()
    {
        if (string.IsNullOrWhiteSpace(Host)) { Note = Localizer.T("ftp.client.requireHost"); return; }
        if (Connecting) return;
        var side = _connectFor;
        var host = Host.Trim();
        var connection = new FtpConnectionSnapshot(host, Port, _tlsMode, UserName, Password, SessionName(host));
        Connecting = true;
        Note = Localizer.T("ftp.client.connectingNote");
        try
        {
            FtpClient? client;
            while ((client = await OpenAsync(connection)) == null) { /* the user trusted the new certificate */ }
            var session = new FtpSessionViewModel(client, connection, AppendLog);
            session.Reported += text => Note = text;
            _router.Add(session.Id, connection);
            Places.Add(session);
            side.Pane = session;
            _connectFor = Right;
            FormOpen = false;
            await session.RefreshAsync();
            AuditLog.Action($"FTP 客户端连接 {host}:{connection.Port} · TLS {connection.TlsMode}");
            Note = Localizer.Format("ftp.client.connectedNote", connection.DisplayName);
        }
        catch (Exception ex)
        {
            Note = Localizer.Format("ftp.client.connectFailed",
                ex is OperationCanceledException ? Localizer.T("ftp.client.connectFailedCanceled") : ex.Message);
        }
        finally { Connecting = false; }
    }

    /// <summary>Null means: the certificate had changed, the user accepted it, try again.</summary>
    private async Task<FtpClient?> OpenAsync(FtpConnectionSnapshot c)
    {
        var client = new FtpClient();
        client.Log += AppendLog;
        try
        {
            await client.ConnectAsync(c.Host, c.Port, c.TlsMode, c.UserName, c.Password, CancellationToken.None);
            // A wrong encryption mode often logs in and then fails on the data connection, so only a listing
            // proves the connection is usable.
            await client.ListAsync(CancellationToken.None);
            return client;
        }
        catch (Exception ex)
        {
            client.Dispose();
            if (client.PendingCertThumbprint is not { } thumbprint || ex is OperationCanceledException) throw;
            if (Dialogs.Show(Localizer.Format("ftp.client.certChangedRetrust", c.Host, thumbprint[..16]),
                    Localizer.T("ftp.client.certChangedTitle"), MessageBoxButton.YesNo, MessageBoxImage.Warning) != MessageBoxResult.Yes) throw;
            FtpTrustStore.Remove($"{c.Host}:{c.Port}");
            return null;
        }
    }

    private string SessionName(string host)
    {
        var name = SelectedProfile is { } p && p.Host.Equals(host, StringComparison.OrdinalIgnoreCase) && p.Port == Port && p.UserName == UserName
            ? p.Name
            : Localizer.Format("ftp.client.profileDefaultName",
                string.IsNullOrWhiteSpace(UserName) ? Localizer.T("ftp.client.anonymous") : UserName, host, Port);
        var unique = name;
        for (var i = 2; Sessions.Any(x => x.Title == unique); i++) unique = $"{name} ({i})";
        return unique;
    }

    /// <summary>Asks before a session is closed; receives the number of its unfinished transfers.</summary>
    public Func<FtpSessionViewModel, int, bool> ConfirmDisconnect { get; set; } = (session, running) =>
    {
        var text = Localizer.Format("ftp.client.disconnectConfirm", session.Title);
        if (running > 0) text += "\n\n" + Localizer.Format("ftp.client.disconnectRunning", running);
        return Dialogs.Show(text, Localizer.T("ftp.transfer.disconnectTitle"), MessageBoxButton.OKCancel,
            running > 0 ? MessageBoxImage.Warning : MessageBoxImage.Question, Localizer.T("ftp.client.disconnect")) == MessageBoxResult.OK;
    };

    private async Task DisconnectAsync(FtpSessionViewModel session)
    {
        bool Uses(FtpTransferJob job) => job.Request.SourceServer == session.Id || job.Request.DestinationServer == session.Id;
        List<FtpTransferJob> Running() => _queue.Jobs.Where(j => Uses(j) && !j.Completion.IsCompleted).ToList();
        if (!ConfirmDisconnect(session, Running().Count) || !Places.Contains(session)) return;
        var running = Running();   // the queue kept moving while the question was open

        foreach (var side in new[] { Left, Right })
            if (ReferenceEquals(side.Pane, session))
                side.Pane = Places.FirstOrDefault(x => !ReferenceEquals(x, session) && !ReferenceEquals(x, side.Other.Pane));
        Places.Remove(session);
        session.Dispose();   // also stops a folder scan that involves this server
        foreach (var job in running) _queue.Cancel(job.Id);
        // Canceled uploads still delete their partial file, which needs the server's entry in the router.
        try { await Task.WhenAll(running.Select(j => j.Completion)).WaitAsync(TimeSpan.FromSeconds(10)); } catch (TimeoutException) { }
        _router.Remove(session.Id);
        Note = Localizer.Format("ftp.client.disconnectedFrom", session.Title);
    }

    // ── moving files ─────────────────────────────────────────────────────────
    /// <summary>Asks what to do about files that already exist; receives their names.</summary>
    public Func<IReadOnlyList<string>, FtpConflictChoice> AskConflict { get; set; } =
        names => FtpConflictDialog.Ask(names);

    /// <summary>Asks before files are moved inside a server.</summary>
    public Func<string, bool> ConfirmMove { get; set; } = text =>
        Dialogs.Show(text, Localizer.T("ftp.pane.moveTitle"), MessageBoxButton.YesNo, MessageBoxImage.Question) == MessageBoxResult.Yes;

    /// <summary>What dropping would do, or null when it is not possible there.</summary>
    public string? DescribeDrop(FtpDrag drag, FtpPaneViewModel to, string folder)
    {
        if (drag.Rows.Count == 0 || folder.Length == 0) return null;
        if (ReferenceEquals(drag.From, to))
        {
            var separator = to.IsRemote ? "/" : "\\";
            var inside = drag.Rows.Any(r => (folder + separator).StartsWith(r.Path.TrimEnd('/', '\\') + separator, StringComparison.OrdinalIgnoreCase));
            return folder == to.Directory || inside ? null : Localizer.Format("ftp.pane.dropMove", drag.Rows.Count, folder);
        }
        if (!drag.Rows.All(r => r.CanRead)) return null;
        if (drag.From?.IsRemote == true)
            return Localizer.Format(to.IsRemote ? "ftp.pane.dropRelay" : "ftp.pane.dropDownload", drag.Rows.Count, folder);
        return to.IsRemote ? Localizer.Format("ftp.pane.dropUpload", drag.Rows.Count, folder) : null;
    }

    public async Task DropAsync(FtpDrag drag, FtpPaneViewModel to, string folder)
    {
        if (DescribeDrop(drag, to, folder) is not { } description) return;
        if (ReferenceEquals(drag.From, to))
        {
            if (ConfirmMove(description)) await to.MoveRowsAsync(drag.Rows, folder);
            return;
        }

        var source = drag.From as FtpSessionViewModel;
        var target = to as FtpSessionViewModel;
        using var stop = CancellationTokenSource.CreateLinkedTokenSource(source?.Closed ?? default, target?.Closed ?? default);
        _planning.Add(stop);
        QueueExpanded = true;
        Note = Localizer.T("ftp.transfer.scanning");
        IReadOnlyList<FtpTransferJob> jobs;
        try
        {
            var plan = await Task.Run(() => PlanAsync(drag, source, target, folder, stop.Token), stop.Token);
            using var listing = target == null ? null
                : await ((IFtpDirectorySessionFactory)_sessions).ConnectAsync(target.Connection, stop.Token);
            var conflicts = new FtpConflicts(folder, target == null, path => ListNamesAsync(listing, path, stop.Token));
            var existing = await conflicts.FindAsync(plan);
            if (existing.Count > 0)
            {
                stop.Token.ThrowIfCancellationRequested();
                var choice = AskConflict(existing.Select(x => x.DestinationPath).ToList());
                if (choice == FtpConflictChoice.Cancel) { Note = Localizer.T("ftp.transfer.notStarted"); return; }
                plan = conflicts.Apply(plan, existing, choice);
            }
            stop.Token.ThrowIfCancellationRequested();
            jobs = _queue.Enqueue(plan);
            Note = Localizer.Format("ftp.transfer.queuedCount", plan.Count);
        }
        catch (OperationCanceledException) { Note = Localizer.T("ftp.transfer.allCanceled"); return; }
        catch (Exception ex) { Note = Localizer.Format("ftp.transfer.planFailed", ex.Message); return; }
        finally { _planning.Remove(stop); }

        AuditLog.Action($"FTP 加入传输队列 {jobs.Count} 项 → {to.Title} {folder}");
        await RefreshWhenDoneAsync(jobs, to);
    }

    private async Task<IReadOnlyList<FtpTransferRequest>> PlanAsync(
        FtpDrag drag, FtpSessionViewModel? source, FtpSessionViewModel? target, string folder, CancellationToken token)
    {
        var batch = Guid.NewGuid();
        var plan = new List<FtpTransferRequest>();
        if (source == null)
            await foreach (var request in _planner.PlanUploadsAsync(drag.Rows.Select(x => x.Path), folder, batch, token)) plan.Add(request);
        else
        {
            var entries = drag.Rows.Select(x => x.Entry!).ToList();
            var from = drag.Rows[0].Path[..^(drag.Rows[0].Name.Length + 1)];
            if (target == null)
                await foreach (var request in _planner.PlanDownloadsAsync(source.Connection, entries, from, folder, batch, token)) plan.Add(request);
            else plan.AddRange(await _planner.PlanRelayAsync(source.Connection, entries, from, folder, batch, token));
        }
        return plan.Select(x => x with
        {
            SourceServer = source?.Id ?? Guid.Empty,
            DestinationServer = target?.Id ?? Guid.Empty,
            DestinationName = target?.Title ?? "",
        }).ToList();
    }

    private static async Task<IReadOnlyList<FtpExistingName>> ListNamesAsync(IFtpDirectorySession? server, string folder, CancellationToken token)
        => server != null
            ? (await server.ListAsync(folder, token)).Select(x => new FtpExistingName(x.Name, x.IsDir)).ToList()
            : await Task.Run(() => new DirectoryInfo(folder).EnumerateFileSystemInfos()
                .Select(x => new FtpExistingName(x.Name, x is DirectoryInfo)).ToList(), token);

    private static async Task RefreshWhenDoneAsync(IReadOnlyList<FtpTransferJob> jobs, FtpPaneViewModel pane)
    {
        await Task.WhenAll(jobs.Select(x => x.Completion));
        if (pane is not FtpSessionViewModel { Closed.IsCancellationRequested: true }) await pane.RefreshAsync();
    }

    /// <summary>Open a file with its program; one on a server is downloaded to the temp folder first.</summary>
    public async Task OpenFileAsync(FtpPaneViewModel pane, FtpRowVm row)
    {
        try
        {
            var path = row.Path;
            if (pane is FtpSessionViewModel session)
            {
                var folder = Path.Combine(Path.GetTempPath(), "OwOWinDeployerFtp");
                System.IO.Directory.CreateDirectory(folder);
                path = Path.Combine(folder, Guid.NewGuid().ToString("N") + "-" + FtpTransferPlanner.SafeLocalName(row.Name));
                Note = Localizer.Format("ftp.client.openingRemote", row.Name);
                var job = _queue.Enqueue(new[]
                {
                    new FtpTransferRequest(FtpTransferDirection.Download, row.Path, path, row.Size, Guid.NewGuid()) { SourceServer = session.Id },
                }).Single();
                await job.Completion;
                if (job.State == FtpTransferState.Canceled) { Note = Localizer.T("ftp.transfer.canceled"); return; }
                if (job.State != FtpTransferState.Completed) throw new IOException(job.Error ?? Localizer.T("ftp.transfer.failedGeneric"));
                Note = Localizer.Format("ftp.client.openedRemote", row.Name);
            }
            System.Diagnostics.Process.Start(new System.Diagnostics.ProcessStartInfo(path) { UseShellExecute = true });
        }
        catch (Exception ex) { Note = Localizer.Format("ftp.client.openFailed", ex.Message); }
    }

    // ── transfer queue ───────────────────────────────────────────────────────
    public ObservableCollection<FtpTransferRowViewModel> TransferRows { get; } = new();
    private bool _hasTransfers; public bool HasTransfers { get => _hasTransfers; private set => Set(ref _hasTransfers, value); }
    private bool _hasActiveTransfers; public bool HasActiveTransfers { get => _hasActiveTransfers; private set => Set(ref _hasActiveTransfers, value); }
    private bool _hasFailedTransfers; public bool HasFailedTransfers { get => _hasFailedTransfers; private set => Set(ref _hasFailedTransfers, value); }
    private bool _queueExpanded = true; public bool QueueExpanded { get => _queueExpanded; set => Set(ref _queueExpanded, value); }
    private string _transferSummary = ""; public string TransferSummary { get => _transferSummary; private set => Set(ref _transferSummary, value); }
    private string _aggregateSpeedText = "—"; public string AggregateSpeedText { get => _aggregateSpeedText; private set => Set(ref _aggregateSpeedText, value); }
    private int _fileConcurrency = 4;
    public int FileConcurrency
    {
        get => _fileConcurrency;
        set
        {
            var normalized = Math.Clamp(value, 1, 8);
            if (Set(ref _fileConcurrency, normalized)) _queue.SetMaxConcurrentFiles(normalized);
        }
    }
    public IReadOnlyList<int> ConcurrencyOptions { get; } = Enumerable.Range(1, 8).ToArray();

    private static bool IsFinished(FtpTransferRowViewModel row) => row.State is FtpTransferState.Completed or FtpTransferState.Canceled;

    private void CancelAllTransfers()
    {
        foreach (var scan in _planning) scan.Cancel();
        _queue.CancelAll();
        Note = Localizer.T("ftp.transfer.allCanceling");
        RefreshTransferUi();
    }

    private void RemoveRows(Func<FtpTransferRowViewModel, bool> which)
    {
        foreach (var row in TransferRows.Where(which).ToList())
        {
            if (!_queue.Remove(row.Id)) continue;
            _dirtyTransferJobs.TryRemove(row.Id, out _);
            _transferRowsById.Remove(row.Id);
            TransferRows.Remove(row);
        }
        RefreshTransferUi();
    }

    private void RetryFailed()
    {
        var requests = TransferRows.Where(x => x.IsFailed).Select(x => x.Request).ToList();
        RemoveRows(x => x.IsFailed);
        var jobs = _queue.Enqueue(requests);
        foreach (var pane in Places)
        {
            var own = jobs.Where(j => j.Request.DestinationServer == pane.Id).ToList();
            if (own.Count > 0) _ = RefreshWhenDoneAsync(own, pane);
        }
    }

    private void RefreshTransferUi()
    {
        if (_logBuffer.TryTakeSnapshot(out var logText)) LogText = logText;
        foreach (var pair in _dirtyTransferJobs.ToArray())
        {
            if (!_dirtyTransferJobs.TryRemove(pair.Key, out var job)) continue;
            if (!_transferRowsById.TryGetValue(job.Id, out var row))
            {
                row = new FtpTransferRowViewModel(job);
                _transferRowsById.Add(job.Id, row);
                TransferRows.Add(row);
            }
            row.Refresh();
        }

        var active = _planning.Count + TransferRows.Count(x => x.State is FtpTransferState.Connecting
            or FtpTransferState.Transferring or FtpTransferState.Completing or FtpTransferState.Canceling);
        var queued = TransferRows.Count(x => x.State == FtpTransferState.Queued);
        var failed = TransferRows.Count(x => x.IsFailed);
        var speed = TransferRows.Sum(x => x.BytesPerSecond);
        HasTransfers = _planning.Count > 0 || TransferRows.Count > 0;
        HasActiveTransfers = active > 0 || queued > 0;
        HasFailedTransfers = failed > 0;
        TransferSummary = Localizer.Format("ftp.transfer.summary", active, queued)
            + (failed > 0 ? " · " + Localizer.Format("ftp.transfer.failedCount", failed) : "");
        AggregateSpeedText = speed > 0 ? FtpTransferRowViewModel.FormatSpeed(speed) : "—";
        Requery();
    }

    public void Shutdown()
    {
        _transferUiTimer.Stop();
        foreach (var scan in _planning) scan.Cancel();
        try { _queue.DisposeAsync().AsTask().GetAwaiter().GetResult(); } catch { /* closing anyway */ }
        foreach (var session in Sessions) session.Dispose();
    }

    // ── saved credentials (site manager) ───────────────────────────────────────
    public ObservableCollection<FtpClientProfile> Profiles { get; } = new();
    public bool HasProfiles => Profiles.Count > 0;

    private FtpClientProfile? _selectedProfile;
    public FtpClientProfile? SelectedProfile
    {
        get => _selectedProfile;
        set { if (Set(ref _selectedProfile, value)) { Requery(); if (value != null) ApplyProfile(value); } }
    }

    /// <summary>Raised when a saved profile is applied, so the view can push the password into its PasswordBox.</summary>
    public event Action<string>? PasswordFilled;

    private void LoadProfiles()
    {
        Profiles.Clear();
        foreach (var p in FtpClientStore.Load()) Profiles.Add(p);
        OnPropertyChanged(nameof(HasProfiles));
    }

    /// <summary>Fill the connection form from a saved profile (decrypting its password) so the user can just
    /// click 连接.</summary>
    private void ApplyProfile(FtpClientProfile p)
    {
        Host = p.Host;
        _tlsMode = string.IsNullOrEmpty(p.TlsMode) ? "explicit" : p.TlsMode;
        OnPropertyChanged(nameof(IsTlsNone)); OnPropertyChanged(nameof(IsTlsExplicit)); OnPropertyChanged(nameof(IsTlsImplicit));
        Port = p.Port;
        UserName = p.UserName;
        Password = Dpapi.Unprotect(p.PasswordEnc);
        PasswordFilled?.Invoke(Password);
        Note = Localizer.Format("ftp.client.profileApplied", p.Name);
    }

    private void SaveProfile()
    {
        if (string.IsNullOrWhiteSpace(Host)) { Note = Localizer.T("ftp.client.profileNeedHost"); return; }
        var def = SelectedProfile?.Name ?? Localizer.Format("ftp.client.profileDefaultName", string.IsNullOrEmpty(UserName) ? Localizer.T("ftp.client.anonymous") : UserName, Host, Port);
        var dlg = new InputDialog(Localizer.T("ftp.client.profileSaveTitle"), Localizer.T("ftp.client.profileSavePrompt"), def, def) { Owner = Application.Current.MainWindow };
        if (dlg.ShowDialog() != true || dlg.Value.Length == 0) return;
        var name = dlg.Value;
        var prof = Profiles.FirstOrDefault(x => x.Name.Equals(name, StringComparison.OrdinalIgnoreCase));
        var isNew = prof == null;
        prof ??= new FtpClientProfile();
        prof.Name = name;
        prof.Host = Host.Trim();
        prof.Port = Port;
        prof.TlsMode = _tlsMode;
        prof.UserName = UserName;
        prof.PasswordEnc = Dpapi.Protect(Password);
        if (isNew) Profiles.Add(prof);
        FtpClientStore.Save(Profiles);
        _selectedProfile = prof; OnPropertyChanged(nameof(SelectedProfile));
        OnPropertyChanged(nameof(HasProfiles));
        Requery();
        AuditLog.Action($"FTP 凭据保存：{name}");
        Note = Localizer.Format("ftp.client.profileSaved", name);
    }

    private void DeleteProfile()
    {
        if (SelectedProfile is not { } p) return;
        if (Dialogs.Show(Localizer.Format("ftp.client.profileDeleteConfirm", p.Name), Localizer.T("ftp.client.profileDeleteTitle"), MessageBoxButton.YesNo, MessageBoxImage.Warning) != MessageBoxResult.Yes) return;
        Profiles.Remove(p);
        _selectedProfile = null; OnPropertyChanged(nameof(SelectedProfile));
        OnPropertyChanged(nameof(HasProfiles));
        Requery();
        FtpClientStore.Save(Profiles);
        AuditLog.Action($"FTP 凭据删除：{p.Name}");
        Note = Localizer.Format("ftp.client.profileDeleted", p.Name);
    }

    internal static string TlsText(string mode) => Localizer.T(mode switch
    {
        "none" => "ftp.client.plaintext",
        "implicit" => "ftp.client.tlsImplicit",
        _ => "ftp.client.tlsExplicit",
    });

    private void AppendLog(string line) => _logBuffer.Append(line);

    private static void Requery() => System.Windows.Input.CommandManager.InvalidateRequerySuggested();

    protected override void OnCultureChanged()
    {
        base.OnCultureChanged();
        foreach (var row in TransferRows) row.RaiseAllPropertiesChanged();
        RefreshTransferUi();
    }
}
