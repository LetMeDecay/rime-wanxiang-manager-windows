using System.IO;
using System.Net;
using System.Net.Http;
using System.Net.Http.Headers;
using System.Security.Cryptography;
using System.Text.Json;
using WanxiangManager.Models;

namespace WanxiangManager.Services;

public record DownloadProgressInfo(
    string AssetName,
    long DownloadedBytes,
    long TotalBytes,
    double BytesPerSecond,
    double Percentage);

public class ReleaseClientService
{
    private const string CnbBase = "https://cnb.cool";
    private const string CnbReleasesUrl = "https://cnb.cool/amzxyz/rime-wanxiang/-/releases?page=1&page_size=10";
    private const string CnbModelTagUrl = "https://cnb.cool/amzxyz/rime-wanxiang/-/releases/tags/model";

    private const string GhModelTagUrl = "https://api.github.com/repos/amzxyz/rime-wanxiang-data/releases/tags/LTS";
    private const string GhSchemaLatestUrl = "https://api.github.com/repos/amzxyz/rime-wanxiang/releases/latest";
    private const string GhDictsNightlyUrl = "https://api.github.com/repos/amzxyz/rime-wanxiang/releases/tags/dict-nightly";
    private const string GhWeaselReleasesUrl = "https://api.github.com/repos/rime/weasel/releases?per_page=5";

    private readonly LogService _log;

    public ReleaseClientService(LogService log)
    {
        _log = log;
    }

    public static (string SchemaAssetName, string DictsAssetName) ResolveEditionAssetNames(string edition)
    {
        return edition.ToLowerInvariant() switch
        {
            "lite" => ("rime-wanxiang-lite.zip", "lite-dicts.zip"),
            "pure" => ("rime-wanxiang-pure.zip", "pure-dicts.zip"),
            "pro-wx" => ("rime-wanxiang-wx-fuzhu.zip", "pro-wx-fuzhu-dicts.zip"),
            "pro-moqi" => ("rime-wanxiang-moqi-fuzhu.zip", "pro-moqi-fuzhu-dicts.zip"),
            "pro-flypy" => ("rime-wanxiang-flypy-fuzhu.zip", "pro-flypy-fuzhu-dicts.zip"),
            "pro-zrm" => ("rime-wanxiang-zrm-fuzhu.zip", "pro-zrm-fuzhu-dicts.zip"),
            "pro-tiger" => ("rime-wanxiang-tiger-fuzhu.zip", "pro-tiger-fuzhu-dicts.zip"),
            "pro-wubi" => ("rime-wanxiang-wubi-fuzhu.zip", "pro-wubi-fuzhu-dicts.zip"),
            "pro-hanxin" => ("rime-wanxiang-hanxin-fuzhu.zip", "pro-hanxin-fuzhu-dicts.zip"),
            "pro-shouyou" => ("rime-wanxiang-shouyou-fuzhu.zip", "pro-shouyou-fuzhu-dicts.zip"),
            "pro-shyplus" => ("rime-wanxiang-shyplus-fuzhu.zip", "pro-shyplus-fuzhu-dicts.zip"),
            _ => ("rime-wanxiang-base.zip", "base-dicts.zip")
        };
    }

    private HttpClient CreateHttpClient(AppSettings settings, TimeSpan timeout)
    {
        var handler = new HttpClientHandler
        {
            AllowAutoRedirect = true,
            AutomaticDecompression = DecompressionMethods.GZip | DecompressionMethods.Deflate
        };

        if (!string.IsNullOrWhiteSpace(settings.ProxyUrl))
        {
            handler.Proxy = new WebProxy(settings.ProxyUrl.Trim());
            handler.UseProxy = true;
        }

        var client = new HttpClient(handler)
        {
            Timeout = timeout
        };
        client.DefaultRequestHeaders.UserAgent.ParseAdd("WanxiangManager/1.0");
        return client;
    }

