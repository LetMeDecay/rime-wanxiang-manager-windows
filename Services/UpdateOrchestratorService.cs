using System.ComponentModel;
using System.Diagnostics;
using System.IO;
using System.IO.Compression;
using System.Text.RegularExpressions;
using WanxiangManager.Models;

namespace WanxiangManager.Services;

public class UpdateOrchestratorService
{
    private readonly LogService _log;
    private readonly ReleaseClientService _releaseClient;
    private readonly BackupService _backupService;
    private readonly WeaselControlService _weasel;
    private readonly SettingsService _settingsService;

    private static readonly HashSet<string> ProtectedExactFiles = new(StringComparer.OrdinalIgnoreCase)
    {
        "custom_phrase.txt",
        "user.yaml",
        "installation.yaml"
    };

    public UpdateOrchestratorService(
        LogService log,
        ReleaseClientService releaseClient,
        BackupService backupService,
        WeaselControlService weasel,
        SettingsService settingsService)
    {
        _log = log;
        _releaseClient = releaseClient;
        _backupService = backupService;
        _weasel = weasel;
        _settingsService = settingsService;
    }

    public async Task<List<ModuleCheckResult>> CheckForUpdatesAsync(
        RimeEnvironment env,
        AppSettings settings,
        UpdateState state,
        CancellationToken ct = default)
    {
        var remoteAssets = await _releaseClient.FetchLatestAssetsAsync(settings, ct);
        var results = new List<ModuleCheckResult>();

        // 1. Gram
        results.Add(await EvaluateGramAsync(env, state, remoteAssets.GetValueOrDefault(UpdateModuleType.Gram), ct));

        // 2. Dicts
        results.Add(EvaluateDicts(env, state, remoteAssets.GetValueOrDefault(UpdateModuleType.Dicts)));

        // 3. Schema
        results.Add(EvaluateSchema(env, state, remoteAssets.GetValueOrDefault(UpdateModuleType.Schema)));

        // 4. Weasel engine
        results.Add(EvaluateWeasel(env, settings, state, remoteAssets.GetValueOrDefault(UpdateModuleType.Weasel)));

        state.LastCheckAt = DateTimeOffset.Now;
        _settingsService.SaveState(state);
        return results;
    }

    private static ModuleCheckResult EvaluateWeasel(
        RimeEnvironment env,
        AppSettings settings,
        UpdateState state,
        RemoteAssetInfo? remote)
    {
        var res = new ModuleCheckResult
        {
            ModuleType = UpdateModuleType.Weasel,
            DisplayName = "小狼毫引擎 (Weasel)",
            RemoteAsset = remote,
            LocalSummary = $"本地版本: v{env.WeaselVersion}"
        };

        if (remote == null)
        {
            res.StatusText = "查询失败 (GitHub)";
            res.RemoteSummary = "-";
            return res;
        }

        string remoteDisplayVer = ExtractVersionLabel(remote);
        res.RemoteSummary = $"{remote.SourceName} | v{remoteDisplayVer} ({remote.SizeBytes / (1024.0 * 1024):F1} MB)";

        if (settings.WeaselChannel == WeaselUpdateChannel.Nightly)
        {
            bool sameRecorded = state.Weasel != null &&
                                (!string.IsNullOrWhiteSpace(remote.Sha256)
                                    ? remote.Sha256.Equals(state.Weasel.Sha256, StringComparison.OrdinalIgnoreCase)
                                    : remote.AssetName.Equals(state.Weasel.AssetName, StringComparison.OrdinalIgnoreCase));
            res.HasUpdate = !sameRecorded;
            res.StatusText = res.HasUpdate ? $"可更新至 Nightly ({remoteDisplayVer})" : "已是最新 Nightly";
            return res;
        }

        if (TryParseComparableVersion(env.WeaselVersion, out var localVer) &&
            TryParseComparableVersion(remoteDisplayVer, out var remoteVer))
        {
            res.HasUpdate = remoteVer > localVer;
            res.StatusText = res.HasUpdate ? $"可升级至 v{remoteDisplayVer}" : "已是最新";
            return res;
        }

        res.HasUpdate = !string.Equals(env.WeaselVersion.Trim(), remoteDisplayVer.Trim(), StringComparison.OrdinalIgnoreCase);
        res.StatusText = res.HasUpdate ? $"可升级至 v{remoteDisplayVer}" : "已是最新";
        return res;
    }

