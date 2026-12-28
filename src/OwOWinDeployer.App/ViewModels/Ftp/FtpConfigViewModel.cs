using System.Collections.ObjectModel;
using System.IO;
using System.Net;
using System.Net.Sockets;
using System.Security.Cryptography;
using System.Security.Cryptography.X509Certificates;
using System.Windows;
using OwOWinDeployer.App;
using OwOWinDeployer.App.Services;
using OwOWinDeployer.App.Services.Ftp;
using OwOWinDeployer.Core.I18n;

namespace OwOWinDeployer.App.ViewModels.Ftp;

/// <summary>Human-readable summaries for a <see cref="FtpPerm"/> flag set.</summary>
public static class FtpPermText
{
    public static string Summary(FtpPerm p)
    {
        if (p == FtpPerm.Full) return Localizer.T("ftp.perm.full");
        if (p == FtpPerm.ReadOnly) return Localizer.T("ftp.perm.readOnly");
        if (p == FtpPerm.None) return Localizer.T("ftp.perm.noPerm");
        var bits = new List<string>();
        if (p.HasFlag(FtpPerm.List)) bits.Add(Localizer.T("ftp.perm.sumList"));
        if (p.HasFlag(FtpPerm.Download)) bits.Add(Localizer.T("ftp.perm.download"));
        if (p.HasFlag(FtpPerm.Upload)) bits.Add(Localizer.T("ftp.perm.upload"));
        if (p.HasFlag(FtpPerm.Append)) bits.Add(Localizer.T("ftp.perm.sumAppend"));
        if (p.HasFlag(FtpPerm.Delete)) bits.Add(Localizer.T("ftp.perm.sumDelete"));
        if (p.HasFlag(FtpPerm.Rename)) bits.Add(Localizer.T("ftp.perm.rename"));
        if (p.HasFlag(FtpPerm.CreateDir)) bits.Add(Localizer.T("ftp.perm.sumCreateDir"));
        if (p.HasFlag(FtpPerm.DeleteDir)) bits.Add(Localizer.T("ftp.perm.sumDeleteDir"));
        return string.Join(" · ", bits);
    }
}

public sealed class FtpUserRow : ObservableObject
{
    public FtpUser Model { get; private set; }
    public FtpUserRow(FtpUser m) { Model = m; }
    public string Name => Model.Name;
    public string Group => string.IsNullOrEmpty(Model.Group) ? "" : Localizer.Format("ftp.user.groupPrefix", Model.Group);
    public string Home => Model.Home;
    public bool Enabled => Model.Enabled;
    public string PermText => Model.UseGroupPermissions && !string.IsNullOrEmpty(Model.Group)
        ? Localizer.T("ftp.perm.inherit") : FtpPermText.Summary(Model.Permissions);
    internal void Replace(FtpUser model) { Model = model; OnPropertyChanged(""); }
}

public sealed class FtpGroupRow : ObservableObject
{
    public FtpGroup Model { get; private set; }
    public FtpGroupRow(FtpGroup m) { Model = m; }
    public string Name => Model.Name;
    public string Home => string.IsNullOrEmpty(Model.Home) ? Localizer.T("ftp.group.homeUnset") : Model.Home!;
    public string PermText => FtpPermText.Summary(Model.Permissions);
    internal void Replace(FtpGroup model) { Model = model; OnPropertyChanged(""); }
}

/// <summary>Persists validated server and account settings as they are edited.</summary>
public sealed class FtpConfigViewModel : LocalizedObject
{
    private readonly FtpServerConfig _cfg;

    private readonly Func<FtpServerConfig, bool> _save;

    public FtpConfigViewModel() : this(FtpConfigStore.Load(), FtpConfigStore.Save) { }

    internal FtpConfigViewModel(FtpServerConfig config, Func<FtpServerConfig, bool> save)
    {
        _cfg = config;
        _save = save;
        foreach (var u in _cfg.Users) Users.Add(new FtpUserRow(u));
        foreach (var g in _cfg.Groups) Groups.Add(new FtpGroupRow(g));

        AddUserCommand = new RelayCommand(_ => AddUser());
        EditUserCommand = new RelayCommand(p => { if (p is FtpUserRow r) EditUser(r); });
        RemoveUserCommand = new RelayCommand(p => { if (p is FtpUserRow r) RemoveUser(r); });

        AddGroupCommand = new RelayCommand(_ => AddGroup());
        EditGroupCommand = new RelayCommand(p => { if (p is FtpGroupRow r) EditGroup(r); });
        RemoveGroupCommand = new RelayCommand(p => { if (p is FtpGroupRow r) RemoveGroup(r); });
    }

