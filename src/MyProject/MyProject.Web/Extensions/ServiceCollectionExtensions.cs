using Microsoft.AspNetCore.Cors.Infrastructure;
using Microsoft.AspNetCore.DataProtection;
using Microsoft.AspNetCore.Localization;
using Microsoft.AspNetCore.RateLimiting;
using Microsoft.Data.Sqlite;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.DependencyInjection.Extensions;
using Microsoft.Extensions.Options;
using MyProject.AccessDatas;
using MyProject.Web.Downloads;
using MyProject.Dtos.Commons;
using MyProject.Business.Services.DataAccess;
using MyProject.Business.Services.Other;
using MyProject.Business.Services.Other.AuditIntegrity;
using MyProject.Business.Startup;
using MyProject.Models.Systems;
using MyProject.Share.Helpers;
using MyProject.Web.Ai;
using MyProject.Web.Ai.Agents;
using MyProject.Web.Auth;
using MyProject.Web.Backup;
using MyProject.Web.Caching;
using MyProject.Web.Shell;
using MyProject.Web.Configuration;
using MyProject.Web.Configuration.Validation;
using MyProject.Web.Email;
using MyProject.Web.Health;
using MyProject.Web.Hosting;
using MyProject.Web.Diagnostics;
using MyProject.Web.Localization;
using MyProject.Web.Dashboard;
using MyProject.Web.DataRetention;
using MyProject.Web.Scheduling;
using MyProject.Web.Scheduling.Jobs;
using System.Globalization;
using System.Threading.Channels;
using System.Threading.RateLimiting;

namespace MyProject.Web.Extensions;

public static class ServiceCollectionExtensions
{
    public static IServiceCollection AddConfiguredLocalization(this IServiceCollection services)
    {
        services.AddLocalization();

        // 只支援繁體中文（0.9.136 起拿掉 en-US）：英文瀏覽器也拿到 zh-TW。
        var supportedCultures = new[]
        {
            new CultureInfo("zh-TW")
        };

        var defaultCulture = supportedCultures[0];

        services.Configure<RequestLocalizationOptions>(options =>
        {
            options.DefaultRequestCulture = new RequestCulture(defaultCulture);
            options.SupportedCultures = supportedCultures;
            options.SupportedUICultures = supportedCultures;

            options.RequestCultureProviders = new List<IRequestCultureProvider>
            {
                new AcceptLanguageHeaderRequestCultureProvider()
            };
        });

        return services;
    }