    private static string ExtractVersionLabel(RemoteAssetInfo remote)
    {
        var m = Regex.Match(remote.AssetName, @"weasel-([0-9]+(?:\.[0-9]+){1,3}(?:\.[A-Za-z0-9]+)?)-installer", RegexOptions.IgnoreCase);
        if (m.Success) return m.Groups[1].Value;
        return remote.TagName.TrimStart('v', 'V');
    }

    private static bool TryParseComparableVersion(string raw, out Version version)
    {
        var m = Regex.Match(raw, @"(\d+\.\d+(?:\.\d+)?(?:\.\d+)?)");
        if (m.Success && Version.TryParse(m.Groups[1].Value, out var parsed))
        {
            version = new Version(
                parsed.Major,
                parsed.Minor,
                parsed.Build < 0 ? 0 : parsed.Build,
                parsed.Revision < 0 ? 0 : parsed.Revision);
            return true;
        }

        version = new Version(0, 0, 0, 0);
        return false;
    }

    private async Task<ModuleCheckResult> EvaluateGramAsync(
        RimeEnvironment env,
        UpdateState state,
        RemoteAssetInfo? remote,
        CancellationToken ct)
    {
        var res = new ModuleCheckResult
        {
            ModuleType = UpdateModuleType.Gram,
            DisplayName = "语法大模型 (.gram)",
            RemoteAsset = remote
        };

        if (env.GramExists)
        {
            res.LocalSummary = $"{env.GramSizeBytes / (1024.0 * 1024):F1} MB | {env.GramLastModified:yyyy-MM-dd}";
        }
        else
        {
            res.LocalSummary = "本地缺失";
        }

        if (remote == null)
        {
            res.StatusText = "查询失败";
            res.RemoteSummary = "-";
            return res;
        }

        res.RemoteSummary = $"{remote.SourceName} | {remote.SizeBytes / (1024.0 * 1024):F1} MB | {remote.UpdatedAt?.ToLocalTime():yyyy-MM-dd HH:mm}";

        if (!env.GramExists)
        {
            res.HasUpdate = true;
            res.StatusText = "缺失，建议下载";
            return res;
        }

        // Fast size mismatch check first
        if (remote.SizeBytes > 0 && env.GramSizeBytes != remote.SizeBytes)
        {
            res.HasUpdate = true;
            res.StatusText = "发现新版本";
            return res;
        }

        // Exact SHA256 comparison
        if (!string.IsNullOrWhiteSpace(remote.Sha256))
        {
            string localSha = state.Gram?.Sha256 ?? "";
            if (string.IsNullOrWhiteSpace(localSha) || state.Gram?.SizeBytes != env.GramSizeBytes)
            {
                localSha = await ReleaseClientService.ComputeSha256Async(env.GramFilePath, ct);
                state.Gram ??= new ModuleStateRecord { AssetName = env.GramFileName };
                state.Gram.Sha256 = localSha;
                state.Gram.SizeBytes = env.GramSizeBytes;
            }

            if (!localSha.Equals(remote.Sha256, StringComparison.OrdinalIgnoreCase))
            {
                res.HasUpdate = true;
                res.StatusText = "发现新版本 (SHA256 变更)";
                return res;
            }
        }
        else if (remote.UpdatedAt.HasValue && env.GramLastModified.HasValue &&
                 remote.UpdatedAt.Value.LocalDateTime > env.GramLastModified.Value.AddMinutes(10))
        {
            res.HasUpdate = true;
            res.StatusText = "发现新版本";
            return res;
        }

        res.HasUpdate = false;
        res.StatusText = "已是最新";
        return res;
    }

