using Microsoft.Data.Sqlite;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.Options;
using MyProject.AccessDatas;
using MyProject.Business.Helpers;
using MyProject.Business.Services.DataAccess;
using MyProject.Business.Services.Other;
using MyProject.Models.Systems;
using MyProject.Web.Ai;
using MyProject.Web.Backup;
using MyProject.Web.Configuration;
using MyProject.Web.Diagnostics;
using MyProject.Web.Health;
using MyProject.Web.Scheduling;
using MyProject.Web.Scheduling.Jobs;

namespace MyProject.Web.SystemReports;

/// <summary>
/// 收集系統巡檢報告的事實（0.10.39 起）。每個區塊各自 try/catch：一個來源讀不到只會變成一則「無法查詢」的黃燈，
/// 不讓整份報告失敗。不花錢、不對外連線（健康檢查用不花錢模式），沒有登入使用者也能跑（排程作業）。
///
/// ⚠️ 不寫稽核：這是系統自己的巡檢，不是有人在瀏覽資料。不要改呼叫會寫瀏覽稽核的查詢方法（例如系統管理助理的工具）。
/// </summary>
public sealed class SystemReportCollector
{
    private readonly ISystemHealthService healthService;
    private readonly ScheduledJobOverviewService jobOverview;
    private readonly BackupStore backupStore;
    private readonly SystemReportMetricsService metricsService;
    private readonly ILogQueryService logQueryService;
    private readonly CapacityProbe capacityProbe;
    private readonly CapacitySnapshotService snapshotService;
    private readonly IAiQuotaService quotaService;
    private readonly BackupVerifier backupVerifier;
    private readonly OffsiteBackupCopier offsiteCopier;
    private readonly IDbContextFactory<BackendDBContext> contextFactory;
    private readonly IOptionsMonitor<ExceptionAlertSettings> alertOptions;
    private readonly IOptionsMonitor<EmailSettings> emailOptions;
    private readonly IOptionsMonitor<AiSettings> aiOptions;
    private readonly TimeProvider timeProvider;
    private readonly ILogger<SystemReportCollector> logger;

    public SystemReportCollector(
        ISystemHealthService healthService,
        ScheduledJobOverviewService jobOverview,
        BackupStore backupStore,
        SystemReportMetricsService metricsService,
        ILogQueryService logQueryService,
        CapacityProbe capacityProbe,
        CapacitySnapshotService snapshotService,
        IAiQuotaService quotaService,
        BackupVerifier backupVerifier,
        OffsiteBackupCopier offsiteCopier,
        IDbContextFactory<BackendDBContext> contextFactory,
        IOptionsMonitor<ExceptionAlertSettings> alertOptions,
        IOptionsMonitor<EmailSettings> emailOptions,
        IOptionsMonitor<AiSettings> aiOptions,
        TimeProvider timeProvider,
        ILogger<SystemReportCollector> logger)
    {
        this.healthService = healthService;
        this.jobOverview = jobOverview;
        this.backupStore = backupStore;
        this.metricsService = metricsService;
        this.logQueryService = logQueryService;
        this.capacityProbe = capacityProbe;
        this.snapshotService = snapshotService;
        this.quotaService = quotaService;
        this.backupVerifier = backupVerifier;
        this.offsiteCopier = offsiteCopier;
        this.contextFactory = contextFactory;
        this.alertOptions = alertOptions;
        this.emailOptions = emailOptions;
        this.aiOptions = aiOptions;
        this.timeProvider = timeProvider;
        this.logger = logger;
    }

