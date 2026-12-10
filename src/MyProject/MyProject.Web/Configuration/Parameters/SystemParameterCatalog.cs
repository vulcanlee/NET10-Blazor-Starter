using System.ComponentModel.DataAnnotations;
using System.Linq.Expressions;
using System.Reflection;
using Microsoft.Extensions.Options;
using MyProject.Dtos.Admins;
using MyProject.Models.Systems;

namespace MyProject.Web.Configuration.Parameters;

/// <summary>
/// 可在「系統參數」頁修改的設定鍵（0.9.98 起）—— <b>唯一的定義來源</b>。不在這裡的鍵，資料庫裡就算有也不會套用。
///
/// 只放符合下列條件的值（速查表「系統參數」）：
/// <list type="bullet">
/// <item>非機密（密碼、金鑰、連線字串一律留在 appsettings 或環境變數）。</item>
/// <item>執行期讀得到新值：讀取端用 <c>IOptionsMonitor&lt;T&gt;.CurrentValue</c>（或 <c>ISystemIdentity</c>），不是啟動時讀一次。</item>
/// <item>單一純量（int／bool／string）；陣列與字典（例如告警收件人、各作業的 cron）不放。</item>
/// <item>屬於啟動時驗證的設定類別，預設值仍寫在 appsettings。</item>
/// </list>
///
/// 新增一個鍵：在 <see cref="All"/> 加一行 <see cref="Define{TOptions, TValue}"/>，並寫進
/// <c>docs/operations/日誌與設定檔說明.md</c> 的系統參數表（<c>SystemParameterTests</c> 會檢查綁定、範圍、白名單與文件）。
/// </summary>
public static class SystemParameterCatalog
{
    public const string GroupIdentity = "系統識別";
    public const string GroupRetention = "資料保留";
    public const string GroupMonitoring = "監控與告警";
    public const string GroupSecurity = "安全與流量";
    public const string GroupBackup = "備份";
    public const string GroupPassword = "密碼與登入";
    public const string GroupAiQuota = "AI 用量";
    public const string GroupAiModel = "AI 模型";
    public const string GroupSystemReport = "系統巡檢報告";

    private const string NextRetentionRun = "下一次排程清理時（預設每天 03:00）";
    private const string NextPasswordSet = "之後設定的密碼（現有的密碼不受影響）";
    private const string ReasoningNote = "推論等級越高，回答通常越周全，但等待越久、推理 Token（費用）越多。空白代表沿用設定檔的 AiSettings:AgentReasoningEffort（預設不送，由模型自己決定）。實際接受哪些值依模型而定，模型不接受的值會在送出時被拒（例如 Azure gpt-6.1-sol 不接受 none）。";

    private const string ReasoningBlank = "沿用 AiSettings:AgentReasoningEffort";

    private const string ModelNote = "空白代表使用 AiSettings:Model（設定檔的預設模型）。Azure OpenAI 請填部署名稱；端點與金鑰共用預設設定。新模型記得在 AiPricingSettings 補費率，否則記為未定價。";

    private const string CapacityNote = "磁碟包含程式、資料庫、備份、日誌與各資料目錄所在的每一顆；預估天數依每日容量快照的成長速度推算，快照少於 7 天時不預估。紅燈與橙燈的百分比、GB 也是「系統健康監控」磁碟空間一項的門檻（異常、警示），下次打開那一頁就生效。";

    private const string QuotaNote = "以「Token 用量」記錄的台幣費用加總，未定價的模型以 0 計；達 80% 與 100% 各通知一次。";

