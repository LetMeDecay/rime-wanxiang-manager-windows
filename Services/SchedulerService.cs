using WanxiangManager.Models;

namespace WanxiangManager.Services;

public class SchedulerService : IDisposable
{
    private readonly LogService _log;
    private readonly Func<CancellationToken, Task> _scheduledTickCallback;
    private CancellationTokenSource? _cts;
    private Task? _loopTask;

    public SchedulerService(LogService log, Func<CancellationToken, Task> scheduledTickCallback)
    {
        _log = log;
        _scheduledTickCallback = scheduledTickCallback;
    }

    public static TimeSpan? GetInterval(UpdateScheduleFrequency freq) => freq switch
    {
        UpdateScheduleFrequency.Daily => TimeSpan.FromDays(1),
        UpdateScheduleFrequency.Every3Days => TimeSpan.FromDays(3),
        UpdateScheduleFrequency.Weekly => TimeSpan.FromDays(7),
        _ => null
    };

    public static string DescribeNextCheck(AppSettings settings, UpdateState state)
    {
        var interval = GetInterval(settings.ScheduleFrequency);
        if (interval == null) return "仅手动检查";
        if (state.LastCheckAt == null) return "待首次检查";
        var next = state.LastCheckAt.Value.Add(interval.Value).ToLocalTime();
        return next <= DateTimeOffset.Now ? "即将检查" : next.ToString("yyyy-MM-dd HH:mm");
    }

    public void Start(AppSettings settings)
    {
        Stop();
        _cts = new CancellationTokenSource();
        var ct = _cts.Token;

        _loopTask = Task.Run(async () =>
        {
            try
            {
                if (settings.CheckOnStartup)
                {
                    await Task.Delay(TimeSpan.FromSeconds(15), ct);
                    await _scheduledTickCallback(ct);
                }

                using var timer = new PeriodicTimer(TimeSpan.FromMinutes(15));
                while (await timer.WaitForNextTickAsync(ct))
                {
                    await _scheduledTickCallback(ct);
                }
            }
            catch (OperationCanceledException)
            {
                // Normal shutdown
            }
            catch (Exception ex)
            {
                _log.Error("定时调度器运行异常", ex);
            }
        }, ct);
    }

    public void Stop()
    {
        _cts?.Cancel();
        _cts?.Dispose();
        _cts = null;
    }

    public void Dispose() => Stop();
}
