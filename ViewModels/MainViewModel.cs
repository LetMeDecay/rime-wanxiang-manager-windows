using System.Collections.ObjectModel;
using System.IO;
using System.Windows;
using WanxiangManager.Models;
using WanxiangManager.Services;

namespace WanxiangManager.ViewModels;

public class MainViewModel : ViewModelBase, IDisposable
{
    private readonly LogService _log;
    private readonly SettingsService _settingsService;
    private readonly RimeEnvironmentService _envService;
    private readonly WeaselControlService _weaselService;
    private readonly ReleaseClientService _releaseClient;
    private readonly BackupService _backupService;
    private readonly UpdateOrchestratorService _orchestrator;
    private readonly ConfigEditorService _configEditor;
    private readonly DiagnosticsService _diagnosticsService;
    private readonly SchedulerService _scheduler;

    private readonly SemaphoreSlim _updateGate = new(1, 1);
    private CancellationTokenSource? _activeUpdateCts;

    public Action<string, string>? NotifyBalloon { get; set; }

    public MainViewModel()
    {
        _log = new LogService();
        _settingsService = new SettingsService(_log);
        _envService = new RimeEnvironmentService(_log);
        _weaselService = new WeaselControlService(_log);
        _releaseClient = new ReleaseClientService(_log);
        _backupService = new BackupService(_log, _weaselService);
        _orchestrator = new UpdateOrchestratorService(_log, _releaseClient, _backupService, _weaselService, _settingsService);
        _configEditor = new ConfigEditorService(_log);
        _diagnosticsService = new DiagnosticsService(_log);
        _scheduler = new SchedulerService(_log, RunScheduledCheckAsync);

        Settings = _settingsService.LoadSettings();
        Settings.StartWithWindows = Win32Helper.IsStartWithWindowsEnabled();
        State = _settingsService.LoadState();

        InitCommands();
        RefreshEnvironment();
        LoadBackups();
        LoadCustomPhrases();
        RunDiagnostics();

        // Sync detected edition on first launch if default
        if (_environment.WanxiangEditionDetected.Contains("Pro", StringComparison.OrdinalIgnoreCase) &&
            Settings.WanxiangEdition == "base")
        {
            Settings.WanxiangEdition = "pro-flypy";
        }

        _scheduler.Start(Settings);
        _log.Info("万象拼音助手已启动。");
    }

    public AppSettings Settings { get; }
    public UpdateState State { get; }
    public ObservableCollection<LogEntry> Logs => _log.Entries;
    public ObservableCollection<ModuleCheckResult> UpdateResults { get; } = new();
    public ObservableCollection<CustomPhraseItem> CustomPhrases { get; } = new();
    public ObservableCollection<BackupSnapshot> Backups { get; } = new();
    public ObservableCollection<DiagnosticItem> Diagnostics { get; } = new();

    public IReadOnlyList<string> ShuangpinOptions => ConfigEditorService.AvailableShuangpinSchemes;

    public IReadOnlyList<string> EditionOptions { get; } = new[]
    {
        "base", "lite", "pure",
        "pro-flypy", "pro-zrm", "pro-moqi", "pro-wx",
        "pro-tiger", "pro-wubi", "pro-hanxin", "pro-shouyou", "pro-shyplus"
    };

    public IReadOnlyList<string> GramLanguageOptions { get; } = new[]
    {
        "wanxiang-lts-zh-hans.gram",
        "wanxiang-lts-zh-hant.gram"
    };

    public IReadOnlyList<DownloadSourcePreference> SourcePreferenceOptions { get; } =
        Enum.GetValues<DownloadSourcePreference>();

    public IReadOnlyList<UpdateScheduleFrequency> FrequencyOptions { get; } =
        Enum.GetValues<UpdateScheduleFrequency>();

    public IReadOnlyList<UpdateApplyMode> ApplyModeOptions { get; } =
        Enum.GetValues<UpdateApplyMode>();

    public IReadOnlyList<WeaselUpdateChannel> WeaselChannelOptions { get; } =
        Enum.GetValues<WeaselUpdateChannel>();

    private int _selectedTabIndex;
    public int SelectedTabIndex
    {
        get => _selectedTabIndex;
        set => SetProperty(ref _selectedTabIndex, value);
    }

    private RimeEnvironment _environment = new();
    public RimeEnvironment Environment
    {
        get => _environment;
        set
        {
            if (SetProperty(ref _environment, value))
            {
                OnPropertyChanged(nameof(ServerStatusText));
                OnPropertyChanged(nameof(GramSummaryText));
                OnPropertyChanged(nameof(NextCheckText));
            }
        }
    }

    public string ServerStatusText => Environment.IsWeaselServerRunning
        ? $"运行中 (PID {Environment.WeaselServerPid})"
        : "已停止";

