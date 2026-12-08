using System.IO;

namespace WanxiangManager.Services;

public static class AppPaths
{
    public static string AppDataRoot { get; } = Path.Combine(
        Environment.GetFolderPath(Environment.SpecialFolder.LocalApplicationData),
        "WanxiangManager");

    public static string SettingsFile => Path.Combine(AppDataRoot, "settings.json");
    public static string StateFile => Path.Combine(AppDataRoot, "state.json");
    public static string BackupsDir => Path.Combine(AppDataRoot, "backups");
    public static string LogsDir => Path.Combine(AppDataRoot, "logs");
    public static string DownloadsDir => Path.Combine(AppDataRoot, "downloads");

    public static void EnsureCreated()
    {
        Directory.CreateDirectory(AppDataRoot);
        Directory.CreateDirectory(BackupsDir);
        Directory.CreateDirectory(LogsDir);
        Directory.CreateDirectory(DownloadsDir);
    }
}