    public static IServiceCollection AddApplicationServices(this IServiceCollection services)
    {
        services.AddSingleton<SystemStartupState>();
        services.AddSingleton<LogLevelRuntimeState>();
        services.AddScoped<INLogFilePathResolver, NLogFilePathResolver>();
        services.AddScoped<ILogQueryService, LogQueryService>();
        // 所有 LLM 呼叫一律經由這裡建立的 MAF agent（0.9.140 起），記帳與 AI 對話紀錄都掛在它的管線上。
        services.AddScoped<IAiAgentFactory, AiAgentFactory>();

        // Agent 骨架（0.9.142 起）：工具的權限檢查與稽核、工具外殼、給畫面用的執行器（範例專案工具 0.10.22 起隨 Agent 測試台移除）。
        services.AddScoped<IAiToolPermissionGuard, AiToolPermissionGuard>();
        services.AddScoped<AiAgentToolFactory>();
        services.AddScoped<IAiAgentRunner, AiAgentRunner>();
        // 工具產生的系統巡檢報告交給對話加「查看報告／下載 PDF」（0.10.42 起；scoped，工具與執行器同一個請求共用）。
        services.AddScoped<AiAgentReportOutputs>();
        services.AddScoped<Ai.Agents.AdminAssistant.AdminAssistantTurnPlanner>();
        services.AddScoped<Ai.Agents.AdminAssistant.MonitoringAssistantTools>();
        services.AddScoped<Ai.Agents.AdminAssistant.OpsAssistantTools>();
        services.AddScoped<Ai.Agents.AdminAssistant.AccountsAssistantTools>();
        services.AddScoped<Ai.Agents.AdminAssistant.AiAssistantTools>();
        services.AddScoped<Ai.Agents.AdminAssistant.ReportAssistantTools>();
        // Agent 對話的 Web API（0.10.7 起，WASM 遷移 M8）：每段對話一把鎖（行程內、singleton）與共用流程。
        services.AddSingleton<AiAgentConversationLocks>();
        services.AddScoped<Controllers.AgentConversationEndpoint>();
        services.AddScoped<IAiChatCompletionClient, AiChatCompletionClient>();
        services.AddScoped<IAiLogAnalysisService, AiLogAnalysisService>();
        services.AddScoped<IAiSystemPromptProvider, AiSystemPromptProvider>();
        services.AddScoped<IAiExceptionAnalysisService, AiExceptionAnalysisService>();
        services.AddScoped<IAiHealthProbe, AiHealthProbe>();

        // 全專案第一個 AddHttpClient。刻意用 **named client** 而非 typed client：
        // 1. AddHttpClient<IAiLogAnalysisService, AiLogAnalysisService>() 會把服務註冊成
        //    Transient，與本方法「一律 AddScoped」的慣例不一致，讀註冊表的人會被誤導。
        // 2. 在 Blazor Server，DI scope 等於 SignalR circuit（可存活數小時）。typed client
        //    會讓同一個 HttpClient 實例活在整個 circuit 上，等於架空 HandlerLifetime 的
        //    輪替機制（DNS 變更吃不到）。named client 是每次呼叫才 CreateClient，
        //    handler 仍由工廠池化。
        // 3. retry 刻意不做：這是使用者主動觸發的單次動作，失敗讓他再按一次即可。
        //    自動重試只會讓成本加倍，還會掩蓋「設定錯誤」這種重試永遠不會好的問題。
        //    （0.9.140 起由 OpenAI SDK 送出，SDK 自己的重試也在 AiAgentFactory 關掉了。）
        // 4. 逾時設為無限（0.9.140 起）：改由 AiAccountingChatClient 以 CancelAfter 控管每一次模型呼叫，
        //    這樣才分得出「使用者取消」與「逾時」，健康探測也能有自己的短逾時。
        services.AddHttpClient(AiAgentFactory.HttpClientName, client => client.Timeout = Timeout.InfiniteTimeSpan);
        services.AddScoped<IDatabaseUsageService, DatabaseUsageService>();
        services.AddScoped<IHealthLogReader, HealthLogReader>();
        services.AddScoped<ISystemHealthService, SystemHealthService>();
        services.AddScoped<NotificationTestService>();
        services.AddScoped<ICurrentUserLoader, CurrentUserLoader>();
        services.AddSingleton<IRefreshTokenStore, RefreshTokenStore>();
        services.AddScoped<CurrentUserService>();
        services.AddScoped<IAuditLogService, AuditLogService>();
        // 稽核防竄改雜湊鏈（0.9.175 起）：金鑰、寫入端與檢查點跨連線共用（singleton），換頁稽核射後不理時 circuit 結束也寫得完。
        services.AddSingleton<IAuditIntegrityKeyStore, AuditIntegrityKeyStore>();
        services.AddSingleton<AuditChainStore>();
        services.AddSingleton<AuditChainCheckpointStore>();
        services.AddScoped<AuditIntegrityVerifier>();
        // 稽核的長內容（修改差異、查詢條件）寫成檔案（0.9.131 起）。
        services.AddScoped<AuditContentFileStore>();
        // 稽核來源 IP（0.9.117 起）：AuditLogService 讀取。
        services.AddScoped<IClientIpProvider, ClientIpProvider>();
        // 站內通知與公告（0.9.100 起）。訊號與公告快取是 singleton（跨連線共用）；發送服務是 scoped。
        services.AddSingleton<INotificationSignal, NotificationSignal>();
        // 通知推播串流（0.10.7 起，WASM 遷移 M8）：時間設定與每位使用者的連線數。
        services.AddSingleton<MyProject.Web.Streaming.NotificationPushOptions>();
        services.AddSingleton<MyProject.Web.Streaming.NotificationPushConnections>();
        services.AddSingleton<AnnouncementCache>();
        services.AddScoped<INotificationMailer, NotificationMailer>();
        services.AddScoped<INotificationSender, NotificationSender>();
        // 登入失敗告警（0.9.166 起）：AuditLogService 寫完登入失敗的稽核後評估；冷卻狀態跨連線共用。
        services.AddSingleton<LoginFailureAlertState>();
        services.AddScoped<ILoginFailureAlert, LoginFailureAlertService>();
        services.AddScoped<NotificationQueryService>();
        services.AddScoped<EmailOutboxQueryService>();
        services.AddScoped<AnnouncementService>();

        // AI 提示詞（0.9.108 起）。
        services.AddScoped<PromptTemplateService>();
        // 個人資料頁（0.9.102 起）。
        services.AddScoped<ProfileService>();
        // 系統名稱與簡介的唯一讀取入口（0.9.98 起，可在「系統參數」頁修改，讀到的永遠是目前的值）。
        services.AddSingleton<ISystemIdentity, SystemIdentity>();
        services.AddScoped<ITotpService, TotpService>();
        // 兩步驟驗證（0.9.104 起）。
        services.AddSingleton<ITwoFactorSecretProtector, DataProtectionTwoFactorSecretProtector>();
        services.AddScoped<ITwoFactorService, TwoFactorService>();
        // 網頁以 Token 登入（0.10.8 起，WASM 遷移 M9）：兩步驟驗證的待驗票證與記住裝置 Token、設定票證、Google 一次性代碼都只在這個行程的記憶體。
        services.AddSingleton<TwoFactorLoginTickets>();
        services.AddSingleton<TwoFactorSetupTickets>();
        services.AddSingleton<GoogleLoginCodes>();
        services.AddScoped<IRbacBackfillService, RbacBackfillService>();

        // 啟動時的資料庫準備（0.9.91 起取代 Program.cs 的 migrate 與 seed）。
        // 衍生專案的種子資料：實作 IDatabaseSeeder 並在這裡註冊成 Scoped（Order 不可重複）。
        services.AddSingleton<IDatabaseInitializer, DatabaseInitializer>();
        services.AddOptions<DatabaseInitializerOptions>();
        services.AddScoped<IDatabaseSeeder, DefaultRoleViewSeeder>();
        services.AddScoped<IDatabaseSeeder, SupportUserSeeder>();
        services.AddScoped<IDatabaseSeeder, RbacBackfillSeeder>();
        services.AddScoped<IDatabaseSeeder, LegacySystemPromptSeeder>();

        services.AddScoped<IPermissionChecker, PermissionChecker>();
        services.AddScoped<IRbacWriteService, RbacWriteService>();
        services.AddScoped<IEffectiveTeamResolver, EffectiveTeamResolver>();
        services.AddSingleton<ITeamTreeCache, TeamTreeCache>();
        // 密碼原則（0.9.101 起）：所有設定密碼的路徑都經過它；只讀 IOptionsMonitor 與時鐘，所以是 singleton。
        services.AddSingleton<IPasswordPolicy, PasswordPolicy>();
        // 工作階段失效（0.9.103 起）：版本讀取有快取，所以是 singleton。
        services.AddSingleton<ISecurityStampService, SecurityStampService>();
        services.AddScoped<MyUserServiceLogin>();
        services.AddScoped<ExternalLoginService>();
        services.AddScoped<PasswordResetService>();
        services.AddScoped<SidebarMenuService>();
        services.AddScoped<PageHelpService>();
        services.AddScoped<RolePermissionService>();
        services.AddScoped<RoleViewService>();
        services.AddScoped<MyUserService>();
        services.AddScoped<IJwtTokenService, JwtTokenService>();
        // Token 的發出規則（效期依管道與「記住我」）與「改到自己後這台保持登入」（0.10.8 起）。
        services.AddScoped<WebSessionTokens>();
        services.AddScoped<SelfSessionRenewal>();
        // 專案附件實體檔的唯一刪除入口（0.9.97 起，含根目錄檢查）。
        services.AddScoped<ProjectFileStore>();
        // 系統備份（0.9.99 起）：檔案清單與建立備份。建立備份只由排程作業 SystemBackup 呼叫（含「立即備份」）。
        services.AddSingleton<BackupStore>();
        services.AddSingleton<BackupVerifier>();
        services.AddSingleton<OffsiteBackupCopier>();
        services.AddScoped<SystemBackupService>();
        services.AddScoped<ProjectService>();
        // 依保留天數永久刪除已軟刪除的資料（0.9.97 起，系統層級、不套團隊範圍；由排程作業呼叫）。
        services.AddScoped<SoftDeletePurgeService>();
        // 專案、分類、團隊的 Web API 與畫面共用同一個服務（0.10.2 起刪除 CategoryRepository、TeamRepository，0.10.3 起刪除 ProjectRepository）。
        // 一次性下載票證（0.10.3 起）：存在記憶體、單一行程有效，所以是 singleton。
        services.AddSingleton<DownloadTicketService>();
        services.AddScoped<CategoryService>();
        services.AddScoped<TeamService>();

        // 稽核紀錄的「讀」端。寫端是 Services/Other 的 AuditLogService（0.9.131 起也改用 IDbContextFactory，
        // 每筆稽核各用一個 context）；讀端只服務 Blazor 畫面（見 DataAccessServiceLifetimeTests）。
        services.AddScoped<AuditLogQueryService>();

        #region 系統例外紀錄
        // 記錄管線：ILoggerProvider（生產）→ 有界 Channel → ExceptionLogWriter（消費）→ ExceptionLogService。
        // Channel 有界且滿載即丟棄：寧可漏記，也不能讓例外記錄拖垮正在等待的使用者。
        // 與 nlog.config 的 AsyncWrapper overflowAction="Discard" 同一種取捨。
        // ⚠️ FullMode 用 Wait 搭配 provider 的 TryWrite（不阻塞），**不要改回 DropWrite**：
        // Drop 系列模式下 TryWrite 永遠回傳 true，丟棄筆數永遠是 0（0.9.77 修正，與 ChannelEmailQueue 同理）。
        var exceptionChannel = Channel.CreateBounded<ExceptionLogEntry>(
            new BoundedChannelOptions(ExceptionLogProvider.QueueCapacity)
            {
                FullMode = BoundedChannelFullMode.Wait,
                SingleReader = true,
                SingleWriter = false,
            });

        services.AddSingleton(exceptionChannel.Reader);
        services.AddSingleton(exceptionChannel.Writer);
        services.AddSingleton<ExceptionContextAccessor>();
        services.AddScoped<ExceptionStackFileStore>();
        services.AddScoped<ExceptionLogService>();
        services.AddHostedService<ExceptionLogWriter>();

        // 程序層級的未處理例外（射後不理的 Task、背景執行緒）。由 Program.cs 在 Build 後呼叫 Register。
        services.AddSingleton<ProcessExceptionHooks>();

        // 例外 Email 告警（LOG-12）。單例：暴增計數、冷卻與每小時配額都是記憶體狀態。
        services.AddSingleton<ExceptionAlertService>();

        // 日誌管線自我監控（LOG-22）與瀏覽器錯誤回報（LOG-20，每個請求一份；每人的頻率上限在 ShellController）。
        services.AddSingleton<LoggingPipelineMonitor>();
        services.AddScoped<BrowserErrorReporter>();
        // 瀏覽器端的連線中斷、資源載入失敗、CSP（0.10.36 起）：只寫日誌檔，不進例外紀錄。
        services.AddScoped<BrowserEventReporter>();
        // 前端診斷記錄（0.10.37 起）：對象只存記憶體（單例），日誌由轉送器依原等級寫進日誌檔。
        services.AddSingleton<ClientDiagnosticsRegistry>();
        services.AddScoped<BrowserLogForwarder>();

        // 以 DI 註冊 ILoggerProvider，讓它拿得到 Channel 與情境存取器。
        // ⚠️ 必須晚於 Program.cs 的 builder.Logging.ClearProviders()，否則會被清掉；
        // 本方法由 AddApplicationServices 呼叫，時序在其後，NLog 與本 provider 並存。
        services.AddSingleton<ILoggerProvider, ExceptionLogProvider>();
        #endregion

        #region Token 用量紀錄
        // 不需要佇列與背景寫入器：LLM 呼叫是使用者主動觸發、一次數秒到數分鐘，
        // 多一次幾毫秒的資料庫寫入可忽略（與例外紀錄「短時間重複數百次」的情境不同）。
        services.AddScoped<TokenUsageRawStore>();
        // 費用計算器：由 TokenUsageLogService 在寫入前呼叫，呼叫端不必知道它的存在。
        services.AddScoped<IAiUsageCostCalculator, AiUsageCostCalculator>();
        services.AddScoped<TokenUsageLogService>();
        // AI 用量上限（0.9.109 起）：每次模型呼叫前檢查（AiAccountingChatClient，0.9.140 起）、記帳後提醒（TokenUsageLogService）。
        services.AddScoped<IAiQuotaService, AiQuotaService>();
        // 轉發到同一個實例：呼叫端只依賴 ITokenUsageRecorder（只有記錄），
        // 頁面才用得到完整的 TokenUsageLogService（查詢、統計、刪除）。
        services.AddScoped<ITokenUsageRecorder>(sp => sp.GetRequiredService<TokenUsageLogService>());
        #endregion

        #region AI 對話紀錄
        // 與 Token 用量同一個模式：呼叫端只依賴 IAiCallLogRecorder（只有記錄），
        // 頁面才用得到完整的 AiCallLogService（查詢、明細、刪除）。內文只准進這裡（速查 §6.7）。
        services.AddScoped<AiCallLogFileStore>();
        services.AddScoped<AiCallLogService>();
        services.AddScoped<IAiCallLogRecorder>(sp => sp.GetRequiredService<AiCallLogService>());
        #endregion

        #region Agent 對話（0.9.143 起）
        // 執行器只依賴 IAiAgentConversationStore（存與讀自己的），畫面才用完整的服務（清單、改名、刪除）。
        services.AddScoped<AiAgentConversationFileStore>();
        services.AddScoped<AiAgentConversationService>();
        services.AddScoped<IAiAgentConversationStore>(sp => sp.GetRequiredService<AiAgentConversationService>());
        #endregion

        #region 系統巡檢報告（0.10.39 起，取代 0.9.161 的定時巡檢）
        // 舊版巡檢報告（AdminPatrolReportService）只剩讀取與清理；新的報告由程式規則判燈號、AI 只寫說明。
        services.AddScoped<AdminPatrolReportFileStore>();
        services.AddScoped<AdminPatrolReportService>();
        services.AddScoped<SystemReportService>();
        services.AddScoped<CapacitySnapshotService>();
        services.AddScoped<SystemReportMetricsService>();
        services.AddScoped<SystemReports.CapacityProbe>();
        services.AddScoped<SystemReports.SystemReportCollector>();
        services.AddScoped<SystemReports.SystemReportNarrator>();
        services.AddScoped<SystemReports.SystemReportGenerator>();
        services.AddScoped<SystemReports.SystemReportAssistantService>();
        services.AddScoped<SystemReports.SystemReportDelivery>();
        // 日報的執行時間來自系統參數（排程器、驗證器與「排程作業」頁都讀它）。
        services.AddSingleton<IScheduledJobCronOverride, SystemReports.SystemReportScheduleProvider>();
        #endregion

        #region 排程作業（0.9.96 起）
        services.AddScheduledJobs();
        #endregion

        services.AddHttpContextAccessor();
        services.AddScoped<IRecordAccessScopeProvider, RecordAccessScopeProvider>();

        return services;
    }

