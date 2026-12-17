using System.Diagnostics;
using Microsoft.AspNetCore.Authentication;
using Microsoft.AspNetCore.Mvc.Infrastructure;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.Options;
using MyProject.AccessDatas;
using MyProject.Models.Systems;
using MyProject.Business.Helpers;
using MyProject.Business.Services.Other;
using MyProject.Web.Ai;
using MyProject.Web.Auth;
using MyProject.Web.Caching;
using MyProject.Web.Components.Commons;
using System.Threading.Channels;
using MyProject.Web.Configuration;
using MyProject.Web.Diagnostics;
using MyProject.Web.Email;
using MyProject.Web.Scheduling;
using MyProject.Web.SystemReports;
using MyProject.Share.Helpers;

namespace MyProject.Web.Health;

public interface ISystemHealthService
{
    /// <param name="requestOrigin">開健康頁的網址（例如 <c>https://erp.公司.com</c>），一併檢查它的 HTTPS 憑證；巡檢報告與系統管理助理不傳。</param>
    Task<SystemHealthReport> GetReportAsync(CancellationToken cancellationToken = default, string? requestOrigin = null);

    /// <summary>
    /// 不花錢的檢查項目（0.10.39 起，給系統巡檢報告）：略過 LLM API 探測（會計費）與寄信伺服器登入，
    /// 其餘 18 項照常檢查。唯一的對外連線是「HTTPS 憑證」連自己網站的對外網址讀憑證（0.10.56 起）。AI 與寄信的健康改由報告從實際的呼叫與寄信紀錄判斷。
    /// ⚠️ 項目的 <see cref="SystemHealthItem.Evidence"/> 含路徑與設定值，不可以放進報告內容。
    /// </summary>
    Task<IReadOnlyList<SystemHealthItem>> GetPassiveItemsAsync(CancellationToken cancellationToken = default);
}

public sealed class SystemHealthService : ISystemHealthService
{
    private readonly BackendDBContext context;
    private readonly IConfiguration configuration;
    private readonly IWebHostEnvironment environment;
    private readonly IActionDescriptorCollectionProvider actionDescriptorProvider;
    private readonly IOptions<AuthenticationOptions> authenticationOptions;
    private readonly IOptions<JwtSettings> jwtOptions;
    private readonly IOptions<SystemSettings> systemSettingsOptions;
    private readonly IOptions<SwaggerSettings> swaggerOptions;
    private readonly IOptions<CorsSettings> corsOptions;
    private readonly IHealthLogReader logReader;
    private readonly SystemStartupState startupState;
    private readonly IAiHealthProbe aiHealthProbe;
    private readonly ICacheService cacheService;
    private readonly IOptionsMonitor<AiSettings> aiOptions;
    private readonly IOptionsMonitor<AiPricingSettings> aiPricingOptions;
    private readonly IOptionsMonitor<AiModelSettings> aiModelOptions;
    private readonly IOptions<CacheSettings> cacheOptions;
    private readonly IEmailHealthProbe emailHealthProbe;
    private readonly IOptionsMonitor<EmailSettings> emailOptions;
    private readonly ILogger<SystemHealthService> logger;
    private readonly LoggingPipelineMonitor pipelineMonitor;
    private readonly ChannelReader<ExceptionLogEntry> exceptionQueue;
    private readonly ScheduledJobOverviewService scheduledJobOverview;
    private readonly HostResourceSampler hostResourceSampler;
    private readonly IOptionsMonitor<SystemReportSettings> systemReportOptions;
    private readonly INLogFilePathResolver nlogPathResolver;
    private readonly OsEventReader osEventReader;
    private readonly HostRunRecorder hostRunRecorder;
    private readonly TimeProvider timeProvider;
    private readonly CertificateProbe certificateProbe;
    private readonly IOptions<ClientSettings> clientOptions;

    public SystemHealthService(
        BackendDBContext context,
        IConfiguration configuration,
        IWebHostEnvironment environment,
        IActionDescriptorCollectionProvider actionDescriptorProvider,
        IOptions<AuthenticationOptions> authenticationOptions,
        IOptions<JwtSettings> jwtOptions,
        IOptions<SystemSettings> systemSettingsOptions,
        IOptions<SwaggerSettings> swaggerOptions,
        IOptions<CorsSettings> corsOptions,
        IHealthLogReader logReader,
        SystemStartupState startupState,
        IAiHealthProbe aiHealthProbe,
        ICacheService cacheService,
        IOptionsMonitor<AiSettings> aiOptions,
        IOptionsMonitor<AiPricingSettings> aiPricingOptions,
        IOptions<CacheSettings> cacheOptions,
        IEmailHealthProbe emailHealthProbe,
        IOptionsMonitor<EmailSettings> emailOptions,
        ILogger<SystemHealthService> logger,
        LoggingPipelineMonitor pipelineMonitor,
        ChannelReader<ExceptionLogEntry> exceptionQueue,
        ScheduledJobOverviewService scheduledJobOverview,
        IOptionsMonitor<AiModelSettings> aiModelOptions,
        HostResourceSampler hostResourceSampler,
        IOptionsMonitor<SystemReportSettings> systemReportOptions,
        INLogFilePathResolver nlogPathResolver,
        OsEventReader osEventReader,
        HostRunRecorder hostRunRecorder,
        TimeProvider timeProvider,
        CertificateProbe certificateProbe,
        IOptions<ClientSettings> clientOptions)
    {
        this.certificateProbe = certificateProbe;
        this.clientOptions = clientOptions;
        this.osEventReader = osEventReader;
        this.hostRunRecorder = hostRunRecorder;
        this.timeProvider = timeProvider;
        this.hostResourceSampler = hostResourceSampler;
        this.systemReportOptions = systemReportOptions;
        this.nlogPathResolver = nlogPathResolver;
        this.aiModelOptions = aiModelOptions;
        this.scheduledJobOverview = scheduledJobOverview;
        this.pipelineMonitor = pipelineMonitor;
        this.exceptionQueue = exceptionQueue;
        this.context = context;
        this.configuration = configuration;
        this.environment = environment;
        this.actionDescriptorProvider = actionDescriptorProvider;
        this.authenticationOptions = authenticationOptions;
        this.jwtOptions = jwtOptions;
        this.systemSettingsOptions = systemSettingsOptions;
        this.swaggerOptions = swaggerOptions;
        this.corsOptions = corsOptions;
        this.logReader = logReader;
        this.startupState = startupState;
        this.aiHealthProbe = aiHealthProbe;
        this.cacheService = cacheService;
        this.aiOptions = aiOptions;
        this.aiPricingOptions = aiPricingOptions;
        this.cacheOptions = cacheOptions;
        this.emailHealthProbe = emailHealthProbe;
        this.logger = logger;
        this.emailOptions = emailOptions;
    }

