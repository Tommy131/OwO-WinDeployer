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
        _planner.Skipped += path => AppendLog(Localizer.Format("ftp.transfer.skippedInTree", path));
        Sites = new FtpSitesViewModel(this);
        Sites.Changed += OnSitesChanged;
        Sites.Picked += site => { if (IsDialogOpen) SelectedProfile = site; };
        Sites.Reported += Show;
        OpenConnectDialog = () => ModalWindow.Show(new FtpConnectDialog(this));

        Left = new FtpSideViewModel(this, isLeft: true);
        Right = new FtpSideViewModel(this, isLeft: false);
        _connectFor = Right;
        var local = new FtpLocalPaneViewModel();
        local.Reported += Show;
        Places.CollectionChanged += (_, _) => { OnPropertyChanged(nameof(Sessions)); OnPropertyChanged(nameof(Note)); };
        Places.Add(local);
        Left.Pane = local;
        _ = local.NavigateAsync(Environment.GetFolderPath(Environment.SpecialFolder.UserProfile));

        ConnectSiteCommand = new RelayCommand(p => { if (p is FtpClientProfile site) _ = ConnectSiteAsync(site); }, _ => !Connecting);
        EditSiteCommand = new RelayCommand(p => { if (p is FtpClientProfile site) { SelectedProfile = null; SelectedProfile = site; ShowDialog(); } }, _ => !Connecting);
        NewProfileCommand = new RelayCommand(_ => ClearForm(), _ => !Connecting);
        NewInGroupCommand = new RelayCommand(p => { ClearForm(); ProfileGroup = p as string ?? ""; if (!IsDialogOpen) ShowDialog(); }, _ => !Connecting);
        DisconnectCommand = new RelayCommand(p => { if (p is FtpSessionViewModel session) _ = DisconnectAsync(session); });
        SaveProfileCommand = new RelayCommand(_ => SaveProfile(), _ => !Connecting);
        DeleteProfileCommand = new RelayCommand(p => DeleteProfile(p as FtpClientProfile ?? SelectedProfile), p => (p is FtpClientProfile || SelectedProfile != null) && !Connecting);
        CancelTransferCommand = new RelayCommand(p => { if (p is FtpTransferRowViewModel row) { _queue.Cancel(row.Id); RefreshTransferUi(); } },
            p => p is FtpTransferRowViewModel { CanCancel: true });
        CancelAllTransfersCommand = new RelayCommand(_ => CancelAllTransfers(), _ => HasActiveTransfers);
        ClearFinishedTransfersCommand = new RelayCommand(_ => RemoveRows(IsFinished), _ => TransferRows.Any(IsFinished));
        RetryFailedCommand = new RelayCommand(_ => RetryFailed(), _ => HasFailedTransfers);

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

    private string _note = "";
    public string Note
    {
        get => _note.Length > 0 ? _note : !Sessions.Any() ? Localizer.T("ftp.client.note") : "";
        private set => Set(ref _note, value);
    }

    private static void Show(string text, bool failed, string key) => Bubble.Tell(!failed, text, key);

    private string _logText = "";
    public string LogText { get => _logText; private set => Set(ref _logText, value); }

    // ── connection dialog ────────────────────────────────────────────────────
    /// <summary>Opens the dialog that edits the fields below and calls <see cref="ConnectAsync"/>; returns when it closes.</summary>
    public Action OpenConnectDialog { get; set; }

    public void ShowConnectForm(FtpSideViewModel side)
    {
        _connectFor = side;
        SetFormNote("");
        ShowDialog();
    }

    private bool _dialogOpen;
    public bool IsDialogOpen { get => _dialogOpen; private set => Set(ref _dialogOpen, value); }

    private void ShowDialog()
    {
        IsDialogOpen = true;
        try { OpenConnectDialog(); }
        finally { IsDialogOpen = false; _connectFor = Right; }
    }

    private CancellationTokenSource? _connect;
    private bool _connecting;
    public bool Connecting
    {
        get => _connecting;
        private set { if (Set(ref _connecting, value)) { OnPropertyChanged(nameof(CanEdit)); Requery(); } }
    }
    public bool CanEdit => !_connecting;
    public void CancelConnect() => _connect?.Cancel();

    private string _formNote = "";
    /// <summary>Progress or error inside the dialog, which covers the note at the bottom of the page.</summary>
    public string FormNote { get => _formNote; private set => Set(ref _formNote, value); }
    private bool _formFailed;
    public bool FormFailed { get => _formFailed; private set => Set(ref _formFailed, value); }
    private void SetFormNote(string text, bool failed = false) { FormFailed = failed; FormNote = text; }

    private string _host = ""; public string Host { get => _host; set => Set(ref _host, value); }
    private int _port = 21; public int Port { get => _port; set => Set(ref _port, value); }
    private string _userName = ""; public string UserName { get => _userName; set => Set(ref _userName, value); }
    private string _password = ""; public string Password { get => _password; set => Set(ref _password, value); }
    private string _keyPath = ""; public string KeyPath { get => _keyPath; set => Set(ref _keyPath, value); }
    private string _profileName = ""; public string ProfileName { get => _profileName; set => Set(ref _profileName, value); }
    private string _profileGroup = "";
    /// <summary>Group of the connection in the form; empty is none.</summary>
    public string ProfileGroup { get => _profileGroup; set => Set(ref _profileGroup, value ?? ""); }
    public IReadOnlyList<KeyValuePair<string, string>> GroupChoices => Sites.Groups.Select(x => new KeyValuePair<string, string>(x.Name, x.Name))
        .Prepend(new KeyValuePair<string, string>("", Localizer.T("ftp.group.ungrouped"))).ToList();

    public IReadOnlyList<KeyValuePair<string, string>> Modes => FtpModes.All.Select(x => new KeyValuePair<string, string>(x, ModeText(x))).ToList();

    private string _mode = FtpModes.Explicit;
    /// <summary>One of <see cref="FtpModes"/>. Changing it moves the port along unless the user chose another one.</summary>
    public string Mode
    {
        get => _mode;
        set
        {
            var previous = _mode;
            if (!Set(ref _mode, value)) return;
            if (Port == FtpModes.DefaultPort(previous)) Port = FtpModes.DefaultPort(value);
            RaiseLoginChanged();
        }
    }

    private bool _useKey;
    /// <summary>SFTP only: log in with a private key instead of a password.</summary>
    public bool UseKey { get => _useKey; set { if (Set(ref _useKey, value)) RaiseLoginChanged(); } }

    public bool IsSftp => Mode == FtpModes.Sftp;
    public bool IsPlain => Mode == FtpModes.Plain;
    public bool ShowKey => IsSftp && UseKey;
    public string PasswordLabel => Localizer.T(ShowKey ? "ftp.client.passphrase" : "ftp.client.password");
    private void RaiseLoginChanged()
    {
        foreach (var name in new[] { nameof(IsSftp), nameof(IsPlain), nameof(ShowKey), nameof(PasswordLabel) }) OnPropertyChanged(name);
    }

    private void ClearForm()
    {
        SelectedProfile = null;
        Mode = FtpModes.Explicit;
        Port = FtpModes.DefaultPort(Mode);
        Host = UserName = KeyPath = ProfileName = ProfileGroup = "";
        UseKey = false;
        FillPassword("");
        SetFormNote("");
        Requery();
    }

    private void FillPassword(string password) { Password = password; PasswordFilled?.Invoke(password); }

    public RelayCommand ConnectSiteCommand { get; }
    public RelayCommand EditSiteCommand { get; }
    public RelayCommand NewProfileCommand { get; }
    public RelayCommand NewInGroupCommand { get; }
    public RelayCommand DisconnectCommand { get; }
    public RelayCommand SaveProfileCommand { get; }
    public RelayCommand DeleteProfileCommand { get; }
    public RelayCommand CancelTransferCommand { get; }
    public RelayCommand CancelAllTransfersCommand { get; }
    public RelayCommand ClearFinishedTransfersCommand { get; }
    public RelayCommand RetryFailedCommand { get; }

    /// <summary>One click on a saved connection. The dialog only appears when something has to be corrected.</summary>
    private async Task ConnectSiteAsync(FtpClientProfile site)
    {
        SelectedProfile = null;
        SelectedProfile = site;
        if (!await ConnectAsync()) ShowDialog();
    }

    /// <summary>What still has to be filled in, or null.</summary>
    private string? MissingInput()
        => string.IsNullOrWhiteSpace(Host) ? Localizer.T("ftp.client.requireHost")
            : Port is < 1 or > 65535 ? Localizer.T("ftp.client.badPort")
            : IsSftp && string.IsNullOrWhiteSpace(UserName) ? Localizer.T("ftp.client.requireUser")
            : ShowKey && !File.Exists(KeyPath) ? Localizer.T("ftp.client.requireKey")
            : null;

    /// <summary>Connect with the values of the form. True when the server is open on one of the sides.</summary>
    public async Task<bool> ConnectAsync()
    {
        if (Connecting) return false;
        if (MissingInput() is { } missing) { SetFormNote(missing, failed: true); return false; }
        var side = _connectFor;
        var host = Host.Trim();
        var connection = new FtpConnectionSnapshot(host, Port, Mode, IsSftp ? UserName.Trim() : UserName, Password, SessionName(host))
        {
            KeyPath = ShowKey ? KeyPath : "",
        };
        using var stop = new CancellationTokenSource();
        _connect = stop;
        Connecting = true;
        SetFormNote(Localizer.T("ftp.client.connectingNote"));
        try
        {
            IFtpRemoteClient? client;
            while ((client = await OpenAsync(connection, stop.Token)) == null) { /* the user trusted the server's identity */ }
            var session = new FtpSessionViewModel(client, connection, AppendLog);
            session.Reported += Show;
            session.PropertyChanged += (_, e) => { if (e.PropertyName is nameof(session.Directory) or nameof(session.IsLost)) OnPropertyChanged(nameof(Sessions)); };
            _router.Add(session.Id, connection);
            Places.Add(session);
            side.Pane = session;
            _connectFor = Right;
            ClearForm();
            await session.RefreshAsync();
            AuditLog.Action($"FTP 客户端连接 {host}:{connection.Port} · {connection.TlsMode}");
            Bubble.Done(Localizer.Format("ftp.client.connectedNote", connection.DisplayName), "ftp.client.connect");
            return true;
        }
        catch (Exception ex)
        {
            SetFormNote("");
            Bubble.Failed(Localizer.Format(ex is FtpLoginException ? "ftp.client.connectFailedLogin" : "ftp.client.connectFailed",
                ex is OperationCanceledException ? Localizer.T("ftp.client.connectFailedCanceled") : ex.Message), "ftp.client.connect");
            return false;
        }
        finally { _connect = null; Connecting = false; }
    }

    /// <summary>Asks whether a server with an unknown or changed certificate or host key is the right one.</summary>
    public Func<FtpConnectionSnapshot, FtpServerIdentity, bool> ConfirmIdentity { get; set; } = (server, identity) =>
    {
        var kind = !server.IsSftp ? "certChanged" : identity.IsNew ? "hostKeyNew" : "hostKeyReplaced";
        var fingerprint = server.IsSftp ? identity.Fingerprint : identity.Fingerprint[..16];
        var (body, title) = (Localizer.Format(server.IsSftp ? $"ftp.client.{kind}Body" : "ftp.client.certChangedRetrust", server.Host, fingerprint), Localizer.T($"ftp.client.{kind}Title"));
        return identity.IsNew ? Dialogs.Show(body, title, MessageBoxButton.YesNo, MessageBoxImage.Question) == MessageBoxResult.Yes
            : Dialogs.ConfirmDanger(body, title, Localizer.T("ftp.client.trustNew"));
    };

    /// <summary>Null means: the server's identity was unknown or had changed, the user accepted it, try again.</summary>
    private async Task<IFtpRemoteClient?> OpenAsync(FtpConnectionSnapshot c, CancellationToken token)
    {
        var client = FtpRemoteClients.Create(c);
        client.Log += AppendLog;
        try
        {
            await client.ConnectAsync(c, token);
            // A wrong encryption mode often logs in and then fails on the data connection, so only a listing
            // proves the connection is usable.
            await client.ListAsync(token);
            return client;
        }
        catch (Exception ex)
        {
            client.Dispose();
            if (client.UntrustedIdentity is not { } identity || ex is OperationCanceledException || !ConfirmIdentity(c, identity)) throw;
            FtpTrustStore.Set(identity.TrustKey, identity.Fingerprint);
            return null;
        }
    }

    private string SessionName(string host)
    {
        var name = SelectedProfile is { } p && p.Host.Equals(host, StringComparison.OrdinalIgnoreCase) && p.Port == Port && p.UserName == UserName
            ? p.Name
            : DefaultName();
        var unique = name;
        for (var i = 2; Sessions.Any(x => x.Title == unique); i++) unique = $"{name} ({i})";
        return unique;
    }

    private string DefaultName() => Localizer.Format("ftp.client.profileDefaultName",
        string.IsNullOrWhiteSpace(UserName) ? Localizer.T("ftp.client.anonymous") : UserName, Host.Trim(), Port);

    /// <summary>Asks before a session is closed; receives the number of its unfinished transfers.</summary>
    public Func<FtpSessionViewModel, int, bool> ConfirmDisconnect { get; set; } = (session, running) =>
    {
        var text = Localizer.Format("ftp.client.disconnectConfirm", session.Title);
        if (running > 0) text += "\n\n" + Localizer.Format("ftp.client.disconnectRunning", running);
        return running > 0 ? Dialogs.ConfirmDanger(text, Localizer.T("ftp.transfer.disconnectTitle"), Localizer.T("ftp.client.disconnect"))
            : Dialogs.Show(text, Localizer.T("ftp.transfer.disconnectTitle"), MessageBoxButton.OKCancel, MessageBoxImage.Question, Localizer.T("ftp.client.disconnect")) == MessageBoxResult.OK;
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
        Bubble.Done(Localizer.Format("ftp.client.disconnectedFrom", session.Title), $"ftp.client.connection.{session.Id}");
    }

    // ── moving files ─────────────────────────────────────────────────────────
    /// <summary>Asks what to do about files that already exist; receives their names.</summary>
    public Func<IReadOnlyList<FtpConflict>, IReadOnlyList<FtpConflictChoice>?> AskConflict { get; set; } =
        FtpConflictDialog.Ask;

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
                if (AskConflict(existing) is not { } choices) { Bubble.Done(Localizer.T("ftp.transfer.notStarted"), "ftp.transfer.plan"); return; }
                plan = conflicts.Apply(plan, existing, choices);
                if (plan.Count == 0) { Bubble.Done(Localizer.T("ftp.transfer.notStarted"), "ftp.transfer.plan"); return; }
            }
            stop.Token.ThrowIfCancellationRequested();
            jobs = _queue.Enqueue(plan);
        }
        catch (OperationCanceledException) { Bubble.Done(Localizer.T("ftp.transfer.allCanceled"), "ftp.transfer.plan"); return; }
        catch (Exception ex) { Bubble.Failed(Localizer.Format("ftp.transfer.planFailed", ex.Message), "ftp.transfer.plan"); return; }
        finally { _planning.Remove(stop); if (_planning.Count == 0) Note = ""; }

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
            ? (await server.ListAsync(folder, token)).Select(x => new FtpExistingName(x.Name, x.IsDir, x.Size, x.Modified)).ToList()
            : await Task.Run(() => new DirectoryInfo(folder).EnumerateFileSystemInfos()
                .Select(x => new FtpExistingName(x.Name, x is DirectoryInfo, x is FileInfo f ? f.Length : 0, x.LastWriteTime)).ToList(), token);

    private async Task RefreshWhenDoneAsync(IReadOnlyList<FtpTransferJob> jobs, FtpPaneViewModel pane)
    {
        await Task.WhenAll(jobs.Select(x => x.Completion));
        if (pane is FtpSessionViewModel { Closed.IsCancellationRequested: true }) return;
        await pane.RefreshAsync();

        var failed = jobs.Where(x => x.State == FtpTransferState.Failed).ToList();
        var key = $"ftp.transfer.batch.{pane.Id}";
        if (failed.Count > 0)
            Bubble.Failed(Localizer.Format("ftp.transfer.batchFailed", failed.Count, jobs.Count, failed[0].Error ?? Localizer.T("ftp.transfer.failedGeneric")), key);
        else if (jobs.Any(x => x.State == FtpTransferState.Canceled))
            Bubble.Done(Localizer.T("ftp.transfer.batchCanceled"), key);
        else
            Bubble.Done(Localizer.Format("ftp.transfer.batchDone", jobs.Count, pane.Title), key);
    }

    /// <summary>Open a file with its program; one on a server is downloaded to the temp folder first.</summary>
    public async Task OpenFileAsync(FtpPaneViewModel pane, FtpRowVm row)
    {
        const string key = "ftp.client.open";
        string? progress = null;
        try
        {
            var path = row.Path;
            if (pane is FtpSessionViewModel session)
            {
                var folder = Path.Combine(Path.GetTempPath(), "OwOWinDeployerFtp");
                System.IO.Directory.CreateDirectory(folder);
                path = Path.Combine(folder, Guid.NewGuid().ToString("N") + "-" + FtpTransferPlanner.SafeLocalName(row.Name));
                Note = progress = Localizer.Format("ftp.client.openingRemote", row.Name);
                var job = _queue.Enqueue(new[]
                {
                    new FtpTransferRequest(FtpTransferDirection.Download, row.Path, path, row.Size, Guid.NewGuid()) { SourceServer = session.Id, Resumable = false },
                }).Single();
                await job.Completion;
                if (job.State == FtpTransferState.Canceled) { Bubble.Done(Localizer.T("ftp.transfer.canceled"), key); return; }
                if (job.State != FtpTransferState.Completed) throw new IOException(job.Error ?? Localizer.T("ftp.transfer.failedGeneric"));
            }
            System.Diagnostics.Process.Start(new System.Diagnostics.ProcessStartInfo(path) { UseShellExecute = true });
            Bubble.Done(Localizer.Format("ftp.client.opened", row.Name), key);
        }
        catch (Exception ex) { Bubble.Failed(Localizer.Format("ftp.client.openFailed", ex.Message), key); }
        finally { if (_note == progress) Note = ""; }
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

    private string? _canceling;

    private void CancelAllTransfers()
    {
        foreach (var scan in _planning) scan.Cancel();
        _queue.CancelAll();
        Note = _canceling = Localizer.T("ftp.transfer.allCanceling");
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
        if (!HasActiveTransfers && _canceling != null)
        {
            if (_note == _canceling) Note = "";
            _canceling = null;
        }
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
    public FtpSitesViewModel Sites { get; }
    public IReadOnlyList<FtpClientProfile> Profiles => Sites.All;
    public bool HasProfiles => Profiles.Count > 0;

    private FtpClientProfile? _selectedProfile;
    public FtpClientProfile? SelectedProfile
    {
        get => _selectedProfile;
        set { if (Set(ref _selectedProfile, value)) { OnPropertyChanged(nameof(SaveText)); Requery(); if (value != null) ApplyProfile(value); } }
    }

    /// <summary>Saving changes the selected connection; without one it adds a new one.</summary>
    public string SaveText => Localizer.T(SelectedProfile == null ? "ftp.client.profileAdd" : "ftp.client.profileUpdate");

    /// <summary>Raised when a saved profile is applied, so the view can push the password into its PasswordBox.</summary>
    public event Action<string>? PasswordFilled;

    private void OnSitesChanged()
    {
        // The box of the form drops its choice when the list behind it changes, so it is set again.
        var group = SelectedProfile?.Group ?? ProfileGroup;
        OnPropertyChanged(nameof(HasProfiles));
        OnPropertyChanged(nameof(GroupChoices));
        ProfileGroup = GroupChoices.FirstOrDefault(x => x.Key.Equals(group, StringComparison.OrdinalIgnoreCase)).Key ?? "";
        OnPropertyChanged(nameof(ProfileGroup));
    }

    /// <summary>Fill the connection form from a saved profile (decrypting its password) so the user can just
    /// click 连接.</summary>
    private void ApplyProfile(FtpClientProfile p)
    {
        ProfileName = p.Name;
        ProfileGroup = p.Group;
        Host = p.Host;
        Mode = FtpModes.All.Contains(p.TlsMode) ? p.TlsMode : FtpModes.Explicit;
        Port = p.Port;
        UserName = p.UserName;
        KeyPath = p.KeyPath;
        UseKey = p.KeyPath.Length > 0;
        FillPassword(Dpapi.Unprotect(p.PasswordEnc));
        SetFormNote("");
    }

    /// <summary>Asks before another saved connection with the same name is replaced.</summary>
    public Func<string, bool> ConfirmReplaceProfile { get; set; } = name =>
        Dialogs.ConfirmDanger(Localizer.Format("ftp.client.profileReplaceConfirm", name), Localizer.T("ftp.client.profileSaveTitle"), Localizer.T("common.replace"));

    /// <summary>Save the form: changes the selected connection, or adds one when none is selected.</summary>
    private void SaveProfile()
    {
        if (string.IsNullOrWhiteSpace(Host)) { SetFormNote(Localizer.T("ftp.client.profileNeedHost"), failed: true); return; }
        var name = string.IsNullOrWhiteSpace(ProfileName) ? DefaultName() : ProfileName.Trim();
        var sameName = Profiles.FirstOrDefault(x => !ReferenceEquals(x, SelectedProfile) && x.Name.Equals(name, StringComparison.OrdinalIgnoreCase));
        if (sameName != null && !ConfirmReplaceProfile(name)) return;

        var saved = new FtpClientProfile
        {
            Name = name, Host = Host.Trim(), Port = Port, TlsMode = Mode, UserName = UserName,
            PasswordEnc = Dpapi.Protect(Password), KeyPath = ShowKey ? KeyPath : "", Group = ProfileGroup,
        };
        var duplicate = SelectedProfile != null ? sameName : null;
        if (!Sites.Save(saved, SelectedProfile ?? sameName, duplicate))
        {
            Bubble.Failed(Localizer.T("ftp.config.errSave"), "ftp.client.profile.save");
            return;
        }
        SelectedProfile = saved;
        AuditLog.Action($"FTP 凭据保存：{name}");
        Bubble.Done(Localizer.Format("ftp.client.profileSaved", name), "ftp.client.profile.save");
    }

    /// <summary>Asks before a saved connection is deleted.</summary>
    public Func<string, bool> ConfirmDeleteProfile { get; set; } = name =>
        Dialogs.ConfirmDanger(Localizer.Format("ftp.client.profileDeleteConfirm", name), Localizer.T("ftp.client.profileDeleteTitle"), Localizer.T("common.delete"));

    private void DeleteProfile(FtpClientProfile? p)
    {
        if (p == null || !ConfirmDeleteProfile(p.Name)) return;
        if (!Sites.Remove(p))
        {
            Bubble.Failed(Localizer.T("ftp.config.errSave"), "ftp.client.profile.delete");
            return;
        }
        if (ReferenceEquals(p, SelectedProfile)) ClearForm();
        AuditLog.Action($"FTP 凭据删除：{p.Name}");
        Bubble.Done(Localizer.Format("ftp.client.profileDeleted", p.Name), "ftp.client.profile.delete");
    }

    internal static string ModeText(string mode) => Localizer.T(mode switch
    {
        FtpModes.Plain => "ftp.client.plaintext",
        FtpModes.Implicit => "ftp.client.tlsImplicit",
        FtpModes.Sftp => "ftp.client.sftp",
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