    public ObservableCollection<FtpUserRow> Users { get; } = new();
    public ObservableCollection<FtpGroupRow> Groups { get; } = new();
    public bool NoUsers => Users.Count == 0;
    public bool NoGroups => Groups.Count == 0;

    private FtpServerViewModel? _server;
    private bool _startupChanged;
    private (int Port, int ImplicitPort, string Address, string Mode, string? Cert, string? Key, string? Password) _started;

    internal void AttachServer(FtpServerViewModel server)
    {
        _server = server;
        server.PropertyChanged += (_, e) =>
        {
            if (e.PropertyName != nameof(FtpServerViewModel.Running)) return;
            if (server.ActiveConfig is { } active)
            {
                _started = RestartSettings(active);
                _startupChanged = false;
            }
            OnPropertyChanged(nameof(NeedsRestart));
            OnPropertyChanged(nameof(CanRestart));
        };
        RestartCommand = new RelayCommand(_ =>
        {
            if (CanRestart && Dialogs.ConfirmDanger(Localizer.T("ftp.config.restartConfirm"),
                    Localizer.T("ftp.config.restart"), Localizer.T("ftp.config.restart")))
                server.RestartServer();
        });
    }

    private static (int, int, string, string, string?, string?, string?) RestartSettings(FtpServerConfig c) =>
        (c.Port, c.ImplicitTls ? c.ImplicitPort : 0, c.ListenAddress, c.TlsMode,
         c.TlsEnabled ? c.CertPath : null, c.TlsEnabled && IsPemPath(c.CertPath) ? c.KeyPath : null,
         c.TlsEnabled && !IsPemPath(c.CertPath) && c.CertPath != null ? c.CertPassword : null);

    public bool NeedsRestart => _server?.Running == true ? _started != RestartSettings(_cfg) : _startupChanged;
    public bool CanRestart => _server?.Running == true && NeedsRestart;
    public RelayCommand? RestartCommand { get; private set; }

    public string Port { get => _cfg.Port.ToString(); set => SetPort(value, false); }
    public string ImplicitPort { get => _cfg.ImplicitPort.ToString(); set => SetPort(value, true); }
    private void SetPort(string value, bool implicitPort)
    {
        var port = Number(value, 1, 65535, "ftp.config.errPortRange");
        if (implicitPort ? _cfg.ImplicitTls && port == _cfg.Port : _cfg.ImplicitTls && port == _cfg.ImplicitPort)
            throw Invalid("ftp.config.errSamePort");
        if (implicitPort) SaveField(port, _cfg.ImplicitPort, (c, v) => c.ImplicitPort = v, startup: true);
        else SaveField(port, _cfg.Port, (c, v) => c.Port = v, startup: true);
    }

    public string ListenAddress
    {
        get => _cfg.ListenAddress;
        set
        {
            var address = value.Trim();
            if (address != "*" && address.Length != 0 && !IPAddress.TryParse(address, out _))
                throw Invalid("ftp.config.errIp");
            SaveField(address.Length == 0 ? "0.0.0.0" : address, _cfg.ListenAddress, (c, v) => c.ListenAddress = v, startup: true);
        }
    }

    public string TlsMode
    {
        get => _cfg.TlsMode;
        set
        {
            if (value is not ("none" or "explicit" or "implicit")) return;
            if (value == "implicit")
            {
                if (_cfg.ImplicitPort is < 1 or > 65535) throw Invalid("ftp.config.errPortRange");
                if (_cfg.ImplicitPort == _cfg.Port) throw Invalid("ftp.config.errSamePort");
            }
            SaveField(value, _cfg.TlsMode, (c, v) => c.TlsMode = v, startup: true);
            OnPropertyChanged(nameof(TlsEnabled));
            OnPropertyChanged(nameof(ShowImplicitPort));
            OnPropertyChanged(nameof(ShowKey));
        }
    }

