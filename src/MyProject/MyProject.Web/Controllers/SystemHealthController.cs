using Microsoft.AspNetCore.Authentication.JwtBearer;
using Microsoft.AspNetCore.Authorization;
using Microsoft.AspNetCore.Mvc;
using Microsoft.Extensions.Options;
using MyProject.Business.Services.Other;
using MyProject.Dtos.Admins;
using MyProject.Dtos.Commons;
using MyProject.Models.Systems;
using MyProject.Web.Configuration;
using MyProject.Web.Components.Commons;
using MyProject.Web.Diagnostics;
using MyProject.Web.Email;
using MyProject.Web.Filters;
using MyProject.Web.Health;
using MyProject.Business.Helpers;
using MyProject.Share.Helpers;

namespace MyProject.Web.Controllers;

/// <summary>
/// 系統健康監控頁的 Web API（0.10.6 起，WASM 遷移 M7）：只限管理員。每個動作一個端點，規則、訊息與稽核都在原本的服務裡
/// （<see cref="ISystemHealthService"/>、<see cref="EmailTestService"/>、<see cref="NotificationTestService"/>），與 Server 版頁面相同。
/// ⚠️ <c>GET</c> 報告每次都會執行全部檢查；AI 已設定時「LLM API」一項會真的呼叫模型（產生費用，記進 Token 用量）。
/// </summary>
[Route("api/v1/system-health")]
[ApiController]
[ApiValidationFilter]
[Authorize(AuthenticationSchemes = JwtBearerDefaults.AuthenticationScheme)]
[AdminOnly]
public sealed class SystemHealthController : ControllerBase
{
    private readonly ISystemHealthService systemHealthService;
    private readonly ILogQueryService logQueryService;
    private readonly EmailTestService emailTestService;
    private readonly NotificationTestService notificationTestService;
    private readonly IOptionsMonitor<EmailSettings> emailOptions;
    private readonly CurrentUserService currentUserService;
    private readonly TimeProvider timeProvider;
    private readonly ILogger<SystemHealthController> logger;

    public SystemHealthController(
        ISystemHealthService systemHealthService,
        ILogQueryService logQueryService,
        EmailTestService emailTestService,
        NotificationTestService notificationTestService,
        IOptionsMonitor<EmailSettings> emailOptions,
        CurrentUserService currentUserService,
        TimeProvider timeProvider,
        ILogger<SystemHealthController> logger)
    {
        this.systemHealthService = systemHealthService;
        this.logQueryService = logQueryService;
        this.emailTestService = emailTestService;
        this.notificationTestService = notificationTestService;
        this.emailOptions = emailOptions;
        this.currentUserService = currentUserService;
        this.timeProvider = timeProvider;
        this.logger = logger;
    }

    /// <summary>健康報告（全部檢查項目）與寄信測試區的設定。</summary>
    [HttpGet]
    public async Task<ActionResult<ApiResult<SystemHealthReportDto>>> Report()
    {
        // 開頁的網址也檢查 HTTPS 憑證（經 ForwardedHeaders 處理後的 Scheme 與 Host）。
        var report = await systemHealthService.GetReportAsync(HttpContext.RequestAborted, $"{Request.Scheme}://{Request.Host}");
        var isEmailEnabled = emailOptions.CurrentValue.TryGetProvider(out var provider) && provider != EmailProvider.None;

        var dto = new SystemHealthReportDto
        {
            // Server 版顯示 CheckedAt.ToLocalTime()：換成伺服器本地時間、不帶時差送出。
            CheckedAtLocal = timeProvider.ToLocalUnzoned(report.CheckedAt),
            Score = report.Score,
            Status = report.Status.ToString(),
            Light = report.Light.ToString(),
            Items = report.Items.Select(x => new SystemHealthItemDto
            {
                Name = x.Name,
                Category = x.Category,
                Weight = x.Weight,
                Status = x.Status.ToString(),
                Light = x.Light.ToString(),
                Evidence = x.Evidence,
                FailureMessage = x.FailureMessage,
            }).ToList(),
            IsEmailEnabled = isEmailEnabled,
            EmailProviderText = ToEmailProviderText(isEmailEnabled ? provider : EmailProvider.None),
            DefaultTestEmailTo = currentUserService.CurrentUser.Email,
            HostResources = ToDto(report.HostResources, timeProvider, report.CheckedAt),
        };
        logger.LogInformation("System health report generated from the API. Score={Score}", report.Score);
        return Ok(ApiResult<SystemHealthReportDto>.SuccessResult(dto, "取得系統健康報告成功"));
    }

