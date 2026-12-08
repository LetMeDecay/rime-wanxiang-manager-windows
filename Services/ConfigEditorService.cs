using System.IO;
using System.Text;
using System.Text.RegularExpressions;
using WanxiangManager.Models;

namespace WanxiangManager.Services;

public class ConfigEditorService
{
    private static readonly UTF8Encoding Utf8NoBom = new(encoderShouldEmitUTF8Identifier: false);
    private readonly LogService _log;

    public static readonly IReadOnlyList<string> AvailableShuangpinSchemes = new[]
    {
        "全拼",
        "小鹤双拼",
        "自然码",
        "微软双拼",
        "搜狗双拼",
        "自然龙",
        "汉心龙",
        "智能ABC",
        "紫光双拼",
        "国标双拼",
        "拼音加加",
        "乱序17"
    };

    public ConfigEditorService(LogService log)
    {
        _log = log;
    }

    public string GetActiveCustomYamlPath(RimeEnvironment env)
    {
        var pro = Path.Combine(env.RimeUserDir, "wanxiang_pro.custom.yaml");
        return File.Exists(pro) ? pro : Path.Combine(env.RimeUserDir, "wanxiang.custom.yaml");
    }

    public void SaveQuickSettings(RimeEnvironment env, string shuangpinScheme, int pageSize, int fontPoint)
    {
        if (!Directory.Exists(env.RimeUserDir))
        {
            throw new DirectoryNotFoundException($"Rime 用户目录不存在: {env.RimeUserDir}");
        }

        // 1. Update wanxiang.custom.yaml (preserving all user comments)
        var customPath = GetActiveCustomYamlPath(env);
        bool isPro = Path.GetFileName(customPath).Equals("wanxiang_pro.custom.yaml", StringComparison.OrdinalIgnoreCase);
        string algebraPrefix = isPro ? "wanxiang_algebra:/pro/" : "wanxiang_algebra:/base/";

        UpdateWanxiangCustomYaml(customPath, algebraPrefix + shuangpinScheme, pageSize);

        // 2. Update weasel.custom.yaml font_point
        var weaselCustomPath = Path.Combine(env.RimeUserDir, "weasel.custom.yaml");
        UpdateWeaselFontPoint(weaselCustomPath, fontPoint);

        _log.Info($"已保存常用配置: 方案={shuangpinScheme}, 候选数={pageSize}, 字体={fontPoint}pt。");
    }

    private static void UpdateWanxiangCustomYaml(string path, string algebraEntry, int pageSize)
    {
        if (!File.Exists(path))
        {
            var fresh =
                "patch:\n" +
                "  speller/algebra:\n" +
                "    __patch:\n" +
                $"      - {algebraEntry}\n" +
                $"  menu/page_size: {pageSize}\n";
            File.WriteAllText(path, fresh, Utf8NoBom);
            return;
        }

        var lines = File.ReadAllLines(path, Encoding.UTF8).ToList();
        bool algebraUpdated = false;
        bool pageSizeUpdated = false;

        for (int i = 0; i < lines.Count; i++)
        {
            if (!algebraUpdated && Regex.IsMatch(lines[i], @"^\s*-\s*wanxiang_algebra:/(?:base|pro)/"))
            {
                var indent = Regex.Match(lines[i], @"^(\s*)").Groups[1].Value;
                lines[i] = $"{indent}- {algebraEntry}";
                algebraUpdated = true;
            }
            else if (!pageSizeUpdated && Regex.IsMatch(lines[i], @"^\s*menu/page_size\s*:"))
            {
                var indent = Regex.Match(lines[i], @"^(\s*)").Groups[1].Value;
                lines[i] = $"{indent}menu/page_size: {pageSize}";
                pageSizeUpdated = true;
            }
        }

        if (!algebraUpdated)
        {
            int patchIdx = lines.FindIndex(l => Regex.IsMatch(l, @"^patch\s*:"));
            if (patchIdx >= 0)
            {
                lines.Insert(patchIdx + 1, $"      - {algebraEntry}");
                lines.Insert(patchIdx + 1, "    __patch:");
                lines.Insert(patchIdx + 1, "  speller/algebra:");
            }
            else
            {
                lines.Add("patch:");
                lines.Add("  speller/algebra:");
                lines.Add("    __patch:");
                lines.Add($"      - {algebraEntry}");
            }
        }

        if (!pageSizeUpdated)
        {
            int patchIdx = lines.FindIndex(l => Regex.IsMatch(l, @"^patch\s*:"));
            if (patchIdx >= 0)
            {
                lines.Insert(patchIdx + 1, $"  menu/page_size: {pageSize}");
            }
            else
            {
                lines.Add($"  menu/page_size: {pageSize}");
            }
        }

        File.WriteAllLines(path, lines, Utf8NoBom);
    }