    public string GramSummaryText => Environment.GramExists
        ? $"{Environment.GramSizeBytes / (1024.0 * 1024):F1} MB（更新于 {Environment.GramLastModified:yyyy-MM-dd}）"
        : "本地缺失";

    public string NextCheckText => SchedulerService.DescribeNextCheck(Settings, State);

    public string LastCheckText => State.LastCheckAt.HasValue
        ? State.LastCheckAt.Value.ToLocalTime().ToString("yyyy-MM-dd HH:mm:ss")
        : "尚未检查";

    private string _weaselLatestDiffText = "尚未检查（点击上方「立即检查更新」）";
    public string WeaselLatestDiffText
    {
        get => _weaselLatestDiffText;
        set => SetProperty(ref _weaselLatestDiffText, value);
    }

    private bool _weaselHasUpdate;
    public bool WeaselHasUpdate
    {
        get => _weaselHasUpdate;
        set => SetProperty(ref _weaselHasUpdate, value);
    }

    private string _weaselReleaseNotesPreview = string.Empty;
    public string WeaselReleaseNotesPreview
    {
        get => _weaselReleaseNotesPreview;
        set => SetProperty(ref _weaselReleaseNotesPreview, value);
    }

    private bool _hasCheckedUpdates;
    public bool HasCheckedUpdates
    {
        get => _hasCheckedUpdates;
        set => SetProperty(ref _hasCheckedUpdates, value);
    }

    // Auto-persisting module toggle wrappers
    public bool UpdateGramEnabled
    {
        get => Settings.UpdateGramEnabled;
        set
        {
            if (Settings.UpdateGramEnabled == value) return;
            Settings.UpdateGramEnabled = value;
            _settingsService.SaveSettings(Settings);
            OnPropertyChanged();
        }
    }

    public bool UpdateDictsEnabled
    {
        get => Settings.UpdateDictsEnabled;
        set
        {
            if (Settings.UpdateDictsEnabled == value) return;
            Settings.UpdateDictsEnabled = value;
            _settingsService.SaveSettings(Settings);
            OnPropertyChanged();
        }
    }

    public bool UpdateSchemaEnabled
    {
        get => Settings.UpdateSchemaEnabled;
        set
        {
            if (Settings.UpdateSchemaEnabled == value) return;
            Settings.UpdateSchemaEnabled = value;
            _settingsService.SaveSettings(Settings);
            OnPropertyChanged();
        }
    }

    public bool UpdateWeaselEnabled
    {
        get => Settings.UpdateWeaselEnabled;
        set
        {
            if (Settings.UpdateWeaselEnabled == value) return;
            Settings.UpdateWeaselEnabled = value;
            _settingsService.SaveSettings(Settings);
            OnPropertyChanged();
        }
    }

    private bool _isBusy;
    public bool IsBusy
    {
        get => _isBusy;
        set => SetProperty(ref _isBusy, value);
    }

    private string _statusMessage = "就绪";
    public string StatusMessage
    {
        get => _statusMessage;
        set => SetProperty(ref _statusMessage, value);
    }

    private double _downloadProgress;
    public double DownloadProgress
    {
        get => _downloadProgress;
        set => SetProperty(ref _downloadProgress, value);
    }

    private string _downloadSpeedText = string.Empty;
    public string DownloadSpeedText
    {
        get => _downloadSpeedText;
        set => SetProperty(ref _downloadSpeedText, value);
    }

    // Quick config fields
    private string _selectedShuangpin = "小鹤双拼";
    public string SelectedShuangpin
    {
        get => _selectedShuangpin;
        set => SetProperty(ref _selectedShuangpin, value);
    }

    private int _pageSize = 6;
    public int PageSize
    {
        get => _pageSize;
        set => SetProperty(ref _pageSize, Math.Clamp(value, 3, 10));
    }

    private int _fontPoint = 16;
    public int FontPoint
    {
        get => _fontPoint;
        set => SetProperty(ref _fontPoint, Math.Clamp(value, 10, 32));
    }

    // New custom phrase input
    private string _newPhraseText = string.Empty;
    public string NewPhraseText
    {
        get => _newPhraseText;
        set => SetProperty(ref _newPhraseText, value);
    }

    private string _newPhraseCode = string.Empty;
    public string NewPhraseCode
    {
        get => _newPhraseCode;
        set => SetProperty(ref _newPhraseCode, value);
    }

    private string _newPhraseWeight = "5";
    public string NewPhraseWeight
    {
        get => _newPhraseWeight;
        set => SetProperty(ref _newPhraseWeight, value);
    }

    private CustomPhraseItem? _selectedPhrase;
    public CustomPhraseItem? SelectedPhrase
    {
        get => _selectedPhrase;
        set => SetProperty(ref _selectedPhrase, value);
    }