    public async Task<Dictionary<UpdateModuleType, RemoteAssetInfo>> FetchLatestAssetsAsync(
        AppSettings settings,
        CancellationToken ct = default)
    {
        var sources = settings.SourcePreference switch
        {
            DownloadSourcePreference.CnbFirst => new[] { "CNB", "GitHub" },
            DownloadSourcePreference.GitHubFirst => new[] { "GitHub", "CNB" },
            DownloadSourcePreference.CnbOnly => new[] { "CNB" },
            DownloadSourcePreference.GitHubOnly => new[] { "GitHub" },
            _ => new[] { "CNB", "GitHub" }
        };

        var result = new Dictionary<UpdateModuleType, RemoteAssetInfo>();
        Exception? lastError = null;

        foreach (var source in sources)
        {
            try
            {
                _log.Info($"正在从 {source} 源获取万象最新版本信息...");
                var fetched = source == "CNB"
                    ? await FetchFromCnbAsync(settings, ct)
                    : await FetchFromGitHubAsync(settings, ct);

                foreach (var kv in fetched)
                {
                    result.TryAdd(kv.Key, kv.Value);
                }

                if (result.Count == 3)
                {
                    break;
                }
            }
            catch (Exception ex) when (ex is not OperationCanceledException)
            {
                lastError = ex;
                _log.Warn($"从 {source} 获取版本信息失败: {ex.Message}");
            }
        }

        if (result.Count == 0 && lastError != null)
        {
            throw new InvalidOperationException($"所有下载源均查询失败: {lastError.Message}", lastError);
        }

        // Also check Rime Weasel releases from GitHub (non-fatal if GitHub is unreachable)
        try
        {
            var weasel = await FetchLatestWeaselAsync(settings, ct);
            if (weasel != null)
            {
                result[UpdateModuleType.Weasel] = weasel;
            }
        }
        catch (Exception ex) when (ex is not OperationCanceledException)
        {
            _log.Warn($"检查小狼毫 (Weasel) 版本失败: {ex.Message}");
        }

        return result;
    }

    public async Task<RemoteAssetInfo?> FetchLatestWeaselAsync(
        AppSettings settings,
        CancellationToken ct = default)
    {
        using var client = CreateHttpClient(settings, TimeSpan.FromSeconds(25));
        client.DefaultRequestHeaders.Accept.Add(new MediaTypeWithQualityHeaderValue("application/vnd.github+json"));

        _log.Info($"正在查询 Rime 小狼毫最新版本 ({settings.WeaselChannel})...");
        var json = await client.GetStringAsync(GhWeaselReleasesUrl, ct);
        using var doc = JsonDocument.Parse(json);
        if (doc.RootElement.ValueKind != JsonValueKind.Array)
        {
            return null;
        }

        JsonElement? chosen = null;
        foreach (var rel in doc.RootElement.EnumerateArray())
        {
            bool pre = rel.TryGetProperty("prerelease", out var p) && p.GetBoolean();
            bool draft = rel.TryGetProperty("draft", out var d) && d.GetBoolean();
            if (draft) continue;

            if (settings.WeaselChannel == WeaselUpdateChannel.Nightly)
            {
                if (pre)
                {
                    chosen = rel;
                    break;
                }
            }
            else
            {
                if (!pre)
                {
                    chosen = rel;
                    break;
                }
            }
        }

        if (!chosen.HasValue)
        {
            return null;
        }

        var releaseObj = chosen.Value;
        if (!releaseObj.TryGetProperty("assets", out var assets) || assets.ValueKind != JsonValueKind.Array)
        {
            return null;
        }

        var tagName = releaseObj.TryGetProperty("tag_name", out var tn) ? tn.GetString() ?? "" : "";
        var releaseTitle = releaseObj.TryGetProperty("name", out var rname) ? rname.GetString() ?? "" : "";
        var releaseBody = releaseObj.TryGetProperty("body", out var rbody) ? rbody.GetString() ?? "" : "";

        foreach (var a in assets.EnumerateArray())
        {
            var name = a.TryGetProperty("name", out var n) ? n.GetString() ?? "" : "";
            if (!name.StartsWith("weasel-", StringComparison.OrdinalIgnoreCase) ||
                !name.EndsWith("-installer.exe", StringComparison.OrdinalIgnoreCase))
            {
                continue;
            }

            var url = a.TryGetProperty("browser_download_url", out var bdu) ? bdu.GetString() ?? "" : "";
            if (!string.IsNullOrWhiteSpace(settings.GitHubMirrorPrefix) && !string.IsNullOrWhiteSpace(url))
            {
                url = settings.GitHubMirrorPrefix.TrimEnd('/') + "/" + url;
            }

            string sha256 = "";
            if (a.TryGetProperty("digest", out var dig) && dig.ValueKind == JsonValueKind.String)
            {
                var raw = dig.GetString() ?? "";
                if (raw.StartsWith("sha256:", StringComparison.OrdinalIgnoreCase))
                {
                    sha256 = raw["sha256:".Length..].Trim().ToLowerInvariant();
                }
            }

            long size = a.TryGetProperty("size", out var sz) ? sz.GetInt64() : 0;
            DateTimeOffset? updatedAt = null;
            if (a.TryGetProperty("updated_at", out var ua) && DateTimeOffset.TryParse(ua.GetString(), out var parsed))
            {
                updatedAt = parsed;
            }

            return new RemoteAssetInfo
            {
                ModuleType = UpdateModuleType.Weasel,
                SourceName = settings.WeaselChannel == WeaselUpdateChannel.Nightly ? "GitHub Nightly" : "GitHub",
                TagName = tagName,
                AssetName = name,
                SizeBytes = size,
                Sha256 = sha256,
                UpdatedAt = updatedAt,
                DownloadUrl = url,
                ReleaseTitle = releaseTitle,
                ReleaseNotes = releaseBody
            };
        }

        return null;
    }

