using System.Windows;
using OwOWinDeployer.App.Services.Clip;
using OwOWinDeployer.Core.I18n;

namespace OwOWinDeployer.App.ViewModels.Clip;

public sealed class ClipSettingsViewModel : LocalizedObject
{
    private readonly ClipSyncManager _manager;

    public ClipSettingsViewModel(ClipSyncManager manager)
    {
        _manager = manager;
        SaveCommand = new RelayCommand(_ => Save());
        Load(manager.Config);
    }

    private string _deviceName = "";
    public string DeviceName { get => _deviceName; set => Set(ref _deviceName, value); }

    private bool _autoApply;
    public bool AutoApply { get => _autoApply; set => Set(ref _autoApply, value); }

    private bool _shareFiles;
    public bool ShareFiles { get => _shareFiles; set => Set(ref _shareFiles, value); }

    private bool _sendFilesOnCopy;
    public bool SendFilesOnCopy
    {
        get => _sendFilesOnCopy;
        set { if (value) SetFileMode(true); }
    }

    public bool SendFilesOnPaste
    {
        get => !_sendFilesOnCopy;
        set { if (value) SetFileMode(false); }
    }

    private void SetFileMode(bool onCopy)
    {
        if (Set(ref _sendFilesOnCopy, onCopy, nameof(SendFilesOnCopy)))
            OnPropertyChanged(nameof(SendFilesOnPaste));
    }

    private bool _persistHistory;
    public bool PersistHistory { get => _persistHistory; set => Set(ref _persistHistory, value); }

    private string _historyLimitText = "";
    public string HistoryLimitText { get => _historyLimitText; set => Set(ref _historyLimitText, value); }

    private string _maxImageMbText = "";
    public string MaxImageMbText { get => _maxImageMbText; set => Set(ref _maxImageMbText, value); }

    public string CapInfo => Localizer.Format("clip.settings.capInfo", LinkEdition.MaxDevices);

    public RelayCommand SaveCommand { get; }

    private void Load(ClipSyncConfig c)
    {
        DeviceName = c.DeviceName;
        AutoApply = c.AutoApplyToLocal;
        ShareFiles = c.ShareFiles;
        SetFileMode(c.SendFilesOnCopy);
        PersistHistory = c.PersistHistory;
        HistoryLimitText = c.HistoryLimit.ToString();
        MaxImageMbText = Math.Max(1, c.MaxImageBytes / (1024 * 1024)).ToString();
    }

    private void Save()
    {
        var name = DeviceName.Trim();
        if (name.Length == 0) { Warn(Localizer.T("clip.settings.nameRequired")); return; }
        int.TryParse(HistoryLimitText.Trim(), out var limit);
        int.TryParse(MaxImageMbText.Trim(), out var mb);

        var cfg = _manager.Config.Clone();
        cfg.DeviceName = name;
        cfg.AutoApplyToLocal = AutoApply;
        cfg.ShareFiles = ShareFiles;
        cfg.SendFilesOnCopy = SendFilesOnCopy;
        cfg.PersistHistory = PersistHistory;
        cfg.HistoryLimit = Math.Clamp(limit <= 0 ? 100 : limit, 1, 5000);
        cfg.MaxImageBytes = Math.Clamp(mb <= 0 ? 4 : mb, 1, 16) * 1024 * 1024;
        _manager.UpdateConfig(cfg, out var historyRemoved);
        Load(cfg);
        AuditLog.Action($"\u526a\u8d34\u677f\u5171\u4eab\u8bbe\u7f6e\u5df2\u4fdd\u5b58 \u00b7 {name}");
        var message = Localizer.T(historyRemoved ? "clip.settings.saved" : "clip.log.historyCleanupFailed");
        Dialogs.Show(message, Localizer.T("clip.tab.settings"), MessageBoxButton.OK,
            historyRemoved ? MessageBoxImage.Information : MessageBoxImage.Warning);
    }

    private static void Warn(string m) => Dialogs.Show(m, Localizer.T("clip.tab.settings"), MessageBoxButton.OK, MessageBoxImage.Warning);
}