    /// <summary>
    /// 最近 24 小時 WARN 以上日誌（新到舊，沿用日誌檢視的上限）。讀取失敗只影響這一區：仍回 200，原因放在 <see cref="SystemHealthWarnLogsDto.EmptyText"/>（與 Server 版相同）。
    /// 「現在」用伺服器時間。
    /// </summary>
    [HttpGet("warn-logs")]
    public async Task<ActionResult<ApiResult<SystemHealthWarnLogsDto>>> WarnLogs()
    {
        var now = timeProvider.GetLocalNow().DateTime;
        var dto = new SystemHealthWarnLogsDto();

        try
        {
            var result = await logQueryService.QueryAsync(new LogQueryRequest
            {
                StartTime = now.AddHours(-24),
                EndTime = now,
                MinimumLevel = LogLevelRank.Warn,
                Take = LogQueryRequest.MaxTake,
            }, HttpContext.RequestAborted);

            dto.Entries = Enumerable.Reverse(result.Entries).Select(ToDto).ToList();
            dto.Warnings = result.Warnings.ToList();
            dto.Message = $"{result.AppliedStartTime.ToString(DisplayFormats.MonthDayTime)} ～ {result.AppliedEndTime.ToString(DisplayFormats.MonthDayTime)}，共 {dto.Entries.Count} 筆警告以上的日誌（WARN、ERROR、FATAL，新到舊）。";

            // 服務的訊息（目錄不存在、區間內沒有日誌檔等）比通用文字更能說明為什麼是空的。
            dto.EmptyText = string.IsNullOrWhiteSpace(result.Message)
                ? "最近 24 小時沒有 WARN 以上的日誌紀錄。"
                : result.Message;

            if (dto.Entries.Count >= LogQueryRequest.MaxTake)
            {
                dto.Warnings.Add($"僅顯示最新 {LogQueryRequest.MaxTake} 筆，完整內容請到「日誌檢視」查詢。");
            }
        }
        catch (Exception ex) when (ex is not OperationCanceledException)
        {
            logger.LogError(ex, "System health API failed to load warning logs.");
            dto = new SystemHealthWarnLogsDto
            {
                EmptyText = $"讀取日誌失敗：{ex.GetType().Name}。{TraceCode.Suffix(HttpContext.TraceIdentifier)}",
            };
        }

        return Ok(ApiResult<SystemHealthWarnLogsDto>.SuccessResult(dto, "取得警告日誌成功"));
    }

    /// <summary>寄出測試信（同步寄送，當場知道成敗）；稽核由 <see cref="EmailTestService"/> 寫，只記 provider 與成敗。</summary>
    [HttpPost("test-email")]
    public async Task<ActionResult<ApiResult<SystemHealthTestResultDto>>> TestEmail([FromBody] SystemHealthTestEmailRequestDto request)
    {
        var user = currentUserService.CurrentUser;
        var result = await emailTestService.SendAsync(request.To, user.Id, user.Account, HttpContext.RequestAborted);
        return Ok(ApiResult<SystemHealthTestResultDto>.SuccessResult(ToDto(result), "寄信測試完成"));
    }

    /// <summary>發一則「測試通知」給全體管理員（不寄信）；稽核由 <see cref="NotificationTestService"/> 寫。</summary>
    [HttpPost("test-notification")]
    public async Task<ActionResult<ApiResult<SystemHealthTestResultDto>>> TestNotification()
    {
        var user = currentUserService.CurrentUser;
        var result = await notificationTestService.SendAsync(user.Id, user.Account, HttpContext.RequestAborted);
        return Ok(ApiResult<SystemHealthTestResultDto>.SuccessResult(ToDto(result), "通知測試完成"));
    }

    private static SystemHealthTestResultDto ToDto(VerifyRecordResult result) => new() { Success = result.Success, Message = result.Message };

    private static SystemHealthHostResourcesDto ToDto(HostResourceDetails? details, TimeProvider timeProvider, DateTimeOffset checkedAt)
    {
        if (details is null)
        {
            return new SystemHealthHostResourcesDto();
        }

        var snapshot = details.Snapshot;
        return new SystemHealthHostResourcesDto
        {
            Drives = details.Drives.Select(x => new SystemHealthDriveDto
            {
                Root = x.Root,
                Purposes = x.Purposes.ToList(),
                TotalBytes = x.TotalBytes,
                FreeBytes = x.FreeBytes,
                FreePercent = x.FreePercent,
                IsScored = x.IsScored,
                Status = x.Status.ToString(),
                Light = SystemHealthScoreCalculator.GetLight(x.Status).ToString(),
            }).ToList(),
            NetworkInterfaces = snapshot.Networks.Select(x => new SystemHealthNetworkDto
            {
                Name = x.Name,
                SpeedBitsPerSecond = x.SpeedBitsPerSecond,
                ReceiveBytesPerSecond = x.ReceiveBytesPerSecond,
                SendBytesPerSecond = x.SendBytesPerSecond,
            }).ToList(),
            NetworkWindowText = snapshot.Window > TimeSpan.Zero ? SystemHealthService.WindowText(snapshot.Window) : string.Empty,
            OsEvents = (details.OsEvents?.Events ?? []).Take(OsEventRules.DisplayLimit).Select(x => new SystemHealthOsEventDto
            {
                TimeLocal = timeProvider.ToLocalUnzoned(x.Event.Time),
                Kind = OsEventRules.Label(x.Kind),
                Light = OsEventRules.IsSevere(x.Kind) && x.Event.Time >= checkedAt - OsEventRules.SevereWindow
                    ? nameof(SystemHealthLight.Red)
                    : nameof(SystemHealthLight.Yellow),
                Log = x.Event.Log,
                Provider = x.Event.Provider,
                EventId = x.Event.EventId,
                Message = x.Event.Message,
            }).ToList(),
            OsEventsUnavailable = details.OsEvents?.Unavailable,
            OsEventTotal = details.OsEvents?.Events.Count ?? 0,
            SystemInfo = SystemInfoRows(details, timeProvider),
        };
    }