    /// <summary>
    /// 排程作業（0.9.96 起）：框架的服務、四個內建清理作業與排程器。
    /// 週期性的背景工作一律以 <see cref="ScheduledJobServiceCollectionExtensions.AddScheduledJob{TJob}"/> 註冊在這裡（速查表「排程作業」），
    /// 不要再自己寫 BackgroundService 計時器。獨立成一個方法：設定驗證器需要作業清單，測試的設定驗證也呼叫它。
    /// </summary>
    public static IServiceCollection AddScheduledJobs(this IServiceCollection services)
    {
        // TimeProvider 讓測試能以假時鐘驗證排程時間與保留天數的門檻。
        services.TryAddSingleton(TimeProvider.System);
        services.AddSingleton<ScheduledJobRunService>();
        services.AddSingleton<JobLockProvider>();
        services.AddSingleton<ScheduledJobTriggerQueue>();
        services.AddSingleton<ScheduledJobRunner>();
        services.AddSingleton<ScheduledJobOverviewService>();

        // 「資料保留與清理」頁（0.9.133 起）：用到的資料服務都是 scoped，所以它也是 scoped。
        services.AddScoped<DataRetentionOverviewService>();

        // 首頁儀表板的小工具（0.9.106 起）；新增小工具在 AddDashboard 加一行 AddDashboardWidget。
        services.AddDashboard();

        services.AddScheduledJob<AuditLogRetentionJob>(
            AuditLogRetentionJob.JobName, "稽核紀錄清理",
            "刪除超過保留天數的稽核紀錄：異動與安全事件預設 365 天、瀏覽類（換頁、搜尋、查看）預設 90 天，在「系統參數」頁設定，0 = 不清除。", "0 3 * * *");
        services.AddScheduledJob<AuditIntegrityVerifyJob>(
            AuditIntegrityVerifyJob.JobName, "稽核紀錄完整性檢查",
            "重算每一筆稽核紀錄的簽章，檢查有沒有被改、被刪或繞過系統塞入；發現問題時作業結果為失敗，並通知全體管理員（含電子郵件）。", "30 3 * * *");
        services.AddScheduledJob<ExceptionLogRetentionJob>(
            ExceptionLogRetentionJob.JobName, "系統例外紀錄清理",
            "刪除超過保留天數的系統例外紀錄與堆疊檔（保留天數在「系統參數」頁設定，預設 90 天，0 = 不清除）。", "0 3 * * *");
        services.AddScheduledJob<AiCallLogRetentionJob>(
            AiCallLogRetentionJob.JobName, "AI 對話紀錄清理",
            "刪除超過保留天數的 AI 對話紀錄與內容檔（保留天數在「系統參數」頁設定，預設 90 天）。", "0 3 * * *");
        services.AddScheduledJob<AiAgentConversationRetentionJob>(
            AiAgentConversationRetentionJob.JobName, "Agent 對話清理",
            "刪除最後一次對話超過保留天數的 Agent 對話與內容檔（保留天數在「系統參數」頁設定，預設 90 天）。", "0 3 * * *");
        services.AddScheduledJob<TokenUsageLogRetentionJob>(
            TokenUsageLogRetentionJob.JobName, "Token 用量紀錄清理",
            "刪除超過保留天數的 Token 用量紀錄與原始檔（保留天數在「系統參數」頁設定，預設 365 天，0 = 不清除）。", "0 3 * * *");
        services.AddScheduledJob<SoftDeletePurgeJob>(
            SoftDeletePurgeJob.JobName, "已刪除資料清理",
            "已刪除超過保留天數的專案（含附件檔）、分類、團隊、使用者與角色，永久刪除（保留天數在「系統參數」頁設定，預設 90 天，0 = 不清除）。", "0 3 * * *");

        services.AddScheduledJob<NotificationRetentionJob>(
            NotificationRetentionJob.JobName, "站內通知清理",
            "刪除建立超過保留天數的站內通知（不論已讀未讀，預設 90 天），以及標為已讀超過已讀保留天數的通知（預設 7 天）；兩者都在「系統參數」頁設定，0 = 不清除。", "0 3 * * *");
        services.AddScheduledJob<EmailLogRetentionJob>(
            EmailLogRetentionJob.JobName, "寄信紀錄清理",
            "刪除建立超過保留天數的寄信紀錄（預設 90 天，「系統參數」頁設定，0 = 不清除）；還在等待寄出或重試的信不會被刪。", "0 3 * * *");
        services.AddScheduledJob<RefreshSessionRetentionJob>(
            RefreshSessionRetentionJob.JobName, "登入 Token 清理",
            "刪除已到期的登入 Token（刷新 Token）紀錄；已撤銷但還沒到期的會保留，用來偵測舊 Token 被重複使用。有效期由 JwtSettings.RefreshTokenDays 決定（預設 7 天）。", "0 3 * * *");
        services.AddScheduledJob<AdminPatrolReportRetentionJob>(
            AdminPatrolReportRetentionJob.JobName, "巡檢報告與容量快照清理",
            "刪除產出超過保留天數的系統巡檢報告（含舊版巡檢報告）與內容檔，以及過期的容量快照（天數在「系統參數」頁設定，預設 90 天與 730 天）。", "0 3 * * *");
        services.AddScheduledJob<SystemReportDailyJob>(
            SystemReportDailyJob.JobName, "系統巡檢日報",
            "每天產生前一天的系統巡檢報告（燈號由程式判定，AI 只寫說明，沒有設定 AI 也照常產生）；有紅燈或橙燈時通知所有管理員並寄信。產生時間在「系統參數」頁設定（預設 07:30），報告在「系統巡檢報告」頁。", "30 7 * * *");
        services.AddScheduledJob<SystemReportWeeklyJob>(
            SystemReportWeeklyJob.JobName, "系統巡檢週報",
            "每週產生上週一～週日的系統巡檢報告，另有和前一週的趨勢比較、容量成長與備份可還原驗證；一律通知所有管理員並寄信（附 PDF）。星期幾與時間在「系統參數」頁設定（預設星期一 08:00）。", "0 8 * * 1");
        services.AddScheduledJob<SystemReportMonthlyJob>(
            SystemReportMonthlyJob.JobName, "系統巡檢月報",
            "每月產生上個月的系統巡檢報告：週報的內容再加 AI 費用；1、4、7、10 月產生的那份另附上一季的帳號與權限清查。一律通知所有管理員並寄信（附 PDF）。幾號與時間在「系統參數」頁設定（預設每月 1 日 08:30）。", "30 8 1 * *");
        services.AddScheduledJob<CapacitySnapshotJob>(
            CapacitySnapshotJob.JobName, "容量快照",
            "記下各磁碟、資料庫與資料目錄的用量，系統巡檢報告用它預估「幾天後用完」。", "0 5 * * *");
        services.AddScheduledJob<SystemBackupJob>(
            SystemBackupJob.JobName, "系統備份",
            "備份資料庫、專案附件、例外堆疊檔、Token 原始檔、稽核內容檔與金鑰環到備份目錄，並依保留份數刪除較舊的備份（份數在「系統參數」頁設定，預設 7 份）。", "0 2 * * *");
        services.AddScheduledJob<PasswordExpiryReminderJob>(
            PasswordExpiryReminderJob.JobName, "密碼到期提醒",
            "密碼在 7 天內到期的使用者各收到一則站內通知（密碼有效天數在「系統參數」頁設定，預設 0 = 不過期，此時不動作）。", "0 8 * * *");

        // ⚠️ 必須註冊在 ExceptionLogWriter 之後：主機以相反順序停止，作業在關機時記的錯誤才還有人寫進系統例外紀錄。
        services.AddHostedService<JobSchedulerWorker>();
        return services;
    }

