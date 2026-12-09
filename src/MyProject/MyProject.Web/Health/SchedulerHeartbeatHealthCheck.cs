using Microsoft.Extensions.Diagnostics.HealthChecks;

namespace MyProject.Web.Health;

/// <summary>
/// <c>/health/ready</c> 的 scheduler 檢查：排程迴圈停擺時回 Degraded（200，網站仍可服務）。
/// 總開關關閉時迴圈照樣在跑，所以不必另外處理。
/// </summary>
public sealed class SchedulerHeartbeatHealthCheck : IHealthCheck
{
    /// <summary>迴圈最多睡一分鐘；超過這個時間沒有心跳就算停擺（含啟動暖機 30 秒的餘裕）。</summary>
    internal static readonly TimeSpan StaleAfter = TimeSpan.FromMinutes(5);

    /// <summary>單一排程作業執行超過這個時間，視為卡住。</summary>
    internal static readonly TimeSpan JobStuckAfter = TimeSpan.FromHours(6);

    private readonly SchedulerHeartbeat heartbeat;
    private readonly TimeProvider timeProvider;

    public SchedulerHeartbeatHealthCheck(SchedulerHeartbeat heartbeat, TimeProvider timeProvider)
    {
        this.heartbeat = heartbeat;
        this.timeProvider = timeProvider;
    }

    public Task<HealthCheckResult> CheckHealthAsync(HealthCheckContext context, CancellationToken cancellationToken = default)
        => Task.FromResult(new HealthCheckResult(Evaluate(heartbeat, timeProvider.GetUtcNow())));

    internal static HealthStatus Evaluate(SchedulerHeartbeat heartbeat, DateTimeOffset nowUtc)
    {
        if (heartbeat.RunningJobSinceUtc is { } jobSince)
        {
            return nowUtc - jobSince <= JobStuckAfter ? HealthStatus.Healthy : HealthStatus.Degraded;
        }

        var reference = heartbeat.LastBeatUtc ?? heartbeat.CreatedAtUtc;
        return nowUtc - reference <= StaleAfter ? HealthStatus.Healthy : HealthStatus.Degraded;
    }
}