    private async Task<Dictionary<UpdateModuleType, RemoteAssetInfo>> FetchFromCnbAsync(
        AppSettings settings,
        CancellationToken ct)
    {
        var found = new Dictionary<UpdateModuleType, RemoteAssetInfo>();
        var (schemaAsset, dictsAsset) = ResolveEditionAssetNames(settings.WanxiangEdition);
        var gramAsset = string.IsNullOrWhiteSpace(settings.GramLanguage)
            ? "wanxiang-lts-zh-hans.gram"
            : settings.GramLanguage;

        using var client = CreateHttpClient(settings, TimeSpan.FromSeconds(20));
        client.DefaultRequestHeaders.Accept.Add(new MediaTypeWithQualityHeaderValue("application/json"));

        // 1. Fetch model release (`tags/model`)
        try
        {
            var modelJson = await client.GetStringAsync(CnbModelTagUrl, ct);
            using var doc = JsonDocument.Parse(modelJson);
            var asset = FindCnbAsset(doc.RootElement, gramAsset, UpdateModuleType.Gram);
            if (asset != null) found[UpdateModuleType.Gram] = asset;
        }
        catch (Exception ex) when (ex is not OperationCanceledException)
        {
            _log.Warn($"CNB 语法模型接口查询失败: {ex.Message}");
        }

        // 2. Fetch releases list for Schema (is_latest) and Dicts (v1.0.0 rolling preview)
        try
        {
            var listJson = await client.GetStringAsync(CnbReleasesUrl, ct);
            using var doc = JsonDocument.Parse(listJson);
            if (doc.RootElement.ValueKind == JsonValueKind.Array)
            {
                JsonElement? latestStable = null;
                JsonElement? rolling = null;

                foreach (var rel in doc.RootElement.EnumerateArray())
                {
                    var tag = rel.TryGetProperty("tag_name", out var t) ? t.GetString() ?? "" : "";
                    bool isLatest = rel.TryGetProperty("is_latest", out var il) && il.GetBoolean();
                    bool pre = rel.TryGetProperty("prerelease", out var pr) && pr.GetBoolean();

                    if (tag.Equals("v1.0.0", StringComparison.OrdinalIgnoreCase) || pre)
                    {
                        rolling ??= rel;
                    }
                    else if (isLatest || (latestStable == null && !tag.Equals("model", StringComparison.OrdinalIgnoreCase)))
                    {
                        latestStable = rel;
                    }
                }

                if (latestStable.HasValue)
                {
                    var schema = FindCnbAsset(latestStable.Value, schemaAsset, UpdateModuleType.Schema)
                                 ?? FindCnbAsset(latestStable.Value, schemaAsset.Replace("rime-wanxiang-", "rime-wanxiang-pro-"), UpdateModuleType.Schema);
                    if (schema != null) found[UpdateModuleType.Schema] = schema;
                }

                if (rolling.HasValue)
                {
                    var dicts = FindCnbAsset(rolling.Value, dictsAsset, UpdateModuleType.Dicts);
                    if (dicts != null) found[UpdateModuleType.Dicts] = dicts;
                }
            }
        }
        catch (Exception ex) when (ex is not OperationCanceledException)
        {
            _log.Warn($"CNB 方案/词库接口查询失败: {ex.Message}");
        }

        return found;
    }