    public static IServiceCollection AddConfiguredOptions(this IServiceCollection services, IConfiguration configuration)
    {
        // 0.9.92 起每個從設定檔綁定的類別都在啟動時驗證（不再有單純的 Configure<T>）：
        // 設定矛盾、拼錯、格式錯誤一律拒絕啟動，而不是帶著錯的值跑、等使用者操作時才失敗或靜默失效。
        // 規則在 Configuration/Validation/ 各類別的 IValidateOptions；Program.cs 會在資料庫初始化之前就執行驗證。
        // 沒有欄位規則的類別（Security、Swagger）也要 ValidateOnStart：型別錯誤（bool 填了 "yes"）才會在啟動時就失敗。
        services.AddValidatedOptions<SystemSettings, SystemSettingsValidator>(configuration, nameof(SystemSettings));
        services.AddValidatedOptions<BootstrapSettings, BootstrapSettingsValidator>(configuration, nameof(BootstrapSettings));
        services.AddValidatedOptions<CorsSettings, CorsSettingsValidator>(configuration, CorsSettings.SectionName);
        // 前端在哪裡（0.10.10 起，WASM 遷移 M11）：留空＝同站台，有值＝獨立的靜態站台。
        services.AddValidatedOptions<ClientSettings, ClientSettingsValidator>(configuration, ClientSettings.SectionName);
        services.AddSingleton<FrontendIndexPage>();
        services.AddValidatedOptions<CacheSettings, CacheSettingsValidator>(configuration, CacheSettings.SectionName);
        services.AddValidatedOptions<RateLimitSettings, RateLimitSettingsValidator>(configuration, RateLimitSettings.SectionName);
        services.AddValidatedOptions<AiSettings, AiSettingsValidator>(configuration, AiSettings.SectionName);
        services.AddValidatedOptions<AiReasoningSettings, AiReasoningSettingsValidator>(configuration, AiReasoningSettings.SectionName);
        services.AddValidatedOptions<AiPricingSettings, AiPricingSettingsValidator>(configuration, AiPricingSettings.SectionName);
        services.AddValidatedOptions<ForwardedHeadersSettings, ForwardedHeadersSettingsValidator>(configuration, ForwardedHeadersSettings.SectionName);
        services.AddValidatedOptions<ScheduledJobSettings, ScheduledJobSettingsValidator>(configuration, ScheduledJobSettings.SectionName);
        services.AddOptions<SecuritySettings>().Bind(configuration.GetSection(SecuritySettings.SectionName)).ValidateOnStart();
        services.AddOptions<SwaggerSettings>().Bind(configuration.GetSection(SwaggerSettings.SectionName)).ValidateOnStart();

        // 保留天數寫壞（0 或超過 3650）就啟動失敗，不要讓自動過期悄悄用錯的門檻刪資料。
        services.AddOptions<SlowOperationSettings>()
            .Bind(configuration.GetSection(SlowOperationSettings.SectionName))
            .ValidateDataAnnotations()
            .ValidateOnStart();

        services.AddOptions<ClientErrorReportingSettings>()
            .Bind(configuration.GetSection(ClientErrorReportingSettings.SectionName))
            .ValidateDataAnnotations()
            .ValidateOnStart();

        services.AddOptions<LogRetentionSettings>()
            .Bind(configuration.GetSection(LogRetentionSettings.SectionName))
            .ValidateDataAnnotations()
            .ValidateOnStart();

        // 稽核紀錄的記錄範圍（0.9.174 起）：程式預設兩個開關都關（出廠設定 0.10.49 起打開記錄瀏覽），AuditLogService 每次寫入讀 CurrentValue。
        services.AddOptions<AuditLogSettings>()
            .Bind(configuration.GetSection(AuditLogSettings.SectionName))
            .ValidateDataAnnotations()
            .ValidateOnStart();

        services.AddOptions<AiCallLogSettings>()
            .Bind(configuration.GetSection(AiCallLogSettings.SectionName))
            .ValidateDataAnnotations()
            .ValidateOnStart();

        services.AddOptions<AiAgentConversationSettings>()
            .Bind(configuration.GetSection(AiAgentConversationSettings.SectionName))
            .ValidateDataAnnotations()
            .ValidateOnStart();

        // 系統巡檢報告（0.10.39 起，取代 AdminPatrolSettings）；跨欄位規則在 IValidatableObject（DataAnnotations 一起跑）。
        services.AddOptions<SystemReportSettings>()
            .Bind(configuration.GetSection(SystemReportSettings.SectionName))
            .ValidateDataAnnotations()
            .ValidateOnStart();

        services.AddOptions<SoftDeleteSettings>()
            .Bind(configuration.GetSection(SoftDeleteSettings.SectionName))
            .ValidateDataAnnotations()
            .ValidateOnStart();

        services.AddOptions<NotificationSettings>()
            .Bind(configuration.GetSection(NotificationSettings.SectionName))
            .ValidateDataAnnotations()
            .ValidateOnStart();

        services.AddOptions<EmailDeliverySettings>()
            .Bind(configuration.GetSection(EmailDeliverySettings.SectionName))
            .ValidateDataAnnotations()
            .ValidateOnStart();

        // 各 AI 功能的模型（0.9.142 起，系統參數可改）。
        services.AddOptions<AiModelSettings>()
            .Bind(configuration.GetSection(AiModelSettings.SectionName))
            .ValidateDataAnnotations()
            .ValidateOnStart();

        services.AddOptions<AiQuotaSettings>()
            .Bind(configuration.GetSection(AiQuotaSettings.SectionName))
            .ValidateDataAnnotations()
            .ValidateOnStart();

        // 異地複製路徑（0.10.52 起）要和 SystemSettings 的資料目錄比對，跨區段規則在 BackupSettingsValidator。
        services.AddOptions<BackupSettings>()
            .Bind(configuration.GetSection(BackupSettings.SectionName))
            .ValidateDataAnnotations()
            .ValidateOnStart();
        services.AddSingleton<IValidateOptions<BackupSettings>, BackupSettingsValidator>();

        services.AddOptions<PasswordPolicySettings>()
            .Bind(configuration.GetSection(PasswordPolicySettings.SectionName))
            .ValidateDataAnnotations()
            .ValidateOnStart();

        services.AddOptions<LockoutSettings>()
            .Bind(configuration.GetSection(LockoutSettings.SectionName))
            .ValidateDataAnnotations()
            .ValidateOnStart();

        services.AddOptions<LoginFailureAlertSettings>()
            .Bind(configuration.GetSection(LoginFailureAlertSettings.SectionName))
            .ValidateDataAnnotations()
            .ValidateOnStart();

        services.AddOptions<TwoFactorSettings>()
            .Bind(configuration.GetSection(TwoFactorSettings.SectionName))
            .ValidateDataAnnotations()
            .ValidateOnStart();

        return services;
    }