    public async Task<SystemHealthReport> GetReportAsync(CancellationToken cancellationToken = default, string? requestOrigin = null)
    {
        var checks = await ReadHostChecksAsync(requestOrigin, cancellationToken);
        var host = ReadHostResources(checks);
        var items = new List<SystemHealthItem>
        {
            CheckApplication(),
            CheckApi(),
            await CheckDatabaseAsync(cancellationToken),
            CheckLogging(),
            CheckAuthentication(),
            CheckFileSystem(),
            CheckCpu(host.Snapshot),
            CheckMemory(host.Memory, host.ProcessWorkingSetBytes),
            CheckDiskSpace(host.Drives),
            CheckOsEvents(checks.OsEvents),
            CheckRestarts(checks.Restarts),
            CheckRuntime(checks.System),
            CheckCertificates(checks.Certificates),
            CheckSecuritySettings(),
            await CheckAiAsync(cancellationToken),
            await CheckCacheAsync(cancellationToken),
            CheckAiPricing(),
            await CheckEmailAsync(cancellationToken),
            CheckLoggingPipeline(),
            await CheckScheduledJobsAsync()
        };

        var score = SystemHealthScoreCalculator.CalculateScore(items);

        return new SystemHealthReport
        {
            CheckedAt = DateTimeOffset.Now,
            Score = score,
            Status = SystemHealthScoreCalculator.GetStatus(score),
            Light = SystemHealthScoreCalculator.GetLight(score),
            Items = items,
            HostResources = host,
        };
    }

    public async Task<IReadOnlyList<SystemHealthItem>> GetPassiveItemsAsync(CancellationToken cancellationToken = default)
    {
        // 磁碟空間也在這裡（項目清單與健康頁一致），但巡檢報告不把它轉成發現：容量由 CAP-VOLUME 負責。
        var checks = await ReadHostChecksAsync(null, cancellationToken);
        var host = ReadHostResources(checks);
        return
        [
            CheckApplication(),
            CheckApi(),
            await CheckDatabaseAsync(cancellationToken),
            CheckLogging(),
            CheckAuthentication(),
            CheckFileSystem(),
            CheckCpu(host.Snapshot),
            CheckMemory(host.Memory, host.ProcessWorkingSetBytes),
            CheckDiskSpace(host.Drives),
            CheckOsEvents(checks.OsEvents),
            CheckRestarts(checks.Restarts),
            CheckRuntime(checks.System),
            CheckCertificates(checks.Certificates),
            CheckSecuritySettings(),
            await CheckCacheAsync(cancellationToken),
            CheckAiPricing(),
            CheckLoggingPipeline(),
            await CheckScheduledJobsAsync(),
        ];
    }

    private SystemHealthItem CheckApplication()
    {
        var systemInfo = systemSettingsOptions.Value.SystemInformation;
        var uptime = DateTimeOffset.Now - startupState.StartedAt;

        return CreateItem(
            "網站 / 應用程式",
            "Application",
            10,
            string.IsNullOrWhiteSpace(systemInfo.SystemVersion)
                ? SystemHealthStatus.Degraded
                : SystemHealthStatus.Healthy,
            $"執行環境：{PlainTerms.Environment(environment.EnvironmentName)}；版本：{systemInfo.SystemVersion}；啟動時間：{startupState.StartedAt.ToString(DisplayFormats.DateTimeSeconds)}；已運作：{PlainTerms.Duration(uptime)}。",
            string.IsNullOrWhiteSpace(systemInfo.SystemVersion) ? "SystemVersion 未設定。" : null);
    }

    private SystemHealthItem CheckApi()
    {
        var controllerCount = actionDescriptorProvider.ActionDescriptors.Items
            .Count(action => action.RouteValues.ContainsKey("controller"));
        var swaggerSettings = swaggerOptions.Value;
        var swaggerEvidence = environment.IsDevelopment() || swaggerSettings.EnabledInProduction
            ? "Swagger UI 依目前環境/設定可啟用"
            : "Swagger UI 在非開發環境預設關閉";

        var status = controllerCount > 0 ? SystemHealthStatus.Healthy : SystemHealthStatus.Unhealthy;

        return CreateItem(
            "API",
            "API",
            10,
            status,
            $"Controller action 數量：{controllerCount}；{swaggerEvidence}。",
            status == SystemHealthStatus.Healthy ? null : "找不到 Controller action 註冊。");
    }

    private async Task<SystemHealthItem> CheckDatabaseAsync(CancellationToken cancellationToken)
    {
        try
        {
            var canConnect = await context.Database.CanConnectAsync(cancellationToken);
            if (!canConnect)
            {
                return CreateItem(
                    "資料庫",
                    "Database",
                    25,
                    SystemHealthStatus.Unhealthy,
                    "Provider：SQLite；無法建立資料庫連線。",
                    "Database.CanConnectAsync 回傳 false。");
            }

            var pendingMigrations = context.Database.GetMigrations().Any()
                ? (await context.Database.GetPendingMigrationsAsync(cancellationToken)).Count()
                : 0;

            var status = pendingMigrations == 0
                ? SystemHealthStatus.Healthy
                : SystemHealthStatus.Degraded;

            return CreateItem(
                "資料庫",
                "Database",
                25,
                status,
                $"Provider：SQLite；可連線；待套用 migration：{pendingMigrations}。",
                pendingMigrations == 0 ? null : "仍有尚未套用的 EF Core migration。");
        }
        catch (Exception ex)
        {
            logger.LogWarning(ex, "Health check failed. Check={Check}", "Database");
            return CreateItem(
                "資料庫",
                "Database",
                25,
                SystemHealthStatus.Unhealthy,
                $"Provider：SQLite；檢查時發生 {ex.GetType().Name}。",
                $"資料庫檢查失敗：{ex.GetType().Name}。");
        }
    }

    private SystemHealthItem CheckLogging()
    {
        var logTail = logReader.ReadLatestLines(100);
        var logDirectory = string.IsNullOrWhiteSpace(logTail.FilePath)
            ? string.Empty
            : Path.GetDirectoryName(logTail.FilePath) ?? string.Empty;
        var directoryWritable = DirectoryIsWritable(logDirectory);
        var status = logTail.Status;

        if (!directoryWritable)
        {
            status = SystemHealthStatus.Unhealthy;
        }
        else if (status == SystemHealthStatus.Healthy && logTail.Lines.Count == 0)
        {
            status = SystemHealthStatus.Degraded;
        }

        return CreateItem(
            "日誌",
            "Logging",
            15,
            status,
            $"目錄：{(string.IsNullOrWhiteSpace(logDirectory) ? "未設定" : logDirectory)}；今日檔案：{logTail.FilePath}；最後讀取筆數：{logTail.Lines.Count}。",
            status == SystemHealthStatus.Healthy ? null : logTail.Message);
    }