    public static IReadOnlyList<SystemParameterDefinition> All { get; } =
    [
        Define<SystemSettings, string>(nameof(SystemSettings), x => x.SystemInformation.SystemName, GroupIdentity,
            "系統名稱", "登入頁、側邊欄、瀏覽器分頁、「關於」、PDF 報告與系統寄出的信件都會顯示。",
            "信件與 PDF 立即；已開啟的畫面在換頁或重新整理後", required: true, maxLength: 50),
        Define<SystemSettings, string>(nameof(SystemSettings), x => x.SystemInformation.SystemDescription, GroupIdentity,
            "系統簡介", "登入頁、首頁與「關於」顯示的一句話說明；可以留空。",
            "已開啟的畫面在換頁或重新整理後", maxLength: 200),

        Define<LogRetentionSettings, int>(LogRetentionSettings.SectionName, x => x.ExceptionLogDays, GroupRetention,
            "系統例外紀錄保留天數", "最後發生早於這麼多天前的例外紀錄（連同堆疊檔）會被自動刪除。",
            NextRetentionRun + "；「系統例外紀錄」頁的清除按鈕立即使用", unit: "天", zeroMeaning: "不自動清除", isRetention: true),
        Define<LogRetentionSettings, int>(LogRetentionSettings.SectionName, x => x.AuditLogDays, GroupRetention,
            "稽核紀錄保留天數", "早於這麼多天前的稽核紀錄會被自動刪除。稽核是責任證據，有保存規定時請依規定設定。",
            NextRetentionRun + "；「稽核紀錄」頁的清除按鈕立即使用", unit: "天", zeroMeaning: "不自動清除", isRetention: true),
        Define<LogRetentionSettings, int>(LogRetentionSettings.SectionName, x => x.AuditBrowsingLogDays, GroupRetention,
            "稽核紀錄（瀏覽類）保留天數", "換頁、搜尋、打開來看這類稽核紀錄的保留天數；筆數最多，所以比上面的「稽核紀錄保留天數」短。只在「稽核：記錄瀏覽類事件」開啟時才會產生這類紀錄。",
            NextRetentionRun + "；「稽核紀錄」頁的清除按鈕立即使用", unit: "天", zeroMeaning: "不自動清除", isRetention: true),
        Define<AuditLogSettings, bool>(AuditLogSettings.SectionName, x => x.RecordFieldChanges, GroupRetention,
            "稽核：記錄修改前後差異", "修改資料時，是否把「改了哪些欄位、舊值與新值」存成稽核的詳細內容（「異動歷程」與「稽核紀錄」明細看得到）。關閉時仍會記下誰在何時修改了哪一筆，只是沒有差異。差異可能含個人資料。",
            "下一次修改起"),
        Define<AuditLogSettings, bool>(AuditLogSettings.SectionName, x => x.RecordBrowsing, GroupRetention,
            "稽核：記錄瀏覽類事件", "是否記錄每個人換了哪一頁、按搜尋查了什麼、打開了哪一筆（包含誰看過稽核紀錄）。這類紀錄筆數最多，是稽核資料變大的主因；登入、權限拒絕、新增、修改、刪除不受這個開關影響，永遠照記。",
            "下一次換頁或搜尋起"),
        Define<LogRetentionSettings, int>(LogRetentionSettings.SectionName, x => x.TokenUsageLogDays, GroupRetention,
            "Token 用量紀錄保留天數", "早於這麼多天前的 Token 用量紀錄（連同原始檔）會被自動刪除。",
            NextRetentionRun, unit: "天", zeroMeaning: "不自動清除", isRetention: true),
        Define<AiCallLogSettings, int>(AiCallLogSettings.SectionName, x => x.RetentionDays, GroupRetention,
            "AI 對話紀錄保留天數", "早於這麼多天前的 AI 對話紀錄（連同內容檔）會被自動刪除。內容含日誌與例外堆疊，不宜留太久。",
            NextRetentionRun, unit: "天", isRetention: true),
        Define<AiCallLogSettings, bool>(AiCallLogSettings.SectionName, x => x.Enabled, GroupRetention,
            "記錄 AI 對話內容", "是否把每次 AI 呼叫的完整請求與回應記進「AI 對話紀錄」。關閉後不再記錄，舊紀錄照樣依天數過期。",
            "下一次 AI 呼叫起"),
        Define<AiAgentConversationSettings, int>(AiAgentConversationSettings.SectionName, x => x.RetentionDays, GroupRetention,
            "Agent 對話保留天數", "最後一次對話早於這麼多天前的 Agent 對話（連同內容檔）會被自動刪除。對話含工具查到的業務資料，不宜留太久。",
            NextRetentionRun + "；Agent 畫面上「會保存 N 天」的說明立即", unit: "天", isRetention: true),
        Define<SystemReportSettings, int>(SystemReportSettings.SectionName, x => x.DailyRetentionDays, GroupRetention,
            "巡檢報告保留天數（日報）", "產出早於這麼多天前的系統巡檢日報與手動產生的報告（連同內容檔）會被自動刪除；舊版巡檢報告也用這個天數。",
            NextRetentionRun + "；「系統巡檢報告」頁上「保存 N 天」的說明立即", unit: "天", isRetention: true),
        Define<SystemReportSettings, int>(SystemReportSettings.SectionName, x => x.WeeklyRetentionDays, GroupRetention,
            "巡檢報告保留天數（週報）", "產出早於這麼多天前的系統巡檢週報（連同內容檔）會被自動刪除。",
            NextRetentionRun + "；「系統巡檢報告」頁上「保存 N 天」的說明立即", unit: "天", isRetention: true),
        Define<SystemReportSettings, int>(SystemReportSettings.SectionName, x => x.MonthlyRetentionDays, GroupRetention,
            "巡檢報告保留天數（月報）", "產出早於這麼多天前的系統巡檢月報（連同內容檔）會被自動刪除。月報附有每季的帳號與權限清查，是資安稽核的留存，請依內控要求設定（預設 3 年）。",
            NextRetentionRun + "；「系統巡檢報告」頁上「保存 N 天」的說明立即", unit: "天", isRetention: true),
        Define<SystemReportSettings, int>(SystemReportSettings.SectionName, x => x.CapacitySnapshotRetentionDays, GroupRetention,
            "容量快照保留天數", "每天記一次的磁碟與資料目錄用量保留多久。系統巡檢報告用它預估「幾天後用完」，太短會預估不準。",
            NextRetentionRun, unit: "天", isRetention: true),
        Define<SoftDeleteSettings, int>(SoftDeleteSettings.SectionName, x => x.PurgeAfterDays, GroupRetention,
            "已刪除資料保留天數", "專案、分類、團隊、使用者、角色被刪除超過這麼多天，就永久刪除（專案連同附件檔）。",
            NextRetentionRun, unit: "天", zeroMeaning: "不自動永久刪除", isRetention: true),
        Define<NotificationSettings, int>(NotificationSettings.SectionName, x => x.RetentionDays, GroupRetention,
            "站內通知保留天數", "建立超過這麼多天的站內通知（不論已讀未讀）會被自動刪除。",
            NextRetentionRun, unit: "天", zeroMeaning: "不自動清除", isRetention: true),
        Define<EmailDeliverySettings, int>(EmailDeliverySettings.SectionName, x => x.RetentionDays, GroupRetention,
            "寄信紀錄保留天數", "建立超過這麼多天的寄信紀錄會被自動刪除；還在等待寄出或重試的信不刪。",
            NextRetentionRun, unit: "天", zeroMeaning: "不自動清除", isRetention: true),
        Define<NotificationSettings, int>(NotificationSettings.SectionName, x => x.ReadRetentionDays, GroupRetention,
            "已讀站內通知保留天數", "標為已讀超過這麼多天的站內通知會被自動刪除；未讀的仍依「站內通知保留天數」。",
            NextRetentionRun, unit: "天", zeroMeaning: "不提早刪除", isRetention: true),
        Define<ScheduledJobSettings, int>(ScheduledJobSettings.SectionName, x => x.JobRunRetentionDays, GroupRetention,
            "排程執行紀錄保留天數", "「排程作業」頁的執行紀錄保留多久。",
            "下一次任何排程作業執行完時", unit: "天", zeroMeaning: "不清除", min: 0, max: 36500, isRetention: true),

        Define<SlowOperationSettings, int>(SlowOperationSettings.SectionName, x => x.HttpRequestMs, GroupMonitoring,
            "慢請求門檻", "一個 HTTP 請求超過這麼久，就在日誌記一筆警告。",
            "立即", unit: "毫秒", zeroMeaning: "不記錄"),
        Define<SlowOperationSettings, int>(SlowOperationSettings.SectionName, x => x.DbCommandMs, GroupMonitoring,
            "慢查詢門檻", "一個資料庫指令超過這麼久，就在日誌記一筆警告。",
            "立即", unit: "毫秒", zeroMeaning: "不記錄"),
        Define<SlowOperationSettings, int>(SlowOperationSettings.SectionName, x => x.ExternalCallMs, GroupMonitoring,
            "慢寄信門檻", "寄出一封信超過這麼久，就在日誌記一筆警告。",
            "立即", unit: "毫秒", zeroMeaning: "不記錄"),
        Define<SlowOperationSettings, int>(SlowOperationSettings.SectionName, x => x.AiCallMs, GroupMonitoring,
            "慢 AI 呼叫門檻", "一次 AI 呼叫超過這麼久，就在日誌記一筆警告。",
            "立即", unit: "毫秒", zeroMeaning: "不記錄"),
        Define<ExceptionAlertSettings, int>(ExceptionAlertSettings.SectionName, x => x.BurstThreshold, GroupMonitoring,
            "例外告警：暴增門檻", "同一段時間內例外發生這麼多次，就寄告警信。收件人在設定檔，沒有收件人時不寄。",
            "立即（下一個例外起）", unit: "次"),
        Define<ExceptionAlertSettings, int>(ExceptionAlertSettings.SectionName, x => x.BurstWindowMinutes, GroupMonitoring,
            "例外告警：暴增視窗", "計算「暴增」的時間長度。",
            "立即（下一個例外起）", unit: "分鐘"),
        Define<ExceptionAlertSettings, int>(ExceptionAlertSettings.SectionName, x => x.PerSignatureCooldownMinutes, GroupMonitoring,
            "例外告警：同類冷卻時間", "同一種例外寄過告警後，這段時間內不再為它寄信。",
            "立即（下一個例外起）", unit: "分鐘", zeroMeaning: "不冷卻"),
        Define<ExceptionAlertSettings, int>(ExceptionAlertSettings.SectionName, x => x.MaxEmailsPerHour, GroupMonitoring,
            "例外告警：每小時上限", "全系統每小時最多寄出幾封告警信，超過的併入下一封。",
            "立即（下一個例外起）", unit: "封"),
        Define<EmailDeliverySettings, int>(EmailDeliverySettings.SectionName, x => x.MaxRetries, GroupMonitoring,
            "寄信失敗重試次數", "連線失敗、逾時、郵件伺服器回「稍後再試」這類暫時性失敗要重試幾次，間隔依序 1、5、15、30、60 分鐘。帳密錯誤、收件者被拒這類失敗不重試。",
            "下一次寄送失敗起", unit: "次", zeroMeaning: "不重試"),
        Define<ClientErrorReportingSettings, bool>(ClientErrorReportingSettings.SectionName, x => x.Enabled, GroupMonitoring,
            "回報瀏覽器端錯誤", "使用者瀏覽器裡發生的錯誤（JavaScript 與畫面程式）是否記進「系統例外紀錄」；連線中斷、資源載入失敗與安全政策擋下的內容是否記進日誌檔。",
            "關閉立即生效；開啟只對之後才載入的頁面"),
        Define<ClientErrorReportingSettings, int>(ClientErrorReportingSettings.SectionName, x => x.MaxPerCircuitPerMinute, GroupMonitoring,
            "瀏覽器錯誤每分鐘上限", "每位使用者每分鐘最多記幾筆瀏覽器端錯誤，避免一個壞掉的頁面灌爆例外紀錄；超過的留在瀏覽器，稍後再送。",
            "立即", unit: "筆"),

        Define<RateLimitSettings, int>(RateLimitSettings.SectionName, x => x.ApiRequestsPerMinute, GroupSecurity,
            "API 每分鐘請求上限", "每個使用者（未登入則每個 IP）每分鐘可以呼叫 Web API 幾次，超過回 429。",
            "立即（計數重新開始）", unit: "次", min: 1, max: 100_000),
        Define<RateLimitSettings, int>(RateLimitSettings.SectionName, x => x.LoginRequestsPerMinute, GroupSecurity,
            "登入每分鐘請求上限", "每個 IP 每分鐘可以呼叫登入 API 幾次。調高會削弱對暴力猜密碼的防護。",
            "立即（計數重新開始）", unit: "次", min: 1, max: 100_000),
        Define<PasswordResetSettings, int>(PasswordResetSettings.SectionName, x => x.TokenLifetimeMinutes, GroupSecurity,
            "重設密碼連結有效時間", "「忘記密碼」寄出的連結多久後失效。",
            "之後寄出的連結（已寄出的維持原本的期限）", unit: "分鐘"),
        Define<PasswordResetSettings, int>(PasswordResetSettings.SectionName, x => x.RequestCooldownSeconds, GroupSecurity,
            "重設密碼申請冷卻時間", "同一個帳號兩次申請「忘記密碼」至少要隔多久。",
            "立即", unit: "秒", zeroMeaning: "不限制"),

        Define<PasswordPolicySettings, int>(PasswordPolicySettings.SectionName, x => x.MinimumLength, GroupPassword,
            "密碼最少字元數", "設定密碼（新增使用者、管理員改密碼、變更密碼、忘記密碼重設）時至少要有幾個字元。",
            NextPasswordSet, unit: "字元"),
        Define<PasswordPolicySettings, bool>(PasswordPolicySettings.SectionName, x => x.RequireLetter, GroupPassword,
            "密碼須含英文字母", "密碼必須包含至少一個英文字母（大小寫皆可）。", NextPasswordSet),
        Define<PasswordPolicySettings, bool>(PasswordPolicySettings.SectionName, x => x.RequireDigit, GroupPassword,
            "密碼須含數字", "密碼必須包含至少一個數字。", NextPasswordSet),
        Define<PasswordPolicySettings, bool>(PasswordPolicySettings.SectionName, x => x.RequireUppercase, GroupPassword,
            "密碼須含大寫字母", "密碼必須包含至少一個大寫英文字母。", NextPasswordSet),
        Define<PasswordPolicySettings, bool>(PasswordPolicySettings.SectionName, x => x.RequireSymbol, GroupPassword,
            "密碼須含符號", "密碼必須包含至少一個英數字以外的符號（例如 ! @ # -）。", NextPasswordSet),
        Define<PasswordPolicySettings, int>(PasswordPolicySettings.SectionName, x => x.HistoryCount, GroupPassword,
            "不可重複最近幾次的密碼", "新密碼不可與最近這麼多次用過的密碼相同（含目前的密碼）。",
            NextPasswordSet, unit: "次", zeroMeaning: "不檢查"),
        Define<PasswordPolicySettings, int>(PasswordPolicySettings.SectionName, x => x.ExpiryDays, GroupPassword,
            "密碼有效天數", "密碼設定後幾天到期；到期後登入會被導去變更密碼，到期前 7 天內會收到一次站內通知。support 帳號與只用 Google 登入的帳號不受影響。",
            "立即（已登入的人在下一次換頁時判斷）", unit: "天", zeroMeaning: "不過期"),
        Define<LockoutSettings, int>(LockoutSettings.SectionName, x => x.MaxFailedAttempts, GroupPassword,
            "連續輸錯幾次鎖定", "同一個帳號連續輸錯密碼這麼多次就暫時鎖定，並通知管理員。調高會削弱對猜密碼的防護。",
            "下一次登入嘗試起", unit: "次"),
        Define<LockoutSettings, int>(LockoutSettings.SectionName, x => x.LockoutMinutes, GroupPassword,
            "鎖定時間", "帳號被鎖定後多久自動解除；管理員也可以在「使用者管理」立即解鎖。",
            "之後發生的鎖定（已鎖定的維持原本的時間）", unit: "分鐘"),
        Define<LoginFailureAlertSettings, int>(LoginFailureAlertSettings.SectionName, x => x.Threshold, GroupPassword,
            "登入失敗告警門檻", "全系統在時間窗內的登入失敗次數（不分帳號、不分 IP，含不存在的帳號）達到這個數，就通知全體管理員並寄信。同一個帳號連續輸錯由上面的鎖定處理；這裡抓的是有人對很多帳號猜密碼。",
            "下一次登入失敗起", unit: "次", zeroMeaning: "不告警"),
        Define<LoginFailureAlertSettings, int>(LoginFailureAlertSettings.SectionName, x => x.WindowMinutes, GroupPassword,
            "登入失敗告警時間窗", "統計最近幾分鐘內的登入失敗。",
            "下一次登入失敗起", unit: "分鐘"),
        Define<LoginFailureAlertSettings, int>(LoginFailureAlertSettings.SectionName, x => x.CooldownMinutes, GroupPassword,
            "登入失敗告警冷卻時間", "發出告警後多久內不再重發，避免攻擊持續時一直收到通知。重新啟動網站後會重新計算。",
            "下一次告警起", unit: "分鐘"),
        Define<TwoFactorSettings, bool>(TwoFactorSettings.SectionName, x => x.RequireForAdmins, GroupPassword,
            "管理員必須使用兩步驟驗證", "開啟後，勾了「管理員」的帳號必須啟用兩步驟驗證，未啟用者登入後先被帶去設定。support 帳號與只用 Google 登入的帳號除外。",
            "立即（已登入的管理員在下一次換頁時判斷）"),
        Define<TwoFactorSettings, int>(TwoFactorSettings.SectionName, x => x.RememberDeviceDays, GroupPassword,
            "記住裝置天數", "輸入驗證碼時勾選「記住這台裝置」後，這麼多天內在同一個瀏覽器登入不再要求驗證碼；改密碼或被強制登出後失效。",
            "之後勾選的裝置", unit: "天", zeroMeaning: "不提供「記住這台裝置」"),

        Define<AiQuotaSettings, int>(AiQuotaSettings.SectionName, x => x.GlobalDailyTwd, GroupAiQuota,
            "全系統每日上限", "所有人今天的 AI 費用合計達到這個金額後，AI 分析暫停到明天 00:00。" + QuotaNote + "管理員收到通知，達上限時另寄信。",
            "下一次 AI 呼叫起", unit: "元（新台幣）", zeroMeaning: "不限制"),
        Define<AiQuotaSettings, int>(AiQuotaSettings.SectionName, x => x.GlobalMonthlyTwd, GroupAiQuota,
            "全系統每月上限", "所有人本月的 AI 費用合計達到這個金額後，AI 分析暫停到下個月 1 日 00:00。" + QuotaNote + "管理員收到通知，達上限時另寄信。",
            "下一次 AI 呼叫起", unit: "元（新台幣）", zeroMeaning: "不限制"),
        Define<AiQuotaSettings, int>(AiQuotaSettings.SectionName, x => x.PerUserDailyTwd, GroupAiQuota,
            "每人每日上限", "同一個人今天的 AI 費用達到這個金額後，他的 AI 分析暫停到明天 00:00。" + QuotaNote + "本人收到通知。",
            "下一次 AI 呼叫起", unit: "元（新台幣）", zeroMeaning: "不限制"),
        Define<AiQuotaSettings, int>(AiQuotaSettings.SectionName, x => x.PerUserMonthlyTwd, GroupAiQuota,
            "每人每月上限", "同一個人本月的 AI 費用達到這個金額後，他的 AI 分析暫停到下個月 1 日 00:00。" + QuotaNote + "本人收到通知。",
            "下一次 AI 呼叫起", unit: "元（新台幣）", zeroMeaning: "不限制"),

        Define<AiModelSettings, string>(AiModelSettings.SectionName, x => x.LogAnalysis, GroupAiModel,
            "AI 日誌分析使用的模型", "日誌檢視頁「AI 分析」用的模型。" + ModelNote,
            "下一次 AI 呼叫起", maxLength: AiModelSettings.MaxModelLength),
        Define<AiModelSettings, string>(AiModelSettings.SectionName, x => x.ExceptionAnalysis, GroupAiModel,
            "AI 例外分析使用的模型", "系統例外紀錄「AI 分析」與追問用的模型。" + ModelNote,
            "下一次 AI 呼叫起", maxLength: AiModelSettings.MaxModelLength),
        Define<AiModelSettings, string>(AiModelSettings.SectionName, x => x.AdminAssistant, GroupAiModel,
            "系統管理助理使用的模型", "「系統管理助理」對話用的模型。工具呼叫需要支援 function calling 的模型。" + ModelNote,
            "下一則訊息起（每則訊息都重新建立助理；畫面上的「使用模型」在開對話或接續時更新）", maxLength: AiModelSettings.MaxModelLength),
        Define<AiReasoningSettings, string>(AiReasoningSettings.SectionName, x => x.AdminAssistant, GroupAiModel,
            "系統管理助理的推論等級", "「系統管理助理」對話送出的推論等級（每則訊息前的分派判斷不送）。" + ReasoningNote,
            "下一則訊息起", allowedValues: AiSettings.AgentReasoningEffortValues, blankMeaning: ReasoningBlank),
        Define<AiModelSettings, string>(AiModelSettings.SectionName, x => x.AdminAssistantRouter, GroupAiModel,
            "系統管理助理分派使用的模型", "「系統管理助理」每則訊息前判斷屬於哪些領域用的模型，可以選便宜的模型。空白時用設定檔的快速模型（AiSettings:FastModel）；快速模型也沒填，才用「系統管理助理使用的模型」。",
            "下一則訊息起", maxLength: AiModelSettings.MaxModelLength),

        Define<BackupSettings, int>(BackupSettings.SectionName, x => x.KeepCount, GroupBackup,
            "備份保留份數", "保留最新幾份系統備份，較舊的在下一次備份成功後刪除（備份失敗時不刪）。",
            "下一次備份成功時（預設每天 02:00）", unit: "份", zeroMeaning: "不自動刪除舊備份", isRetention: true),
        Define<BackupSettings, bool>(BackupSettings.SectionName, x => x.IncludeAiCallLogs, GroupBackup,
            "備份 AI 對話內容", "是否一併備份 AI 對話紀錄的內容檔。內容含日誌與例外堆疊、檔案較大，預設不備份。",
            "下一次備份起"),
        Define<BackupSettings, bool>(BackupSettings.SectionName, x => x.IncludeAiAgentConversations, GroupBackup,
            "備份 Agent 對話", "是否一併備份 Agent 對話的內容檔。不備份時，還原後對話清單仍在但點開會提示內容已不存在；預設不備份。",
            "下一次備份起"),

        Define<SystemReportSettings, string>(SystemReportSettings.SectionName, x => x.DailyTime, GroupSystemReport,
            "日報產生時間", "每天幾點產生系統巡檢日報（24 小時制 HH:mm），報告涵蓋前一天 00:00～24:00。要不要產生在「排程作業」頁的「系統巡檢日報」開關。有紅燈或橙燈才通知管理員並寄信。",
            "約一分鐘內（「排程作業」頁的下次執行時間會跟著變）", required: true, maxLength: 5),
        Define<SystemReportSettings, int>(SystemReportSettings.SectionName, x => x.WeeklyDayOfWeek, GroupSystemReport,
            "週報產生日（星期幾）", "每週星期幾產生系統巡檢週報：1＝星期一、2＝星期二 … 7＝星期日。報告涵蓋上週一～週日，加上和前一週的趨勢比較、容量成長與備份可還原驗證，一律通知所有管理員並寄信。要不要產生在「排程作業」頁的「系統巡檢週報」開關。",
            "約一分鐘內（「排程作業」頁的下次執行時間會跟著變）"),
        Define<SystemReportSettings, string>(SystemReportSettings.SectionName, x => x.WeeklyTime, GroupSystemReport,
            "週報產生時間", "週報在那一天的幾點產生（24 小時制 HH:mm）。週報會驗證最新的備份（解開資料庫做完整性檢查），請避開系統備份的時間。",
            "約一分鐘內（「排程作業」頁的下次執行時間會跟著變）", required: true, maxLength: 5),
        Define<SystemReportSettings, int>(SystemReportSettings.SectionName, x => x.MonthlyDay, GroupSystemReport,
            "月報產生日（每月幾號）", "每月幾號產生系統巡檢月報（1～28）。報告涵蓋上個月，週報的內容之外再加 AI 費用；1、4、7、10 月產生的那份另附上一季的帳號與權限清查。要不要產生在「排程作業」頁的「系統巡檢月報」開關。",
            "約一分鐘內（「排程作業」頁的下次執行時間會跟著變）"),
        Define<SystemReportSettings, string>(SystemReportSettings.SectionName, x => x.MonthlyTime, GroupSystemReport,
            "月報產生時間", "月報在那一天的幾點產生（24 小時制 HH:mm）。",
            "約一分鐘內（「排程作業」頁的下次執行時間會跟著變）", required: true, maxLength: 5),
        Define<SystemReportSettings, bool>(SystemReportSettings.SectionName, x => x.AiNarrativeEnabled, GroupSystemReport,
            "AI 寫報告說明", "是否請 AI 依報告的燈號與數字寫「整體狀況、建議處理順序、下期預測」（只送去識別的數字，每份約 NT$ 1 以內）。關閉時改用固定句型；燈號與數字一律由程式判定，不受影響。日報全部綠燈時不呼叫 AI。",
            "下一份報告起"),
        Define<SystemReportSettings, int>(SystemReportSettings.SectionName, x => x.CapacityRedFreePercent, GroupSystemReport,
            "容量紅燈：可用空間低於", "任一顆磁碟的可用空間低於這個百分比就是紅燈（已發生問題）。" + CapacityNote,
            "下一份報告起", unit: "%"),
        Define<SystemReportSettings, int>(SystemReportSettings.SectionName, x => x.CapacityRedFreeGb, GroupSystemReport,
            "容量紅燈：可用空間低於（GB）", "不論百分比，可用空間低於這麼多 GB 也是紅燈（大容量磁碟的百分比看起來還很多時用）。",
            "下一份報告起", unit: "GB", zeroMeaning: "不檢查"),
        Define<SystemReportSettings, int>(SystemReportSettings.SectionName, x => x.CapacityRedForecastDays, GroupSystemReport,
            "容量紅燈：預估幾天內用完", "依成長速度預估這麼多天內會用完就是紅燈。",
            "下一份報告起", unit: "天"),
        Define<SystemReportSettings, int>(SystemReportSettings.SectionName, x => x.CapacityOrangeFreePercent, GroupSystemReport,
            "容量橙燈：可用空間低於", "可用空間低於這個百分比就是橙燈（即將發生，要開始處理）。設得比紅燈小時以紅燈為準。",
            "下一份報告起", unit: "%"),
        Define<SystemReportSettings, int>(SystemReportSettings.SectionName, x => x.CapacityOrangeForecastDays, GroupSystemReport,
            "容量橙燈：預估幾天內用完", "依成長速度預估這麼多天內會用完就是橙燈，報告會寫出預估用完的日期。設得比紅燈小時以紅燈為準。",
            "下一份報告起", unit: "天"),
        Define<SystemReportSettings, int>(SystemReportSettings.SectionName, x => x.CapacityYellowForecastDays, GroupSystemReport,
            "容量黃燈：預估幾天內用完", "依成長速度預估這麼多天內會用完就是黃燈（注意，開始準備擴充）。設得比橙燈小時以橙燈為準。",
            "下一份報告起", unit: "天"),
    ];

