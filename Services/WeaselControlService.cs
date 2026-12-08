using System.Diagnostics;
using System.IO;
using WanxiangManager.Models;

namespace WanxiangManager.Services;

public class WeaselControlService
{
    private readonly LogService _log;

    public WeaselControlService(LogService log)
    {
        _log = log;
    }

    public async Task<bool> StopServerAsync(RimeEnvironment env, CancellationToken ct = default)
    {
        if (Process.GetProcessesByName("WeaselServer").Length == 0)
        {
            _log.Info("WeaselServer 当前未运行，无需停止。");
            return true;
        }

        _log.Info("正在优雅停止小狼毫算法服务 (WeaselServer.exe /q)...");
        if (File.Exists(env.WeaselServerPath))
        {
            try
            {
                using var proc = Process.Start(new ProcessStartInfo
                {
                    FileName = env.WeaselServerPath,
                    Arguments = "/q",
                    WorkingDirectory = env.WeaselInstallDir,
                    UseShellExecute = false,
                    CreateNoWindow = true
                });
                if (proc != null)
                {
                    await proc.WaitForExitAsync(ct);
                }
            }
            catch (Exception ex)
            {
                _log.Warn($"调用 WeaselServer /q 失败: {ex.Message}");
            }
        }

        // Wait up to 5 seconds for graceful shutdown
        for (int i = 0; i < 25; i++)
        {
            if (Process.GetProcessesByName("WeaselServer").Length == 0)
            {
                _log.Info("WeaselServer 已优雅停止。");
                return true;
            }
            await Task.Delay(200, ct);
        }

        // Fallback: force kill remaining processes to release .gram handle
        _log.Warn("WeaselServer 未在 5 秒内退出，执行强制终止以释放文件锁...");
        foreach (var p in Process.GetProcessesByName("WeaselServer"))
        {
            try
            {
                p.Kill(entireProcessTree: true);
                p.WaitForExit(3000);
            }
            catch (Exception ex)
            {
                _log.Warn($"终止进程 {p.Id} 失败: {ex.Message}");
            }
            finally
            {
                p.Dispose();
            }
        }

        await Task.Delay(500, ct);
        return Process.GetProcessesByName("WeaselServer").Length == 0;
    }

    public async Task<bool> StartServerAsync(RimeEnvironment env, CancellationToken ct = default)
    {
        if (!File.Exists(env.WeaselServerPath))
        {
            _log.Error($"未找到 WeaselServer.exe: {env.WeaselServerPath}");
            return false;
        }

        if (Process.GetProcessesByName("WeaselServer").Length > 0)
        {
            _log.Info("WeaselServer 已在运行中。");
            return true;
        }

        _log.Info("正在启动小狼毫算法服务...");
        try
        {
            Process.Start(new ProcessStartInfo
            {
                FileName = env.WeaselServerPath,
                WorkingDirectory = env.WeaselInstallDir,
                UseShellExecute = true
            });
            await Task.Delay(1000, ct);
            bool running = Process.GetProcessesByName("WeaselServer").Length > 0;
            _log.Info(running ? "WeaselServer 启动成功。" : "已触发 WeaselServer 启动。");
            return true;
        }
        catch (Exception ex)
        {
            _log.Error("启动 WeaselServer 失败", ex);
            return false;
        }
    }

    public async Task<bool> RestartServerAsync(RimeEnvironment env, CancellationToken ct = default)
    {
        await StopServerAsync(env, ct);
        await Task.Delay(500, ct);
        return await StartServerAsync(env, ct);
    }

    public async Task<bool> DeployAsync(RimeEnvironment env, CancellationToken ct = default)
    {
        if (!File.Exists(env.WeaselDeployerPath))
        {
            _log.Error($"未找到 WeaselDeployer.exe: {env.WeaselDeployerPath}");
            return false;
        }

        _log.Info($"正在执行小狼毫重新部署 ({env.WeaselDeployerPath} /deploy)...");
        try
        {
            using var proc = Process.Start(new ProcessStartInfo
            {
                FileName = env.WeaselDeployerPath,
                Arguments = "/deploy",
                WorkingDirectory = env.WeaselInstallDir,
                UseShellExecute = false,
                CreateNoWindow = true
            });

            if (proc == null)
            {
                _log.Error("无法启动 WeaselDeployer.exe 进程。");
                return false;
            }

            using var timeoutCts = CancellationTokenSource.CreateLinkedTokenSource(ct);
            timeoutCts.CancelAfter(TimeSpan.FromMinutes(3));
            await proc.WaitForExitAsync(timeoutCts.Token);

            _log.Info($"重新部署完成 (ExitCode={proc.ExitCode})。");
            return proc.ExitCode == 0;
        }
        catch (OperationCanceledException)
        {
            _log.Warn("重新部署超时或已取消。");
            return false;
        }
        catch (Exception ex)
        {
            _log.Error("重新部署失败", ex);
            return false;
        }
    }

    public void OpenDirectory(string path)
    {
        if (string.IsNullOrWhiteSpace(path) || !Directory.Exists(path))
        {
            _log.Warn($"目录不存在: {path}");
            return;
        }

        Process.Start(new ProcessStartInfo
        {
            FileName = "explorer.exe",
            Arguments = $"\"{path}\"",
            UseShellExecute = true
        });
    }
}