    private SystemHealthItem CheckAuthentication()
    {
        var jwtSettings = jwtOptions.Value;
        // 0.10.8 起只用 Token 登入（登入 Cookie 的 scheme 已移除）：檢查 JWT 是預設驗證機制且設定完整。
        var schemes = authenticationOptions.Value.Schemes.Select(scheme => scheme.Name).ToHashSet(StringComparer.Ordinal);
        var hasJwt = schemes.Contains(Microsoft.AspNetCore.Authentication.JwtBearer.JwtBearerDefaults.AuthenticationScheme)
            && authenticationOptions.Value.DefaultScheme == Microsoft.AspNetCore.Authentication.JwtBearer.JwtBearerDefaults.AuthenticationScheme;
        var hasRequiredJwtSettings = !string.IsNullOrWhiteSpace(jwtSettings.Issuer)
            && !string.IsNullOrWhiteSpace(jwtSettings.Audience)
            && !string.IsNullOrWhiteSpace(jwtSettings.SigningKey)
            && jwtSettings.SigningKey.Length >= 32;
        var usesDevelopmentKeyInProduction = environment.IsProduction()
            && JwtSettings.IsPlaceholderSigningKey(jwtSettings.SigningKey);

        var status = hasJwt && hasRequiredJwtSettings && !usesDevelopmentKeyInProduction
            ? SystemHealthStatus.Healthy
            : SystemHealthStatus.Unhealthy;

        return CreateItem(
            "身分驗證",
            "Authentication",
            15,
            status,
            $"JWT bearer（預設）：{hasJwt}；Issuer：{MaskPresence(jwtSettings.Issuer)}；Audience：{MaskPresence(jwtSettings.Audience)}；SigningKey 長度：{jwtSettings.SigningKey.Length}。",
            status == SystemHealthStatus.Healthy ? null : "JWT 設定不完整，或 Production 仍使用開發用 JWT key。");
    }

    /// <summary>「檔案系統」要檢查的目錄（鍵是報告裡顯示的名稱）。</summary>
    internal static IReadOnlyList<KeyValuePair<string, string>> FileSystemPaths(ExternalFileSystem fs) =>
    [
        new("Database", fs.DatabasePath),
        new("Download", fs.DownloadPath),
        new("Upload", fs.UploadPath),
        new("ProjectFile", fs.ProjectFilePath),
        new("Exception", fs.ExceptionPath),
        new("TokenUsage", fs.TokenUsagePath),
        new("AiCallLog", fs.AiCallLogPath),
        new("AiAgentConversation", fs.AiAgentConversationPath),
        new("AuditContent", fs.AuditContentPath),
        new("DataProtectionKey", fs.DataProtectionKeyPath),
        new("Backup", fs.BackupPath),
        new("AuditKey", fs.AuditKeyPath),
        new("DataRoot", fs.DataRootPath),
    ];

    private SystemHealthItem CheckFileSystem()
    {
        var paths = FileSystemPaths(systemSettingsOptions.Value.ExternalFileSystem);

        var failures = paths
            .Where(path => string.IsNullOrWhiteSpace(path.Value) || !Directory.Exists(path.Value) || !DirectoryIsWritable(path.Value))
            .Select(path => path.Key)
            .ToList();
        var status = failures.Count == 0 ? SystemHealthStatus.Healthy : SystemHealthStatus.Unhealthy;

        return CreateItem(
            "檔案系統",
            "FileSystem",
            10,
            status,
            string.Join("；", paths.Select(path => $"{path.Key}：{path.Value}")),
            status == SystemHealthStatus.Healthy ? null : $"目錄不存在或不可寫入：{string.Join(", ", failures)}。");
    }

    /// <summary>
    /// 日誌與例外管線本身（LOG-22）：記錄機制壞了卻沒人知道，是最難發現的一種故障。
    /// 數值都是「本次啟動以來」的累計。
    /// </summary>
    private SystemHealthItem CheckLoggingPipeline()
    {
        double? freeGb = null;
        try
        {
            var basePath = configuration.GetValue<string>("NLog:BasePath");
            var root = string.IsNullOrWhiteSpace(basePath) ? null : Path.GetPathRoot(Path.GetFullPath(basePath));
            if (string.IsNullOrWhiteSpace(root) == false)
            {
                freeGb = new DriveInfo(root).AvailableFreeSpace / 1024d / 1024d / 1024d;
            }
        }
        catch (Exception ex)
        {
            logger.LogWarning(ex, "Health check failed. Check={Check}", "LogDisk");
        }

        return EvaluateLoggingPipeline(
            pipelineMonitor.Snapshot(),
            exceptionQueue.CanCount ? exceptionQueue.Count : 0,
            ExceptionLogProvider.QueueCapacity,
            ExceptionLogProvider.DroppedCount,
            freeGb);
    }

    /// <summary>
    /// 判斷「日誌管線」的狀態。純函式，方便測試各種組合。
    /// 不健康：日誌磁碟剩不到 200 MB，或例外佇列已滿。
    /// 降級：任何丟棄、寫入失敗、告警失敗、NLog 內部錯誤，佇列使用率達八成，或磁碟剩不到 1 GB。
    /// 前端回報被頻率限制擋下的筆數只列在佐證、不影響狀態：那是限流照設計運作。
    /// </summary>
    internal static SystemHealthItem EvaluateLoggingPipeline(
        LoggingPipelineSnapshot snapshot,
        int queueLength,
        int queueCapacity,
        long droppedEntries,
        double? logDiskFreeGb)
    {
        var problems = new List<string>();
        var status = SystemHealthStatus.Healthy;

        void Degrade(string problem)
        {
            problems.Add(problem);
            if (status == SystemHealthStatus.Healthy)
            {
                status = SystemHealthStatus.Degraded;
            }
        }

        void Fail(string problem)
        {
            problems.Add(problem);
            status = SystemHealthStatus.Unhealthy;
        }

        if (logDiskFreeGb is < 0.2)
        {
            Fail("日誌所在磁碟可用空間低於 200 MB，日誌即將無法寫入。");
        }
        else if (logDiskFreeGb is < 1)
        {
            Degrade("日誌所在磁碟可用空間低於 1 GB。");
        }

        if (queueLength >= queueCapacity)
        {
            Fail("例外佇列已滿，新的例外會被丟棄。");
        }
        else if (queueLength >= queueCapacity * 0.8)
        {
            Degrade("例外佇列使用率已達八成。");
        }

        if (droppedEntries > 0)
        {
            Degrade($"有 {droppedEntries:N0} 筆例外因佇列滿載被丟棄。");
        }

        if (snapshot.WriteFailures > 0)
        {
            Degrade($"有 {snapshot.WriteFailures:N0} 筆例外寫入資料庫失敗。");
        }

        if (snapshot.AlertQueueFailures + snapshot.AlertSendFailures > 0)
        {
            Degrade($"例外告警信有 {snapshot.AlertQueueFailures + snapshot.AlertSendFailures:N0} 封未能送出。");
        }

        if (snapshot.NLogInternalErrors > 0)
        {
            Degrade($"NLog 發生 {snapshot.NLogInternalErrors:N0} 次內部錯誤（請看 NLog 內部日誌）。");
        }

        var lastWriteFailure = snapshot.LastWriteFailureAt?.ToLocalTime().ToString("yyyy/MM/dd HH:mm:ss") ?? "—";
        var disk = logDiskFreeGb is null ? "未設定或無法讀取" : $"{logDiskFreeGb:N2} GB";
        var evidence =
            $"本次啟動以來：例外佇列 {queueLength:N0}/{queueCapacity:N0}；丟棄 {droppedEntries:N0}；"
            + $"寫入失敗 {snapshot.WriteFailures:N0}（最後 {lastWriteFailure}）；"
            + $"告警入列失敗 {snapshot.AlertQueueFailures:N0}、寄送失敗 {snapshot.AlertSendFailures:N0}；"
            + $"NLog 內部錯誤 {snapshot.NLogInternalErrors:N0}；日誌磁碟可用 {disk}。";

        return CreateItem(
            "日誌管線",
            "LoggingPipeline",
            10,
            status,
            evidence,
            problems.Count == 0 ? null : string.Join(" ", problems));
    }

