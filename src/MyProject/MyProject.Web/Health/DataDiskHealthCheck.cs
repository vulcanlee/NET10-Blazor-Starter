using Microsoft.Extensions.Diagnostics.HealthChecks;
using Microsoft.Extensions.Options;
using MyProject.Models.Systems;
using MyProject.Web.SystemReports;

namespace MyProject.Web.Health;

/// <summary>
/// <c>/health/ready</c> 的 disk 檢查：資料庫所在磁碟剩不到 1 GB 回 Degraded（200，網站仍可服務）。
/// 門檻與健康頁「主機資源」相同；讀不到磁碟資訊（權限、網路分享離線）視為正常，交給健康頁與巡檢。
/// </summary>
public sealed class DataDiskHealthCheck : IHealthCheck
{
    internal const long MinimumFreeBytes = 1024L * 1024 * 1024;

    private readonly IOptions<SystemSettings> systemSettings;

    public DataDiskHealthCheck(IOptions<SystemSettings> systemSettings)
    {
        this.systemSettings = systemSettings;
    }

    public Task<HealthCheckResult> CheckHealthAsync(HealthCheckContext context, CancellationToken cancellationToken = default)
        => Task.FromResult(new HealthCheckResult(Evaluate(VolumeResolver.Resolve(systemSettings.Value.ExternalFileSystem.DatabasePath))));

    internal static HealthStatus Evaluate(VolumeInfo? volume)
        => volume is null || volume.FreeBytes >= MinimumFreeBytes ? HealthStatus.Healthy : HealthStatus.Degraded;
}
