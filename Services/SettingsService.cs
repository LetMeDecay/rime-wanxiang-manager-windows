using System.IO;
using System.Text.Json;
using System.Text.Json.Serialization;
using WanxiangManager.Models;

namespace WanxiangManager.Services;

public class SettingsService
{
    private static readonly JsonSerializerOptions JsonOptions = new()
    {
        WriteIndented = true,
        Converters = { new JsonStringEnumConverter() }
    };

    private readonly LogService _log;

    public SettingsService(LogService log)
    {
        _log = log;
        AppPaths.EnsureCreated();
    }

    public AppSettings LoadSettings()
    {
        try
        {
            if (File.Exists(AppPaths.SettingsFile))
            {
                var json = File.ReadAllText(AppPaths.SettingsFile);
                var loaded = JsonSerializer.Deserialize<AppSettings>(json, JsonOptions);
                if (loaded != null) return loaded;
            }
        }
        catch (Exception ex)
        {
            _log.Warn($"读取设置失败，已使用默认设置: {ex.Message}");
        }

        return new AppSettings();
    }

    public void SaveSettings(AppSettings settings)
    {
        try
        {
            AppPaths.EnsureCreated();
            var json = JsonSerializer.Serialize(settings, JsonOptions);
            File.WriteAllText(AppPaths.SettingsFile, json);
        }
        catch (Exception ex)
        {
            _log.Error("保存设置失败", ex);
        }
    }

    public UpdateState LoadState()
    {
        try
        {
            if (File.Exists(AppPaths.StateFile))
            {
                var json = File.ReadAllText(AppPaths.StateFile);
                var loaded = JsonSerializer.Deserialize<UpdateState>(json, JsonOptions);
                if (loaded != null) return loaded;
            }
        }
        catch (Exception ex)
        {
            _log.Warn($"读取更新状态失败: {ex.Message}");
        }

        return new UpdateState();
    }

    public void SaveState(UpdateState state)
    {
        try
        {
            AppPaths.EnsureCreated();
            var json = JsonSerializer.Serialize(state, JsonOptions);
            File.WriteAllText(AppPaths.StateFile, json);
        }
        catch (Exception ex)
        {
            _log.Error("保存更新状态失败", ex);
        }
    }
}