    private BackupSnapshot? _selectedBackup;
    public BackupSnapshot? SelectedBackup
    {
        get => _selectedBackup;
        set => SetProperty(ref _selectedBackup, value);
    }

    private bool _backupIncludeGram;
    public bool BackupIncludeGram
    {
        get => _backupIncludeGram;
        set => SetProperty(ref _backupIncludeGram, value);
    }

    // Commands
    public RelayCommand RefreshEnvCommand { get; private set; } = null!;
    public AsyncRelayCommand DeployCommand { get; private set; } = null!;
    public AsyncRelayCommand StartServerCommand { get; private set; } = null!;
    public AsyncRelayCommand StopServerCommand { get; private set; } = null!;
    public AsyncRelayCommand RestartServerCommand { get; private set; } = null!;
    public RelayCommand OpenUserDirCommand { get; private set; } = null!;
    public RelayCommand OpenWeaselDirCommand { get; private set; } = null!;
    public RelayCommand GoToUpdatesTabCommand { get; private set; } = null!;

    public AsyncRelayCommand CheckUpdatesCommand { get; private set; } = null!;
    public AsyncRelayCommand ApplyUpdatesNowCommand { get; private set; } = null!;
    public AsyncRelayCommand ApplyUpdatesWhenIdleCommand { get; private set; } = null!;
    public AsyncRelayCommand ApplySingleModuleCommand { get; private set; } = null!;
    public AsyncRelayCommand UpdateWeaselNowCommand { get; private set; } = null!;
    public RelayCommand CancelUpdateCommand { get; private set; } = null!;

    public AsyncRelayCommand SaveQuickConfigCommand { get; private set; } = null!;
    public RelayCommand AddPhraseCommand { get; private set; } = null!;
    public RelayCommand DeletePhraseCommand { get; private set; } = null!;
    public AsyncRelayCommand SavePhrasesCommand { get; private set; } = null!;

    public AsyncRelayCommand CreateBackupCommand { get; private set; } = null!;
    public AsyncRelayCommand RestoreBackupCommand { get; private set; } = null!;
    public RelayCommand DeleteBackupCommand { get; private set; } = null!;
    public RelayCommand OpenBackupsDirCommand { get; private set; } = null!;

    public RelayCommand RunDiagnosticsCommand { get; private set; } = null!;
    public AsyncRelayCommand FixDiagnosticCommand { get; private set; } = null!;

    public RelayCommand SaveSettingsCommand { get; private set; } = null!;
    public RelayCommand ClearLogsCommand { get; private set; } = null!;
    public RelayCommand OpenLogsDirCommand { get; private set; } = null!;

    private void InitCommands()
    {
        RefreshEnvCommand = new RelayCommand(RefreshEnvironment);
        DeployCommand = new AsyncRelayCommand(() => RunWeaselOpAsync("正在重新部署小狼毫...", ct => _weaselService.DeployAsync(Environment, ct)));
        StartServerCommand = new AsyncRelayCommand(() => RunWeaselOpAsync("正在启动小狼毫服务...", ct => _weaselService.StartServerAsync(Environment, ct)));
        StopServerCommand = new AsyncRelayCommand(() => RunWeaselOpAsync("正在停止小狼毫服务...", ct => _weaselService.StopServerAsync(Environment, ct)));
        RestartServerCommand = new AsyncRelayCommand(() => RunWeaselOpAsync("正在重启小狼毫服务...", ct => _weaselService.RestartServerAsync(Environment, ct)));
        OpenUserDirCommand = new RelayCommand(() => _weaselService.OpenDirectory(Environment.RimeUserDir));
        OpenWeaselDirCommand = new RelayCommand(() => _weaselService.OpenDirectory(Environment.WeaselInstallDir));
        GoToUpdatesTabCommand = new RelayCommand(() => SelectedTabIndex = 1);

        CheckUpdatesCommand = new AsyncRelayCommand(() => CheckUpdatesAsync(isScheduled: false));
        ApplyUpdatesNowCommand = new AsyncRelayCommand(() => ApplySelectedUpdatesAsync(waitForIdle: false));
        ApplyUpdatesWhenIdleCommand = new AsyncRelayCommand(() => ApplySelectedUpdatesAsync(waitForIdle: true));
        ApplySingleModuleCommand = new AsyncRelayCommand(ApplySingleModuleAsync);
        UpdateWeaselNowCommand = new AsyncRelayCommand(UpdateWeaselNowAsync);
        CancelUpdateCommand = new RelayCommand(() => _activeUpdateCts?.Cancel());

        SaveQuickConfigCommand = new AsyncRelayCommand(SaveQuickConfigAsync);
        AddPhraseCommand = new RelayCommand(AddPhrase);
        DeletePhraseCommand = new RelayCommand(DeleteSelectedPhrase);
        SavePhrasesCommand = new AsyncRelayCommand(SavePhrasesAsync);

        CreateBackupCommand = new AsyncRelayCommand(CreateManualBackupAsync);
        RestoreBackupCommand = new AsyncRelayCommand(RestoreSelectedBackupAsync);
        DeleteBackupCommand = new RelayCommand(DeleteSelectedBackup);
        OpenBackupsDirCommand = new RelayCommand(() => _weaselService.OpenDirectory(AppPaths.BackupsDir));

        RunDiagnosticsCommand = new RelayCommand(RunDiagnostics);
        FixDiagnosticCommand = new AsyncRelayCommand(FixDiagnosticAsync);

        SaveSettingsCommand = new RelayCommand(SaveSettings);
        ClearLogsCommand = new RelayCommand(() => _log.ClearMemory());
        OpenLogsDirCommand = new RelayCommand(() => _weaselService.OpenDirectory(AppPaths.LogsDir));
    }

