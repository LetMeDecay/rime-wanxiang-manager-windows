namespace WanxiangManager.Models;

public class RimeEnvironment
{
    public string RimeUserDir { get; set; } = string.Empty;
    public string WeaselInstallDir { get; set; } = string.Empty;
    public string WeaselVersion { get; set; } = "未知";
    public string RimeEngineVersion { get; set; } = "未知";
    public bool IsWeaselServerRunning { get; set; }
    public int? WeaselServerPid { get; set; }

    public string WanxiangVersion { get; set; } = "未检测到";
    public string WanxiangEditionDetected { get; set; } = "未知";
    public string ActiveSchema { get; set; } = "未知";
    public string ActiveShuangpin { get; set; } = "未知";
    public int PageSize { get; set; } = 5;
    public int FontPoint { get; set; } = 14;

    public string GramFileName { get; set; } = "wanxiang-lts-zh-hans.gram";
    public string GramFilePath { get; set; } = string.Empty;
    public bool GramExists { get; set; }
    public long GramSizeBytes { get; set; }
    public DateTime? GramLastModified { get; set; }

    public string WeaselServerPath => string.IsNullOrEmpty(WeaselInstallDir)
        ? string.Empty
        : System.IO.Path.Combine(WeaselInstallDir, "WeaselServer.exe");

    public string WeaselDeployerPath => string.IsNullOrEmpty(WeaselInstallDir)
        ? string.Empty
        : System.IO.Path.Combine(WeaselInstallDir, "WeaselDeployer.exe");
}