    private static ModuleCheckResult EvaluateDicts(RimeEnvironment env, UpdateState state, RemoteAssetInfo? remote)
    {
        string localSummary;
        if (state.Dicts?.LocalAppliedAt != null)
        {
            localSummary = $"已更新: {state.Dicts.LocalAppliedAt.Value.ToLocalTime():yyyy-MM-dd HH:mm}";
        }
        else
        {
            var dictsDir = Path.Combine(env.RimeUserDir, "dicts");
            if (Directory.Exists(dictsDir))
            {
                var dictFiles = Directory.GetFiles(dictsDir, "*.dict.yaml");
                if (dictFiles.Length > 0)
                {
                    var latestWrite = dictFiles.Max(File.GetLastWriteTime);
                    localSummary = $"本地 {dictFiles.Length} 个词典 | {latestWrite:yyyy-MM-dd}";
                }
                else
                {
                    localSummary = "本地 dicts 目录为空";
                }
            }
            else
            {
                localSummary = "本地无 dicts 目录";
            }
        }

        var res = new ModuleCheckResult
        {
            ModuleType = UpdateModuleType.Dicts,
            DisplayName = "万象词库 (dicts/)",
            RemoteAsset = remote,
            LocalSummary = localSummary
        };

        if (remote == null)
        {
            res.StatusText = "查询失败";
            return res;
        }

        res.RemoteSummary = $"{remote.SourceName} | {remote.AssetName} | {remote.UpdatedAt?.ToLocalTime():yyyy-MM-dd HH:mm}";

        if (state.Dicts == null)
        {
            res.HasUpdate = true;
            res.StatusText = "可更新";
            return res;
        }

        // If the remote SHA256 matches either the applied asset or the primary asset we fell back from, treat as up-to-date
        if (!string.IsNullOrWhiteSpace(remote.Sha256))
        {
            bool matchesApplied = remote.Sha256.Equals(state.Dicts.Sha256, StringComparison.OrdinalIgnoreCase);
            bool matchesPrimaryFallback = !string.IsNullOrWhiteSpace(state.Dicts.FallbackFromPrimarySha256) &&
                                          remote.Sha256.Equals(state.Dicts.FallbackFromPrimarySha256, StringComparison.OrdinalIgnoreCase);
            if (matchesApplied || matchesPrimaryFallback)
            {
                res.HasUpdate = false;
                res.StatusText = matchesPrimaryFallback && !matchesApplied ? "已是最新 (备用源)" : "已是最新";
                return res;
            }

            res.HasUpdate = true;
            res.StatusText = "发现新词库";
            return res;
        }

        bool timeChanged = remote.UpdatedAt.HasValue &&
                           (!state.Dicts.RemoteUpdatedAt.HasValue || remote.UpdatedAt > state.Dicts.RemoteUpdatedAt);

        res.HasUpdate = timeChanged;
        res.StatusText = res.HasUpdate ? "发现新词库" : "已是最新";
        return res;
    }

    private static ModuleCheckResult EvaluateSchema(RimeEnvironment env, UpdateState state, RemoteAssetInfo? remote)
    {
        var res = new ModuleCheckResult
        {
            ModuleType = UpdateModuleType.Schema,
            DisplayName = "万象方案 (Schema & Lua)",
            RemoteAsset = remote,
            LocalSummary = $"本地版本: v{env.WanxiangVersion.TrimStart('v', 'V')}"
        };

        if (remote == null)
        {
            res.StatusText = "查询失败";
            return res;
        }

        res.RemoteSummary = $"{remote.SourceName} | {remote.TagName} ({remote.AssetName})";

        var localVer = env.WanxiangVersion.Trim().TrimStart('v', 'V');
        var remoteVer = remote.TagName.Trim().TrimStart('v', 'V');
        bool tagDiff = !string.Equals(localVer, remoteVer, StringComparison.OrdinalIgnoreCase);

        res.HasUpdate = tagDiff;
        res.StatusText = res.HasUpdate ? $"可升级至 {remote.TagName}" : "已是最新";
        return res;
    }