    public void RefreshEnvironment()
    {
        Environment = _envService.Detect(Settings.GramLanguage);
        SelectedShuangpin = ShuangpinOptions.Contains(Environment.ActiveShuangpin)
            ? Environment.ActiveShuangpin
            : "小鹤双拼";
        PageSize = Environment.PageSize;
        FontPoint = Environment.FontPoint;
        OnPropertyChanged(nameof(LastCheckText));
        OnPropertyChanged(nameof(NextCheckText));
    }

    private async Task RunWeaselOpAsync(string busyMsg, Func<CancellationToken, Task<bool>> op)
    {
        IsBusy = true;
        StatusMessage = busyMsg;
        try
        {
            bool ok = await op(CancellationToken.None);
            StatusMessage = ok ? "操作成功" : "操作未完成，请查看日志";
        }
        finally
        {
            IsBusy = false;
            RefreshEnvironment();
        }
    }

    public async Task CheckUpdatesAsync(bool isScheduled)
    {
        if (!await _updateGate.WaitAsync(0))
        {
            if (!isScheduled) _log.Warn("已有更新任务正在执行，请稍候。");
            return;
        }

        _activeUpdateCts = new CancellationTokenSource();
        var ct = _activeUpdateCts.Token;
        IsBusy = true;
        StatusMessage = "正在检查远端最新版本...";

        try
        {
            RefreshEnvironment();
            var results = await _orchestrator.CheckForUpdatesAsync(Environment, Settings, State, ct);
            RunOnUi(() =>
            {
                UpdateResults.Clear();
                foreach (var r in results) UpdateResults.Add(r);
                HasCheckedUpdates = UpdateResults.Count > 0;
                UpdateWeaselDiffSummary(results.FirstOrDefault(r => r.ModuleType == UpdateModuleType.Weasel));
                OnPropertyChanged(nameof(LastCheckText));
                OnPropertyChanged(nameof(NextCheckText));
            });

            var weaselResult = results.FirstOrDefault(r => r.ModuleType == UpdateModuleType.Weasel);
            string weaselBrief = weaselResult == null
                ? ""
                : weaselResult.HasUpdate
                    ? $"小狼毫：{weaselResult.StatusText}"
                    : $"小狼毫：已是最新 (v{Environment.WeaselVersion})";

            var actionable = FilterEnabledUpdates(results);
            var allWithUpdates = results.Where(r => r.HasUpdate).ToList();

            if (actionable.Count > 0)
            {
                var names = string.Join("、", actionable.Select(a => a.DisplayName));
                StatusMessage = string.IsNullOrEmpty(weaselBrief)
                    ? $"发现可用更新: {names}"
                    : $"检查完成｜{weaselBrief}｜可更新: {names}";
                _log.Info(StatusMessage);

                if (isScheduled)
                {
                    if (Settings.ApplyMode == UpdateApplyMode.AutoWhenIdle)
                    {
                        NotifyBalloon?.Invoke("万象拼音助手", $"检测到更新 ({names})，将在后台下载并于空闲时自动应用。");
                        await ExecuteApplyCoreAsync(actionable.Select(a => a.RemoteAsset!).ToList(), waitForIdle: true, ct);
                    }
                    else
                    {
                        NotifyBalloon?.Invoke("发现万象数据更新", $"可更新: {names}，请打开万象助手查看。");
                    }
                }
            }
            else if (allWithUpdates.Count > 0)
            {
                var otherNames = string.Join("、", allWithUpdates.Select(a => $"{a.DisplayName}({a.StatusText})"));
                StatusMessage = $"已勾选模块均为最新｜其他模块可更新: {otherNames}";
                _log.Info(StatusMessage);
            }
            else
            {
                StatusMessage = string.IsNullOrEmpty(weaselBrief)
                    ? "全部模块均为最新版本"
                    : $"全部模块均为最新｜{weaselBrief}";
                _log.Info(StatusMessage);
            }
        }
        catch (OperationCanceledException)
        {
            StatusMessage = "检查更新已取消";
            _log.Warn(StatusMessage);
        }
        catch (Exception ex)
        {
            StatusMessage = $"检查更新失败: {ex.Message}";
            _log.Error("检查更新失败", ex);
        }
        finally
        {
            IsBusy = false;
            _activeUpdateCts?.Dispose();
            _activeUpdateCts = null;
            _updateGate.Release();
        }
    }