    /// <summary>綁定設定區段、在啟動時驗證，並註冊該類別的驗證器。</summary>
    public static IServiceCollection AddValidatedOptions<TOptions, TValidator>(this IServiceCollection services, IConfiguration configuration, string sectionName)
        where TOptions : class
        where TValidator : class, IValidateOptions<TOptions>
    {
        services.AddOptions<TOptions>().Bind(configuration.GetSection(sectionName)).ValidateOnStart();
        services.AddSingleton<IValidateOptions<TOptions>, TValidator>();
        return services;
    }

    /// <summary>
    /// 資料庫註冊。
    ///
    /// ⚠️ **以 <c>IDbContextFactory</c> 為主**，不要改回單純的 <c>AddDbContext</c>：
    /// 在 Blazor Server，DI scope ＝ SignalR circuit，存活時間等同使用者整個連線
    /// （數分鐘到數小時），不是一次 HTTP 請求。scoped 的 DbContext 會導致
    /// 追蹤實體只增不減（記憶體成長、讀到過期資料），兩個元件事件重疊時還會炸
    /// 「A second operation was started on this context」。
    ///
    /// Blazor 路徑的 <c>Services/DataAccess/*</c> 一律注入工廠、每個方法用完即棄。
    /// 仍保留一個 scoped 的 <see cref="BackendDBContext"/> 供 API 路徑上直接查詢的元件（scope ＝ 單次 HTTP 請求，
    /// 本來就正確；0.10.3 起已沒有 Repository）與健康檢查／診斷服務使用，
    /// 但它改由工廠產生，避免 options 生命週期與工廠衝突。
    /// </summary>
    public static IServiceCollection AddConfiguredDatabase(this IServiceCollection services, SystemSettings systemSettings)
    {
        services.AddDbContextFactory<BackendDBContext>((sp, options) =>
        {
            // Foreign Keys 明確開啟：目前的原生程式庫（e_sqlite3）預設就是開啟，但不能靠預設 ——
            // 日後換原生程式庫時若預設變成關閉，所有 FK 的 Restrict／Cascade 會靜默失效。
            // 刻意不加 busy_timeout：Microsoft.Data.Sqlite 遇到 SQLITE_BUSY 會自己重試到命令逾時（預設 30 秒）。
            // 兩者都由 SqliteBehaviorTests 釘住。WAL 存在資料庫檔內，由 DatabaseInitializer 設定一次。
            var sqliteConnectionString = new SqliteConnectionStringBuilder(
                MagicObjectHelper.GetSQLiteConnectionString(systemSettings.ExternalFileSystem.DatabasePath))
            {
                ForeignKeys = true,
            }.ToString();
            options.UseSqlite(sqliteConnectionString);

            // 慢資料庫指令（LOG-21）：只記指令類型與耗時，不記 SQL 與參數。
            options.AddInterceptors(sp.GetRequiredService<SlowDbCommandInterceptor>());

            // 工作階段版本一被改就清快取（0.10.0 起）：強制登出、停用、改密碼等立即生效。
            options.AddInterceptors(sp.GetRequiredService<SecurityStampInvalidationInterceptor>());
        });
        services.AddSingleton<SlowDbCommandInterceptor>();
        services.AddSingleton<SecurityStampCache>();
        services.AddSingleton<PerUserRateLimiter>();
        services.AddSingleton<SecurityStampInvalidationInterceptor>();

        services.AddScoped(sp => sp.GetRequiredService<IDbContextFactory<BackendDBContext>>().CreateDbContext());

        return services;
    }

