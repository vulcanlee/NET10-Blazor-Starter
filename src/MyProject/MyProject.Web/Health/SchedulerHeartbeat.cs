namespace MyProject.Web.Health;

/// <summary>
/// 排程器心跳（<c>/health/ready</c> 的 scheduler 檢查用）。
/// <see cref="Scheduling.JobSchedulerWorker"/> 每次迴圈（最多一分鐘一次）呼叫 <see cref="Beat"/>；
/// 迴圈裡同步執行排程作業時以 <see cref="JobStarted"/>／<see cref="JobFinished"/> 標示，
/// 長時間作業（備份、月報）期間不會被誤判為停擺。只放記憶體，不寫資料庫。
/// </summary>
public sealed class SchedulerHeartbeat
{
    private readonly TimeProvider timeProvider;
    private long lastBeatTicks;
    private long jobStartedTicks;

    public SchedulerHeartbeat(TimeProvider timeProvider)
    {
        this.timeProvider = timeProvider;
        CreatedAtUtc = timeProvider.GetUtcNow();
    }

    /// <summary>建立時間（≈ 網站啟動時間），用來判斷排程器是否還在暖機。</summary>
    public DateTimeOffset CreatedAtUtc { get; }

    public DateTimeOffset? LastBeatUtc => FromTicks(Interlocked.Read(ref lastBeatTicks));

    /// <summary>排程迴圈正在同步執行的作業從何時開始；沒有則為 null。</summary>
    public DateTimeOffset? RunningJobSinceUtc => FromTicks(Interlocked.Read(ref jobStartedTicks));

    public void Beat() => Interlocked.Exchange(ref lastBeatTicks, timeProvider.GetUtcNow().UtcTicks);

    public void JobStarted() => Interlocked.Exchange(ref jobStartedTicks, timeProvider.GetUtcNow().UtcTicks);

    public void JobFinished()
    {
        Interlocked.Exchange(ref jobStartedTicks, 0);
        Beat();
    }

    private static DateTimeOffset? FromTicks(long ticks)
        => ticks == 0 ? null : new DateTimeOffset(ticks, TimeSpan.Zero);
}
