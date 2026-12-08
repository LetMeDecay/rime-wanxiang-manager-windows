using System.IO;
using System.Text;
using System.Text.RegularExpressions;
using WanxiangManager.Models;

namespace WanxiangManager.Services;

public class DiagnosticsService
{
    private static readonly UTF8Encoding Utf8NoBom = new(encoderShouldEmitUTF8Identifier: false);
    private readonly LogService _log;

    public DiagnosticsService(LogService log)
    {
        _log = log;
    }

    public List<DiagnosticItem> RunDiagnostics(RimeEnvironment env)
    {
        var items = new List<DiagnosticItem>();

        // 1. Weasel installation check
        if (string.IsNullOrEmpty(env.WeaselInstallDir) || !File.Exists(env.WeaselDeployerPath))
        {
            items.Add(new DiagnosticItem
            {
                Severity = DiagnosticSeverity.Error,
                Title = "未检测到小狼毫 (Weasel) 安装目录",
                Detail = "未能定位 WeaselDeployer.exe，请确认小狼毫已正确安装。"
            });
        }
        else
        {
            items.Add(new DiagnosticItem
            {
                Severity = DiagnosticSeverity.Ok,
                Title = $"小狼毫引擎正常 (v{env.WeaselVersion})",
                Detail = $"安装目录: {env.WeaselInstallDir}"
            });
        }

        // 2. WeaselServer running status
        items.Add(env.IsWeaselServerRunning
            ? new DiagnosticItem
            {
                Severity = DiagnosticSeverity.Ok,
                Title = "小狼毫算法服务运行中",
                Detail = $"WeaselServer.exe (PID: {env.WeaselServerPid}) 正在运行。"
            }
            : new DiagnosticItem
            {
                Severity = DiagnosticSeverity.Warning,
                Title = "小狼毫算法服务未运行",
                Detail = "WeaselServer.exe 未启动，可在看板点击「启动服务」。"
            });

        if (!Directory.Exists(env.RimeUserDir))
        {
            items.Add(new DiagnosticItem
            {
                Severity = DiagnosticSeverity.Error,
                Title = "Rime 用户目录不存在",
                Detail = $"路径无效: {env.RimeUserDir}"
            });
            return items;
        }

        // 3. Gram model file check
        if (!env.GramExists)
        {
            items.Add(new DiagnosticItem
            {
                Severity = DiagnosticSeverity.Error,
                Title = $"缺失语法大模型文件 ({env.GramFileName})",
                Detail = "方案配置引用了语法模型，但本地目录不存在该文件，建议前往「更新中心」立即下载。",
                FilePath = env.GramFilePath
            });
        }
        else if (env.GramSizeBytes < 10 * 1024 * 1024)
        {
            items.Add(new DiagnosticItem
            {
                Severity = DiagnosticSeverity.Error,
                Title = $"语法大模型体积异常 ({env.GramSizeBytes / 1024.0:F1} KB)",
                Detail = "正常万象语法模型约 200~450 MB，当前文件可能已损坏或不完整。",
                FilePath = env.GramFilePath
            });
        }
        else
        {
            var ageDays = env.GramLastModified.HasValue
                ? (DateTime.Now - env.GramLastModified.Value).TotalDays
                : 0;
            if (ageDays > 60)
            {
                items.Add(new DiagnosticItem
                {
                    Severity = DiagnosticSeverity.Warning,
                    Title = $"语法大模型已 {(int)ageDays} 天未更新",
                    Detail = $"当前文件大小 {env.GramSizeBytes / (1024.0 * 1024):F1} MB（修改于 {env.GramLastModified:yyyy-MM-dd}），建议检查更新。",
                    FilePath = env.GramFilePath
                });
            }
            else
            {
                items.Add(new DiagnosticItem
                {
                    Severity = DiagnosticSeverity.Ok,
                    Title = $"语法大模型正常 ({env.GramSizeBytes / (1024.0 * 1024):F1} MB)",
                    Detail = $"文件: {env.GramFileName}，修改于 {env.GramLastModified:yyyy-MM-dd HH:mm}",
                    FilePath = env.GramFilePath
                });
            }
        }

        // 4. Duplicate top-level `patch:` key check in *.custom.yaml
        foreach (var file in Directory.GetFiles(env.RimeUserDir, "*.custom.yaml"))
        {
            var lines = File.ReadAllLines(file, Encoding.UTF8);
            int patchCount = lines.Count(l => Regex.IsMatch(l, @"^patch\s*:\s*(#.*)?$"));
            if (patchCount > 1)
            {
                var name = Path.GetFileName(file);
                items.Add(new DiagnosticItem
                {
                    Severity = DiagnosticSeverity.Error,
                    Title = $"{name} 存在 {patchCount} 个重复的顶级 patch: 键",
                    Detail = "YAML 中重复的顶级 patch: 会导致前面的配置块（例如配色方案）被后面的块覆盖失效。可一键自动合并。",
                    FilePath = file,
                    CanAutoFix = true,
                    FixKey = "MERGE_DUPLICATE_PATCH"
                });
            }
        }

        // 5. UTF-8 BOM check on *.yaml files
        var bomFiles = new List<string>();
        foreach (var file in Directory.GetFiles(env.RimeUserDir, "*.yaml"))
        {
            var bytes = new byte[3];
            using (var fs = File.OpenRead(file))
            {
                if (fs.Read(bytes, 0, 3) == 3 && bytes[0] == 0xEF && bytes[1] == 0xBB && bytes[2] == 0xBF)
                {
                    bomFiles.Add(file);
                }
            }
        }

        if (bomFiles.Count > 0)
        {
            foreach (var bf in bomFiles)
            {
                items.Add(new DiagnosticItem
                {
                    Severity = DiagnosticSeverity.Warning,
                    Title = $"{Path.GetFileName(bf)} 包含 UTF-8 BOM 头",
                    Detail = "带 BOM 的 YAML 文件在某些 Rime 部署场景下可能触发解析异常，建议转换为无 BOM 的 UTF-8。",
                    FilePath = bf,
                    CanAutoFix = true,
                    FixKey = "STRIP_UTF8_BOM"
                });
            }
        }
        else
        {
            items.Add(new DiagnosticItem
            {
                Severity = DiagnosticSeverity.Ok,
                Title = "YAML 编码检查通过",
                Detail = "用户目录下所有 .yaml 文件均为无 BOM 编码。"
            });
        }

        return items;
    }