    /// <summary>
    /// 把 Data Protection 的金鑰環固定到檔案系統，並固定應用程式識別名稱。
    ///
    /// <para>⚠️ **沒有這一段，登入就存不住。** 登入 Cookie 是用 Data Protection 的金鑰
    /// 加密的；不設定時金鑰預設落在使用者設定檔下，而 IIS 的應用程式集區若未載入使用者
    /// 設定檔，就會退化成「只存在記憶體」—— 每次回收都換一批金鑰，舊 Cookie 全部解不開，
    /// 全站使用者被登出。0.9.39 之前正是這個狀態。</para>
    ///
    /// <para>⚠️ <c>SetApplicationName</c> 同樣不可省略：不設定時判別子取自 content root
    /// 路徑，**換一個部署目錄就等於換一組金鑰用途**，既有 Cookie 一樣失效。</para>
    ///
    /// <para>⚠️ 這裡沒有呼叫任何 <c>ProtectKeysWith…</c>，因此**金鑰檔是明文**（Windows 也一樣，
    /// 框架只在預設位置才自動套用 DPAPI）：換主機或換應用程式集區身分仍讀得到，但拿到金鑰目錄
    /// 或備份 zip 的人也能解開兩步驟驗證密鑰與「記住這台裝置」Token。金鑰目錄與備份目錄都要
    /// 收緊權限，部署注意事項見正式部署與安全檢查清單。</para>
    /// </summary>
    public static IServiceCollection AddConfiguredDataProtection(
        this IServiceCollection services, SystemSettings systemSettings)
    {
        var keyPath = systemSettings.ExternalFileSystem.DataProtectionKeyPath;
        if (string.IsNullOrWhiteSpace(keyPath))
        {
            throw new InvalidOperationException(
                "SystemSettings:ExternalFileSystem:DataProtectionKeyPath 不可為空白 —— "
                + "留空會讓金鑰退回框架預設位置，在 IIS 上等同每次回收就把所有人登出。");
        }

        services.AddDataProtection()
            .PersistKeysToFileSystem(new DirectoryInfo(keyPath))
            .SetApplicationName(MagicObjectHelper.DataProtectionApplicationName);

        return services;
    }

    public static IServiceCollection AddConfiguredCache(this IServiceCollection services, IConfiguration configuration)
    {
        var settings = configuration.GetSection(CacheSettings.SectionName).Get<CacheSettings>() ?? new CacheSettings();

        switch (settings.GetProvider())
        {
            case CacheProvider.Redis:
                if (string.IsNullOrWhiteSpace(settings.RedisConnection))
                {
                    throw new InvalidOperationException("CacheSettings:RedisConnection 不可為空白。");
                }

                services.AddStackExchangeRedisCache(options =>
                {
                    options.Configuration = settings.RedisConnection;
                    options.InstanceName = settings.InstanceName;
                });
                break;

            case CacheProvider.Memory:
                services.AddDistributedMemoryCache();
                break;

            default:
                throw new InvalidOperationException($"不支援的快取 provider：{settings.Provider}");
        }

        services.AddSingleton<ICacheService, DistributedCacheService>();

        return services;
    }

