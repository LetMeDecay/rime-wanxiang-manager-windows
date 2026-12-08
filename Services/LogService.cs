using System.Collections.ObjectModel;
using System.IO;
using System.Windows;
using WanxiangManager.Models;

namespace WanxiangManager.Services;

public class LogService
{
    private readonly object _fileLock = new();
    private const int MaxMemoryEntries = 500;

    public ObservableCollection<LogEntry> Entries { get; } = new();

    public void Info(string message) => Write("INFO", message);
    public void Warn(string message) => Write("WARN", message);
    public void Error(string message, Exception? ex = null) =>
        Write("ERROR", ex == null ? message : $"{message}: {ex.Message}");

    public void ClearMemory()
    {
        RunOnUi(() => Entries.Clear());
    }

    private void Write(string level, string message)
    {
        var entry = new LogEntry
        {
            Timestamp = DateTime.Now,
            Level = level,
            Message = message
        };

        RunOnUi(() =>
        {
            Entries.Add(entry);
            while (Entries.Count > MaxMemoryEntries)
            {
                Entries.RemoveAt(0);
            }
        });

        try
        {
            AppPaths.EnsureCreated();
            var logFile = Path.Combine(AppPaths.LogsDir, $"wanxiang-{DateTime.Now:yyyy-MM-dd}.log");
            lock (_fileLock)
            {
                File.AppendAllText(logFile, entry.Formatted + Environment.NewLine);
            }
        }
        catch
        {
            // Ignore file logging failures to avoid cascading crashes.
        }
    }

    private static void RunOnUi(Action action)
    {
        var dispatcher = System.Windows.Application.Current?.Dispatcher;
        if (dispatcher == null || dispatcher.CheckAccess())
        {
            action();
        }
        else
        {
            dispatcher.BeginInvoke(action);
        }
    }
}