    private async Task ApplySelectedUpdatesAsync(bool waitForIdle)
    {
        if (!await _updateGate.WaitAsync(0))
        {
            _log.Warn("已有更新任务正在执行，请稍候。");
            return;
        }

        _activeUpdateCts = new CancellationTokenSource();
        var ct = _activeUpdateCts.Token;
        IsBusy = true;

        try
        {
            if (UpdateResults.Count == 0)
            {
                StatusMessage = "正在先拉取远端版本信息...";
                var results = await _orchestrator.CheckForUpdatesAsync(Environment, Settings, State, ct);
                RunOnUi(() =>
                {
                    UpdateResults.Clear();
                    foreach (var r in results) UpdateResults.Add(r);
                });
            }

            var toApply = FilterEnabledUpdates(UpdateResults)
                .Where(r => r.RemoteAsset != null)
                .Select(r => r.RemoteAsset!)
                .ToList();

            if (toApply.Count == 0)
            {
                var uncheckedWithUpdates = UpdateResults
                    .Where(r => !IsModuleEnabled(r.ModuleType) && r.HasUpdate)
                    .Select(r => r.DisplayName)
                    .ToList();

                StatusMessage = uncheckedWithUpdates.Count > 0
                    ? $"已勾选模块均为最新；未勾选模块有更新：{string.Join("、", uncheckedWithUpdates)}（请勾选或点击对应行「更新」）"
                    : "已勾选的模块均为最新版本，无需重复下载";
                _log.Info(StatusMessage);
                return;
            }

            await ExecuteApplyCoreAsync(toApply, waitForIdle, ct);
            await RefreshUpdateResultsSilentAsync(ct);
        }
        catch (OperationCanceledException)
        {
            StatusMessage = "更新任务已取消";
            _log.Warn(StatusMessage);
        }
        catch (Exception ex)
        {
            StatusMessage = $"更新失败: {ex.Message}";
            _log.Error("应用更新失败", ex);
            NotifyBalloon?.Invoke("万象更新失败", ex.Message);
        }
        finally
        {
            IsBusy = false;
            DownloadProgress = 0;
            DownloadSpeedText = string.Empty;
            _activeUpdateCts?.Dispose();
            _activeUpdateCts = null;
            _updateGate.Release();
            RefreshEnvironment();
            LoadBackups();
            RunDiagnostics();
        }
    }

    private async Task ExecuteApplyCoreAsync(List<RemoteAssetInfo> assets, bool waitForIdle, CancellationToken ct)
    {
        var progress = new Progress<DownloadProgressInfo>(p =>
        {
            DownloadProgress = p.Percentage;
            double speedMb = p.BytesPerSecond / (1024.0 * 1024.0);
            double dlMb = p.DownloadedBytes / (1024.0 * 1024.0);
            double totMb = p.TotalBytes / (1024.0 * 1024.0);
            DownloadSpeedText = $"{p.AssetName}  {dlMb:F1} / {totMb:F1} MB  ({p.Percentage:F1}%  {speedMb:F2} MB/s)";
        });

        await _orchestrator.ApplyUpdatesAsync(
            Environment,
            Settings,
            State,
            assets,
            waitForIdle,
            progress,
            msg => StatusMessage = msg,
            ct);

        NotifyBalloon?.Invoke("万象拼音更新完成", $"已成功更新 {assets.Count} 项数据并重新部署小狼毫。");
    }

    private async Task RunScheduledCheckAsync(CancellationToken ct)
    {
        var interval = SchedulerService.GetInterval(Settings.ScheduleFrequency);
        if (interval == null) return;

        if (State.LastCheckAt.HasValue && DateTimeOffset.Now - State.LastCheckAt.Value < interval.Value)
        {
            return;
        }

        _log.Info("定时任务触发自动检查更新...");
        await CheckUpdatesAsync(isScheduled: true);
    }