    private static RemoteAssetInfo? FindCnbAsset(JsonElement releaseObj, string targetName, UpdateModuleType type)
    {
        if (!releaseObj.TryGetProperty("assets", out var assets) || assets.ValueKind != JsonValueKind.Array)
        {
            return null;
        }

        var tagName = releaseObj.TryGetProperty("tag_name", out var tn) ? tn.GetString() ?? "" : "";

        foreach (var a in assets.EnumerateArray())
        {
            var name = a.TryGetProperty("name", out var n) ? n.GetString() ?? "" : "";
            if (!name.Equals(targetName, StringComparison.OrdinalIgnoreCase)) continue;

            string downloadUrl = "";
            if (a.TryGetProperty("browser_download_url", out var bdu) && !string.IsNullOrWhiteSpace(bdu.GetString()))
            {
                downloadUrl = bdu.GetString()!;
            }
            else if (a.TryGetProperty("path", out var p) && !string.IsNullOrWhiteSpace(p.GetString()))
            {
                downloadUrl = CnbBase + p.GetString()!;
            }

            string sha256 = "";
            if (a.TryGetProperty("hash_algo", out var ha) &&
                string.Equals(ha.GetString(), "sha256", StringComparison.OrdinalIgnoreCase) &&
                a.TryGetProperty("hash_value", out var hv))
            {
                sha256 = (hv.GetString() ?? "").Trim().ToLowerInvariant();
            }

            long size = a.TryGetProperty("size", out var sz) ? sz.GetInt64() : 0;
            DateTimeOffset? updatedAt = null;
            if (a.TryGetProperty("updated_at", out var ua) && DateTimeOffset.TryParse(ua.GetString(), out var parsed))
            {
                updatedAt = parsed;
            }

            return new RemoteAssetInfo
            {
                ModuleType = type,
                SourceName = "CNB",
                TagName = tagName,
                AssetName = name,
                SizeBytes = size,
                Sha256 = sha256,
                UpdatedAt = updatedAt,
                DownloadUrl = downloadUrl
            };
        }

        return null;
    }

