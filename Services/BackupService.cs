using System.IO;
using System.Text.Json;
using WanxiangManager.Models;

namespace WanxiangManager.Services;

public class BackupService
{
    private readonly LogService _log;
    private readonly WeaselControlService _weasel;

    private static readonly JsonSerializerOptions JsonOptions = new() { WriteIndented = true };

    public BackupService(LogService log, WeaselControlService weasel)
    {
        _log = log;
        _weasel = weasel;
        AppPaths.EnsureCreated();
    }

    public List<BackupSnapshot> ListSnapshots()
    {
        var result = new List<BackupSnapshot>();
        if (!Directory.Exists(AppPaths.BackupsDir)) return result;

        foreach (var dir in Directory.GetDirectories(AppPaths.BackupsDir))
        {
            var metaFile = Path.Combine(dir, "snapshot.json");
            if (!File.Exists(metaFile)) continue;
            try
            {
                var snap = JsonSerializer.Deserialize<BackupSnapshot>(File.ReadAllText(metaFile));
                if (snap != null)
                {
                    snap.DirectoryPath = dir;
                    result.Add(snap);
                }
            }
            catch (Exception ex)
            {
                _log.Warn($"读取快照元数据失败 ({dir}): {ex.Message}");
            }
        }

        return result.OrderByDescending(s => s.CreatedAt).ToList();
    }

    public async Task<BackupSnapshot?> CreateSnapshotAsync(
        RimeEnvironment env,
        string reason,
        bool includeGram,
        int maxSnapshots = 10,
        CancellationToken ct = default)
    {
        if (!Directory.Exists(env.RimeUserDir))
        {
            _log.Error($"无法创建备份，Rime 用户目录不存在: {env.RimeUserDir}");
            return null;
        }

        var id = DateTime.Now.ToString("yyyyMMdd-HHmmss") + "-" + Guid.NewGuid().ToString("N")[..4];
        var snapDir = Path.Combine(AppPaths.BackupsDir, id);
        var filesDir = Path.Combine(snapDir, "files");
        Directory.CreateDirectory(filesDir);

        int count = 0;
        long totalBytes = 0;
        bool gramBackedUp = false;

        _log.Info($"正在创建备份快照 ({reason}, 包含大模型={includeGram})...");

        await Task.Run(() =>
        {
            // Backup all user customization files & core metadata
            var topFiles = Directory.GetFiles(env.RimeUserDir);
            foreach (var file in topFiles)
            {
                ct.ThrowIfCancellationRequested();
                var name = Path.GetFileName(file);
                bool shouldCopy =
                    name.EndsWith(".custom.yaml", StringComparison.OrdinalIgnoreCase) ||
                    name.Equals("custom_phrase.txt", StringComparison.OrdinalIgnoreCase) ||
                    name.Equals("user.yaml", StringComparison.OrdinalIgnoreCase) ||
                    name.Equals("installation.yaml", StringComparison.OrdinalIgnoreCase) ||
                    name.Equals("version.txt", StringComparison.OrdinalIgnoreCase);

                if (includeGram && name.EndsWith(".gram", StringComparison.OrdinalIgnoreCase))
                {
                    shouldCopy = true;
                    gramBackedUp = true;
                }

                if (!shouldCopy) continue;

                var dest = Path.Combine(filesDir, name);
                File.Copy(file, dest, overwrite: true);
                count++;
                totalBytes += new FileInfo(dest).Length;
            }
        }, ct);

        var snapshot = new BackupSnapshot
        {
            Id = id,
            CreatedAt = DateTime.Now,
            Reason = reason,
            FileCount = count,
            TotalBytes = totalBytes,
            IncludesGram = gramBackedUp,
            DirectoryPath = snapDir
        };

        File.WriteAllText(Path.Combine(snapDir, "snapshot.json"), JsonSerializer.Serialize(snapshot, JsonOptions));
        _log.Info($"备份快照创建完成: {id} ({count} 个文件, {snapshot.SizeText})。");

        PruneOldSnapshots(maxSnapshots);
        return snapshot;
    }

    public async Task<bool> RestoreSnapshotAsync(RimeEnvironment env, BackupSnapshot snapshot, CancellationToken ct = default)
    {
        var filesDir = Path.Combine(snapshot.DirectoryPath, "files");
        if (!Directory.Exists(filesDir))
        {
            _log.Error($"快照文件目录缺失: {filesDir}");
            return false;
        }

        _log.Info($"开始从快照 {snapshot.Id} ({snapshot.Reason}) 回滚...");

        await _weasel.StopServerAsync(env, ct);

        try
        {
            await Task.Run(() =>
            {
                foreach (var src in Directory.GetFiles(filesDir))
                {
                    ct.ThrowIfCancellationRequested();
                    var name = Path.GetFileName(src);
                    var dest = Path.Combine(env.RimeUserDir, name);
                    File.Copy(src, dest, overwrite: true);
                }
            }, ct);

            _log.Info("快照文件已恢复，正在重新部署并启动小狼毫...");
            await _weasel.DeployAsync(env, ct);
            await _weasel.StartServerAsync(env, ct);
            _log.Info($"回滚快照 {snapshot.Id} 完成！");
            return true;
        }
        catch (Exception ex)
        {
            _log.Error("回滚快照失败", ex);
            await _weasel.StartServerAsync(env, CancellationToken.None);
            return false;
        }
    }

    public bool DeleteSnapshot(BackupSnapshot snapshot)
    {
        try
        {
            if (Directory.Exists(snapshot.DirectoryPath))
            {
                Directory.Delete(snapshot.DirectoryPath, recursive: true);
                _log.Info($"已删除备份快照: {snapshot.Id}");
            }
            return true;
        }
        catch (Exception ex)
        {
            _log.Error($"删除备份快照失败 ({snapshot.Id})", ex);
            return false;
        }
    }

    private void PruneOldSnapshots(int maxSnapshots)
    {
        if (maxSnapshots <= 0) return;
        var all = ListSnapshots();
        if (all.Count <= maxSnapshots) return;

        foreach (var old in all.Skip(maxSnapshots))
        {
            DeleteSnapshot(old);
        }
    }
}