    private bool IsModuleEnabled(UpdateModuleType type) => type switch
    {
        UpdateModuleType.Gram => Settings.UpdateGramEnabled,
        UpdateModuleType.Dicts => Settings.UpdateDictsEnabled,
        UpdateModuleType.Schema => Settings.UpdateSchemaEnabled,
        UpdateModuleType.Weasel => Settings.UpdateWeaselEnabled,
        _ => false
    };

    private async Task ApplySingleModuleAsync(object? param)
    {
        if (param is not ModuleCheckResult item || item.RemoteAsset == null)
        {
            StatusMessage = "该模块暂无可用的远端下载信息，请先检查更新";
            return;
        }

        if (item.ModuleType == UpdateModuleType.Weasel)
        {
            await UpdateWeaselNowAsync();
            return;
        }

        if (!await _updateGate.WaitAsync(0))
        {
            _log.Warn("已有更新任务正在执行，请稍候。");
            return;
        }

        _activeUpdateCts = new CancellationTokenSource();
        var ct = _activeUpdateCts.Token;
        IsBusy = true;

        try
        {
            await ExecuteApplyCoreAsync(new List<RemoteAssetInfo> { item.RemoteAsset }, waitForIdle: false, ct);
            await RefreshUpdateResultsSilentAsync(ct);
        }
        catch (OperationCanceledException)
        {
            StatusMessage = "更新任务已取消";
            _log.Warn(StatusMessage);
        }
        catch (Exception ex)
        {
            StatusMessage = $"更新 {item.DisplayName} 失败: {ex.Message}";
            _log.Error($"更新 {item.DisplayName} 失败", ex);
            NotifyBalloon?.Invoke("万象更新失败", ex.Message);
        }
        finally
        {
            IsBusy = false;
            DownloadProgress = 0;
            DownloadSpeedText = string.Empty;
            _activeUpdateCts?.Dispose();
            _activeUpdateCts = null;
            _updateGate.Release();
            RefreshEnvironment();
            LoadBackups();
            RunDiagnostics();
        }
    }

    private async Task RefreshUpdateResultsSilentAsync(CancellationToken ct)
    {
        try
        {
            RefreshEnvironment();
            var latest = await _orchestrator.CheckForUpdatesAsync(Environment, Settings, State, ct);
            RunOnUi(() =>
            {
                UpdateResults.Clear();
                foreach (var r in latest) UpdateResults.Add(r);
                HasCheckedUpdates = UpdateResults.Count > 0;
                UpdateWeaselDiffSummary(latest.FirstOrDefault(r => r.ModuleType == UpdateModuleType.Weasel));
                OnPropertyChanged(nameof(LastCheckText));
                OnPropertyChanged(nameof(NextCheckText));
            });
        }
        catch
        {
            // Keep applied success status even if post-check refresh fails.
        }
    }

    private async Task UpdateWeaselNowAsync()
    {
        if (!await _updateGate.WaitAsync(0))
        {
            _log.Warn("已有更新任务正在执行，请稍候。");
            return;
        }

        _activeUpdateCts = new CancellationTokenSource();
        var ct = _activeUpdateCts.Token;
        IsBusy = true;

        try
        {
            StatusMessage = $"正在检查小狼毫 ({Settings.WeaselChannel}) 最新版本...";
            var asset = await _releaseClient.FetchLatestWeaselAsync(Settings, ct);
            if (asset == null)
            {
                StatusMessage = "未找到可用的小狼毫安装包，请检查网络或代理设置";
                return;
            }

            var progress = new Progress<DownloadProgressInfo>(p =>
            {
                DownloadProgress = p.Percentage;
                double speedMb = p.BytesPerSecond / (1024.0 * 1024.0);
                double dlMb = p.DownloadedBytes / (1024.0 * 1024.0);
                double totMb = p.TotalBytes / (1024.0 * 1024.0);
                DownloadSpeedText = $"{p.AssetName}  {dlMb:F1} / {totMb:F1} MB  ({p.Percentage:F1}%  {speedMb:F2} MB/s)";
            });

            bool ok = await _orchestrator.ApplyWeaselUpdateAsync(
                Environment,
                Settings,
                State,
                asset,
                progress,
                msg => StatusMessage = msg,
                ct);

            if (ok)
            {
                RefreshEnvironment();
                await _weaselService.StartServerAsync(Environment, CancellationToken.None);
                NotifyBalloon?.Invoke("小狼毫更新完成", $"小狼毫已更新 ({asset.AssetName})。");
            }
        }
        catch (OperationCanceledException)
        {
            StatusMessage = "小狼毫更新已取消";
            _log.Warn(StatusMessage);
        }
        catch (Exception ex)
        {
            StatusMessage = $"更新小狼毫失败: {ex.Message}";
            _log.Error("更新小狼毫失败", ex);
            NotifyBalloon?.Invoke("小狼毫更新失败", ex.Message);
        }
        finally
        {
            IsBusy = false;
            DownloadProgress = 0;
            DownloadSpeedText = string.Empty;
            _activeUpdateCts?.Dispose();
            _activeUpdateCts = null;
            _updateGate.Release();
            RefreshEnvironment();
            LoadBackups();
            RunDiagnostics();
        }
    }