    private static void UpdateWeaselFontPoint(string path, int fontPoint)
    {
        if (!File.Exists(path))
        {
            var fresh = $"patch:\n  style/font_point: {fontPoint}\n";
            File.WriteAllText(path, fresh, Utf8NoBom);
            return;
        }

        var lines = File.ReadAllLines(path, Encoding.UTF8).ToList();
        bool updated = false;

        for (int i = 0; i < lines.Count; i++)
        {
            if (Regex.IsMatch(lines[i], @"^\s*""?style/font_point""?\s*:"))
            {
                var indent = Regex.Match(lines[i], @"^(\s*)").Groups[1].Value;
                lines[i] = $"{indent}style/font_point: {fontPoint}";
                updated = true;
                break;
            }
        }

        if (!updated)
        {
            int patchIdx = lines.FindLastIndex(l => Regex.IsMatch(l, @"^patch\s*:"));
            if (patchIdx >= 0)
            {
                lines.Insert(patchIdx + 1, $"  style/font_point: {fontPoint}");
            }
            else
            {
                lines.Add("patch:");
                lines.Add($"  style/font_point: {fontPoint}");
            }
        }

        File.WriteAllLines(path, lines, Utf8NoBom);
    }

    public List<CustomPhraseItem> LoadCustomPhrases(RimeEnvironment env)
    {
        var items = new List<CustomPhraseItem>();
        var path = Path.Combine(env.RimeUserDir, "custom_phrase.txt");
        if (!File.Exists(path)) return items;

        foreach (var raw in File.ReadAllLines(path, Encoding.UTF8))
        {
            if (string.IsNullOrWhiteSpace(raw) || raw.TrimStart().StartsWith('#'))
            {
                continue;
            }

            var parts = raw.Split('\t');
            if (parts.Length >= 2)
            {
                items.Add(new CustomPhraseItem
                {
                    Text = parts[0],
                    Code = parts[1],
                    Weight = parts.Length >= 3 ? parts[2] : "5"
                });
            }
        }

        return items;
    }

    public void SaveCustomPhrases(RimeEnvironment env, IEnumerable<CustomPhraseItem> items)
    {
        var path = Path.Combine(env.RimeUserDir, "custom_phrase.txt");
        var headerComments = new List<string>();

        if (File.Exists(path))
        {
            foreach (var raw in File.ReadAllLines(path, Encoding.UTF8))
            {
                if (raw.TrimStart().StartsWith('#') || string.IsNullOrWhiteSpace(raw))
                {
                    headerComments.Add(raw);
                }
                else
                {
                    break;
                }
            }
        }
        else
        {
            headerComments.Add("# Rime custom_phrase.txt (Tab 分隔: 词条<TAB>编码<TAB>权重)");
        }

        var output = new List<string>(headerComments);
        foreach (var item in items)
        {
            if (string.IsNullOrWhiteSpace(item.Text) || string.IsNullOrWhiteSpace(item.Code))
            {
                continue;
            }
            var weight = string.IsNullOrWhiteSpace(item.Weight) ? "5" : item.Weight.Trim();
            output.Add($"{item.Text.Trim()}\t{item.Code.Trim()}\t{weight}");
        }

        File.WriteAllLines(path, output, Utf8NoBom);
        _log.Info($"已保存自定义短语 ({output.Count - headerComments.Count} 条) 到 custom_phrase.txt。");
    }
}
