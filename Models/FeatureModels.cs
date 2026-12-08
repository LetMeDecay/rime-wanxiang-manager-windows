namespace WanxiangManager.Models;

public class CustomPhraseItem
{
    public string Text { get; set; } = string.Empty;
    public string Code { get; set; } = string.Empty;
    public string Weight { get; set; } = "5";
}

public enum DiagnosticSeverity
{
    Ok,
    Warning,
    Error
}

public class DiagnosticItem
{
    public DiagnosticSeverity Severity { get; set; }
    public string Title { get; set; } = string.Empty;
    public string Detail { get; set; } = string.Empty;
    public string FilePath { get; set; } = string.Empty;
    public bool CanAutoFix { get; set; }
    public string FixKey { get; set; } = string.Empty;

    public string SeverityLabel => Severity switch
    {
        DiagnosticSeverity.Ok => "正常",
        DiagnosticSeverity.Warning => "警告",
        DiagnosticSeverity.Error => "异常",
        _ => "信息"
    };
}

public class BackupSnapshot
{
    public string Id { get; set; } = string.Empty;
    public DateTime CreatedAt { get; set; }
    public string Reason { get; set; } = string.Empty;
    public int FileCount { get; set; }
    public long TotalBytes { get; set; }
    public bool IncludesGram { get; set; }
    public string DirectoryPath { get; set; } = string.Empty;

    public string CreatedAtText => CreatedAt.ToString("yyyy-MM-dd HH:mm:ss");
    public string SizeText => TotalBytes >= 1024L * 1024 * 1024
        ? $"{TotalBytes / (1024.0 * 1024 * 1024):F2} GB"
        : TotalBytes >= 1024L * 1024
            ? $"{TotalBytes / (1024.0 * 1024):F1} MB"
            : $"{TotalBytes / 1024.0:F1} KB";
}

public class LogEntry
{
    public DateTime Timestamp { get; set; } = DateTime.Now;
    public string Level { get; set; } = "INFO";
    public string Message { get; set; } = string.Empty;
    public string Formatted => $"[{Timestamp:HH:mm:ss}] [{Level}] {Message}";
}