    private static readonly Dictionary<string, SystemParameterDefinition> ByKey =
        All.ToDictionary(x => x.Key, StringComparer.OrdinalIgnoreCase);

    public static SystemParameterDefinition? Find(string key) => ByKey.GetValueOrDefault(key);

    public static IEnumerable<string> Sections => All.Select(x => x.SectionName).Distinct(StringComparer.OrdinalIgnoreCase);

    private static SystemParameterDefinition Define<TOptions, TValue>(
        string sectionName,
        Expression<Func<TOptions, TValue>> property,
        string group,
        string label,
        string description,
        string effectNote,
        string? unit = null,
        string? zeroMeaning = null,
        int? min = null,
        int? max = null,
        int? maxLength = null,
        bool required = false,
        bool isRetention = false,
        IReadOnlyList<string>? allowedValues = null,
        string? blankMeaning = null)
        where TOptions : class
    {
        var members = new Stack<PropertyInfo>();
        for (var expression = property.Body; expression is MemberExpression member; expression = member.Expression!)
        {
            members.Push((PropertyInfo)member.Member);
        }

        var leaf = members.Last();
        var propertyPath = string.Join(':', members.Select(x => x.Name));
        var range = leaf.GetCustomAttribute<RangeAttribute>();
        var kind = typeof(TValue) == typeof(int) ? SystemParameterKind.Int
            : typeof(TValue) == typeof(bool) ? SystemParameterKind.Bool
            : typeof(TValue) == typeof(string) ? SystemParameterKind.String
            : throw new InvalidOperationException($"系統參數只支援 int、bool、string：{sectionName}:{propertyPath}");

        return new SystemParameterDefinition
        {
            Key = $"{sectionName}:{propertyPath}",
            SectionName = sectionName,
            PropertyPath = propertyPath,
            OptionsType = typeof(TOptions),
            Group = group,
            Label = label,
            Description = description,
            EffectNote = effectNote,
            Kind = kind,
            Unit = unit,
            ZeroMeaning = zeroMeaning,
            Min = min ?? (range is null ? null : Convert.ToInt32(range.Minimum, System.Globalization.CultureInfo.InvariantCulture)),
            Max = max ?? (range is null ? null : Convert.ToInt32(range.Maximum, System.Globalization.CultureInfo.InvariantCulture)),
            MaxLength = maxLength,
            Required = required,
            IsRetention = isRetention,
            AllowedValues = allowedValues,
            BlankMeaning = blankMeaning,
            ValidateSection = ValidateWithOptionsPipeline<TOptions>,
        };
    }

    /// <summary>
    /// 用真的 options 管線綁定並驗證：DI 裡這個類型的所有 <see cref="IValidateOptions{TOptions}"/>
    /// （DataAnnotations、<c>.Validate(...)</c> 規則、自訂驗證器）都會執行，與啟動時、執行期 reload 時的判斷一致。
    /// </summary>
    private static IReadOnlyList<string> ValidateWithOptionsPipeline<TOptions>(IServiceProvider services, IConfiguration section)
        where TOptions : class
    {
        var factory = new OptionsFactory<TOptions>(
            [new NamedConfigureFromConfigurationOptions<TOptions>(Options.DefaultName, section)],
            services.GetServices<IPostConfigureOptions<TOptions>>(),
            services.GetServices<IValidateOptions<TOptions>>());
        try
        {
            factory.Create(Options.DefaultName);
            return [];
        }
        catch (OptionsValidationException ex)
        {
            return ex.Failures.ToList();
        }
        catch (InvalidOperationException ex)
        {
            // 綁定時型別轉換失敗（例如數字欄位拿到文字）。
            return [ex.Message];
        }
    }
}