    private async Task<SystemHealthItem> CheckScheduledJobsAsync()
    {
        try
        {
            return EvaluateScheduledJobs(await scheduledJobOverview.GetOverviewAsync());
        }
        catch (Exception ex)
        {
            logger.LogWarning(ex, "Health check failed. Check={Check}", "ScheduledJobs");
            return CreateItem(
                "排程作業",
                "ScheduledJobs",
                5,
                SystemHealthStatus.Unhealthy,
                "無法讀取排程作業的狀態。",
                "讀取排程作業狀態時發生錯誤，詳細內容請看系統例外紀錄。");
        }
    }

    /// <summary>
    /// 排程作業（0.9.96 起）：啟用中的作業最近一次執行失敗 → 異常；總開關關閉、作業逾期沒有被任何行程執行、
    /// 或執行中的設定被改壞 → 警示。「逾期」是唯一看得出「應用程式集區閒置停止、排程根本沒跑」的地方。
    /// </summary>
    internal static SystemHealthItem EvaluateScheduledJobs(ScheduledJobOverview overview)
    {
        var problems = new List<string>();
        var status = SystemHealthStatus.Healthy;

        void Degrade(string problem)
        {
            problems.Add(problem);
            if (status == SystemHealthStatus.Healthy)
            {
                status = SystemHealthStatus.Degraded;
            }
        }

        var failed = overview.Items
            .Where(x => x.IsEnabled && x.LastFinishedRun?.Status == JobRunStatuses.Failed)
            .Select(x => x.DisplayName)
            .ToList();
        if (failed.Count > 0)
        {
            problems.Add($"最近一次執行失敗：{string.Join("、", failed)}。");
            status = SystemHealthStatus.Unhealthy;
        }

        var overdue = overview.Items.Where(x => x.OverdueSlotUtc is not null).Select(x => x.DisplayName).ToList();
        if (!overview.SchedulingEnabled)
        {
            Degrade("排程總開關已關閉（ScheduledJobSettings:Enabled），作業不會自動執行；要恢復請聯絡系統維護人員。");
        }
        else if (overdue.Count > 0)
        {
            Degrade($"逾期未執行：{string.Join("、", overdue)}（網站可能閒置停止，請確認 IIS 的「永遠執行」與閒置逾時設定）。");
        }

        if (overview.SettingsError is not null)
        {
            Degrade("排程設定有誤，目前沿用上一份正確的設定。");
        }

        var enabledCount = overview.Items.Count(x => x.IsEnabled);
        var evidence = $"{overview.Items.Count} 個作業，啟用 {enabledCount} 個；最近一次失敗 {failed.Count} 個；逾期 {overdue.Count} 個。";

        return CreateItem(
            "排程作業",
            "ScheduledJobs",
            5,
            status,
            evidence,
            problems.Count == 0 ? null : string.Join(" ", problems));
    }

    /// <summary>「磁碟空間」評分目錄的用途名稱（鍵是 <see cref="FileSystemPaths"/> 的鍵）。</summary>
    private static readonly Dictionary<string, string> DiskPurposeLabels = new(StringComparer.Ordinal)
    {
        ["Database"] = "資料庫",
        ["Download"] = "下載暫存",
        ["Upload"] = "上傳暫存",
        ["ProjectFile"] = "專案附件",
        ["Exception"] = "例外堆疊檔",
        ["TokenUsage"] = "Token 用量原始檔",
        ["AiCallLog"] = "AI 對話紀錄",
        ["AiAgentConversation"] = "Agent 對話與巡檢報告",
        ["AuditContent"] = "稽核內容檔",
        ["DataProtectionKey"] = "資料保護金鑰",
        ["Backup"] = "系統備份",
        ["AuditKey"] = "稽核金鑰",
        ["DataRoot"] = "資料根目錄",
    };

    /// <summary>
    /// 讀這台電腦的 CPU（背景取樣）、記憶體與磁碟。評分的磁碟＝程式目錄、<see cref="FileSystemPaths"/> 全部資料目錄與日誌目錄所在的磁碟；
    /// 其他本機硬碟只列出不評分。
    /// </summary>
    private HostResourceDetails ReadHostResources(HostChecks checks)
    {
        MemoryInfo? memory = null;
        try
        {
            memory = HostResourceReader.ReadMemory();
        }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException)
        {
            logger.LogWarning(ex, "Health check failed. Check={Check}", "Memory");
        }

        var scoredPaths = new List<KeyValuePair<string, string?>> { new("程式", AppContext.BaseDirectory) };
        scoredPaths.AddRange(FileSystemPaths(systemSettingsOptions.Value.ExternalFileSystem)
            .Select(x => new KeyValuePair<string, string?>(DiskPurposeLabels.GetValueOrDefault(x.Key, x.Key), x.Value)));
        scoredPaths.Add(new("日誌檔", nlogPathResolver.GetLogDirectory()));

