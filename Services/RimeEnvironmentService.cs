using System.Diagnostics;
using System.IO;
using System.Text.RegularExpressions;
using Microsoft.Win32;
using WanxiangManager.Models;

namespace WanxiangManager.Services;

public class RimeEnvironmentService
{
    private readonly LogService _log;

    public RimeEnvironmentService(LogService log)
    {
        _log = log;
    }

    public RimeEnvironment Detect(string preferredGramName = "wanxiang-lts-zh-hans.gram")
    {
        var env = new RimeEnvironment();

        // 1. User directory from HKCU\Software\Rime\Weasel -> RimeUserDir
        env.RimeUserDir = DetectRimeUserDir();

        // 2. Weasel installation directory & version
        (env.WeaselInstallDir, env.WeaselVersion) = DetectWeaselInstallDir();

        // 3. Running WeaselServer process
        var procs = Process.GetProcessesByName("WeaselServer");
        if (procs.Length > 0)
        {
            env.IsWeaselServerRunning = true;
            env.WeaselServerPid = procs[0].Id;
            foreach (var p in procs) p.Dispose();
        }

        if (!Directory.Exists(env.RimeUserDir))
        {
            return env;
        }

        // 4. installation.yaml -> rime_version
        var installYaml = Path.Combine(env.RimeUserDir, "installation.yaml");
        if (File.Exists(installYaml))
        {
            var text = File.ReadAllText(installYaml);
            var m = Regex.Match(text, @"^\s*rime_version\s*:\s*([^\r\n#]+)", RegexOptions.Multiline);
            if (m.Success) env.RimeEngineVersion = m.Groups[1].Value.Trim().Trim('"', '\'');
        }

        // 5. Wanxiang version & edition
        var versionTxt = Path.Combine(env.RimeUserDir, "version.txt");
        if (File.Exists(versionTxt))
        {
            env.WanxiangVersion = File.ReadAllText(versionTxt).Trim();
        }

        if (File.Exists(Path.Combine(env.RimeUserDir, "wanxiang_pro.schema.yaml")))
        {
            env.WanxiangEditionDetected = "增强版 (Pro)";
        }
        else if (File.Exists(Path.Combine(env.RimeUserDir, "wanxiang.schema.yaml")))
        {
            env.WanxiangEditionDetected = "标准版 (Base)";
        }

        // 6. Active schema from default.custom.yaml
        var defaultCustom = Path.Combine(env.RimeUserDir, "default.custom.yaml");
        if (File.Exists(defaultCustom))
        {
            var text = File.ReadAllText(defaultCustom);
            var m = Regex.Match(text, @"schema\s*:\s*([A-Za-z0-9_\-]+)");
            if (m.Success) env.ActiveSchema = m.Groups[1].Value.Trim();
        }

        // 7. Shuangpin & page_size from wanxiang.custom.yaml or wanxiang_pro.custom.yaml
        var customSchemaPath = File.Exists(Path.Combine(env.RimeUserDir, "wanxiang_pro.custom.yaml"))
            ? Path.Combine(env.RimeUserDir, "wanxiang_pro.custom.yaml")
            : Path.Combine(env.RimeUserDir, "wanxiang.custom.yaml");

        if (File.Exists(customSchemaPath))
        {
            var text = File.ReadAllText(customSchemaPath);
            var mAlg = Regex.Match(text, @"^\s*-\s*wanxiang_algebra:/(?:base|pro)/([^\r\n#\s]+)", RegexOptions.Multiline);
            if (mAlg.Success)
            {
                env.ActiveShuangpin = mAlg.Groups[1].Value.Trim();
            }
            else
            {
                env.ActiveShuangpin = "全拼 (默认)";
            }

            var mPage = Regex.Match(text, @"^\s*menu/page_size\s*:\s*(\d+)", RegexOptions.Multiline);
            if (mPage.Success && int.TryParse(mPage.Groups[1].Value, out int pageSize))
            {
                env.PageSize = pageSize;
            }
        }

        // 8. Font point from weasel.custom.yaml
        var weaselCustom = Path.Combine(env.RimeUserDir, "weasel.custom.yaml");
        if (File.Exists(weaselCustom))
        {
            var text = File.ReadAllText(weaselCustom);
            var mFont = Regex.Match(text, @"^\s*""?style/font_point""?\s*:\s*(\d+)", RegexOptions.Multiline);
            if (mFont.Success && int.TryParse(mFont.Groups[1].Value, out int fontPt))
            {
                env.FontPoint = fontPt;
            }
        }

        // 9. Gram file info
        var gramName = DetectConfiguredGramName(env.RimeUserDir) ?? preferredGramName;
        env.GramFileName = gramName;
        env.GramFilePath = Path.Combine(env.RimeUserDir, gramName);
        if (File.Exists(env.GramFilePath))
        {
            var fi = new FileInfo(env.GramFilePath);
            env.GramExists = true;
            env.GramSizeBytes = fi.Length;
            env.GramLastModified = fi.LastWriteTime;
        }

        return env;
    }