    private void UpdateWeaselDiffSummary(ModuleCheckResult? weaselRes)
    {
        if (weaselRes == null || weaselRes.RemoteAsset == null)
        {
            WeaselHasUpdate = false;
            WeaselLatestDiffText = "检查失败（无法连接 GitHub，可配置代理或镜像）";
            WeaselReleaseNotesPreview = string.Empty;
            return;
        }

        var remote = weaselRes.RemoteAsset;
        string pubDate = remote.UpdatedAt.HasValue ? remote.UpdatedAt.Value.ToLocalTime().ToString("yyyy-MM-dd") : "未知日期";
        WeaselHasUpdate = weaselRes.HasUpdate;

        WeaselLatestDiffText = weaselRes.HasUpdate
            ? $"发现新版：{weaselRes.StatusText}（本地 v{Environment.WeaselVersion}，发布于 {pubDate}）"
            : $"已是最新：本地 v{Environment.WeaselVersion}，远端 {remote.TagName}（发布于 {pubDate}）";

        if (!string.IsNullOrWhiteSpace(remote.ReleaseNotes))
        {
            var summaryLines = remote.ReleaseNotes
                .Split(new[] { "\r\n", "\n" }, StringSplitOptions.RemoveEmptyEntries)
                .Select(l => l.Trim())
                .Where(l => !string.IsNullOrWhiteSpace(l))
                .Take(3);
            WeaselReleaseNotesPreview = string.Join(" | ", summaryLines);
        }
        else
        {
            WeaselReleaseNotesPreview = string.Empty;
        }
    }

    private List<ModuleCheckResult> FilterEnabledUpdates(IEnumerable<ModuleCheckResult> results) =>
        results.Where(r => IsModuleEnabled(r.ModuleType) && r.HasUpdate && r.RemoteAsset != null).ToList();

    // Quick Config & Custom Phrases
    private async Task SaveQuickConfigAsync()
    {
        IsBusy = true;
        StatusMessage = "正在备份并保存配置...";
        try
        {
            await _backupService.CreateSnapshotAsync(Environment, "修改常用配置前备份", includeGram: false, Settings.MaxBackupSnapshots);
            _configEditor.SaveQuickSettings(Environment, SelectedShuangpin, PageSize, FontPoint);
            StatusMessage = "配置已保存，正在重新部署小狼毫...";
            await _weaselService.DeployAsync(Environment);
            StatusMessage = "常用配置已保存并重新部署生效！";
        }
        catch (Exception ex)
        {
            StatusMessage = $"保存配置失败: {ex.Message}";
            _log.Error("保存常用配置失败", ex);
        }
        finally
        {
            IsBusy = false;
            RefreshEnvironment();
            LoadBackups();
            RunDiagnostics();
        }
    }

    private void LoadCustomPhrases()
    {
        CustomPhrases.Clear();
        foreach (var item in _configEditor.LoadCustomPhrases(Environment))
        {
            CustomPhrases.Add(item);
        }
    }

    private void AddPhrase()
    {
        if (string.IsNullOrWhiteSpace(NewPhraseText) || string.IsNullOrWhiteSpace(NewPhraseCode))
        {
            StatusMessage = "请输入词条内容和编码";
            return;
        }

        CustomPhrases.Add(new CustomPhraseItem
        {
            Text = NewPhraseText.Trim(),
            Code = NewPhraseCode.Trim(),
            Weight = string.IsNullOrWhiteSpace(NewPhraseWeight) ? "5" : NewPhraseWeight.Trim()
        });

        NewPhraseText = string.Empty;
        NewPhraseCode = string.Empty;
        StatusMessage = "已添加短语到列表（点击「保存并部署」生效）";
    }

    private void DeleteSelectedPhrase()
    {
        if (SelectedPhrase == null) return;
        CustomPhrases.Remove(SelectedPhrase);
        SelectedPhrase = null;
        StatusMessage = "已移除选中短语（点击「保存并部署」生效）";
    }

    private async Task SavePhrasesAsync()
    {
        IsBusy = true;
        StatusMessage = "正在保存 custom_phrase.txt 并部署...";
        try
        {
            await _backupService.CreateSnapshotAsync(Environment, "修改自定义短语前备份", includeGram: false, Settings.MaxBackupSnapshots);
            _configEditor.SaveCustomPhrases(Environment, CustomPhrases);
            await _weaselService.DeployAsync(Environment);
            StatusMessage = "自定义短语已保存并部署生效！";
        }
        catch (Exception ex)
        {
            StatusMessage = $"保存短语失败: {ex.Message}";
            _log.Error("保存自定义短语失败", ex);
        }
        finally
        {
            IsBusy = false;
            LoadBackups();
        }
    }