    public bool TlsEnabled => _cfg.TlsEnabled;
    public bool ShowImplicitPort => _cfg.ImplicitTls;
    public bool ShowKey => TlsEnabled && IsPemPath(_cfg.CertPath);
    private static bool IsPemPath(string? path) => !string.IsNullOrEmpty(path) &&
        Path.GetExtension(path).ToLowerInvariant() is not (".pfx" or ".p12");

    public bool RequireTls
    {
        get => _cfg.RequireTls;
        set => SaveField(value, _cfg.RequireTls, (c, v) => c.RequireTls = v);
    }

    public string CertPath
    {
        get => _cfg.CertPath ?? "";
        set
        {
            var path = OptionalPath(value, "ftp.config.errCertFile");
            SaveField(path, _cfg.CertPath, (c, v) => c.CertPath = v, startup: true);
            OnPropertyChanged(nameof(ShowKey));
        }
    }

    public string KeyPath
    {
        get => _cfg.KeyPath ?? "";
        set => SaveField(OptionalPath(value, "ftp.config.errKeyFile"), _cfg.KeyPath, (c, v) => c.KeyPath = v, startup: true);
    }

    public string CertPassword
    {
        get => _cfg.CertPassword ?? "";
        set
        {
            if (value == CertPassword) return;
            if (_cfg.CertPath is { } path && !IsPemPath(path))
            {
                try
                {
                    using var certificate = X509CertificateLoader.LoadPkcs12FromFile(path, value, X509KeyStorageFlags.EphemeralKeySet);
                }
                catch (Exception ex) when (ex is CryptographicException or IOException or UnauthorizedAccessException)
                {
                    throw Invalid("ftp.config.errCertPassword");
                }
            }
            SaveField(value.Length == 0 ? null : value, _cfg.CertPassword, (c, v) => c.CertPassword = v, startup: true);
        }
    }

    private static string? OptionalPath(string value, string error)
    {
        var path = NullIfBlank(value);
        if (path == null) return null;
        try { using var file = File.OpenRead(path); }
        catch (Exception ex) when (ex is IOException or ArgumentException or UnauthorizedAccessException or NotSupportedException)
        { throw Invalid(error); }
        return path;
    }

    public string PassiveMin { get => _cfg.PassiveMin.ToString(); set => SetPassive(value, true); }
    public string PassiveMax { get => _cfg.PassiveMax.ToString(); set => SetPassive(value, false); }
    private void SetPassive(string value, bool min)
    {
        var port = Number(value, 1024, 65535, "ftp.config.errPassiveRange");
        if (min ? port > _cfg.PassiveMax : port < _cfg.PassiveMin) throw Invalid("ftp.config.errPassiveOrder");
        if (min) SaveField(port, _cfg.PassiveMin, (c, v) => c.PassiveMin = v);
        else SaveField(port, _cfg.PassiveMax, (c, v) => c.PassiveMax = v);
    }

    public string PassiveExternalIp
    {
        get => _cfg.PassiveExternalIp ?? "";
        set
        {
            var address = NullIfBlank(value);
            if (address != null && (!IPAddress.TryParse(address, out var ip) || ip.AddressFamily != AddressFamily.InterNetwork))
                throw Invalid("ftp.config.errIp");
            SaveField(address, _cfg.PassiveExternalIp, (c, v) => c.PassiveExternalIp = v);
        }
    }

    public string MaxConnections
    {
        get => _cfg.MaxConnections.ToString();
        set => SaveField(Limit(value), _cfg.MaxConnections, (c, v) => c.MaxConnections = v);
    }
    public string MaxConnectionsPerUser
    {
        get => _cfg.MaxConnectionsPerUser.ToString();
        set => SaveField(Limit(value), _cfg.MaxConnectionsPerUser, (c, v) => c.MaxConnectionsPerUser = v);
    }
    public string MaxConnectionsPerIp
    {
        get => _cfg.MaxConnectionsPerIp.ToString();
        set => SaveField(Limit(value), _cfg.MaxConnectionsPerIp, (c, v) => c.MaxConnectionsPerIp = v);
    }