    public async Task<SystemReportFacts> CollectAsync(SystemReportPeriod period, CancellationToken cancellationToken)
    {
        var nowLocal = timeProvider.GetLocalNow().DateTime;
        var nowUtc = timeProvider.GetUtcNow().UtcDateTime;
        var zone = timeProvider.LocalTimeZone;
        var failures = new List<SystemReportSourceFailure>();
        var limitations = new List<string>();

        var health = await TryAsync(SystemReportSections.Health, "健康檢查", failures,
            () => healthService.GetPassiveItemsAsync(cancellationToken));
        var jobs = await TryAsync(SystemReportSections.Jobs, "排程作業狀態", failures, jobOverview.GetOverviewAsync);
        var backups = await TryAsync(SystemReportSections.Backup, "備份清單", failures,
            () => Task.FromResult(backupStore.List()));

        TimeSpan? backupInterval = null;
        DateTime? nextBackup = null;
        if (jobs?.Items.FirstOrDefault(x => x.Name == SystemBackupJob.JobName) is { } backupJob && backupJob.IsEnabled
            && ScheduleCalculator.TryParse(backupJob.Cron, out var backupCron))
        {
            var first = ScheduleCalculator.NextOccurrenceUtc(backupCron!, nowUtc, zone);
            var second = first is { } f ? ScheduleCalculator.NextOccurrenceUtc(backupCron!, f, zone) : null;
            if (first is { } a && second is { } b)
            {
                backupInterval = b - a;
            }

            nextBackup = backupJob.NextRunLocal;
        }

        var range = Range(period, zone, nowUtc);
        var metrics = await TryAsync(SystemReportSections.Errors, "例外、排程、寄信、AI 與安全事件的統計", failures,
            () => metricsService.GetAsync(range, cancellationToken));
        var previousMetrics = period.IsPeriodic
            ? await TryAsync(SystemReportSections.Errors, "上一期的統計", failures,
                () => metricsService.GetAsync(Range(period.Previous(), zone, nowUtc), cancellationToken))
            : null;

        var (errorCount, errorCapped) = await CountErrorLogsAsync(period, failures, cancellationToken);
        if (errorCapped)
        {
            limitations.Add($"Error 以上的日誌每天最多數 {LogQueryRequest.MaxTake:N0} 筆，報告上的筆數是「至少」。");
        }

        var capacity = await TryAsync(SystemReportSections.Capacity, "磁碟與資料目錄", failures,
            () => capacityProbe.MeasureAsync(cancellationToken));
        var volumes = new List<SystemReportVolumeFact>();
        IReadOnlyList<CapacitySnapshotRow>? history = null;
        if (capacity is not null)
        {
            limitations.AddRange(capacity.Notes);
            var historyFrom = nowLocal.Date.AddDays(-CapacityForecast.WindowDays);
            history = await TryAsync(SystemReportSections.Capacity, "容量快照", failures,
                () => snapshotService.GetHistoryAsync(period.Start < historyFrom ? period.Start : historyFrom));
            foreach (var volume in capacity.Volumes)
            {
                var samples = (history ?? [])
                    .Where(x => x.Category == CapacitySnapshotKinds.Volume && string.Equals(x.Key, volume.Root, StringComparison.OrdinalIgnoreCase) && x.UsedBytes is not null)
                    .Select(x => (x.SnapshotDate, x.UsedBytes!.Value))
                    .ToList();
                // 今天的量測也算一筆（快照作業還沒跑時也能用到最新的數字）。
                samples.RemoveAll(x => x.SnapshotDate.Date == nowLocal.Date);
                samples.Add((nowLocal.Date, volume.TotalBytes - volume.FreeBytes));
                volumes.Add(new SystemReportVolumeFact(volume, CapacityForecast.Predict(samples, volume.FreeBytes)));
            }

            if (volumes.Count > 0 && volumes.All(x => !x.Forecast.HasEnoughData))
            {
                var days = volumes.Max(x => x.Forecast.SampleDays);
                limitations.Add($"容量快照目前只有 {days} 天（至少要 {CapacityForecast.MinimumSampleDays} 天），暫時無法預估幾天後用完，只看剩餘空間。");
            }
        }

        var aiConfigured = AiChatEndpoint.Validate(aiOptions.CurrentValue) is null;
        var quota = aiConfigured
            ? await TryAsync(SystemReportSections.Ai, "AI 用量上限", failures, () => quotaService.GetStatusAsync(null, cancellationToken))
            : null;

        // 週報、月報：備份可還原驗證（最新一份；沒有備份時另有 BKP-NONE）。
        var verification = period.IsPeriodic && backups is { Count: > 0 }
            ? await TryAsync(SystemReportSections.Backup, "備份可還原驗證", failures, () => backupVerifier.VerifyAsync(backups.MaxBy(x => x.CreatedAtLocal)!, cancellationToken))
            : null;

        // 異地複製（0.10.52 起）：直接比對異地目錄裡有沒有最新一份，不另外存狀態。
        var offsite = backups is null ? null : offsiteCopier.Inspect(backups.MaxBy(x => x.CreatedAtLocal));

        // 週報、月報：運作中的資料庫做 PRAGMA quick_check（0.10.52 起；唯讀、不經 EF）。記憶體資料庫不檢查。
        bool? quickCheckPassed = null;
        if (period.IsPeriodic
            && await TryAsync(SystemReportSections.Capacity, "資料庫快速檢查", failures, () => QuickCheckLiveDatabaseAsync(cancellationToken)) is { } quickCheck)
        {
            quickCheckPassed = quickCheck == NotChecked ? null : SqliteSnapshot.IsOk(quickCheck);
            if (quickCheckPassed == false)
            {
                logger.LogError("The live database failed PRAGMA quick_check. Result={Result}", quickCheck);
            }
        }

        // 月報：AI 費用（和上個月比）；季末那個月的月報：帳號與權限清查（涵蓋整季）。
        var aiCost = period.IncludesAiCost
            ? await TryAsync(SystemReportSections.Ai, "AI 費用", failures,
                () => metricsService.GetAiCostAsync(period.Start, period.End, period.Previous().Start, cancellationToken))
            : null;
        var review = period.IncludesAccountReview
            ? await TryAsync(SystemReportSections.Security, "帳號與權限清查", failures,
                () => metricsService.GetAccountReviewAsync(Range(period.Quarter, zone, nowUtc).StartUtc, range.EndUtc, nowUtc, nowLocal, StaleAccountDays, cancellationToken))
            : null;

        limitations.Add("日誌管線與告警的計數從網站上次啟動起算，重新啟動後歸零。");

        return new SystemReportFacts
        {
            Period = period,
            NowLocal = nowLocal,
            Health = health,
            Jobs = jobs,
            Backups = backups,
            BackupInterval = backupInterval,
            NextBackupLocal = nextBackup,
            Metrics = metrics,
            ErrorLogCount = errorCount,
            ErrorLogCapped = errorCapped,
            Capacity = capacity,
            Volumes = volumes,
            EmailProvider = emailOptions.CurrentValue.Provider,
            AiConfigured = aiConfigured,
            Quota = quota,
            Zone = zone,
            PreviousMetrics = previousMetrics,
            CapacityHistory = history,
            BackupVerification = verification,
            OffsiteCopy = offsite,
            DatabaseQuickCheckPassed = quickCheckPassed,
            ExceptionAlertsEnabled = alertOptions.CurrentValue.IsEnabled,
            AiCost = aiCost,
            AccountReview = review,
            Failures = failures,
            Limitations = limitations,
        };
    }