    public async Task<bool> ApplyUpdatesAsync(
        RimeEnvironment env,
        AppSettings settings,
        UpdateState state,
        IReadOnlyList<RemoteAssetInfo> assetsToApply,
        bool waitForIdle,
        IProgress<DownloadProgressInfo>? progress,
        Action<string>? statusCallback,
        CancellationToken ct = default)
    {
        if (assetsToApply.Count == 0) return true;

        var downloadedFiles = new Dictionary<UpdateModuleType, (RemoteAssetInfo Asset, string Path, string PrimarySha256)>();

        // 1. Download & verify all assets while Weasel continues running (with automatic source fallback)
        foreach (var asset in assetsToApply)
        {
            statusCallback?.Invoke($"正在下载 {asset.AssetName} ({asset.SourceName})...");
            var (appliedAsset, localPath, primarySha) = await _releaseClient.DownloadWithFallbackAsync(asset, settings, progress, ct);
            downloadedFiles[appliedAsset.ModuleType] = (appliedAsset, localPath, primarySha);
        }

        // 2. Wait for system idle if requested (so typing is not interrupted)
        if (waitForIdle && settings.IdleThresholdSeconds > 0)
        {
            _log.Info($"下载校验完成，等待系统空闲满 {settings.IdleThresholdSeconds} 秒后执行无感切换...");
            while (!ct.IsCancellationRequested)
            {
                double idle = Win32Helper.GetSystemIdleSeconds();
                if (idle >= settings.IdleThresholdSeconds)
                {
                    break;
                }
                int remaining = (int)Math.Ceiling(settings.IdleThresholdSeconds - idle);
                statusCallback?.Invoke($"等待空闲无感切换 (还需空闲 {remaining} 秒)...");
                await Task.Delay(2000, ct);
            }
        }

        // 3. Create pre-update backup snapshot
        bool updatingGram = downloadedFiles.ContainsKey(UpdateModuleType.Gram);
        statusCallback?.Invoke("正在创建更新前备份快照...");
        await _backupService.CreateSnapshotAsync(
            env,
            "自动更新前备份",
            includeGram: updatingGram && settings.BackupGramBeforeUpdate,
            maxSnapshots: settings.MaxBackupSnapshots,
            ct: ct);

        // 4. Stop WeaselServer gracefully
        statusCallback?.Invoke("正在停止小狼毫服务释放文件锁...");
        await _weasel.StopServerAsync(env, ct);

        try
        {
            // 5. Apply in order: Schema -> Dicts -> Gram
            if (downloadedFiles.TryGetValue(UpdateModuleType.Schema, out var schemaItem))
            {
                statusCallback?.Invoke("正在解压并更新万象方案（保护私有配置）...");
                ExtractSchemaSafe(schemaItem.Path, env.RimeUserDir);
                state.Schema = BuildRecord(schemaItem.Asset, schemaItem.PrimarySha256);
                _log.Info($"万象方案已更新至 {schemaItem.Asset.TagName}。");
            }

            if (downloadedFiles.TryGetValue(UpdateModuleType.Dicts, out var dictsItem))
            {
                statusCallback?.Invoke("正在更新万象词库 (dicts/)...");
                ExtractDictsSafe(dictsItem.Path, env.RimeUserDir);
                state.Dicts = BuildRecord(dictsItem.Asset, dictsItem.PrimarySha256);
                _log.Info($"万象词库已更新（来源: {dictsItem.Asset.SourceName}）。");
            }

            if (downloadedFiles.TryGetValue(UpdateModuleType.Gram, out var gramItem))
            {
                statusCallback?.Invoke("正在原子替换语法大模型 (.gram)...");
                var destPath = Path.Combine(env.RimeUserDir, gramItem.Asset.AssetName);
                ReplaceFileAtomic(gramItem.Path, destPath);
                state.Gram = BuildRecord(gramItem.Asset, gramItem.PrimarySha256);
                _log.Info($"语法大模型 {gramItem.Asset.AssetName} 已更新。");
            }

            _settingsService.SaveState(state);

            // 6. Deploy & restart WeaselServer
            bool hasDataUpdates = downloadedFiles.ContainsKey(UpdateModuleType.Schema) ||
                                  downloadedFiles.ContainsKey(UpdateModuleType.Dicts) ||
                                  downloadedFiles.ContainsKey(UpdateModuleType.Gram);
            if (hasDataUpdates)
            {
                statusCallback?.Invoke("正在重新部署小狼毫...");
                await _weasel.DeployAsync(env, ct);
            }

            // 7. Apply Weasel engine installer if included (triggers UAC elevation)
            if (downloadedFiles.TryGetValue(UpdateModuleType.Weasel, out var weaselItem))
            {
                await RunWeaselInstallerCoreAsync(env, settings, state, weaselItem.Asset, weaselItem.Path, statusCallback, ct);
            }
            else
            {
                statusCallback?.Invoke("正在重启小狼毫服务...");
                await _weasel.StartServerAsync(env, ct);
            }

            // Clean up verified download cache after successful apply
            foreach (var item in downloadedFiles.Values)
            {
                try { if (File.Exists(item.Path)) File.Delete(item.Path); } catch { }
            }

            statusCallback?.Invoke("更新全部完成并已生效！");
            _log.Info("本次自动更新全部完成并重新部署成功。");
            return true;
        }
        catch (Exception ex)
        {
            _log.Error("应用更新过程中发生异常，正在尝试恢复小狼毫服务", ex);
            await _weasel.StartServerAsync(env, CancellationToken.None);
            throw;
        }
    }