    private async Task<Dictionary<UpdateModuleType, RemoteAssetInfo>> FetchFromGitHubAsync(
        AppSettings settings,
        CancellationToken ct)
    {
        var found = new Dictionary<UpdateModuleType, RemoteAssetInfo>();
        var (schemaAsset, dictsAsset) = ResolveEditionAssetNames(settings.WanxiangEdition);
        var gramAsset = string.IsNullOrWhiteSpace(settings.GramLanguage)
            ? "wanxiang-lts-zh-hans.gram"
            : settings.GramLanguage;

        using var client = CreateHttpClient(settings, TimeSpan.FromSeconds(25));
        client.DefaultRequestHeaders.Accept.Add(new MediaTypeWithQualityHeaderValue("application/vnd.github+json"));

        // 1. Model (LTS tag)
        try
        {
            var json = await client.GetStringAsync(GhModelTagUrl, ct);
            using var doc = JsonDocument.Parse(json);
            var asset = FindGitHubAsset(doc.RootElement, gramAsset, UpdateModuleType.Gram, settings.GitHubMirrorPrefix);
            if (asset != null) found[UpdateModuleType.Gram] = asset;
        }
        catch (Exception ex) when (ex is not OperationCanceledException)
        {
            _log.Warn($"GitHub 语法模型接口查询失败: {ex.Message}");
        }

        // 2. Dicts (dict-nightly tag)
        try
        {
            var json = await client.GetStringAsync(GhDictsNightlyUrl, ct);
            using var doc = JsonDocument.Parse(json);
            var asset = FindGitHubAsset(doc.RootElement, dictsAsset, UpdateModuleType.Dicts, settings.GitHubMirrorPrefix);
            if (asset != null) found[UpdateModuleType.Dicts] = asset;
        }
        catch (Exception ex) when (ex is not OperationCanceledException)
        {
            _log.Warn($"GitHub 词库接口查询失败: {ex.Message}");
        }

        // 3. Schema (latest stable)
        try
        {
            var json = await client.GetStringAsync(GhSchemaLatestUrl, ct);
            using var doc = JsonDocument.Parse(json);
            var asset = FindGitHubAsset(doc.RootElement, schemaAsset, UpdateModuleType.Schema, settings.GitHubMirrorPrefix)
                        ?? FindGitHubAsset(doc.RootElement, schemaAsset.Replace("rime-wanxiang-", "rime-wanxiang-pro-"), UpdateModuleType.Schema, settings.GitHubMirrorPrefix);
            if (asset != null) found[UpdateModuleType.Schema] = asset;
        }
        catch (Exception ex) when (ex is not OperationCanceledException)
        {
            _log.Warn($"GitHub 方案接口查询失败: {ex.Message}");
        }

        return found;
    }

    private static RemoteAssetInfo? FindGitHubAsset(
        JsonElement releaseObj,
        string targetName,
        UpdateModuleType type,
        string mirrorPrefix)
    {
        if (!releaseObj.TryGetProperty("assets", out var assets) || assets.ValueKind != JsonValueKind.Array)
        {
            return null;
        }

        var tagName = releaseObj.TryGetProperty("tag_name", out var tn) ? tn.GetString() ?? "" : "";

        foreach (var a in assets.EnumerateArray())
        {
            var name = a.TryGetProperty("name", out var n) ? n.GetString() ?? "" : "";
            if (!name.Equals(targetName, StringComparison.OrdinalIgnoreCase)) continue;

            var url = a.TryGetProperty("browser_download_url", out var bdu) ? bdu.GetString() ?? "" : "";
            if (!string.IsNullOrWhiteSpace(mirrorPrefix) && !string.IsNullOrWhiteSpace(url))
            {
                var prefix = mirrorPrefix.TrimEnd('/') + "/";
                url = prefix + url;
            }

            string sha256 = "";
            if (a.TryGetProperty("digest", out var dig) && dig.ValueKind == JsonValueKind.String)
            {
                var raw = dig.GetString() ?? "";
                if (raw.StartsWith("sha256:", StringComparison.OrdinalIgnoreCase))
                {
                    sha256 = raw["sha256:".Length..].Trim().ToLowerInvariant();
                }
            }

            long size = a.TryGetProperty("size", out var sz) ? sz.GetInt64() : 0;
            DateTimeOffset? updatedAt = null;
            if (a.TryGetProperty("updated_at", out var ua) && DateTimeOffset.TryParse(ua.GetString(), out var parsed))
            {
                updatedAt = parsed;
            }

            return new RemoteAssetInfo
            {
                ModuleType = type,
                SourceName = "GitHub",
                TagName = tagName,
                AssetName = name,
                SizeBytes = size,
                Sha256 = sha256,
                UpdatedAt = updatedAt,
                DownloadUrl = url
            };
        }

        return null;
    }

