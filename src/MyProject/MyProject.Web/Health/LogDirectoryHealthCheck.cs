using Microsoft.Extensions.Diagnostics.HealthChecks;
using MyProject.Web.Diagnostics;

namespace MyProject.Web.Health;

/// <summary>
/// <c>/health/ready</c> 的 logs 檢查：日誌目錄寫不進去回 Unhealthy（503）——出事時沒有任何紀錄可查。
/// 註冊為 singleton，結果快取 <see cref="CacheFor"/>：這是匿名端點，不能被打一次就寫一次檔。
/// </summary>
public sealed class LogDirectoryHealthCheck : IHealthCheck
{
    internal static readonly TimeSpan CacheFor = TimeSpan.FromSeconds(30);

    private readonly INLogFilePathResolver pathResolver;
    private readonly TimeProvider timeProvider;
    private readonly ILogger<LogDirectoryHealthCheck> logger;
    private readonly object gate = new();
    private DateTimeOffset checkedAtUtc = DateTimeOffset.MinValue;
    private HealthStatus cached;

    public LogDirectoryHealthCheck(IConfiguration configuration, IWebHostEnvironment environment, TimeProvider timeProvider, ILogger<LogDirectoryHealthCheck> logger)
        : this(new NLogFilePathResolver(configuration, environment), timeProvider, logger)
    {
    }

    internal LogDirectoryHealthCheck(INLogFilePathResolver pathResolver, TimeProvider timeProvider, ILogger<LogDirectoryHealthCheck> logger)
    {
        this.pathResolver = pathResolver;
        this.timeProvider = timeProvider;
        this.logger = logger;
    }

    public Task<HealthCheckResult> CheckHealthAsync(HealthCheckContext context, CancellationToken cancellationToken = default)
    {
        var now = timeProvider.GetUtcNow();
        lock (gate)
        {
            if (now - checkedAtUtc >= CacheFor)
            {
                cached = DirectoryProbe.IsWritable(pathResolver.GetLogDirectory()) ? HealthStatus.Healthy : HealthStatus.Unhealthy;
                checkedAtUtc = now;
                if (cached == HealthStatus.Unhealthy)
                {
                    // 日誌檔本身可能寫不進去，但其他輸出（主控台、事件檢視器）仍收得到。
                    logger.LogWarning("Log directory readiness check failed: the log directory is missing or not writable.");
                }
            }

            return Task.FromResult(new HealthCheckResult(cached));
        }
    }
}