    /// <summary>帳號清查：超過這麼多天沒有登入算「久未登入」。</summary>
    public const int StaleAccountDays = 90;

    private static SystemReportMetricsRange Range(SystemReportPeriod period, TimeZoneInfo zone, DateTime nowUtc)
        => new(
            period.Start, period.End,
            TimeZoneInfo.ConvertTimeToUtc(DateTime.SpecifyKind(period.Start, DateTimeKind.Unspecified), zone),
            TimeZoneInfo.ConvertTimeToUtc(DateTime.SpecifyKind(period.End, DateTimeKind.Unspecified), zone),
            nowUtc);

    /// <summary>區間內 Error 以上的日誌筆數：一天查一次（日誌查詢一次最多 3 天、最多 <see cref="LogQueryRequest.MaxTake"/> 筆）。</summary>
    private async Task<(int? Count, bool Capped)> CountErrorLogsAsync(SystemReportPeriod period, List<SystemReportSourceFailure> failures, CancellationToken cancellationToken)
    {
        try
        {
            var total = 0;
            var capped = false;
            for (var day = period.Start; day < period.End; day = day.AddDays(1))
            {
                var end = day.AddDays(1) < period.End ? day.AddDays(1) : period.End;
                var result = await logQueryService.QueryAsync(new LogQueryRequest
                {
                    StartTime = day,
                    EndTime = end.AddTicks(-1),
                    MinimumLevel = LogLevelRank.Error,
                    Take = LogQueryRequest.MaxTake,
                }, cancellationToken);
                var count = result.Entries.Count(x => x.Rank is LogLevelRank.Error or LogLevelRank.Fatal);
                total += count;
                capped |= result.Entries.Count >= LogQueryRequest.MaxTake;
            }

            return (total, capped);
        }
        catch (Exception ex) when (ex is not OperationCanceledException)
        {
            logger.LogWarning(ex, "System report source failed. Source={Source}", "ErrorLogs");
            failures.Add(new SystemReportSourceFailure(SystemReportSections.Errors, "日誌檔"));
            return (null, false);
        }
    }

    private const string NotChecked = "not-checked";

    /// <summary>運作中資料庫的 quick_check 結果；記憶體資料庫回 <see cref="NotChecked"/>（不檢查）。</summary>
    private async Task<string> QuickCheckLiveDatabaseAsync(CancellationToken cancellationToken)
    {
        string? databaseFile;
        await using (var context = await contextFactory.CreateDbContextAsync(cancellationToken))
        {
            databaseFile = CrossProcessFileLock.ResolveDatabaseFile(new SqliteConnectionStringBuilder(context.Database.GetConnectionString()).DataSource);
        }

        return databaseFile is null || !File.Exists(databaseFile) ? NotChecked : await SqliteSnapshot.QuickCheckAsync(databaseFile, cancellationToken);
    }

    private async Task<T?> TryAsync<T>(string section, string source, List<SystemReportSourceFailure> failures, Func<Task<T>> read)
        where T : class
    {
        try
        {
            return await read();
        }
        catch (Exception ex) when (ex is not OperationCanceledException)
        {
            logger.LogWarning(ex, "System report source failed. Section={Section}", section);
            failures.Add(new SystemReportSourceFailure(section, source));
            return null;
        }
    }
}