    /// <summary>
    /// 寄信服務：None／Pickup／Smtp 三選一，外加背景寄送佇列。
    ///
    /// ⚠️ **provider 在解析 <see cref="IEmailSender"/> 時才決定**，不像 <see cref="AddConfiguredCache"/>
    /// 在註冊當下 switch：註冊時讀設定會讓 <c>WebApplicationFactory</c> 子類的組態覆寫失效
    /// （它們在 Build 之後才套用），測試就無法切換 provider。
    /// </summary>
    public static IServiceCollection AddConfiguredEmail(this IServiceCollection services, IConfiguration configuration)
    {
        services.AddOptions<EmailSettings>()
            .Bind(configuration.GetSection(EmailSettings.SectionName))
            .ValidateDataAnnotations()
            .Validate(s => s.TryGetProvider(out _), "EmailSettings:Provider 只接受 None、Pickup 或 Smtp。")
            .Validate(s => s.TryGetSecurity(out _), "EmailSettings:Security 只接受 Auto、None、StartTls 或 SslOnConnect。")
            .Validate(s => s.HasRequiredSmtpFields(), "EmailSettings 使用 Smtp 時，Host 不可留空、FromAddress 必須是有效的 Email。")
            .Validate(
                s => string.IsNullOrWhiteSpace(s.PublicBaseUrl) || OptionsErrors.IsHttpUrl(s.PublicBaseUrl),
                "EmailSettings:PublicBaseUrl 有填時必須是以 http:// 或 https:// 開頭的完整網址（信件裡的連結以它為開頭）。")
            // 信中連結指向前端（0.10.10 起）：雙站台時 ClientSettings:BaseUrl 優先，所有讀 PublicBaseUrl 的地方
            // （重設密碼、站內通知、巡檢報告、例外告警）一起換成前端網址；同站台（留空）照舊用 PublicBaseUrl。
            .PostConfigure<IOptions<ClientSettings>>((settings, client) =>
                settings.PublicBaseUrl = client.Value.IsSeparateSite ? client.Value.BaseUrl.Trim() : settings.PublicBaseUrl)
            .ValidateOnStart();

        // 例外告警（0.9.78 起，LOG-12）。收件人為空即停用；實際寄出仍要 Provider 不是 None。
        services.AddOptions<ExceptionAlertSettings>()
            .Bind(configuration.GetSection(ExceptionAlertSettings.SectionName))
            .ValidateDataAnnotations()
            .Validate(
                s => s.Recipients.Where(x => !string.IsNullOrWhiteSpace(x)).All(x => System.Net.Mail.MailAddress.TryCreate(x.Trim(), out _)),
                "ExceptionAlertSettings:Recipients 每一項都必須是有效的 Email（寫錯的收件人要到寄告警信時才會失敗，而且只留在日誌裡）。")
            .ValidateOnStart();

        // 忘記密碼的時效（0.9.60 起）。類別在 Models（Business 要讀），驗證跟著寄信一起註冊。
        services.AddOptions<PasswordResetSettings>()
            .Bind(configuration.GetSection(PasswordResetSettings.SectionName))
            .ValidateDataAnnotations()
            .ValidateOnStart();

        services.AddScoped<NullEmailSender>();
        services.AddScoped<PickupEmailSender>();
        services.AddScoped<SmtpEmailSender>();
        services.AddScoped<IEmailSender>(sp =>
            sp.GetRequiredService<IOptionsMonitor<EmailSettings>>().CurrentValue.GetProvider() switch
            {
                EmailProvider.Pickup => sp.GetRequiredService<PickupEmailSender>(),
                EmailProvider.Smtp => sp.GetRequiredService<SmtpEmailSender>(),
                _ => sp.GetRequiredService<NullEmailSender>(),
            });

        // 記憶體交接區是 singleton（全站共用一條），消費端是背景服務；0.9.167 起背景服務先把信存進資料庫
        // （EmailOutbox，內文加密）再寄，暫時性失敗會重試。寄送時才由 EmailOutboxProcessor 逐封建立 scope 解析 IEmailSender。
        services.AddSingleton<ChannelEmailQueue>();
        services.AddSingleton<IEmailQueue>(sp => sp.GetRequiredService<ChannelEmailQueue>());
        services.AddSingleton<EmailBodyProtector>();
        services.AddSingleton<EmailOutboxProcessor>();
        services.AddHostedService<EmailDispatchWorker>();

        services.AddScoped<IEmailHealthProbe, EmailHealthProbe>();
        services.AddScoped<EmailTestService>();

        return services;
    }

    /// <summary>CORS 原則名稱（<c>UseConfiguredCors</c> 套用）。</summary>
    public const string CorsPolicyName = "ConfiguredCors";

    /// <summary>
    /// CORS（0.10.10 起改由 <see cref="ClientSettings"/> 決定）：允許的來源是 <c>ClientSettings:BaseUrl</c> 的來源（雙站台的前端）
    /// 加上 <c>Cors:AllowedOrigins</c>（其他要跨來源呼叫 API 的網站）；兩者都沒有＝不開放（同站台的預設），不回任何 CORS 標頭。
    /// <list type="bullet">
    /// <item>只允許前端實際送的標頭（<c>Authorization</c>、<c>Content-Type</c>）與用到的方法；不允許憑證（不用 Cookie）。</item>
    /// <item>前端要讀下載檔名，所以公開 <c>Content-Disposition</c>（NDJSON 串流與上傳只讀 Content-Type，本來就讀得到）；
    /// 0.10.36 起也公開 <c>X-Trace-Code</c>（每個請求的追蹤碼，前端記進操作軌跡）。</item>
    /// <item>預檢由 CORS 中介軟體直接回應，不經過驗證與限流（<c>UseConfiguredCors</c> 排在前面），也快取 10 分鐘。</item>
    /// </list>
    /// ⚠️ 在請求時才讀設定（Options），不在註冊時讀：WebApplicationFactory 的設定覆寫要到建置主機時才套用。
    /// </summary>
    public static IServiceCollection AddConfiguredCors(this IServiceCollection services)
    {
        services.AddCors();
        services.AddOptions<CorsOptions>()
            .Configure<IOptions<ClientSettings>, IOptions<CorsSettings>>((options, client, cors) =>
            {
                var origins = new[] { client.Value.Origin }
                    .Concat(cors.Value.AllowedOrigins)
                    .Where(origin => !string.IsNullOrWhiteSpace(origin))
                    .Select(origin => origin!.Trim())
                    .Distinct(StringComparer.OrdinalIgnoreCase)
                    .ToArray();

                options.AddPolicy(CorsPolicyName, policy =>
                {
                    if (origins.Length == 0)
                    {
                        policy.SetIsOriginAllowed(_ => false);
                        return;
                    }

                    policy
                        .WithOrigins(origins)
                        .WithHeaders("Authorization", "Content-Type")
                        .WithMethods(HttpMethods.Get, HttpMethods.Post, HttpMethods.Put, HttpMethods.Delete)
                        // X-Trace-Code（0.10.36 起）：前端把每次 API 呼叫的追蹤碼記進操作軌跡，錯誤回報時一起送回來。
                        // X-Client-Diagnostics（0.10.37 起）：這位使用者的前端診斷記錄開著（等級、到期時間），前端據此開始送日誌。
                        .WithExposedHeaders("Content-Disposition", "X-Trace-Code", "X-Client-Diagnostics")
                        .SetPreflightMaxAge(TimeSpan.FromMinutes(10));
                });
            });

        return services;
    }

