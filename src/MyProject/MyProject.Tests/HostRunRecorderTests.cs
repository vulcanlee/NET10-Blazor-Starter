using Microsoft.Data.Sqlite;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.Logging.Abstractions;
using MyProject.AccessDatas;
using MyProject.AccessDatas.Models;
using MyProject.Web.Health;

namespace MyProject.Tests;

/// <summary>網站執行紀錄（0.10.56 起）：啟動記一列、正常關閉補時間、刪掉 30 天前的、只讀本機。</summary>
public sealed class HostRunRecorderTests : IAsyncLifetime
{
    private static readonly DateTimeOffset Now = new(2026, 12, 10, 4, 0, 0, TimeSpan.Zero);
    private readonly SqliteConnection connection = new("Data Source=:memory:");

    public async Task InitializeAsync()
    {
        await connection.OpenAsync();
        await using var context = CreateContext();
        await context.Database.EnsureCreatedAsync();
    }

    public async Task DisposeAsync() => await connection.DisposeAsync();

    private BackendDBContext CreateContext() => new(new DbContextOptionsBuilder<BackendDBContext>().UseSqlite(connection).Options);

    private HostRunRecorder CreateRecorder(TimeProvider time)
        => new(new TestDbContextFactory(connection), time, NullLogger<HostRunRecorder>.Instance);

    [Fact]
    public async Task StartAndStop_RecordTheCurrentProcess_AndDropOldRows()
    {
        await using (var context = CreateContext())
        {
            context.HostRunLog.AddRange(
                new HostRunLog { MachineName = Environment.MachineName, ProcessId = 1, StartedAtUtc = Now.AddDays(-31).UtcDateTime },
                new HostRunLog { MachineName = Environment.MachineName, ProcessId = 2, StartedAtUtc = Now.AddDays(-1).UtcDateTime },
                new HostRunLog { MachineName = "OTHER-HOST", ProcessId = 3, StartedAtUtc = Now.AddHours(-2).UtcDateTime });
            await context.SaveChangesAsync();
        }

        var time = new ManualTimeProvider(Now);
        var recorder = CreateRecorder(time);
        await recorder.StartAsync(CancellationToken.None);

        var runs = await recorder.GetRunsAsync(Now.AddDays(-7).UtcDateTime, CancellationToken.None);
        Assert.NotNull(runs);
        Assert.Equal([2, Environment.ProcessId], runs.Select(x => x.ProcessId));
        Assert.False(runs[0].IsCurrent);
        Assert.True(runs[1].IsCurrent);
        Assert.Null(runs[1].StoppedAtUtc);

        time.Advance(TimeSpan.FromMinutes(5));
        await recorder.StopAsync(CancellationToken.None);

        await using var check = CreateContext();
        Assert.False(await check.HostRunLog.AnyAsync(x => x.ProcessId == 1));
        var current = await check.HostRunLog.SingleAsync(x => x.ProcessId == Environment.ProcessId);
        Assert.Equal(Now.AddMinutes(5).UtcDateTime, current.StoppedAtUtc);
    }

    [Fact]
    public async Task Failures_DoNotThrow()
    {
        await connection.CloseAsync();
        var recorder = CreateRecorder(new ManualTimeProvider(Now));

        await recorder.StartAsync(CancellationToken.None);
        await recorder.StopAsync(CancellationToken.None);
        Assert.Null(await recorder.GetRunsAsync(Now.AddDays(-1).UtcDateTime, CancellationToken.None));
    }
}
