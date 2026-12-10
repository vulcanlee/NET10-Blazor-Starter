using Microsoft.EntityFrameworkCore;
using MyProject.AccessDatas;
using MyProject.AccessDatas.Models;
using MyProject.Share.Helpers;

namespace MyProject.Web.Health;

/// <summary>一次網站執行（一個程序）的紀錄。</summary>
/// <param name="IsCurrent">是不是目前這個程序。</param>
public sealed record HostRun(int ProcessId, DateTime StartedAtUtc, DateTime? StoppedAtUtc, bool IsCurrent);

/// <summary>
/// 網站執行紀錄（0.10.56 起）：啟動時在 <see cref="HostRunLog"/> 記一列並刪掉 30 天前的；正常關閉時（主機呼叫 <see cref="StopAsync"/>，
/// 包含 IIS 回收、重新部署）補上關閉時間。當掉或被強制結束不會走到 <see cref="StopAsync"/>，所以那一列沒有關閉時間。
/// 資料庫在 <c>app.Run()</c> 之前已初始化，這裡一定拿得到資料表。寫入失敗只記 Warning，不影響網站。
/// </summary>
public sealed class HostRunRecorder : IHostedService
{
    internal static readonly TimeSpan Retention = TimeSpan.FromDays(30);

    private readonly IDbContextFactory<BackendDBContext> contextFactory;
    private readonly TimeProvider timeProvider;
    private readonly ILogger<HostRunRecorder> logger;
    private int? currentRunId;

    public HostRunRecorder(IDbContextFactory<BackendDBContext> contextFactory, TimeProvider timeProvider, ILogger<HostRunRecorder> logger)
    {
        this.contextFactory = contextFactory;
        this.timeProvider = timeProvider;
        this.logger = logger;
    }

    public async Task StartAsync(CancellationToken cancellationToken)
    {
        try
        {
            var now = timeProvider.GetUtcNow().UtcDateTime;
            await using var context = await contextFactory.CreateDbContextAsync(cancellationToken);
            var cutoff = now - Retention;
            await context.HostRunLog.Where(x => x.StartedAtUtc < cutoff).ExecuteDeleteAsync(cancellationToken);

            var run = new HostRunLog
            {
                MachineName = TextTruncate.Cut(Environment.MachineName, 100)!,
                ProcessId = Environment.ProcessId,
                StartedAtUtc = now,
            };
            context.HostRunLog.Add(run);
            await context.SaveChangesAsync(cancellationToken);
            currentRunId = run.Id;
        }
        catch (Exception ex) when (ex is not OperationCanceledException)
        {
            logger.LogWarning(ex, "Host run record failed. Action={Action}", "Start");
        }
    }

    public async Task StopAsync(CancellationToken cancellationToken)
    {
        if (currentRunId is not { } id)
        {
            return;
        }

        try
        {
            var now = timeProvider.GetUtcNow().UtcDateTime;
            await using var context = await contextFactory.CreateDbContextAsync(cancellationToken);
            await context.HostRunLog.Where(x => x.Id == id)
                .ExecuteUpdateAsync(setters => setters.SetProperty(x => x.StoppedAtUtc, now), cancellationToken);
        }
        catch (Exception ex) when (ex is not OperationCanceledException)
        {
            logger.LogWarning(ex, "Host run record failed. Action={Action}", "Stop");
        }
    }

    /// <summary>這台主機從 <paramref name="sinceUtc"/> 起啟動的程序，依啟動時間排序；讀不到回 null。</summary>
    public async Task<IReadOnlyList<HostRun>?> GetRunsAsync(DateTime sinceUtc, CancellationToken cancellationToken)
    {
        try
        {
            await using var context = await contextFactory.CreateDbContextAsync(cancellationToken);
            var machine = TextTruncate.Cut(Environment.MachineName, 100)!;
            var rows = await context.HostRunLog.AsNoTracking()
                .Where(x => x.MachineName == machine && x.StartedAtUtc >= sinceUtc)
                .OrderBy(x => x.StartedAtUtc)
                .ToListAsync(cancellationToken);
            return rows.Select(x => new HostRun(x.ProcessId, x.StartedAtUtc, x.StoppedAtUtc, x.Id == currentRunId)).ToList();
        }
        catch (Exception ex) when (ex is not OperationCanceledException)
        {
            logger.LogWarning(ex, "Host run record failed. Action={Action}", "Read");
            return null;
        }
    }
}
