namespace WanxiangManager.Models;

public enum DownloadSourcePreference
{
    CnbFirst,
    GitHubFirst,
    CnbOnly,
    GitHubOnly
}

public enum UpdateScheduleFrequency
{
    Manual,
    Daily,
    Every3Days,
    Weekly
}

public enum UpdateApplyMode
{
    AutoWhenIdle,
    NotifyOnly
}

public enum WeaselUpdateChannel
{
    Stable,
    Nightly
}

public class AppSettings
{
    // Source & Network
    public DownloadSourcePreference SourcePreference { get; set; } = DownloadSourcePreference.CnbFirst;
    public string ProxyUrl { get; set; } = string.Empty;
    public string GitHubMirrorPrefix { get; set; } = string.Empty;

    // Edition & Variants
    public string WanxiangEdition { get; set; } = "base"; // base, lite, pure, pro-flypy, pro-zrm, pro-moqi, pro-wx, pro-tiger, pro-wubi, pro-hanxin, pro-shouyou, pro-shyplus
    public string GramLanguage { get; set; } = "wanxiang-lts-zh-hans.gram"; // or wanxiang-lts-zh-hant.gram

    // Update Modules
    public bool UpdateGramEnabled { get; set; } = true;
    public bool UpdateDictsEnabled { get; set; } = false;
    public bool UpdateSchemaEnabled { get; set; } = false;
    public bool UpdateWeaselEnabled { get; set; } = false;

    // Weasel Engine Update Options
    public WeaselUpdateChannel WeaselChannel { get; set; } = WeaselUpdateChannel.Stable;
    public bool WeaselSilentInstall { get; set; } = false;

    // Scheduler & Behavior
    public UpdateScheduleFrequency ScheduleFrequency { get; set; } = UpdateScheduleFrequency.Weekly;
    public UpdateApplyMode ApplyMode { get; set; } = UpdateApplyMode.AutoWhenIdle;
    public int IdleThresholdSeconds { get; set; } = 60;
    public bool CheckOnStartup { get; set; } = true;
    public bool StartWithWindows { get; set; } = false;
    public bool MinimizeToTrayOnClose { get; set; } = true;

    // Backups
    public int MaxBackupSnapshots { get; set; } = 10;
    public bool BackupGramBeforeUpdate { get; set; } = true;
}