    public async Task<bool> ApplyWeaselUpdateAsync(
        RimeEnvironment env,
        AppSettings settings,
        UpdateState state,
        RemoteAssetInfo weaselAsset,
        IProgress<DownloadProgressInfo>? progress,
        Action<string>? statusCallback,
        CancellationToken ct = default)
    {
        statusCallback?.Invoke($"正在下载小狼毫安装包 {weaselAsset.AssetName}...");
        var installerPath = await _releaseClient.DownloadAndVerifyAsync(weaselAsset, settings, progress, ct);

        statusCallback?.Invoke("正在创建更新前配置快照...");
        await _backupService.CreateSnapshotAsync(env, "更新小狼毫引擎前备份", includeGram: false, settings.MaxBackupSnapshots, ct);

        statusCallback?.Invoke("正在停止小狼毫服务以便安装升级...");
        await _weasel.StopServerAsync(env, ct);

        try
        {
            bool ok = await RunWeaselInstallerCoreAsync(env, settings, state, weaselAsset, installerPath, statusCallback, ct);
            if (ok)
            {
                try { if (File.Exists(installerPath)) File.Delete(installerPath); } catch { }
            }
            return ok;
        }
        catch
        {
            await _weasel.StartServerAsync(env, CancellationToken.None);
            throw;
        }
    }

    private async Task<bool> RunWeaselInstallerCoreAsync(
        RimeEnvironment env,
        AppSettings settings,
        UpdateState state,
        RemoteAssetInfo weaselAsset,
        string installerPath,
        Action<string>? statusCallback,
        CancellationToken ct)
    {
        string args = settings.WeaselSilentInstall
            ? (settings.GramLanguage.Contains("hant", StringComparison.OrdinalIgnoreCase) ? "/t" : "/s")
            : string.Empty;

        statusCallback?.Invoke(settings.WeaselSilentInstall
            ? "正在请求管理员权限静默安装小狼毫 (/s)..."
            : "正在启动小狼毫安装向导，请按提示完成升级...");
        _log.Info($"启动小狼毫安装程序: {installerPath} {args}".Trim());

        try
        {
            using var proc = Process.Start(new ProcessStartInfo
            {
                FileName = installerPath,
                Arguments = args,
                UseShellExecute = true,
                Verb = "runas"
            });

            if (proc == null)
            {
                _log.Error("未能启动小狼毫安装程序。");
                return false;
            }

            await proc.WaitForExitAsync(ct);

            if (proc.ExitCode == 0)
            {
                state.Weasel = BuildRecord(weaselAsset);
                _settingsService.SaveState(state);
                _log.Info($"小狼毫安装程序已完成 ({weaselAsset.AssetName})。");
                statusCallback?.Invoke("小狼毫更新完成！");
                return true;
            }

            _log.Warn($"小狼毫安装程序退出代码非 0: ExitCode={proc.ExitCode}");
            statusCallback?.Invoke($"小狼毫安装程序已退出 (代码 {proc.ExitCode})");
            return false;
        }
        catch (Win32Exception ex) when (ex.NativeErrorCode == 1223)
        {
            _log.Warn("用户取消了小狼毫安装程序的管理员权限请求 (UAC)。");
            statusCallback?.Invoke("已取消小狼毫安装（未授予管理员权限）");
            await _weasel.StartServerAsync(env, CancellationToken.None);
            return false;
        }
    }

    private static ModuleStateRecord BuildRecord(RemoteAssetInfo asset, string? primarySha256 = null) => new()
    {
        TagName = asset.TagName,
        AssetName = asset.AssetName,
        Sha256 = asset.Sha256,
        FallbackFromPrimarySha256 = primarySha256 ?? string.Empty,
        SizeBytes = asset.SizeBytes,
        RemoteUpdatedAt = asset.UpdatedAt,
        LocalAppliedAt = DateTimeOffset.Now
    };

    private static void ReplaceFileAtomic(string sourcePath, string destPath)
    {
        var stagingPath = destPath + ".new";
        File.Copy(sourcePath, stagingPath, overwrite: true);
        if (File.Exists(destPath))
        {
            var oldPath = destPath + ".old_swap";
            if (File.Exists(oldPath)) File.Delete(oldPath);
            File.Replace(stagingPath, destPath, oldPath);
            try { File.Delete(oldPath); } catch { }
        }
        else
        {
            File.Move(stagingPath, destPath);
        }
    }