    public async Task<(RemoteAssetInfo AppliedAsset, string LocalPath, string PrimarySha256)> DownloadWithFallbackAsync(
        RemoteAssetInfo primaryAsset,
        AppSettings settings,
        IProgress<DownloadProgressInfo>? progress,
        CancellationToken ct)
    {
        try
        {
            var path = await DownloadAndVerifyAsync(primaryAsset, settings, progress, ct);
            return (primaryAsset, path, primaryAsset.Sha256);
        }
        catch (Exception ex) when (ex is not OperationCanceledException || !ct.IsCancellationRequested)
        {
            string? fallbackSource = ResolveFallbackSource(primaryAsset.SourceName, settings.SourcePreference);
            if (fallbackSource == null || primaryAsset.ModuleType == UpdateModuleType.Weasel)
            {
                throw;
            }

            _log.Warn($"从 {primaryAsset.SourceName} 下载 {primaryAsset.AssetName} 失败 ({ex.Message})，正在自动切换至 {fallbackSource} 备用源重试...");
            var fetched = fallbackSource == "CNB"
                ? await FetchFromCnbAsync(settings, ct)
                : await FetchFromGitHubAsync(settings, ct);

            if (!fetched.TryGetValue(primaryAsset.ModuleType, out var fallbackAsset))
            {
                throw new InvalidOperationException(
                    $"主源 ({primaryAsset.SourceName}) 下载失败 ({ex.Message})，且备用源 ({fallbackSource}) 未找到对应资源。", ex);
            }

            var path = await DownloadAndVerifyAsync(fallbackAsset, settings, progress, ct);
            return (fallbackAsset, path, primaryAsset.Sha256);
        }
    }

    private static string? ResolveFallbackSource(string currentSource, DownloadSourcePreference pref)
    {
        if (pref == DownloadSourcePreference.CnbOnly || pref == DownloadSourcePreference.GitHubOnly)
        {
            return null;
        }

        if (currentSource.Equals("CNB", StringComparison.OrdinalIgnoreCase))
        {
            return "GitHub";
        }

        if (currentSource.Equals("GitHub", StringComparison.OrdinalIgnoreCase))
        {
            return "CNB";
        }

        return null;
    }