    public static IServiceCollection AddConfiguredRateLimiting(this IServiceCollection services)
    {
        services.AddRateLimiter(options =>
        {
            options.RejectionStatusCode = StatusCodes.Status429TooManyRequests;

            // 被限流時也要維持 ApiResult 信封（專案不變量：Web API 回應一律包信封），訊息寫明「請求過於頻繁」。
            // （0.10.9 以前另一個作用是避免空 body 的 429 被重跑成 /not-found 頁；0.10.10 起 API 路徑的空錯誤由 UseApiStatusCodePages 補信封。）
            options.OnRejected = async (context, cancellationToken) =>
            {
                context.HttpContext.Response.StatusCode = StatusCodes.Status429TooManyRequests;
                context.HttpContext.Response.ContentType = "application/json; charset=utf-8";

                var payload = ApiResult.FailureResult("請求過於頻繁，請稍後再試。", StatusCodes.Status429TooManyRequests);
                await context.HttpContext.Response.WriteAsJsonAsync(payload, cancellationToken);
            };

            // ⚠️ 一定要用 AddPolicy + PartitionedRateLimiter，不要用 AddFixedWindowLimiter。
            // 後者是**全站共用的單一計數器**：任一呼叫端每分鐘打滿配額，
            // 其他所有使用者都會拿到 429（0.4.34 之前正是如此）。
            //
            // ⚠️ 登入的較嚴格配額**寫在同一個 policy 裡**，而不是用
            // [EnableRateLimiting("login")] 屬性 —— 端點慣例（MapControllers().RequireRateLimiting("api")）
            // 套用時機晚於屬性，會把屬性指定的 policy 蓋掉，導致登入配額靜默失效。
            // 這一點單靠測試看不出來（兩者都回 401），是實跑才發現的。
            options.AddPolicy("api", context =>
            {
                // ⚠️ 在**請求時**才讀設定，不要在註冊時急切讀取：
                // 那樣不但無法支援設定重載，連 WebApplicationFactory 的測試覆寫都會失效
                // （它套用組態的時機晚於服務註冊）。
                var settings = context.RequestServices
                    .GetRequiredService<IOptionsMonitor<RateLimitSettings>>()
                    .CurrentValue;

                var isLogin = IsLoginRequest(context);
                var permitLimit = isLogin ? settings.LoginRequestsPerMinute : settings.ApiRequestsPerMinute;

                var partitionKey = BuildRateLimitPartitionKey(isLogin, permitLimit, ResolvePartitionKey(context));

                return RateLimitPartition.GetFixedWindowLimiter(
                    partitionKey,
                    _ => new FixedWindowRateLimiterOptions
                    {
                        PermitLimit = permitLimit,
                        Window = TimeSpan.FromMinutes(1),
                        QueueLimit = 0,
                        QueueProcessingOrder = QueueProcessingOrder.OldestFirst,
                    });
            });
        });

        return services;
    }

    /// <summary>
    /// 限流計數器的鍵。前綴讓登入與一般 API 各自計數，不會互相消耗配額。
    ///
    /// ⚠️ 鍵含上限值（0.9.98 起，上限可在「系統參數」頁修改）：limiter 依鍵快取，工廠只在第一次建立時呼叫，
    /// 不含上限值的話持續呼叫的用戶端會一直沿用舊上限。改了上限就換一個新的計數器，舊的閒置後由框架回收。
    /// </summary>
    internal static string BuildRateLimitPartitionKey(bool isLogin, int permitLimit, string caller)
        => $"{(isLogin ? "login" : "api")}:{permitLimit}:{caller}";

    /// <summary>
    /// 算進較嚴格登入配額的路徑前綴（0.10.8 起擴充）：登入（含網頁登入 <c>login/web</c>）、兩步驟驗證（登入第二步與自己的設定；
    /// 重新產生備用碼與停用時驗證碼錯了不計入鎖定，只靠這裡擋）、Google 代碼兌換、忘記／重設／變更密碼、新分頁取得 Token。
    /// 登入頁設定（<c>login-settings</c>）刻意不算：每次開登入頁、啟動頁都會呼叫，沒有可猜的東西，算進去會讓同一個出口 IP 的人開不了頁。
    /// </summary>
    internal static readonly string[] LoginQuotaPaths =
    [
        "/api/v1/Auth/login",
        "/api/v1/Auth/two-factor",
        "/api/v1/Auth/google",
        "/api/v1/Auth/password",
        "/api/v1/Auth/session",
    ];

    /// <summary>
    /// 登入相關端點（清單見 <see cref="LoginQuotaPaths"/>）。登入是暴力破解的主要標的，配額比一般 API 嚴格得多；
    /// 帳號鎖定是第二道防線，但它擋不住「橫向」猜測多個帳號。
    /// </summary>
    internal static bool IsLoginRequest(HttpContext context)
    {
        var path = context.Request.Path;
        if (LoginQuotaExcludedPaths.Any(prefix => path.StartsWithSegments(prefix, StringComparison.OrdinalIgnoreCase)))
        {
            return false;
        }

        return LoginQuotaPaths.Any(prefix => path.StartsWithSegments(prefix, StringComparison.OrdinalIgnoreCase));
    }

    /// <summary>
    /// 不算進登入配額的例外（0.10.8 獨立審查）：網頁登入（<c>login/web</c>）照 Server 版「畫面登入不受登入配額」，
    /// 防猜密碼靠帳號鎖定，並受一般 API 每 IP 配額限制 —— 算進每 IP 每分鐘 10 次的話，同一個出口 IP 的公司早上登入尖峰會被擋。
    /// App 用的 <c>/api/v1/Auth/login</c> 照舊算進登入配額。
    /// </summary>
    internal static readonly string[] LoginQuotaExcludedPaths =
    [
        "/api/v1/Auth/login/web",
    ];

    /// <summary>
    /// 限流的分割鍵：已驗證身分優先（同一人換 IP 也受同一份配額），
    /// 未登入則退回來源 IP，取不到 IP 時才落到共用的 "anonymous" 分割。
    ///
    /// ⚠️ 取 IP 會受 <c>X-Forwarded-For</c> 影響，因此
    /// <c>UseForwardedHeaders</c> 必須設定 KnownProxies/KnownNetworks，
    /// 否則呼叫端可自行偽造標頭來繞過配額。見 ApplicationBuilderExtensions。
    /// </summary>
    internal static string ResolvePartitionKey(HttpContext context)
    {
        var user = context.User?.Identity;
        if (user is { IsAuthenticated: true } && !string.IsNullOrWhiteSpace(context.User!.Identity!.Name))
        {
            return $"user:{context.User.Identity.Name}";
        }

        var ip = context.Connection.RemoteIpAddress;
        return ip is null ? "anonymous" : $"ip:{ip}";
    }

    /// <summary>
    /// <c>/health/ready</c> 的檢查：database、logs 不通過回 503（Unhealthy）；
    /// scheduler、disk 不通過回 200＋Degraded（網站仍可服務）。外部看門狗 <c>scripts/Watch-SiteHealth.ps1</c> 依此分成停機與警告。
    /// </summary>
    public static IServiceCollection AddConfiguredHealthChecks(this IServiceCollection services)
    {
        services.TryAddSingleton(TimeProvider.System);
        services.AddSingleton<SchedulerHeartbeat>();
        // 單例才能讓 30 秒快取跨請求生效（AddCheck<T> 會優先取容器裡註冊的實例）。
        services.AddSingleton<LogDirectoryHealthCheck>();

        services
            .AddHealthChecks()
            .AddCheck("self", () => Microsoft.Extensions.Diagnostics.HealthChecks.HealthCheckResult.Healthy(), tags: ["live"])
            .AddCheck<DatabaseHealthCheck>("database", tags: ["ready"])
            .AddCheck<LogDirectoryHealthCheck>("logs", tags: ["ready"])
            .AddCheck<SchedulerHeartbeatHealthCheck>("scheduler", tags: ["ready"])
            .AddCheck<DataDiskHealthCheck>("disk", tags: ["ready"]);

        return services;
    }
}