    /// <summary>「作業系統與網站程序」表格的各列（0.10.56 起，只顯示）。</summary>
    private static List<SystemHealthInfoRowDto> SystemInfoRows(HostResourceDetails details, TimeProvider timeProvider)
    {
        if (details.System is not { } system)
        {
            return [];
        }

        static SystemHealthInfoRowDto Row(string name, string value, bool needsAttention = false)
            => new() { Name = name, Value = value, NeedsAttention = needsAttention };

        var rows = new List<SystemHealthInfoRowDto>
        {
            Row("作業系統", $"{system.OsDescription}（{system.OsArchitecture}）"),
            Row("主機名稱", system.MachineName),
            Row("主機已開機", FormatDuration(system.HostUptime)),
            Row("等待重新開機的更新", system.RebootPending switch
            {
                true => "有，請安排維護時段重新開機",
                false => "沒有",
                null => "無法取得",
            }, system.RebootPending == true),
            Row(".NET 執行環境", $"{system.RuntimeVersion}（建置時：{system.BuiltWithRuntime ?? "無法取得"}）"),
            Row("ASP.NET Core", system.AspNetCoreVersion),
            Row("執行帳號", system.ProcessAccount),
            Row("IIS 應用程式集區", system.AppPoolName ?? "不是 IIS（直接執行）"),
            Row("網站程序啟動時間", $"{timeProvider.ToLocalUnzoned(system.ProcessStartedAt).ToString(DisplayFormats.DateTimeSeconds)}（已執行 {FormatDuration(timeProvider.GetUtcNow() - system.ProcessStartedAt)}）"),
            Row("網站程序記憶體", $"{SizeFormatHelper.FormatBytes(details.ProcessWorkingSetBytes)}（其中受控記憶體 {SizeFormatHelper.FormatBytes(system.GcHeapBytes)}）"),
            Row("執行緒／Handle", $"{system.ThreadCount:N0} 個／{system.HandleCount:N0} 個"),
        };

        if (details.Memory is { SwapTotalBytes: > 0 and var total, SwapFreeBytes: { } free })
        {
            var used = total - free;
            var percent = used * 100.0 / total;
            rows.Add(Row(
                OperatingSystem.IsWindows() ? "認可記憶體（實體＋分頁檔）" : "Swap",
                $"已用 {SizeFormatHelper.FormatBytes(used)}／共 {SizeFormatHelper.FormatBytes(total)}（{percent:0.#}%）",
                percent >= 90));
        }

        return rows;
    }

    private static string FormatDuration(TimeSpan value)
    {
        if (value < TimeSpan.Zero)
        {
            value = TimeSpan.Zero;
        }

        return value.TotalDays >= 1
            ? $"{(int)value.TotalDays} 天 {value.Hours} 小時"
            : value.TotalHours >= 1 ? $"{(int)value.TotalHours} 小時 {value.Minutes} 分鐘" : $"{value.Minutes} 分鐘";
    }

    /// <summary>寄送方式的白話說法（0.10.73 起，可用性報告 S3）：中文為主、原文為輔。</summary>
    internal static string ToEmailProviderText(EmailProvider provider) => provider switch
    {
        EmailProvider.Smtp => "正式寄信（Smtp）",
        EmailProvider.Pickup => "存成檔案、不寄出（Pickup，開發用）",
        _ => "未啟用（None）",
    };

    private static LogEntryDto ToDto(LogEntry entry) => new()
    {
        Sequence = entry.Sequence,
        Timestamp = DateTime.SpecifyKind(entry.Timestamp, DateTimeKind.Unspecified),
        TraceId = entry.TraceId,
        Level = entry.Level,
        ThreadId = entry.ThreadId,
        Logger = entry.Logger,
        Message = entry.Message,
        Raw = entry.Raw,
        HasException = entry.HasException,
    };
}