    public async Task<string> DownloadAndVerifyAsync(
        RemoteAssetInfo asset,
        AppSettings settings,
        IProgress<DownloadProgressInfo>? progress,
        CancellationToken ct)
    {
        AppPaths.EnsureCreated();
        var tmpPath = Path.Combine(AppPaths.DownloadsDir, asset.AssetName + ".downloading");
        var verifiedPath = Path.Combine(AppPaths.DownloadsDir, asset.AssetName);

        // If already downloaded & verified on disk, reuse it directly
        if (File.Exists(verifiedPath) && await VerifyFileAsync(verifiedPath, asset.SizeBytes, asset.Sha256, ct))
        {
            _log.Info($"复用已校验的缓存文件: {asset.AssetName}");
            progress?.Report(new DownloadProgressInfo(asset.AssetName, asset.SizeBytes, asset.SizeBytes, 0, 100));
            return verifiedPath;
        }

        using var client = CreateHttpClient(settings, TimeSpan.FromMinutes(30));

        long existingLen = 0;
        if (File.Exists(tmpPath))
        {
            existingLen = new FileInfo(tmpPath).Length;
            if (asset.SizeBytes > 0 && existingLen >= asset.SizeBytes)
            {
                File.Delete(tmpPath);
                existingLen = 0;
            }
        }

        using var req = new HttpRequestMessage(HttpMethod.Get, asset.DownloadUrl);
        if (existingLen > 0)
        {
            req.Headers.Range = new RangeHeaderValue(existingLen, null);
            _log.Info($"尝试断点续传 {asset.AssetName} (已下载 {existingLen / (1024.0 * 1024):F1} MB)...");
        }
        else
        {
            _log.Info($"开始从 {asset.SourceName} 下载 {asset.AssetName} ({asset.SizeBytes / (1024.0 * 1024):F1} MB)...");
        }

        using var resp = await client.SendAsync(req, HttpCompletionOption.ResponseHeadersRead, ct);
        if (resp.StatusCode == HttpStatusCode.RequestedRangeNotSatisfiable)
        {
            File.Delete(tmpPath);
            return await DownloadAndVerifyAsync(asset, settings, progress, ct);
        }

        resp.EnsureSuccessStatusCode();

        bool isPartial = resp.StatusCode == HttpStatusCode.PartialContent;
        if (!isPartial && existingLen > 0)
        {
            existingLen = 0;
        }

        long totalBytes = isPartial
            ? existingLen + (resp.Content.Headers.ContentLength ?? 0)
            : (resp.Content.Headers.ContentLength ?? asset.SizeBytes);

        if (totalBytes <= 0) totalBytes = asset.SizeBytes;

        await using (var remoteStream = await resp.Content.ReadAsStreamAsync(ct))
        await using (var fs = new FileStream(
                         tmpPath,
                         isPartial ? FileMode.Append : FileMode.Create,
                         FileAccess.Write,
                         FileShare.None,
                         bufferSize: 128 * 1024,
                         useAsync: true))
        {
            var buffer = new byte[128 * 1024];
            long downloaded = existingLen;
            var sw = System.Diagnostics.Stopwatch.StartNew();
            long lastReportMs = 0;
            long lastBytes = downloaded;

            int read;
            while ((read = await remoteStream.ReadAsync(buffer, ct)) > 0)
            {
                await fs.WriteAsync(buffer.AsMemory(0, read), ct);
                downloaded += read;

                long nowMs = sw.ElapsedMilliseconds;
                if (nowMs - lastReportMs >= 250 || downloaded == totalBytes)
                {
                    double dt = Math.Max(0.05, (nowMs - lastReportMs) / 1000.0);
                    double speed = (downloaded - lastBytes) / dt;
                    double pct = totalBytes > 0 ? Math.Min(100.0, downloaded * 100.0 / totalBytes) : 0;
                    progress?.Report(new DownloadProgressInfo(asset.AssetName, downloaded, totalBytes, speed, pct));
                    lastReportMs = nowMs;
                    lastBytes = downloaded;
                }
            }
        }

        _log.Info($"下载完成，正在校验 {asset.AssetName} 完整性 (SHA256 & 大小)...");
        bool ok = await VerifyFileAsync(tmpPath, asset.SizeBytes, asset.Sha256, ct);
        if (!ok)
        {
            File.Delete(tmpPath);
            throw new InvalidDataException($"文件校验失败 ({asset.AssetName})，已删除损坏的临时文件。");
        }

        if (File.Exists(verifiedPath)) File.Delete(verifiedPath);
        File.Move(tmpPath, verifiedPath);
        _log.Info($"校验通过: {asset.AssetName}");
        return verifiedPath;
    }

    public static async Task<string> ComputeSha256Async(string filePath, CancellationToken ct = default)
    {
        await using var fs = new FileStream(filePath, FileMode.Open, FileAccess.Read, FileShare.ReadWrite, 128 * 1024, useAsync: true);
        using var sha = SHA256.Create();
        var hash = await sha.ComputeHashAsync(fs, ct);
        return Convert.ToHexString(hash).ToLowerInvariant();
    }

    private static async Task<bool> VerifyFileAsync(string path, long expectedSize, string expectedSha256, CancellationToken ct)
    {
        var fi = new FileInfo(path);
        if (!fi.Exists || fi.Length == 0) return false;
        if (expectedSize > 0 && fi.Length != expectedSize) return false;

        if (!string.IsNullOrWhiteSpace(expectedSha256))
        {
            var actual = await ComputeSha256Async(path, ct);
            return actual.Equals(expectedSha256, StringComparison.OrdinalIgnoreCase);
        }

        return true;
    }
}