    public bool TryAutoFix(DiagnosticItem item)
    {
        if (!item.CanAutoFix || string.IsNullOrEmpty(item.FilePath) || !File.Exists(item.FilePath))
        {
            return false;
        }

        try
        {
            if (item.FixKey == "MERGE_DUPLICATE_PATCH")
            {
                MergeDuplicatePatchBlocks(item.FilePath);
                _log.Info($"已自动合并 {Path.GetFileName(item.FilePath)} 中的重复 patch: 块。");
                return true;
            }

            if (item.FixKey == "STRIP_UTF8_BOM")
            {
                var content = File.ReadAllText(item.FilePath, Encoding.UTF8);
                File.WriteAllText(item.FilePath, content, Utf8NoBom);
                _log.Info($"已移除 {Path.GetFileName(item.FilePath)} 的 UTF-8 BOM 头。");
                return true;
            }
        }
        catch (Exception ex)
        {
            _log.Error($"自动修复失败 ({item.Title})", ex);
        }

        return false;
    }

    private static void MergeDuplicatePatchBlocks(string path)
    {
        var lines = File.ReadAllLines(path, Encoding.UTF8);
        var output = new List<string>();
        bool seenPatch = false;

        foreach (var line in lines)
        {
            if (Regex.IsMatch(line, @"^patch\s*:\s*(#.*)?$"))
            {
                if (!seenPatch)
                {
                    seenPatch = true;
                    output.Add("patch:");
                }
                else
                {
                    // Skip duplicate top-level `patch:` line so its indented entries merge into the first `patch:` block.
                    continue;
                }
            }
            else
            {
                output.Add(line);
            }
        }

        File.WriteAllLines(path, output, Utf8NoBom);
    }
}