    private static void ExtractDictsSafe(string zipPath, string rimeUserDir)
    {
        var dictsDir = Path.Combine(rimeUserDir, "dicts");
        Directory.CreateDirectory(dictsDir);

        using var archive = ZipFile.OpenRead(zipPath);
        foreach (var entry in archive.Entries)
        {
            if (string.IsNullOrEmpty(entry.Name)) continue; // directory entry
            var full = entry.FullName.Replace('\\', '/').TrimStart('/');

            // Strip any top-level wrapper folder like "base-dicts/" or "dicts/"
            string relativeInsideDicts;
            int dictsIdx = full.IndexOf("dicts/", StringComparison.OrdinalIgnoreCase);
            if (dictsIdx >= 0)
            {
                relativeInsideDicts = full[(dictsIdx + "dicts/".Length)..];
            }
            else
            {
                // If zip has single root folder, strip it if needed, or put yaml/txt directly in dicts/
                var segments = full.Split('/');
                relativeInsideDicts = segments.Length > 1 ? string.Join('/', segments.Skip(1)) : full;
            }

            if (string.IsNullOrWhiteSpace(relativeInsideDicts)) continue;
            var dest = Path.GetFullPath(Path.Combine(dictsDir, relativeInsideDicts));
            if (!dest.StartsWith(Path.GetFullPath(dictsDir), StringComparison.OrdinalIgnoreCase)) continue;

            Directory.CreateDirectory(Path.GetDirectoryName(dest)!);
            entry.ExtractToFile(dest, overwrite: true);
        }
    }

    private void ExtractSchemaSafe(string zipPath, string rimeUserDir)
    {
        using var archive = ZipFile.OpenRead(zipPath);

        // Detect if all entries share a single root folder (e.g. "rime-wanxiang-base/")
        var firstSegments = archive.Entries
            .Where(e => !string.IsNullOrEmpty(e.Name))
            .Select(e => e.FullName.Replace('\\', '/').TrimStart('/').Split('/')[0])
            .Distinct(StringComparer.OrdinalIgnoreCase)
            .ToList();

        string? commonPrefix = null;
        if (firstSegments.Count == 1 && archive.Entries.Any(e => e.FullName.Replace('\\', '/').Contains('/')))
        {
            var candidate = firstSegments[0];
            if (!candidate.Equals("dicts", StringComparison.OrdinalIgnoreCase) &&
                !candidate.Equals("lua", StringComparison.OrdinalIgnoreCase) &&
                !candidate.Equals("custom", StringComparison.OrdinalIgnoreCase))
            {
                commonPrefix = candidate + "/";
            }
        }

        var fullUserDir = Path.GetFullPath(rimeUserDir);

        foreach (var entry in archive.Entries)
        {
            if (string.IsNullOrEmpty(entry.Name)) continue;
            var rel = entry.FullName.Replace('\\', '/').TrimStart('/');
            if (commonPrefix != null && rel.StartsWith(commonPrefix, StringComparison.OrdinalIgnoreCase))
            {
                rel = rel[commonPrefix.Length..];
            }

            if (string.IsNullOrWhiteSpace(rel) || IsProtectedUserPath(rel))
            {
                continue;
            }

            var dest = Path.GetFullPath(Path.Combine(fullUserDir, rel));
            if (!dest.StartsWith(fullUserDir, StringComparison.OrdinalIgnoreCase)) continue;

            Directory.CreateDirectory(Path.GetDirectoryName(dest)!);
            entry.ExtractToFile(dest, overwrite: true);
        }
    }

    private static bool IsProtectedUserPath(string relativePath)
    {
        var normalized = relativePath.Replace('\\', '/').TrimStart('/');
        var fileName = Path.GetFileName(normalized);

        if (ProtectedExactFiles.Contains(fileName)) return true;
        if (fileName.EndsWith(".custom.yaml", StringComparison.OrdinalIgnoreCase)) return true;
        if (fileName.EndsWith(".gram", StringComparison.OrdinalIgnoreCase)) return true;

        var topDir = normalized.Split('/')[0];
        if (topDir.EndsWith(".userdb", StringComparison.OrdinalIgnoreCase)) return true;
        if (topDir.Equals("sync", StringComparison.OrdinalIgnoreCase)) return true;
        if (topDir.Equals("build", StringComparison.OrdinalIgnoreCase)) return true;

        return false;
    }
}