    private static string DetectRimeUserDir()
    {
        try
        {
            using var key = Registry.CurrentUser.OpenSubKey(@"Software\Rime\Weasel");
            if (key?.GetValue("RimeUserDir") is string dir && !string.IsNullOrWhiteSpace(dir))
            {
                return dir;
            }
        }
        catch
        {
            // Fallback below.
        }

        return Path.Combine(
            Environment.GetFolderPath(Environment.SpecialFolder.ApplicationData),
            "Rime");
    }

    private (string Dir, string Version) DetectWeaselInstallDir()
    {
        var candidates = new List<string>();

        try
        {
            foreach (var root in new[] { Registry.LocalMachine, Registry.CurrentUser })
            {
                foreach (var sub in new[] { @"SOFTWARE\Rime\Weasel", @"SOFTWARE\WOW6432Node\Rime\Weasel" })
                {
                    using var key = root.OpenSubKey(sub);
                    if (key?.GetValue("WeaselRoot") is string r && Directory.Exists(r))
                    {
                        candidates.Add(r);
                    }
                }
            }
        }
        catch (Exception ex)
        {
            _log.Warn($"读取小狼毫注册表安装路径时出现异常: {ex.Message}");
        }

        foreach (var baseDir in new[]
                 {
                     Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.ProgramFiles), "Rime"),
                     Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.ProgramFilesX86), "Rime")
                 })
        {
            if (Directory.Exists(baseDir))
            {
                candidates.AddRange(Directory.GetDirectories(baseDir, "weasel-*"));
            }
        }

        var best = candidates
            .Distinct(StringComparer.OrdinalIgnoreCase)
            .Where(d => File.Exists(Path.Combine(d, "WeaselDeployer.exe")))
            .OrderByDescending(ParseVersionFromDirName)
            .ThenByDescending(Directory.GetLastWriteTimeUtc)
            .FirstOrDefault();

        if (string.IsNullOrEmpty(best))
        {
            return (string.Empty, "未检测到");
        }

        var folderName = Path.GetFileName(best);
        var version = folderName.StartsWith("weasel-", StringComparison.OrdinalIgnoreCase)
            ? folderName["weasel-".Length..]
            : folderName;

        return (best, version);
    }

    private static Version ParseVersionFromDirName(string dir)
    {
        var name = Path.GetFileName(dir);
        var m = Regex.Match(name, @"(\d+\.\d+(?:\.\d+)?)");
        return m.Success && Version.TryParse(m.Groups[1].Value, out var v) ? v : new Version(0, 0);
    }

    private static string? DetectConfiguredGramName(string userDir)
    {
        foreach (var schema in new[] { "wanxiang_pro.schema.yaml", "wanxiang.schema.yaml" })
        {
            var path = Path.Combine(userDir, schema);
            if (!File.Exists(path)) continue;
            var text = File.ReadAllText(path);
            var m = Regex.Match(text, @"^\s*language\s*:\s*([A-Za-z0-9_\-\.]+)", RegexOptions.Multiline);
            if (m.Success)
            {
                var lang = m.Groups[1].Value.Trim();
                return lang.EndsWith(".gram", StringComparison.OrdinalIgnoreCase) ? lang : lang + ".gram";
            }
        }
        return null;
    }
}