        using var process = Process.GetCurrentProcess();
        return new HostResourceDetails
        {
            Snapshot = hostResourceSampler.GetSnapshot(),
            Memory = memory,
            ProcessWorkingSetBytes = process.WorkingSet64,
            Drives = HostResourceRules.CollectDrives(scoredPaths, VolumeResolver.Resolve, ReadLocalFixedDrives(), systemReportOptions.CurrentValue),
            OsEvents = checks.OsEvents,
            Certificates = checks.Certificates,
            System = checks.System,
            Restarts = checks.Restarts,
        };
    }

    /// <summary>已就緒的本機硬碟（不含網路磁碟、光碟、抽取式裝置）。</summary>
    private List<VolumeInfo> ReadLocalFixedDrives()
    {
        var drives = new List<VolumeInfo>();
        try
        {
            foreach (var drive in DriveInfo.GetDrives().Where(x => x.DriveType == DriveType.Fixed))
            {
                try
                {
                    if (drive.IsReady)
                    {
                        drives.Add(new VolumeInfo(drive.RootDirectory.FullName, drive.TotalSize, drive.AvailableFreeSpace));
                    }
                }
                catch (Exception ex) when (ex is IOException or UnauthorizedAccessException)
                {
                    logger.LogDebug(ex, "Health check skipped a drive. Check={Check}", "Disk");
                }
            }
        }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException)
        {
            logger.LogWarning(ex, "Health check failed. Check={Check}", "Disk");
        }

        return drives;
    }

    private static string FormatPercent(double value) => $"{value:0.#}%";

    private static SystemHealthItem CheckCpu(HostResourceSnapshot snapshot)
    {
        var status = HostResourceRules.EvaluateCpu(snapshot);
        var current = snapshot.CpuCurrentPercent is { } c ? FormatPercent(c) : "－";
        string evidence;
        if (!snapshot.CpuSupported)
        {
            evidence = "無法取得這台電腦的 CPU 使用率（不扣分）。";
        }
        else if (!HostResourceRules.HasEnoughCpuSamples(snapshot))
        {
            evidence = $"取樣中（已取樣 {(int)snapshot.Window.TotalSeconds} 秒，滿 1 分鐘後才判定）；目前：{current}；邏輯處理器：{Environment.ProcessorCount} 個。";
        }
        else
        {
            evidence = $"{WindowText(snapshot.Window)}平均：{FormatPercent(snapshot.CpuAveragePercent!.Value)}；目前：{current}；邏輯處理器：{Environment.ProcessorCount} 個。";
        }

        return CreateItem(
            "CPU",
            "Cpu",
            5,
            status,
            evidence,
            status switch
            {
                SystemHealthStatus.Unhealthy => $"CPU {WindowText(snapshot.Window)}平均使用率達 {HostResourceRules.CpuUnhealthyPercent}% 以上。",
                SystemHealthStatus.Degraded => $"CPU {WindowText(snapshot.Window)}平均使用率達 {HostResourceRules.CpuDegradedPercent}% 以上。",
                _ => null,
            });
    }

    /// <summary>「近 N 分鐘」：取樣不滿 5 分鐘時照實際分鐘數寫，不滿 1 分鐘寫秒數。</summary>
    internal static string WindowText(TimeSpan window) => window < TimeSpan.FromMinutes(1)
        ? $"近 {(int)window.TotalSeconds} 秒"
        : $"近 {(int)Math.Round(window.TotalMinutes)} 分鐘";

    private static SystemHealthItem CheckMemory(MemoryInfo? memory, long processWorkingSetBytes)
    {
        var status = HostResourceRules.EvaluateMemory(memory);
        var process = $"本網站使用：{SizeFormatHelper.FormatBytes(processWorkingSetBytes)}";
        var evidence = memory is { } m
            ? $"實體記憶體：共 {SizeFormatHelper.FormatBytes(m.TotalBytes)}，可用 {SizeFormatHelper.FormatBytes(m.AvailableBytes)}（{FormatPercent(m.AvailableBytes * 100.0 / m.TotalBytes)}）；{process}。"
            : $"無法取得這台電腦的記憶體用量（不扣分）；{process}。";

        return CreateItem(
            "記憶體",
            "Memory",
            5,
            status,
            evidence,
            status switch
            {
                SystemHealthStatus.Unhealthy => $"可用實體記憶體低於 {HostResourceRules.MemoryUnhealthyFreePercent}%。",
                SystemHealthStatus.Degraded => $"可用實體記憶體低於 {HostResourceRules.MemoryDegradedFreePercent}%。",
                _ => null,
            });
    }

    private SystemHealthItem CheckDiskSpace(IReadOnlyList<HostDriveUsage> drives)
    {
        var settings = systemReportOptions.CurrentValue;
        var scored = drives.Where(x => x.IsScored).ToList();
        var status = HostResourceRules.Worst(scored);
        var evidence = scored.Count == 0
            ? "沒有需要評分的磁碟。"
            : string.Join("；", scored.Select(x => x.FreePercent is { } percent
                ? $"{x.Root}（{string.Join("、", x.Purposes)}）共 {SizeFormatHelper.FormatBytes(x.TotalBytes!.Value)}，已用 {SizeFormatHelper.FormatBytes(x.TotalBytes.Value - x.FreeBytes!.Value)}（{FormatPercent(100 - percent)}），可用 {SizeFormatHelper.FormatBytes(x.FreeBytes.Value)}（{FormatPercent(percent)}）"
                : $"{x.Root}（{string.Join("、", x.Purposes)}）無法讀取")) + "。";

        var problems = scored.Where(x => x.Status != SystemHealthStatus.Healthy).Select(x => x.FreePercent is null
            ? $"{x.Root} 無法讀取容量"
            : x.Status == SystemHealthStatus.Unhealthy
                ? $"{x.Root} 可用空間低於 {settings.CapacityRedFreePercent}%{(settings.CapacityRedFreeGb > 0 ? $" 或 {settings.CapacityRedFreeGb} GB" : string.Empty)}"
                : $"{x.Root} 可用空間低於 {settings.EffectiveOrangeFreePercent}%").ToList();

        return CreateItem(
            "磁碟空間",
            "Disk",
            10,
            status,
            evidence,
            problems.Count == 0 ? null : string.Join("；", problems) + "。");
    }

    /// <summary>讀事件記錄並分類（本網站的程序依最近 7 天的網站執行紀錄比對）。</summary>
    /// <summary>作業系統事件、網站重啟、執行環境與 HTTPS 憑證要用的資料（0.10.56 起）。</summary>
    private sealed record HostChecks(
        OsEventSummary OsEvents,
        RestartSummary? Restarts,
        HostSystemInfo System,
        IReadOnlyList<CertificateCheck> Certificates);

    private async Task<HostChecks> ReadHostChecksAsync(string? requestOrigin, CancellationToken cancellationToken)
    {
        var now = timeProvider.GetUtcNow();
        // 多讀一天：7 天窗口開頭的事件要比對到前一次執行，重啟判定也要看窗口前一次執行是怎麼結束的。
        var runs = await hostRunRecorder.GetRunsAsync((now - OsEventRules.Window - TimeSpan.FromDays(1)).UtcDateTime, cancellationToken);
        return new HostChecks(
            ReadOsEvents(runs ?? [], now),
            runs is null ? null : HostSystemRules.EvaluateRestarts(runs, now.UtcDateTime),
            HostSystemInfoReader.Read(),
            await certificateProbe.CheckAsync(CertificateUrls(requestOrigin), cancellationToken));
    }

    /// <summary>
    /// 要檢查憑證的網址：<c>EmailSettings:PublicBaseUrl</c>、<c>ClientSettings:BaseUrl</c>，健康頁另加開頁的網址；只取 https、以主機與連接埠去重。
    /// </summary>
    private List<Uri> CertificateUrls(string? requestOrigin)
        => new[] { emailOptions.CurrentValue.PublicBaseUrl, clientOptions.Value.BaseUrl, requestOrigin }
            .Select(x => Uri.TryCreate(x?.Trim(), UriKind.Absolute, out var uri) && uri.Scheme == Uri.UriSchemeHttps ? uri : null)
            .OfType<Uri>()
            .DistinctBy(x => x.GetLeftPart(UriPartial.Authority), StringComparer.OrdinalIgnoreCase)
            .ToList();

    private OsEventSummary ReadOsEvents(IReadOnlyList<HostRun> runs, DateTimeOffset now)
    {
        var read = osEventReader.Read();
        if (read.Unavailable is { } reason)
        {
            return new OsEventSummary(SystemHealthStatus.Healthy, reason, []);
        }

        var context = new OsEventContext(runs, Environment.GetEnvironmentVariable("APP_POOL_ID"), environment.ContentRootPath);
        var matches = OsEventRules.Match(read.Events, context, now);
        return new OsEventSummary(OsEventRules.Evaluate(matches, now), null, matches);
    }

    /// <summary>網站重啟（0.10.56 起）：最近 24 小時的啟動次數與非正常結束次數。</summary>
    private static SystemHealthItem CheckRestarts(RestartSummary? summary)
    {
        if (summary is null)
        {
            return CreateItem("網站重啟", "Restarts", 5, SystemHealthStatus.Healthy, "無法讀取網站執行紀錄（不扣分）。", null);
        }

        var problems = new List<string>();
        if (summary.AbnormalExits > 0)
        {
            problems.Add($"有 {summary.AbnormalExits} 次沒有正常關閉就結束（當掉或被強制結束）");
        }

        if (summary.Starts >= HostSystemRules.RestartDegradedStarts)
        {
            problems.Add($"啟動了 {summary.Starts} 次（{HostSystemRules.RestartDegradedStarts} 次以上）");
        }

        return CreateItem(
            "網站重啟",
            "Restarts",
            5,
            summary.Status,
            $"最近 24 小時：啟動 {summary.Starts} 次（含目前這次），非正常結束 {summary.AbnormalExits} 次。",
            problems.Count == 0 ? null : $"最近 24 小時{string.Join("，", problems)}。");
    }

    /// <summary>執行環境版本（0.10.56 起）：主機的 .NET 執行環境不可比建置時 SDK 內含的版本舊（舊版可能有已修補的弱點）。</summary>
    private static SystemHealthItem CheckRuntime(HostSystemInfo system)
    {
        var builtWith = HostSystemRules.ParseVersion(system.BuiltWithRuntime);
        var status = HostSystemRules.EvaluateRuntime(Environment.Version, builtWith);
        var evidence = $".NET 執行環境：{system.RuntimeVersion}；ASP.NET Core：{system.AspNetCoreVersion}；建置時的版本：{system.BuiltWithRuntime ?? "無法取得"}。";

        return CreateItem(
            "執行環境版本",
            "Runtime",
            5,
            status,
            evidence,
            status == SystemHealthStatus.Healthy
                ? null
                : $"主機的 .NET 執行環境 {system.RuntimeVersion} 比建置時的 {system.BuiltWithRuntime} 舊，請在主機安裝 {system.BuiltWithRuntime} 以上的版本（IIS 是 Hosting Bundle）。");
    }

    /// <summary>HTTPS 憑證（0.10.56 起）：取最差的一個網址；都連不上或沒有 https 網址時不扣分。</summary>
    private SystemHealthItem CheckCertificates(IReadOnlyList<CertificateCheck> checks)
    {
        var now = timeProvider.GetUtcNow();
        if (checks.Count == 0)
        {
            return CreateItem("HTTPS 憑證", "Certificate", 10, SystemHealthStatus.Healthy,
                "沒有可檢查的 https 網址（不扣分）：請以 https 開啟這一頁，或請系統維護人員設定對外網址（EmailSettings:PublicBaseUrl）。", null);
        }

        var results = checks.Select(x => (Check: x, Status: HostSystemRules.EvaluateCertificate(x, now))).ToList();
        var status = results.Max(x => x.Status);
        var evidence = string.Join("；", results.Select(x => x.Check switch
        {
            { Failure: { } failure } => $"{x.Check.Url}：{failure}（不扣分）",
            { NotAfter: { } notAfter } => $"{x.Check.Url}：{timeProvider.ToLocalUnzoned(notAfter):yyyy/MM/dd} 到期（剩 {Math.Floor((notAfter - now).TotalDays):0} 天）"
                + (x.Check.Errors == System.Net.Security.SslPolicyErrors.None ? string.Empty : $"，憑證無效（{x.Check.Errors}）"),
            _ => $"{x.Check.Url}：無法取得",
        })) + "。";
        var problems = results.Where(x => x.Status != SystemHealthStatus.Healthy).Select(x => x.Check.Errors != System.Net.Security.SslPolicyErrors.None
            ? $"{x.Check.Url} 的憑證無效"
            : x.Status == SystemHealthStatus.Unhealthy
                ? $"{x.Check.Url} 的憑證 {HostSystemRules.CertificateUnhealthyDays} 天內到期或已過期"
                : $"{x.Check.Url} 的憑證 {HostSystemRules.CertificateDegradedDays} 天內到期").ToList();

        return CreateItem(
            "HTTPS 憑證",
            "Certificate",
            10,
            status,
            evidence,
            problems.Count == 0 ? null : string.Join("；", problems) + "，請更新憑證。");
    }

    /// <summary>
    /// 作業系統事件（0.10.56 起）。Evidence 只寫分類與次數，不放事件訊息（會進巡檢報告與系統管理助理）；訊息只在健康頁的明細表。
    /// </summary>
    private SystemHealthItem CheckOsEvents(OsEventSummary summary)
    {
        if (summary.Unavailable is { } reason)
        {
            return CreateItem("作業系統事件", "OsEvents", 10, SystemHealthStatus.Healthy, $"無法取得（不扣分）：{reason}", null);
        }

        var now = timeProvider.GetUtcNow();
        var groups = summary.Events
            .GroupBy(x => x.Kind)
            .OrderBy(x => x.Key)
            .Select(x => (Kind: x.Key, Recent: x.Count(e => e.Event.Time >= now - OsEventRules.SevereWindow), Total: x.Count()))
            .ToList();
        var evidence = groups.Count == 0
            ? "最近 7 天沒有需要注意的作業系統事件。"
            : "最近 7 天：" + string.Join("；", groups.Select(x => $"{OsEventRules.Label(x.Kind)} {x.Total} 次（24 小時內 {x.Recent} 次）")) + "。";
        var severeRecent = groups.Where(x => OsEventRules.IsSevere(x.Kind) && x.Recent > 0).Select(x => OsEventRules.Label(x.Kind)).ToList();

        return CreateItem(
            "作業系統事件",
            "OsEvents",
            10,
            summary.Status,
            evidence,
            summary.Status switch
            {
                SystemHealthStatus.Unhealthy => $"24 小時內發生：{string.Join("、", severeRecent)}。",
                SystemHealthStatus.Degraded => $"最近 7 天發生：{string.Join("、", groups.Select(x => OsEventRules.Label(x.Kind)))}。",
                _ => null,
            });
    }

    private SystemHealthItem CheckSecuritySettings()
    {
        var swaggerSettings = swaggerOptions.Value;
        var corsSettings = corsOptions.Value;
        var returnExceptionDetails = configuration.GetValue<bool?>("Security:ReturnExceptionDetails");
        var productionRisk = environment.IsProduction()
            && (swaggerSettings.EnabledInProduction || returnExceptionDetails == true);
        var status = productionRisk ? SystemHealthStatus.Degraded : SystemHealthStatus.Healthy;

        return CreateItem(
            "安全設定",
            "Security",
            10,
            status,
            $"Swagger.EnabledInProduction：{swaggerSettings.EnabledInProduction}；CORS origins：{corsSettings.AllowedOrigins.Length}；ReturnExceptionDetails：{returnExceptionDetails?.ToString() ?? "null"}。",
            status == SystemHealthStatus.Healthy ? null : "Production 開啟了診斷或 Swagger 設定，請確認是否符合部署政策。");
    }

    /// <summary>
    /// LLM API 檢測（權重 10）：實際送一句 hello，確認 API 真的有回應。
    ///
    /// ⚠️ 這是唯一一項<b>每次開頁面都會產生費用</b>的檢查，且會記進「Token 用量」
    /// （作業名稱「系統健康檢測」）。逾時由 AiHealthProbe 自己控制在 30 秒，
    /// 刻意不沿用 AiSettings.TimeoutSeconds（預設 600 秒）。
    ///
    /// AI 是選配功能：未設定時回黃燈而非紅燈，否則沒接 AI 的部署會永遠是紅的。
    /// </summary>
    private async Task<SystemHealthItem> CheckAiAsync(CancellationToken cancellationToken)
    {
        try
        {
            var probe = await aiHealthProbe.ProbeAsync(cancellationToken);

            if (probe.IsConfigured == false)
            {
                return CreateItem(
                    "LLM API",
                    "Ai",
                    10,
                    SystemHealthStatus.Degraded,
                    "AI 未設定（選配功能），未發出任何請求。",
                    probe.Message);
            }

            var status = probe.Success ? SystemHealthStatus.Healthy : SystemHealthStatus.Unhealthy;

            return CreateItem(
                "LLM API",
                "Ai",
                10,
                status,
                $"端點：{probe.EndpointHost}；模型：{probe.ModelName}；耗時：{probe.ElapsedMilliseconds} ms。",
                status == SystemHealthStatus.Healthy ? null : probe.Message);
        }
        catch (Exception ex)
        {
            logger.LogWarning(ex, "Health check failed. Check={Check}", "Ai");
            // AiHealthProbe 內部已全程吞例外，這裡是最後一道保險 ——
            // 單一項目絕不能讓整份報告掛掉（其他檢查項目沒有這層保護）。
            return CreateItem(
                "LLM API",
                "Ai",
                10,
                SystemHealthStatus.Unhealthy,
                $"檢查時發生 {ex.GetType().Name}。",
                $"LLM 檢查失敗：{ex.GetType().Name}。");
        }
    }

    /// <summary>
    /// 快取服務實測（權重 10）：寫一筆 sentinel 再讀回比對，確認快取真的能用。
    ///
    /// 只看設定不夠 —— Provider 設成 Redis 但連不上時，設定看起來完全正常。
    /// ⚠️ DistributedCacheService 不吞例外，Redis 掛掉會直接往外拋，所以整段必須包住。
    /// </summary>
    private async Task<SystemHealthItem> CheckCacheAsync(CancellationToken cancellationToken)
    {
        var settings = cacheOptions.Value;

        // GetProvider() 在 provider 打錯字時會拋例外，先擋下來翻成可讀訊息。
        string providerName;
        try
        {
            providerName = settings.GetProvider().ToString();
        }
        catch (Exception ex)
        {
            logger.LogWarning(ex, "Health check failed. Check={Check}", "CacheProvider");
            return CreateItem(
                "快取服務",
                "Cache",
                10,
                SystemHealthStatus.Unhealthy,
                $"Provider 設定值無法解析：{settings.Provider}。",
                $"快取 provider 設定錯誤：{ex.GetType().Name}。");
        }

        var evidence =
            $"Provider：{providerName}；InstanceName：{settings.InstanceName}；"
            + $"Redis 連線字串：{MaskPresence(settings.RedisConnection)}";

        try
        {
            using var timeoutSource = CancellationTokenSource.CreateLinkedTokenSource(cancellationToken);
            timeoutSource.CancelAfter(TimeSpan.FromSeconds(5));

            var key = $"health:probe:{Guid.NewGuid():N}";
            var expected = Guid.NewGuid().ToString("N");

            var stopwatch = Stopwatch.StartNew();
            await cacheService.SetAsync(key, expected, TimeSpan.FromMinutes(1), timeoutSource.Token);
            var actual = await cacheService.GetAsync<string>(key, timeoutSource.Token);
            stopwatch.Stop();

            await cacheService.RemoveAsync(key, timeoutSource.Token);

            var matched = string.Equals(actual, expected, StringComparison.Ordinal);
            var status = matched ? SystemHealthStatus.Healthy : SystemHealthStatus.Degraded;

            return CreateItem(
                "快取服務",
                "Cache",
                10,
                status,
                $"{evidence}；往返耗時：{stopwatch.ElapsedMilliseconds} ms。",
                matched ? null : "寫入後讀回的值與寫入值不符，快取可能未真正生效。");
        }
        catch (Exception ex)
        {
            logger.LogWarning(ex, "Health check failed. Check={Check}", "Cache");
            return CreateItem(
                "快取服務",
                "Cache",
                10,
                SystemHealthStatus.Unhealthy,
                $"{evidence}；讀寫測試發生 {ex.GetType().Name}。",
                $"快取讀寫失敗：{ex.GetType().Name}。");
        }
    }

    /// <summary>
    /// 要查得到費率的模型：預設模型、快速模型（0.10.22 起，有填才算）與系統參數替各功能指定的模型（0.9.142 起），不分大小寫去重。
    /// </summary>
    internal static List<string> ModelsToPrice(AiSettings aiSettings, AiModelSettings modelSettings)
        => new[] { aiSettings.Model, aiSettings.FastModel?.Trim() }
            .Where(model => !string.IsNullOrWhiteSpace(model))
            .Select(model => model!)
            .Concat(modelSettings.OverriddenModels())
            .Distinct(StringComparer.OrdinalIgnoreCase)
            .ToList();

    /// <summary>
    /// AI 計費表涵蓋率（權重 5）：確認目前使用的模型在 AiPricingSettings 裡查得到價格。
    ///
    /// 查不到不影響系統運作，但「Token 用量」頁的費用會靜默記成未定價（估算為 0），
    /// 對帳時才會發現少算 —— 所以值得一個黃燈。
    ///
    /// 比對邏輯直接重用 AiUsageCostCalculator.Resolve，不自己實作：
    /// 它是完全比對優先、再取後綴合法的最長前綴，自己寫一份必然會和實際計費行為不一致。
    /// </summary>
    private SystemHealthItem CheckAiPricing()
    {
        var aiSettings = aiOptions.CurrentValue;
        var pricing = aiPricingOptions.CurrentValue;

        if (AiChatEndpoint.Validate(aiSettings) is not null)
        {
            return CreateItem(
                "AI 計費表",
                "AiPricing",
                5,
                SystemHealthStatus.Healthy,
                "AI 未啟用，無需計費表。",
                null);
        }

        if (pricing.UsdToTwd <= 0)
        {
            return CreateItem(
                "AI 計費表",
                "AiPricing",
                5,
                SystemHealthStatus.Degraded,
                $"模型：{aiSettings.Model}；匯率 UsdToTwd：{pricing.UsdToTwd}。",
                "UsdToTwd 未設定（小於等於 0），所有呼叫都會記為未定價。");
        }

        var resolved = ModelsToPrice(aiSettings, aiModelOptions.CurrentValue)
            .Select(model => (Model: model, Price: AiUsageCostCalculator.Resolve(pricing, model)))
            .ToList();
        var unpriced = resolved.Where(x => x.Price is null).Select(x => x.Model).ToList();
        var status = unpriced.Count > 0 ? SystemHealthStatus.Degraded : SystemHealthStatus.Healthy;

        return CreateItem(
            "AI 計費表",
            "AiPricing",
            5,
            status,
            $"模型：{string.Join("、", resolved.Select(x => $"{x.Model}（{x.Price?.Key ?? "無價格"}）"))}；"
            + $"計費表筆數：{pricing.Models.Count}；匯率：{pricing.UsdToTwd}。",
            unpriced.Count > 0
                ? $"模型 {string.Join("、", unpriced)} 在 AiPricingSettings.Models 查無對應價格，費用會估算為 0（記為未定價）。"
                : null);
    }

    /// <summary>
    /// 寄信服務（權重 10）。
    ///
    /// 寄信是選配功能：None（未啟用）與 Pickup（開發用，信不會真的寄出）回黃燈而非紅燈，
    /// 比照 LLM 的做法。Smtp 才實測：5 秒內完成連線＋加密＋登入為綠燈，不實際寄信。
    /// </summary>
    private async Task<SystemHealthItem> CheckEmailAsync(CancellationToken cancellationToken)
    {
        var settings = emailOptions.CurrentValue;

        if (!settings.TryGetProvider(out var provider))
        {
            return CreateItem(
                "寄信服務",
                "Email",
                10,
                SystemHealthStatus.Unhealthy,
                $"Provider 設定值無法解析：{settings.Provider}。",
                "寄信 provider 設定錯誤，只接受 None、Pickup 或 Smtp。");
        }

        if (provider == EmailProvider.None)
        {
            return CreateItem(
                "寄信服務",
                "Email",
                10,
                SystemHealthStatus.Degraded,
                "Provider：None；寄信功能未啟用（選配功能），系統不會寄出任何信件，登入頁也不提供忘記密碼。",
                "尚未設定寄信服務。");
        }

        if (provider == EmailProvider.Pickup)
        {
            return CreateItem(
                "寄信服務",
                "Email",
                10,
                SystemHealthStatus.Degraded,
                $"Provider：Pickup；信件寫入 {settings.PickupDirectory}，不會真正寄出。",
                "Pickup 僅供開發使用，正式環境請改用 Smtp。");
        }

        var evidence =
            $"Provider：Smtp；主機：{settings.Host}:{settings.Port}；加密：{settings.Security}；"
            + $"登入帳號：{MaskPresence(settings.UserName)}；寄件者：{MaskPresence(settings.FromAddress)}";

        // EmailHealthProbe 內部已吞下所有例外並自帶 5 秒上限。
        var probe = await emailHealthProbe.ProbeAsync(cancellationToken);

        return CreateItem(
            "寄信服務",
            "Email",
            10,
            probe.Success ? SystemHealthStatus.Healthy : SystemHealthStatus.Unhealthy,
            $"{evidence}；耗時：{probe.ElapsedMilliseconds} ms。",
            probe.Success ? null : probe.Message);
    }

    private static SystemHealthItem CreateItem(
        string name,
        string category,
        int weight,
        SystemHealthStatus status,
        string evidence,
        string? failureMessage)
    {
        return new SystemHealthItem
        {
            Name = name,
            Category = category,
            Weight = weight,
            Status = status,
            Light = SystemHealthScoreCalculator.GetLight(status),
            Evidence = evidence,
            FailureMessage = failureMessage
        };
    }

    private static string MaskPresence(string value)
    {
        return string.IsNullOrWhiteSpace(value) ? "未設定" : "已設定";
    }

    private static bool DirectoryIsWritable(string directoryPath)
    {
        if (string.IsNullOrWhiteSpace(directoryPath) || !Directory.Exists(directoryPath))
        {
            return false;
        }

        try
        {
            var testFile = Path.Combine(directoryPath, $".health-write-{Guid.NewGuid():N}.tmp");
            File.WriteAllText(testFile, "ok");
            File.Delete(testFile);
            return true;
        }
        catch
        {
            return false;
        }
    }
}
