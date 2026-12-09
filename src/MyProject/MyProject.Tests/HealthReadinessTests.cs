using System.Net;
using System.Text.Json;
using Microsoft.Extensions.Diagnostics.HealthChecks;
using Microsoft.Extensions.Logging.Abstractions;
using MyProject.Web.Diagnostics;
using MyProject.Web.Health;
using MyProject.Web.SystemReports;

namespace MyProject.Tests;

/// <summary>
/// /health/ready 的四項檢查與匿名回應格式（外部看門狗 scripts/Watch-SiteHealth.ps1 依此判斷停機與警告）。
/// </summary>
public class HealthReadinessTests : IClassFixture<ApiTestApplicationFactory>
{
    private static readonly DateTimeOffset Start = new(2026, 12, 9, 0, 0, 0, TimeSpan.Zero);
    private readonly ApiTestApplicationFactory factory;

    public HealthReadinessTests(ApiTestApplicationFactory factory)
    {
        this.factory = factory;
    }

    [Fact]
    public async Task Ready_ShouldReturnJsonWithOnlyStatusPerCheck()
    {
        using var client = factory.CreateClient();

        var response = await client.GetAsync("/health/ready");
        var json = await response.Content.ReadAsStringAsync();

        Assert.Equal(HttpStatusCode.OK, response.StatusCode);
        Assert.Equal("application/json", response.Content.Headers.ContentType?.MediaType);
        Assert.Contains("no-store", response.Headers.CacheControl?.ToString());

        using var document = JsonDocument.Parse(json);
        var root = document.RootElement;
        Assert.Equal(["status", "checks"], root.EnumerateObject().Select(x => x.Name));
        Assert.Equal("Healthy", root.GetProperty("status").GetString());
        var checks = root.GetProperty("checks").EnumerateObject().ToDictionary(x => x.Name, x => x.Value.GetString());
        Assert.Equal(["database", "disk", "logs", "scheduler"], checks.Keys.Order());
        Assert.All(checks.Values, value => Assert.Equal("Healthy", value));

        // 匿名端點：不可以帶出路徑或描述文字。
        Assert.DoesNotContain(Path.GetTempPath().TrimEnd('\\', '/').Replace("\\", "\\\\"), json);
        Assert.DoesNotContain("description", json, StringComparison.OrdinalIgnoreCase);
    }

    [Fact]
    public async Task LogDirectory_MissingDirectory_ShouldBeUnhealthy()
    {
        var check = CreateLogCheck(Path.Combine(Path.GetTempPath(), "missing-" + Guid.NewGuid().ToString("N")), new ManualTimeProvider(Start));

        var result = await check.CheckHealthAsync(new HealthCheckContext());

        Assert.Equal(HealthStatus.Unhealthy, result.Status);
        Assert.Null(result.Description);
    }

    [Fact]
    public async Task LogDirectory_ShouldCacheResultForThirtySeconds()
    {
        var directory = Path.Combine(Path.GetTempPath(), "log-check-" + Guid.NewGuid().ToString("N"));
        var clock = new ManualTimeProvider(Start);
        var check = CreateLogCheck(directory, clock);

        Assert.Equal(HealthStatus.Unhealthy, (await check.CheckHealthAsync(new HealthCheckContext())).Status);

        Directory.CreateDirectory(directory);
        try
        {
            clock.Advance(TimeSpan.FromSeconds(29));
            Assert.Equal(HealthStatus.Unhealthy, (await check.CheckHealthAsync(new HealthCheckContext())).Status);

            clock.Advance(TimeSpan.FromSeconds(1));
            Assert.Equal(HealthStatus.Healthy, (await check.CheckHealthAsync(new HealthCheckContext())).Status);
            Assert.Empty(Directory.EnumerateFiles(directory));
        }
        finally
        {
            Directory.Delete(directory, recursive: true);
        }
    }

    [Fact]
    public void Scheduler_NoBeatWithinGraceAfterStartup_ShouldBeHealthy()
    {
        var clock = new ManualTimeProvider(Start);
        var heartbeat = new SchedulerHeartbeat(clock);

        Assert.Equal(HealthStatus.Healthy, SchedulerHeartbeatHealthCheck.Evaluate(heartbeat, Start.AddMinutes(5)));
        Assert.Equal(HealthStatus.Degraded, SchedulerHeartbeatHealthCheck.Evaluate(heartbeat, Start.AddMinutes(5).AddSeconds(1)));
    }

    [Fact]
    public void Scheduler_StaleBeat_ShouldBeDegraded()
    {
        var clock = new ManualTimeProvider(Start);
        var heartbeat = new SchedulerHeartbeat(clock);
        clock.Advance(TimeSpan.FromMinutes(10));
        heartbeat.Beat();

        Assert.Equal(HealthStatus.Healthy, SchedulerHeartbeatHealthCheck.Evaluate(heartbeat, clock.GetUtcNow().AddMinutes(5)));
        Assert.Equal(HealthStatus.Degraded, SchedulerHeartbeatHealthCheck.Evaluate(heartbeat, clock.GetUtcNow().AddMinutes(6)));
    }

    [Fact]
    public void Scheduler_LongRunningJob_ShouldStayHealthyUntilStuck()
    {
        var clock = new ManualTimeProvider(Start);
        var heartbeat = new SchedulerHeartbeat(clock);
        heartbeat.Beat();
        heartbeat.JobStarted();

        Assert.Equal(HealthStatus.Healthy, SchedulerHeartbeatHealthCheck.Evaluate(heartbeat, Start.AddHours(2)));
        Assert.Equal(HealthStatus.Degraded, SchedulerHeartbeatHealthCheck.Evaluate(heartbeat, Start.AddHours(6).AddMinutes(1)));

        clock.Advance(TimeSpan.FromHours(2));
        heartbeat.JobFinished();
        Assert.Null(heartbeat.RunningJobSinceUtc);
        Assert.Equal(HealthStatus.Healthy, SchedulerHeartbeatHealthCheck.Evaluate(heartbeat, clock.GetUtcNow().AddMinutes(1)));
    }

    [Fact]
    public void DataDisk_ShouldDegradeBelowOneGigabyte()
    {
        const long gb = 1024L * 1024 * 1024;

        Assert.Equal(HealthStatus.Healthy, DataDiskHealthCheck.Evaluate(null));
        Assert.Equal(HealthStatus.Healthy, DataDiskHealthCheck.Evaluate(new VolumeInfo("C:\\", 100 * gb, gb)));
        Assert.Equal(HealthStatus.Degraded, DataDiskHealthCheck.Evaluate(new VolumeInfo("C:\\", 100 * gb, gb - 1)));
    }

    private static LogDirectoryHealthCheck CreateLogCheck(string directory, TimeProvider clock)
        => new(new FixedLogDirectory(directory), clock, NullLogger<LogDirectoryHealthCheck>.Instance);

    private sealed class FixedLogDirectory(string directory) : INLogFilePathResolver
    {
        public string GetLogDirectory() => directory;

        public string GetLogFilePath(DateOnly date) => Path.Combine(directory, $"{date:yyyy-MM-dd}.log");

        public IReadOnlyList<string> GetExistingFilesInRange(DateOnly from, DateOnly to) => [];
    }
}