    public bool AllowAnonymous
    {
        get => _cfg.AllowAnonymous;
        set
        {
            if (value) CheckAnonymousHome(_cfg.AnonymousHome);
            SaveField(value, _cfg.AllowAnonymous, (c, v) => c.AllowAnonymous = v);
        }
    }
    public string AnonymousHome
    {
        get => _cfg.AnonymousHome ?? "";
        set
        {
            var path = NullIfBlank(value);
            if (_cfg.AllowAnonymous || path != null) CheckAnonymousHome(path);
            SaveField(path, _cfg.AnonymousHome, (c, v) => c.AnonymousHome = v);
        }
    }
    public bool AnonAllowUpload
    {
        get => _cfg.AnonymousPermissions.HasFlag(FtpPerm.Upload);
        set
        {
            if (value == AnonAllowUpload) return;
            var perms = value ? FtpPerm.ReadOnly | FtpPerm.Upload | FtpPerm.Append | FtpPerm.CreateDir : FtpPerm.ReadOnly;
            SaveField(perms, _cfg.AnonymousPermissions, (c, v) => c.AnonymousPermissions = v);
        }
    }

    private static void CheckAnonymousHome(string? path)
    {
        if (path == null) throw Invalid("ftp.config.errAnonHomeRequired");
        if (!Directory.Exists(path)) throw Invalid("ftp.config.errDirectory");
    }

    private static string? NullIfBlank(string value) => string.IsNullOrWhiteSpace(value) ? null : value.Trim();
    private static ArgumentException Invalid(string key) => new(Localizer.T(key));
    private static int Limit(string value) => Number(value, 0, int.MaxValue, "ftp.config.errLimit");
    private static int Number(string value, int min, int max, string error) =>
        int.TryParse(value, out var parsed) && parsed >= min && parsed <= max ? parsed : throw Invalid(error);

    private void SaveField<T>(T value, T previous, Action<FtpServerConfig, T> apply, bool startup = false)
    {
        if (EqualityComparer<T>.Default.Equals(value, previous)) return;
        if (!Commit(c => apply(c, value), startup)) throw Invalid("ftp.config.errSave");
    }

    private bool Commit(Action<FtpServerConfig> change, bool startup = false)
    {
        var updated = _cfg.Copy();
        change(updated);
        if (!_save(updated)) return false;
        if (startup && RestartSettings(updated) != RestartSettings(_cfg)) _startupChanged = true;
        change(_cfg);
        if (!startup && _server?.ActiveConfig is { } active) change(active);
        OnPropertyChanged(nameof(NeedsRestart));
        OnPropertyChanged(nameof(CanRestart));
        return true;
    }

    internal FtpServerConfig Snapshot() => _cfg.Copy();

    public RelayCommand AddUserCommand { get; }
    public RelayCommand EditUserCommand { get; }
    public RelayCommand RemoveUserCommand { get; }
    public RelayCommand AddGroupCommand { get; }
    public RelayCommand EditGroupCommand { get; }
    public RelayCommand RemoveGroupCommand { get; }

    internal void ClearCertificate()
    {
        if (!Commit(c => { c.CertPath = null; c.KeyPath = null; c.CertPassword = null; }, startup: true))
            throw Invalid("ftp.config.errSave");
        OnPropertyChanged(nameof(CertPath));
        OnPropertyChanged(nameof(KeyPath));
        OnPropertyChanged(nameof(ShowKey));
    }

    internal bool SetUserEnabled(FtpUserRow row, bool enabled)
    {
        var replacement = row.Model.Copy();
        replacement.Enabled = enabled;
        if (!Commit(c => c.Users = c.Users.Select(u => u == row.Model ? replacement : u).ToList())) return false;
        row.Replace(replacement);
        return true;
    }

    private void AddUser()
    {
        var dlg = new FtpUserDialog(null, _cfg.Groups, _cfg.Users.Select(u => u.Name).ToList());
        if (ModalWindow.Show(dlg) != true || dlg.Result is not { } result) return;
        if (!Persist(c => c.Users = [.. c.Users, result], "ftp.config.userAdded", result.Name, "新增用户")) return;
        Users.Add(new FtpUserRow(result));
        OnPropertyChanged(nameof(NoUsers));
    }

    private void EditUser(FtpUserRow row)
    {
        var names = _cfg.Users.Where(u => u != row.Model).Select(u => u.Name).ToList();
        var dlg = new FtpUserDialog(row.Model, _cfg.Groups, names, mounts =>
        {
            var updated = row.Model.Copy();
            updated.Mounts = mounts;
            if (!Commit(c => c.Users = c.Users.Select(u => u == row.Model ? updated : u).ToList())) return false;
            row.Replace(updated);
            return true;
        });
        if (ModalWindow.Show(dlg) != true || dlg.Result is not { } result) return;
        if (Persist(c => c.Users = c.Users.Select(u => u == row.Model ? result : u).ToList(),
            "ftp.config.userEdited", result.Name, "编辑用户")) row.Replace(result);
    }