    // Backups
    private void LoadBackups()
    {
        RunOnUi(() =>
        {
            Backups.Clear();
            foreach (var b in _backupService.ListSnapshots())
            {
                Backups.Add(b);
            }
        });
    }

    private async Task CreateManualBackupAsync()
    {
        IsBusy = true;
        StatusMessage = BackupIncludeGram ? "正在创建完整备份（含约 400MB 大模型）..." : "正在创建配置备份快照...";
        try
        {
            await _backupService.CreateSnapshotAsync(Environment, "手动备份", BackupIncludeGram, Settings.MaxBackupSnapshots);
            StatusMessage = "手动备份快照创建成功！";
        }
        catch (Exception ex)
        {
            StatusMessage = $"创建备份失败: {ex.Message}";
            _log.Error("创建手动备份失败", ex);
        }
        finally
        {
            IsBusy = false;
            LoadBackups();
        }
    }

    private async Task RestoreSelectedBackupAsync()
    {
        if (SelectedBackup == null)
        {
            StatusMessage = "请先在列表中选择一个快照";
            return;
        }

        var confirm = System.Windows.MessageBox.Show(
            $"确定要从快照 [{SelectedBackup.Id}] ({SelectedBackup.Reason}) 回滚吗？\n这将短暂停止小狼毫服务，恢复快照文件并重新部署。",
            "确认回滚",
            MessageBoxButton.YesNo,
            MessageBoxImage.Question);

        if (confirm != MessageBoxResult.Yes) return;

        IsBusy = true;
        StatusMessage = $"正在回滚快照 {SelectedBackup.Id}...";
        try
        {
            bool ok = await _backupService.RestoreSnapshotAsync(Environment, SelectedBackup);
            StatusMessage = ok ? "回滚完成并已重新部署！" : "回滚未完全成功，请查看日志";
        }
        finally
        {
            IsBusy = false;
            RefreshEnvironment();
            LoadCustomPhrases();
            RunDiagnostics();
        }
    }

    private void DeleteSelectedBackup()
    {
        if (SelectedBackup == null) return;
        _backupService.DeleteSnapshot(SelectedBackup);
        LoadBackups();
        StatusMessage = "已删除所选快照";
    }

    // Diagnostics
    public void RunDiagnostics()
    {
        var items = _diagnosticsService.RunDiagnostics(Environment);
        RunOnUi(() =>
        {
            Diagnostics.Clear();
            foreach (var i in items) Diagnostics.Add(i);
        });
    }

    private async Task FixDiagnosticAsync(object? param)
    {
        if (param is not DiagnosticItem item || !item.CanAutoFix) return;

        IsBusy = true;
        StatusMessage = $"正在修复: {item.Title}...";
        try
        {
            await _backupService.CreateSnapshotAsync(Environment, $"诊断修复前备份 ({Path.GetFileName(item.FilePath)})", false, Settings.MaxBackupSnapshots);
            if (_diagnosticsService.TryAutoFix(item))
            {
                await _weaselService.DeployAsync(Environment);
                StatusMessage = "修复完成并已重新部署！";
            }
            else
            {
                StatusMessage = "未能自动修复，请查看日志";
            }
        }
        finally
        {
            IsBusy = false;
            RefreshEnvironment();
            LoadBackups();
            RunDiagnostics();
        }
    }

    // Settings
    public void SaveSettings()
    {
        _settingsService.SaveSettings(Settings);
        try
        {
            Win32Helper.SetStartWithWindows(Settings.StartWithWindows);
        }
        catch (Exception ex)
        {
            _log.Warn($"设置开机自启失败: {ex.Message}");
        }

        _scheduler.Start(Settings);
        OnPropertyChanged(nameof(NextCheckText));
        StatusMessage = "设置已保存并立即生效";
        _log.Info($"已保存应用设置: 定时={Settings.ScheduleFrequency}, 源={Settings.SourcePreference}, 开机自启={Settings.StartWithWindows}");
    }

    private static void RunOnUi(Action action)
    {
        var dispatcher = System.Windows.Application.Current?.Dispatcher;
        if (dispatcher == null || dispatcher.CheckAccess()) action();
        else dispatcher.Invoke(action);
    }

    public void Dispose()
    {
        _scheduler.Dispose();
        _activeUpdateCts?.Cancel();
        _activeUpdateCts?.Dispose();
        _updateGate.Dispose();
    }
}
