namespace WanxiangManager.Models;

public enum UpdateModuleType
{
    Gram,
    Dicts,
    Schema,
    Weasel
}

public class RemoteAssetInfo
{
    public UpdateModuleType ModuleType { get; set; }
    public string SourceName { get; set; } = string.Empty; // "CNB" or "GitHub"
    public string TagName { get; set; } = string.Empty;
    public string AssetName { get; set; } = string.Empty;
    public long SizeBytes { get; set; }
    public string Sha256 { get; set; } = string.Empty;
    public DateTimeOffset? UpdatedAt { get; set; }
    public string DownloadUrl { get; set; } = string.Empty;
    public string ReleaseTitle { get; set; } = string.Empty;
    public string ReleaseNotes { get; set; } = string.Empty;
}

public class ModuleStateRecord
{
    public string TagName { get; set; } = string.Empty;
    public string AssetName { get; set; } = string.Empty;
    public string Sha256 { get; set; } = string.Empty;
    public string FallbackFromPrimarySha256 { get; set; } = string.Empty;
    public long SizeBytes { get; set; }
    public DateTimeOffset? RemoteUpdatedAt { get; set; }
    public DateTimeOffset? LocalAppliedAt { get; set; }
}

public class UpdateState
{
    public DateTimeOffset? LastCheckAt { get; set; }
    public ModuleStateRecord? Gram { get; set; }
    public ModuleStateRecord? Dicts { get; set; }
    public ModuleStateRecord? Schema { get; set; }
    public ModuleStateRecord? Weasel { get; set; }
}

public class ModuleCheckResult
{
    public UpdateModuleType ModuleType { get; set; }
    public string DisplayName { get; set; } = string.Empty;
    public bool HasUpdate { get; set; }
    public string StatusText { get; set; } = "未检查";
    public string LocalSummary { get; set; } = "-";
    public string RemoteSummary { get; set; } = "-";
    public RemoteAssetInfo? RemoteAsset { get; set; }
}