    private void RemoveUser(FtpUserRow row)
    {
        if (!Dialogs.ConfirmDanger(Localizer.Format("ftp.user.removeConfirm", row.Name), Localizer.T("ftp.user.removeTitle"), Localizer.T("common.delete"))) return;
        if (!Persist(c => c.Users = c.Users.Where(u => u != row.Model).ToList(), "ftp.config.userRemoved", row.Name, "删除用户")) return;
        Users.Remove(row);
        OnPropertyChanged(nameof(NoUsers));
    }

    private void AddGroup()
    {
        var dlg = new FtpGroupDialog(null, _cfg.Groups.Select(g => g.Name).ToList());
        if (ModalWindow.Show(dlg) != true || dlg.Result is not { } result) return;
        if (!Persist(c => c.Groups = [.. c.Groups, result], "ftp.config.groupAdded", result.Name, "新增分组")) return;
        Groups.Add(new FtpGroupRow(result));
        OnPropertyChanged(nameof(NoGroups));
    }

    private void EditGroup(FtpGroupRow row)
    {
        var names = _cfg.Groups.Where(g => g != row.Model).Select(g => g.Name).ToList();
        var dlg = new FtpGroupDialog(row.Model, names, mounts =>
        {
            var updated = row.Model.Copy();
            updated.Mounts = mounts;
            if (!Commit(c => c.Groups = c.Groups.Select(g => g == row.Model ? updated : g).ToList())) return false;
            row.Replace(updated);
            return true;
        });
        if (ModalWindow.Show(dlg) != true || dlg.Result is not { } result) return;
        var users = RenameGroupMembers(row.Name, result.Name);
        if (!Persist(c => { c.Groups = c.Groups.Select(g => g == row.Model ? result : g).ToList(); c.Users = users; },
            "ftp.config.groupEdited", result.Name, "编辑分组")) return;
        row.Replace(result);
        RefreshUserRows(users);
    }

    private void RemoveGroup(FtpGroupRow row)
    {
        if (!Dialogs.ConfirmDanger(Localizer.Format("ftp.group.removeConfirm", row.Name), Localizer.T("ftp.group.removeTitle"), Localizer.T("common.delete"))) return;
        var users = RenameGroupMembers(row.Name, null);
        if (!Persist(c => { c.Groups = c.Groups.Where(g => g != row.Model).ToList(); c.Users = users; },
            "ftp.config.groupRemoved", row.Name, "删除分组")) return;
        Groups.Remove(row);
        RefreshUserRows(users);
        OnPropertyChanged(nameof(NoGroups));
    }

    private List<FtpUser> RenameGroupMembers(string oldName, string? newName) => _cfg.Users.Select(u =>
    {
        if (u.Group != oldName || u.Group == newName) return u;
        var updated = u.Copy();
        updated.Group = newName;
        return updated;
    }).ToList();

    private void RefreshUserRows(List<FtpUser> users)
    {
        for (var i = 0; i < users.Count; i++) Users[i].Replace(users[i]);
    }

    private string? _noteKey;
    private string? _noteName;
    public string Note => _noteKey == null ? "" : _noteName == null
        ? Localizer.T(_noteKey) : Localizer.Format("ftp.config.savedNote", Localizer.Format(_noteKey, _noteName));
    public bool HasSaveError => _noteKey == "ftp.config.errSave";

    private bool Persist(Action<FtpServerConfig> change, string key, string name, string auditAction)
    {
        var saved = Commit(change);
        _noteKey = saved ? key : "ftp.config.errSave";
        _noteName = saved ? name : null;
        OnPropertyChanged(nameof(Note));
        OnPropertyChanged(nameof(HasSaveError));
        if (saved) AuditLog.Action($"FTP：{auditAction} {name}");
        return saved;
    }

    protected override void OnCultureChanged()
    {
        base.OnCultureChanged();
        foreach (var u in Users) u.RaiseAllPropertiesChanged();
        foreach (var g in Groups) g.RaiseAllPropertiesChanged();
    }
}
